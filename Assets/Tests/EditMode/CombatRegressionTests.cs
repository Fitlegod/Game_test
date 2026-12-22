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
                    Assert.AreSame(encounter.playerSpawnPoint, combat.player.transform.parent);
                    Rect playerBounds = Bounds(playerArt);
                    var previous = new List<Rect>();
                    foreach (var enemy in combat.Enemies)
                    {
                        Assert.AreSame(encounter.enemiesArea, enemy.transform.parent);
                        var art = Art(enemy);
                        CheckAspect(art, enemy.DisplayName ?? enemy.name);
                        Rect bounds = Bounds(art);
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
        AssertBossHealthBarAboveArt(boss);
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
            AssertBossHealthBarAboveArt(boss);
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

    private static void AssertBossHealthBarAboveArt(Enemy boss)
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
