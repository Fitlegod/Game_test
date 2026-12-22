using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public class CombatRegressionTests
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [Test]
    public void BattleRewardsUseSelectedClassEvenWithOtherClassAsDefault()
    {
        var monk = AssetDatabase.LoadAssetAtPath<RunCharacterData>("Assets/Data/Characters/Monk.asset");
        var warlock = AssetDatabase.LoadAssetAtPath<RunCharacterData>("Assets/Data/Characters/Warlock.asset");
        Assert.AreEqual(10, warlock.startingDeck.Count);
        Assert.AreEqual(4, warlock.startingDeck.Distinct().Count());
        Assert.AreEqual(31, warlock.rewardLibrary.Cards.Count);
        Assert.AreEqual(35, warlock.startingDeck.Concat(warlock.rewardLibrary.Cards).Distinct().Count());

        var node = new GameObject("Class reward test");
        try
        {
            var map = node.AddComponent<MapManager>();
            var type = typeof(MapManager);
            var create = type.GetMethod("CreateReward", PrivateInstance);
            var library = type.GetField("rewardLibrary", PrivateInstance);
            foreach (var character in new[] { monk, warlock })
            {
                library.SetValue(map, character == monk ? warlock.rewardLibrary : monk.rewardLibrary);
                var run = new MapRunState("class rewards", character.startingHP, character: character);
                type.GetProperty(nameof(MapManager.RunState)).SetValue(map, run);
                var allowed = new HashSet<string>(character.rewardLibrary.Cards
                    .SelectMany(card => new[] { card, card.upgradedVersion }).Where(card => card != null)
                    .Select(card => card.nameKey));
                foreach (var roomType in new[] { RoomType.Enemy, RoomType.Elite, RoomType.Boss })
                    foreach (int row in new[] { 2, 9, 17 })
                        for (int id = 0; id < 30; id++)
                        {
                            var room = new MapNode { id = id, row = row, type = roomType };
                            var reward = (RunCheckpoint.PendingReward)create.Invoke(map,
                                new object[] { room, 1, false, RunCheckpoint.BattleReward.Standard, 0 });
                            var offers = reward.cardOffers.Single().cards;
                            Assert.AreEqual(3, offers.Length);
                            Assert.IsTrue(offers.All(allowed.Contains), character.id + " " + roomType);
                        }
            }
        }
        finally { Object.DestroyImmediate(node); }
    }

    [Test]
    public void GlowAddsDamageBeforeVulnerabilityAndTicksAndHealingConsumeIt()
    {
        var combatNode = new GameObject("Glow test combat");
        var playerNode = new GameObject("Glow test player");
        var enemyNode = new GameObject("Glow test enemy");
        try
        {
            var combat = combatNode.AddComponent<CombatManager>();
            combat.ResetForNewCombat(new System.Random(19));
            var player = playerNode.AddComponent<Player>();
            player.combatManager = combat;
            player.maxHP = 100;
            player.Init();
            combat.SetPlayer(player);
            var enemy = enemyNode.AddComponent<Enemy>();
            enemy.combatManager = combat;
            enemy.maxHP = 100;
            enemy.Init();
            combat.RegisterEnemies(new List<Enemy> { enemy });

            enemy.AddEffectStacks(StatusEffectType.Glow, 4, player);
            enemy.AddEffectStacks(StatusEffectType.Vulnerable, 1, player);
            var hit = new InstantActionEntry { kind = InstantActionKind.Damage, amount = 10 };
            hit.Apply(combat, player, enemy);
            Assert.AreEqual(79, enemy.CurrentHP);
            Assert.AreEqual(3, enemy.GetStacks(StatusEffectType.Glow));

            enemy.LoseHP(2);
            Assert.AreEqual(74, enemy.CurrentHP);
            Assert.AreEqual(2, enemy.GetStacks(StatusEffectType.Glow));
            enemy.Heal(2);
            Assert.AreEqual(76, enemy.CurrentHP);
            Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Glow));
        }
        finally
        {
            Object.DestroyImmediate(enemyNode);
            Object.DestroyImmediate(playerNode);
            Object.DestroyImmediate(combatNode);
        }
    }

    [Test]
    public void KnowledgeShowsTwoAdditionalActionsOfEachEnemyAndNegativeKnowledgeHidesIntent()
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            var assembly = typeof(CombatManager).Assembly;
            var timeline = assembly.GetType("CombatTimeline");
            var lineType = assembly.GetType("TimelineLine");
            var lines = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(lineType));
            var read = timeline.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic);
            var kind = lineType.GetField("Kind", PrivateInstance);
            var time = lineType.GetField("Time", PrivateInstance);

            player.AddEffectStacks(StatusEffectType.Knowledge, 2, player);
            read.Invoke(null, new object[] { combat, 0, 12, lines });
            var future = lines.Cast<object>().Where(line => kind.GetValue(line).ToString() == "Action")
                .Select(line => (int)time.GetValue(line)).OrderBy(value => value).ToArray();
            CollectionAssert.AreEqual(new[] { 5, 5, 7, 7 }, future);

            player.AddEffectStacks(StatusEffectType.Knowledge, -3, player);
            read.Invoke(null, new object[] { combat, 0, 12, lines });
            var revealed = lines.Cast<object>().Where(line => kind.GetValue(line).ToString() == "Action");
            Assert.IsEmpty(revealed);
            Assert.AreEqual(2, lines.Cast<object>().Count(line => kind.GetValue(line).ToString() == "Hidden"));
        });
    }

    [Test]
    public void MemoryRecognizesTheSecondEnemyAfterFirstKillAndAfterReload()
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            var memory = AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/WarlockMemory_data.asset");
            Card.ApplyAllEffects(memory, combat, right);
            Assert.AreEqual(1, player.GetStacks(StatusEffectType.Knowledge));

            left.TakeDamage(left.CurrentHP, player);
            Card.ApplyAllEffects(memory, combat, right);
            Assert.AreEqual(1 + 1 + memory.warlockAmount, player.GetStacks(StatusEffectType.Knowledge));

            var map = new MapData();
            map.nodes.Add(new MapNode { id = 0, type = RoomType.Start });
            Assert.IsTrue(run.TrySelect(map, 0));
            var checkpoint = (RunCheckpoint)typeof(MapRunState).GetMethod("CaptureCheckpoint", PrivateInstance).Invoke(run, null);
            var saved = JsonUtility.FromJson<RunCheckpoint>(JsonUtility.ToJson(checkpoint));
            var restore = typeof(MapRunState).GetMethod("RestoreCheckpoint", BindingFlags.Static | BindingFlags.NonPublic);
            var loaded = (MapRunState)restore.Invoke(null,
                new object[] { saved, map, run.Character, Array.Empty<CardData>(), Array.Empty<PotionData>(), null });
            Assert.IsNotNull(loaded);
            typeof(Player).GetProperty(nameof(Player.Run)).SetValue(player, loaded);

            int before = (int)player.GetStacks(StatusEffectType.Knowledge);
            Card.ApplyAllEffects(memory, combat, right);
            Assert.AreEqual(before + 1 + memory.warlockAmount, player.GetStacks(StatusEffectType.Knowledge));
        });
    }

    [Test]
    public void KickCountsNegativeStrengthAndBagDamageUsesStrengthWithZeroPurpurus()
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            var kick = AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/WarlockKick_data.asset");
            var bag = AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/WarlockBagStrike_data.asset");
            player.AddEffectStacks(StatusEffectType.Strength, -4, player);
            player.AddEffectStacks(StatusEffectType.Toughness, 8, player);
            Card.ApplyAllEffects(kick, combat, left);
            Assert.AreEqual(92, left.CurrentHP);

            Assert.AreEqual(0, run.Purpurus);
            Card.ApplyAllEffects(bag, combat, right);
            Assert.AreEqual(100, right.CurrentHP);
            player.AddEffectStacks(StatusEffectType.Strength, 7, player);
            Card.ApplyAllEffects(bag, combat, right);
            Assert.AreEqual(97, right.CurrentHP);
        });
    }

    [TestCase("WarlockHurry_data", 20)]
    [TestCase("WarlockHurry_Upgraded_data", 26)]
    public void FreshHurryPlayAfterRewindAlsoGrantsParryBlock(string cardId, int block)
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            combat.blockDecayBase = 0;
            combat.RegisterScheduledEvent(new OneShotEvent(combat, 1, EventGroup.Player, _ => combat.Rewind(1)));
            combat.AdvanceTime(1);
            combat.ResolveUpTo();
            Assert.AreEqual(0, combat.CurrentTime);

            combat.AdvanceTime(1);
            PlayWarlockCard(cardId, combat, null);
            Assert.AreEqual(block, player.CurrentBlock);
        });
    }

    [Test]
    public void LethalGoldPaysOnlyOnceWhenTheOriginalHitRepeats()
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            left.SetCurrentHP(15);
            left.AddEffectStacks(StatusEffectType.Strength, 3, left);
            left.AddEffectStacks(StatusEffectType.Toughness, 2, left);
            PlayWarlockCard("WarlockLethalGold_data", combat, left);
            long gold = run.Purpurus;
            Assert.That(gold, Is.InRange(100, 125));
            Assert.AreEqual(0, left.CurrentHP);

            combat.RegisterScheduledEvent(new OneShotEvent(combat, 2, EventGroup.Player, _ => combat.Rewind(2)));
            combat.AdvanceTime(1);
            combat.ResolveUpTo();
            Assert.AreEqual(15, left.CurrentHP);
            combat.AdvanceTime(1);
            combat.ResolveUpTo();
            Assert.AreEqual(0, left.CurrentHP);
            Assert.AreEqual(gold, run.Purpurus);
        });
    }

    [Test]
    public void LethalRewindDoesNotRewindAfterKillingTheLastEnemy()
    {
        WithWarlockCombat((combat, player, left, right, run) =>
        {
            right.TakeDamage(right.CurrentHP, player);
            left.SetCurrentHP(5);
            combat.AdvanceTime(3);
            combat.ResolveUpTo();
            PlayWarlockCard("WarlockLethalRewind_data", combat, left);
            Assert.AreEqual(true, combat.Victory);
            Assert.AreEqual(4, combat.CurrentTime);
        });
    }

    private static void PlayWarlockCard(string cardId, CombatManager combat, Enemy target)
    {
        var data = AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/" + cardId + ".asset");
        Assert.IsNotNull(data);
        var node = new GameObject(cardId);
        try
        {
            var card = node.AddComponent<Card>();
            card.Initialize(new CardInstance(data), combat);
            card.Play(target);
        }
        finally { Object.DestroyImmediate(node); }
    }

    private static void WithWarlockCombat(Action<CombatManager, Player, Enemy, Enemy, MapRunState> test)
    {
        var root = new GameObject("Synthetic Warlock combat");
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>();
        try
        {
            pattern.name = "test enemy species";
            foreach (int delay in new[] { 2, 3 })
                pattern.steps.Add(new EnemyActionStep { delaySeconds = delay, stepNameKey = "enemy.guardian.shift",
                    target = EnemyActionTarget.Player });
            var combat = root.AddComponent<CombatManager>();
            combat.ResetForNewCombat(new System.Random(19));
            var player = Participant<Player>("Player");
            var left = Participant<Enemy>("First enemy");
            var right = Participant<Enemy>("Second enemy");
            var character = AssetDatabase.LoadAssetAtPath<RunCharacterData>("Assets/Data/Characters/Warlock.asset");
            var run = new MapRunState("warlock combat", player.maxHP, character: character);
            typeof(Player).GetProperty(nameof(Player.Run)).SetValue(player, run);
            combat.SetPlayer(player);
            combat.RegisterEnemies(new List<Enemy> { left, right });
            foreach (var enemy in new[] { left, right })
            {
                enemy.pattern = pattern;
                enemy.player = player;
                enemy.ScheduleFirstAction();
                combat.RegisterScheduledEvent(enemy);
            }
            test(combat, player, left, right, run);

            T Participant<T>(string name) where T : Combatant
            {
                var node = new GameObject(name);
                node.transform.SetParent(root.transform);
                var participant = node.AddComponent<T>();
                participant.combatManager = combat;
                participant.maxHP = 100;
                participant.Init();
                return participant;
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(pattern);
        }
    }

    [UnityTest]
    public IEnumerator EveryCardAssetCanBePlayedFromTheRealHand()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
        yield return null;

        var selection = TargetSelectionManager.Instance;
        var combat = selection.combatManager;
        var hand = HandManager.Instance;
        var cards = AssetDatabase.FindAssets("t:CardData", new[] { "Assets/Data/Cards" })
            .Select(id => AssetDatabase.LoadAssetAtPath<CardData>(AssetDatabase.GUIDToAssetPath(id)))
            .OrderBy(card => card.name).ToArray();
        var deck = cards.First(card => card.name == "MonkStrike_data");
        Assert.Greater(cards.Length, 100);
        var failures = new List<string>();
        int played = 0;
        foreach (bool prepared in new[] { false, true })
        {
            foreach (var data in cards)
            {
                yield return null;
                var player = new GameObject("Card test player").AddComponent<Player>();
                var enemy = new GameObject("Card test enemy").AddComponent<Enemy>();
                var other = new GameObject("Card test second enemy").AddComponent<Enemy>();
                try
                {
                    hand.ClearHand();
                    selection.CancelSelection();
                    combat.ResetForNewCombat(new System.Random(19));
                    player.combatManager = combat;
                    player.maxHP = 2000;
                    player.Init();
                    player.SetCurrentHP(1000);
                    combat.SetPlayer(player);
                    foreach (var target in new[] { enemy, other })
                    {
                        target.combatManager = combat;
                        target.maxHP = 100000;
                        target.Init();
                    }
                    combat.RegisterEnemies(new List<Enemy> { enemy, other });
                    hand.deckManager.UseRunDeck(Enumerable.Range(0, 24).Select(_ => new CardInstance(deck)).ToArray());
                    hand.deckManager.StartCombat(new System.Random(1));
                    if (prepared)
                    {
                        foreach (var status in new[] { StatusEffectType.Fire, StatusEffectType.Earth, StatusEffectType.Water, StatusEffectType.Air })
                            player.AddEffectStacks(status, 30);
                        player.AddEffectStacks(StatusEffectType.Slow, 1, enemy);
                        enemy.AddEffectStacks(StatusEffectType.Weak, 2, player);
                        enemy.AddEffectStacks(StatusEffectType.Poison, 2, player);
                        enemy.GainBlock(12);
                    }

                    var instance = new CardInstance(data);
                    Assert.IsTrue(hand.TryAddToHand(instance));
                    var card = hand.GetCardInSlot(0);
                    Assert.IsNotNull(card);
                    int plays = 0;
                    void CardPlayed(CardInstance actual, Combatant target)
                    {
                        if (actual == instance) plays++;
                    }
                    combat.OnCardPlayed += CardPlayed;
                    try
                    {
                        selection.SelectCard(card);
                        if (card.RequiresTarget)
                        {
                            Assert.AreSame(card, selection.PendingCard);
                            selection.SelectTarget(enemy);
                        }
                        if (ScreenManager.Instance.TopOverlay != null)
                        {
                            var option = ScreenManager.Instance.TopOverlay.GetComponentsInChildren<CardPreviewDisplay>()
                                .First(display => display.GetComponent<Button>().interactable);
                            option.GetComponent<Button>().onClick.Invoke();
                        }
                        Assert.AreEqual(1, plays, "Розыгрыш должен сработать ровно один раз.");
                        Assert.IsFalse(Enumerable.Range(0, HandManager.MaxHandSize).Select(hand.GetCardInSlot)
                            .Any(remaining => remaining != null && remaining.instance == instance));
                        combat.AdvanceTime(12);
                        combat.ResolveUpTo();
                        Assert.IsFalse(combat.IsOver);
                        if (prepared) Assert.AreEqual(0, player.GetStacks(StatusEffectType.Slow));
                        played++;
                    }
                    finally { combat.OnCardPlayed -= CardPlayed; }
                }
                catch (Exception ex)
                {
                    failures.Add(data.name + " (prepared=" + prepared + "): " + ex.Message);
                }
                finally
                {
                    selection.CancelSelection();
                    if (ScreenManager.Instance.TopOverlay != null)
                        ScreenManager.Instance.CloseOverlay(ScreenManager.Instance.TopOverlay);
                    hand.ClearHand();
                    Object.Destroy(enemy.gameObject);
                    Object.Destroy(other.gameObject);
                    Object.Destroy(player.gameObject);
                }
            }
        }
        Debug.Log($"CARD_AUDIT assets={cards.Length}, successful_plays={played}");
        Assert.IsEmpty(failures, string.Join("\n", failures));
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator EnemyAndPlayerArtAndGuardianStatusesInCombat()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
        yield return null;

        var encounter = Object.FindFirstObjectByType<EncounterManager>();
        var combat = encounter.combatManager;
        var map = AssetDatabase.LoadAssetAtPath<MapGenerationConfig>("Assets/Data/Map/DefaultMapConfig.asset");
        var battles = map.normalEncounters.Concat(map.eliteEncounters)
            .Concat(map.bossEncounters).Concat(map.campfireEncounters
                .SelectMany(pool => pool.approach.Concat(pool.ordinary)).SelectMany(choice => choice.variants))
            .Distinct().OrderBy(battle => battle.name).ToArray();
        var chars = AssetDatabase.FindAssets("t:RunCharacterData", new[] { "Assets/Data/Characters" })
            .Select(id => AssetDatabase.LoadAssetAtPath<RunCharacterData>(AssetDatabase.GUIDToAssetPath(id))).ToArray();
        var cleanup = typeof(EncounterManager).GetMethod("CleanupCombatants", PrivateInstance);
        var originalPlayer = encounter.playerPrefab;
        var failures = new List<string>();
        int artChecks = 0;
        foreach (var character in chars)
        {
            foreach (var battle in battles)
            {
                encounter.playerPrefab = character.playerPrefab;
                encounter.StartEncounter(battle, new System.Random(13), new System.Random(17));
                yield return null;
                Canvas.ForceUpdateCanvases();
                try
                {
                    var playerArt = Art(combat.player);
                    CheckAspect(playerArt, character.name);
                    Assert.AreEqual(character.id == "warlock" ? "Warlock" : "Monk", playerArt.sprite.name);
                    Assert.AreSame(encounter.playerSpawnPoint, combat.player.transform.parent);
                    Rect playerBounds = Bounds(playerArt);
                    var previous = new List<Rect>();
                    foreach (var enemy in combat.Enemies)
                    {
                        Assert.AreSame(encounter.enemiesArea, enemy.transform.parent);
                        var art = Art(enemy);
                        CheckAspect(art, enemy.DisplayName ?? enemy.name);
                        Rect bounds = Bounds(art);
                        if (enemy.transform.Find("Art") != null)
                            AssertHealthBarAboveArt(enemy);
                        if (enemy.pattern.name == "ChimeraDrillPattern")
                        {
                            Assert.That(AssetDatabase.GetAssetPath(art.sprite), Does.EndWith("WeakChimeras.png"));
                            Assert.Less(art.rectTransform.localScale.x, 0f, "Бур должен быть отражён к игроку.");
                            Assert.Greater(art.rectTransform.rect.height * art.rectTransform.localScale.y, 195f);
                            Assert.IsTrue(art.raycastTarget, "Спрайт бура должен принимать клики.");
                        }
                        if (enemy.pattern.name != "ChimeraDronePattern")
                            Assert.Less(Mathf.Abs(bounds.yMin - playerBounds.yMin), playerBounds.height * .5f,
                                "Наземные бойцы должны стоять на площадке.");
                        Assert.LessOrEqual(playerBounds.xMax, bounds.xMin + 2f, "Команды перекрываются.");
                        Assert.IsFalse(previous.Any(check => SignificantOverlap(check, bounds)), "Спрайты врагов перекрываются.");
                        previous.Add(bounds);
                        artChecks++;
                    }
                }
                catch (Exception ex) { failures.Add(character.name + "/" + battle.name + ": " + ex.Message); }
                cleanup.Invoke(encounter, null);
                yield return null;
            }
        }
        encounter.StartEncounter(map.eliteEncounters.Single(battle => battle.name == "EliteRabbit"),
            new System.Random(13), new System.Random(17));
        combat.AdvanceTime(12);
        combat.ResolveUpTo();
        yield return null;
        Assert.AreEqual(5, combat.Enemies.Count);
        var timeline = (IEnumerable)typeof(CombatManager).GetField("TimelineHistory", PrivateInstance).GetValue(combat);
        string[] history = timeline.Cast<object>()
            .Select(item => (string)item.GetType().GetField("Text", PrivateInstance).GetValue(item)).ToArray();
        Assert.That(history, Does.Contain(Loc.Format("combat.timeline.summon", Loc.Get("enemy.elite.summon"), 2)));
        var wish = AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/StrangeWish.asset");
        Assert.That(history, Does.Contain(Loc.Format("combat.timeline.statusCard", wish.DisplayName)));
        var summonedBounds = combat.Enemies.Select(enemy => Bounds(Art(enemy))).ToArray();
        for (int i = 1; i < summonedBounds.Length; i++)
        {
            Assert.Less(summonedBounds[i - 1].center.x, summonedBounds[i].center.x);
            Assert.IsFalse(SignificantOverlap(summonedBounds[i - 1], summonedBounds[i]));
        }
        cleanup.Invoke(encounter, null);
        yield return null;
        encounter.playerPrefab = originalPlayer;
        Debug.Log($"ART_AUDIT characters={chars.Length}, encounters={battles.Length}, checked_enemy_sprites={artChecks}");
        if (failures.Count != 0) Debug.Log("ART_AUDIT geometry issues:\n" + string.Join("\n", failures));

        encounter.StartEncounter(map.bossEncounters[0], new System.Random(4), new System.Random(5));
        yield return null;
        var boss = combat.Enemies[0];
        var status = boss.GetComponentInChildren<CombatantStatusDisplay>();
        Assert.That(status.effectsLabel.text, Does.Contain(Loc.Get("effect.name.Untouchable")));
        Assert.AreEqual("MistGuardianMist", Art(boss).sprite.name);
        AssertHealthBarAboveArt(boss);
        // Дать таймлайну отрисовать ячейки при появлении Замедления и его последующем снятии.
        int initialHealth = combat.player.CurrentHP;
        combat.AdvanceTime(4);
        combat.ResolveUpTo();
        Assert.AreEqual(initialHealth - 15, combat.player.CurrentHP);
        Assert.AreEqual(3, combat.player.GetStacks(StatusEffectType.Poison));
        combat.AdvanceTime(3);
        combat.ResolveUpTo();
        yield return null;
        Assert.AreEqual(2, combat.player.GetStacks(StatusEffectType.Slow));
        Assert.That(combat.player.GetComponentInChildren<CombatantStatusDisplay>().effectsLabel.text,
            Does.Contain(Loc.Get("effect.name.Slow")));
        combat.player.RemoveStacks(StatusEffectType.Slow, 1);
        boss.TakeDamage(100, combat.player);
        yield return null;
        Assert.That(status.effectsLabel.text, Does.Contain(Loc.Get("effect.name.Untouchable")));
        // Не полагаемся на текущий размер экрана: проверяем привязку каждой смены спрайта.
        string[] forms = { "Tardigrade", "Panther", "Bull", "Human" };
        foreach (string form in forms)
        {
            combat.AdvanceTime(2);
            combat.ResolveUpTo();
            yield return null;
            Assert.AreEqual("MistGuardian" + form, Art(boss).sprite.name);
            CheckAspect(Art(boss), form);
            AssertHealthBarAboveArt(boss);
            if (form != "Human") boss.TakeDamage(100, combat.player);
        }
        cleanup.Invoke(encounter, null);
        yield return null;

        encounter.StartEncounter(map.bossEncounters[0], new System.Random(4), new System.Random(5));
        yield return null;
        boss = combat.Enemies[0];
        initialHealth = combat.player.CurrentHP;
        combat.AdvanceTime(2);
        combat.ResolveUpTo();
        boss.TakeDamage(350, combat.player);
        combat.AdvanceTime(8);
        combat.ResolveUpTo();
        Assert.AreEqual(initialHealth, combat.player.CurrentHP, "Подготовка Быка не должна наносить урон.");
        combat.AdvanceTime(1);
        combat.ResolveUpTo();
        Assert.AreEqual(initialHealth - 40, combat.player.CurrentHP);
        Assert.AreEqual(14, combat.CurrentTime, "Рывок должен промотать время ещё на 3 секунды.");
        Assert.AreEqual(2, combat.player.GetStacks(StatusEffectType.Frailty));
        cleanup.Invoke(encounter, null);
        Assert.IsEmpty(failures, string.Join("\n", failures));
        yield return new ExitPlayMode();
    }

    private static void AssertHealthBarAboveArt(Enemy boss)
    {
        var bar = boss.GetComponentInChildren<CombatantStatusDisplay>().hpSlider.GetComponent<RectTransform>();
        var corners = new Vector3[4];
        bar.GetWorldCorners(corners);
        Assert.Greater(corners[0].y, Bounds(Art(boss)).yMax, "Полоска здоровья перекрывает спрайт.");
    }

    private static Image Art(Combatant unit)
    {
        var image = unit.transform.Find("Art")?.GetComponent<Image>() ?? unit.GetComponent<Image>();
        Assert.IsNotNull(image, unit.name);
        Assert.IsNotNull(image.sprite, unit.name);
        return image;
    }

    private static void CheckAspect(Image image, string name)
    {
        Rect rect = image.rectTransform.rect;
        Assert.Greater(rect.width, 0f, name);
        Assert.Greater(rect.height, 0f, name);
        Assert.That(Mathf.Abs(image.transform.lossyScale.x / image.transform.lossyScale.y), Is.EqualTo(1f).Within(.025f), name);
        if (!image.preserveAspect)
            Assert.That(rect.width / rect.height, Is.EqualTo(image.sprite.rect.width / image.sprite.rect.height).Within(.04f), name);
    }

    private static Rect Bounds(Image image)
    {
        var rt = image.rectTransform;
        Rect rect = rt.rect;
        Vector2 size = rect.size;
        if (image.preserveAspect)
        {
            float ratio = image.sprite.rect.width / image.sprite.rect.height;
            size.x = Mathf.Min(size.x, size.y * ratio);
            size.y = size.x / ratio;
        }
        var min = (Vector2)rt.TransformPoint(rect.min + Vector2.Scale(rect.size - size, rt.pivot));
        var max = (Vector2)rt.TransformPoint(rect.max - Vector2.Scale(rect.size - size, Vector2.one - rt.pivot));
        return Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y), Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
    }

    private static bool SignificantOverlap(Rect first, Rect second)
    {
        float overlap = Mathf.Min(first.xMax, second.xMax) - Mathf.Max(first.xMin, second.xMin);
        return overlap > Mathf.Min(first.width, second.width) * .18f;
    }
}
