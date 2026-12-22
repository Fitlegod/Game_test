using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class MistGuardianTests
{
    private GameObject root;
    private CombatManager combat;
    private Enemy guardian;
    private Player player;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("Guardian test");
        combat = root.AddComponent<CombatManager>();
        combat.ResetForNewCombat(new System.Random(1));
        player = root.AddComponent<Player>();
        player.combatManager = combat;
        player.maxHP = 1000;
        player.Init();
        combat.SetPlayer(player);

        var encounter = AssetDatabase.LoadAssetAtPath<MapGenerationConfig>("Assets/Data/Map/DefaultMapConfig.asset").bossEncounters[0];
        Assert.AreEqual("MistGuardian", encounter.name);
        guardian = Object.Instantiate(encounter.enemyPrefabs[0], root.transform).GetComponent<Enemy>();
        guardian.combatManager = combat;
        guardian.player = player;
        guardian.Init();
        guardian.ScheduleFirstAction();
        combat.RegisterEnemies(new List<Enemy> { guardian });
        combat.RegisterScheduledEvent(guardian);
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(root);

    private void Advance(int seconds)
    {
        combat.AdvanceTime(seconds);
        combat.ResolveUpTo();
    }

    [Test]
    public void MistRejectsTargetingDamageAndEffects()
    {
        var cardObject = new GameObject("Targeting test");
        cardObject.transform.SetParent(root.transform);
        var card = cardObject.AddComponent<Card>();
        Assert.IsFalse(card.IsValidTarget(guardian));
        guardian.TakeDamage(600, player);
        guardian.LoseHP(600, player);
        typeof(Combatant).GetMethod("Execute", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic).Invoke(guardian, new object[] { player, 1f });
        guardian.AddEffectStacks(StatusEffectType.Poison, 3, player);
        guardian.ApplyStun(7);
        Assert.AreEqual(500, guardian.CurrentHP);
        Assert.AreEqual(0, guardian.GetStacks(StatusEffectType.Poison));
        Assert.AreEqual(2, guardian.NextTime);

        Advance(2);
        Assert.IsTrue(card.IsValidTarget(guardian));
        Assert.AreEqual("MistGuardianSpiderPattern", guardian.pattern.name);
        Assert.AreEqual(4, guardian.NextTime);
    }

    [Test]
    public void LargeHitSkipsPhasesAndKeepsAllDamage()
    {
        Advance(2);
        guardian.TakeDamage(305, player);
        Assert.AreEqual(195, guardian.CurrentHP);
        Assert.IsFalse(guardian.GetStacks(StatusEffectType.Untouchable) == 0);
        Assert.AreEqual(4, guardian.NextTime);
        Advance(2);
        Assert.AreEqual("MistGuardianBullPattern", guardian.pattern.name);
        Assert.AreEqual(10, guardian.NextTime);
        guardian.TakeDamage(300, player);
        Assert.AreEqual(true, combat.Victory);
    }

    [Test]
    public void TardigradeDoublesActualBlockAndHumanRestoresBothStats()
    {
        Advance(2);
        guardian.TakeDamage(100, player);
        Advance(5);
        Assert.AreEqual(3, guardian.GetStacks(StatusEffectType.Toughness));
        Assert.AreEqual(13, guardian.CurrentBlock);
        Advance(3);
        Assert.AreEqual(26, guardian.CurrentBlock);
        int hp = player.CurrentHP;
        Advance(4);
        Assert.AreEqual(hp - 26, player.CurrentHP);
        guardian.TakeDamage(126, player);
        Assert.AreEqual(300, guardian.CurrentHP);
        Assert.AreEqual(0, guardian.GetStacks(StatusEffectType.Toughness));

        Advance(8);
        Assert.AreEqual(4, guardian.GetStacks(StatusEffectType.Strength));
        guardian.TakeDamage(200, player);
        Assert.AreEqual(100, guardian.CurrentHP);
        Assert.AreEqual(0, guardian.GetStacks(StatusEffectType.Strength));
        Advance(6);
        Assert.AreEqual("MistGuardianHumanPattern", guardian.pattern.name);
        Assert.AreEqual(4, guardian.GetStacks(StatusEffectType.Strength));
        Assert.AreEqual(3, guardian.GetStacks(StatusEffectType.Toughness));
        Advance(7);
        Assert.AreEqual(2, player.GetStacks(StatusEffectType.Poison));

        Advance(3);
        player.GainBlock(10);
        int previousTime = combat.CurrentTime;
        int previousHp = player.CurrentHP;
        // Держим блок до удара, чтобы периодическое угасание не исказило сценарий.
        guardian.Trigger();
        Assert.AreEqual(previousTime + 1, combat.CurrentTime);
        Assert.AreEqual(previousHp, player.CurrentHP);
    }

    [Test]
    public void SlowIsConsumedOnPlayAndStillAffectsScheduledDamage()
    {
        Advance(2);
        player.AddEffectStacks(StatusEffectType.Slow, 1, guardian);
        var data = ScriptableObject.CreateInstance<CardData>();
        try
        {
            data.cardType = CardType.Attack;
            data.effectDelaySeconds = 1;
            data.instantActions.Add(new InstantActionEntry
            {
                kind = InstantActionKind.Damage, amount = 11, targetTag = EffectTargetTag.Enemy
            });
            var node = new GameObject("Slow test card");
            node.transform.SetParent(root.transform);
            var card = node.AddComponent<Card>();
            card.Initialize(new CardInstance(data), combat);
            Assert.AreEqual(2, card.EffectDelay);
            card.Play(guardian);
            Assert.AreEqual(0, player.GetStacks(StatusEffectType.Slow));
            Advance(1);
            Assert.AreEqual(500, guardian.CurrentHP);
            Advance(1);
            Assert.AreEqual(495, guardian.CurrentHP);
        }
        finally { Object.DestroyImmediate(data); }
    }

    [Test]
    public void RewindRestoresPreviousFormBeforeReplayingTheThresholdHit()
    {
        Advance(2);
        var blow = new OneShotEvent(combat, 3, EventGroup.Player, _ => guardian.TakeDamage(120, player));
        combat.RegisterScheduledEvent(blow);
        Advance(2);
        Assert.AreEqual(380, guardian.CurrentHP);
        Assert.IsTrue(guardian.GetStacks(StatusEffectType.Untouchable) > 0);
        var rewind = new OneShotEvent(combat, 4, EventGroup.Player, _ => combat.Rewind(2));
        combat.RegisterScheduledEvent(rewind);
        combat.ResolveUpTo();
        Assert.AreEqual(500, guardian.CurrentHP);
        Assert.AreEqual("MistGuardianSpiderPattern", guardian.pattern.name);
        Assert.IsTrue(guardian.GetStacks(StatusEffectType.Untouchable) == 0);
        Advance(1);
        Assert.AreEqual(380, guardian.CurrentHP);
        Assert.IsTrue(guardian.GetStacks(StatusEffectType.Untouchable) > 0);
    }
}



public class MistGuardianPlayModeTests
{
    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator BossRoomOpensVictoryScreen()
    {
        yield return new UnityEngine.TestTools.EnterPlayMode();
        UnityEngine.SceneManagement.SceneManager.LoadScene("SampleScene");
        yield return null;
        yield return null;

        var map = Object.FindFirstObjectByType<MapManager>();
        var encounter = Object.FindFirstObjectByType<EncounterManager>();
        Assert.IsNotNull(map);
        Assert.IsNotNull(encounter);

        const System.Reflection.BindingFlags privateInstance =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        string saveDir = System.IO.Path.Combine(Application.temporaryCachePath, "GuardianSmoke", System.Guid.NewGuid().ToString("N"));
        typeof(MapManager).GetField("saves", privateInstance).SetValue(map, new RunSaveStore(saveDir));
        map.StartRun("guardian-play-mode");
        MapNode bossRoom;
        do
        {
            bossRoom = map.RunState.GetSelectableNodes(map.CurrentMap)[0];
            Assert.IsTrue(map.RunState.TrySelect(map.CurrentMap, bossRoom.id));
        } while (bossRoom.type != RoomType.Boss);

        typeof(MapManager).GetMethod("EnterBattle", privateInstance)
            .Invoke(map, new object[] { bossRoom, EnemyRank.EncounterDefault });
        yield return null;

        var combat = encounter.combatManager;
        Assert.AreEqual(ScreenManager.Combat, ScreenManager.Instance.CurrentScreenId);
        Assert.AreEqual(1, combat.Enemies.Count);
        var guardian = combat.Enemies[0];
        Assert.AreEqual(500, guardian.CurrentHP);
        Assert.AreEqual(1, guardian.GetStacks(StatusEffectType.Untouchable));

        combat.Wait();
        combat.Wait();
        guardian.TakeDamage(410, combat.player);
        Assert.AreEqual(90, guardian.CurrentHP);
        Assert.AreEqual(1, guardian.GetStacks(StatusEffectType.Untouchable));
        combat.Wait();
        combat.Wait();
        Assert.AreEqual("MistGuardianHumanPattern", guardian.pattern.name);

        guardian.TakeDamage(90, combat.player);
        yield return null;
        Assert.AreEqual(ScreenManager.Results, ScreenManager.Instance.CurrentScreenId);
        Assert.IsTrue(map.RunState.IsFinished);
        Assert.IsFalse(map.RunState.IsDefeated);
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }
}
