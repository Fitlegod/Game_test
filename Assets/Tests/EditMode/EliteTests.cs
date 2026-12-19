using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class EliteTests
{
    private GameObject root;
    private CombatManager combat;
    private Player player;

    [SetUp]
    public void Setup()
    {
        root = new GameObject("Elite test");
        combat = root.AddComponent<CombatManager>();
        combat.ResetForNewCombat(new System.Random(1));
        player = root.AddComponent<Player>();
        player.combatManager = combat;
        player.maxHP = 100;
        player.Init();
        combat.SetPlayer(player);
    }

    [TearDown]
    public void Cleanup() => Object.DestroyImmediate(root);

    private Enemy Load(string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Combat/" + name + ".prefab");
        var enemy = Object.Instantiate(prefab,root.transform).GetComponent<Enemy>();
        enemy.player = player;
        enemy.combatManager = combat;
        enemy.Init();
        enemy.ScheduleFirstAction();
        return enemy;
    }

    [Test]
    public void ElitePoolContainsTwoValidSoloEncounters()
    {
        var pool = AssetDatabase.LoadAssetAtPath<MapGenerationConfig>("Assets/Data/Map/DefaultMapConfig.asset").eliteEncounters;
        CollectionAssert.AreEquivalent(new[] { "EliteRabbit", "EliteGolem" }, pool.ConvertAll(e => e.name));
        foreach (var fight in pool)
        {
            Assert.AreEqual(1, fight.enemyPrefabs.Count);
            Assert.AreEqual(EnemyRank.Elite, fight.enemyPrefabs[0].GetComponent<Enemy>().rank);
        }
    }

    [Test]
    public void ScanDoesNotRepeat()
    {
        var golem = Load("EliteGolem");
        combat.RegisterEnemies(new List<Enemy> { golem });
        combat.RegisterScheduledEvent(golem);
        combat.AdvanceTime(6);
        combat.ResolveUpTo();
        Assert.AreEqual(100, player.CurrentHP);
        Assert.AreEqual(1, golem.CurrentStepIndex);
        combat.AdvanceTime(12);
        combat.ResolveUpTo();
        Assert.AreEqual(1, golem.CurrentStepIndex);
        Assert.Greater(golem.GetStacks(StatusEffectType.Strength), 0);
        Assert.Greater(golem.GetStacks(StatusEffectType.Toughness), 0);
        Assert.Greater(golem.CurrentBlock, 0);
        Assert.Less(player.CurrentHP, 100);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void RabbitCountsOnlyLivingAllies(int count)
    {
        var rabbit = Load("EliteRabbit");
        var group = new List<Enemy> { rabbit };
        for (int i = 0; i < 4; i++)
        {
            var child = Load("LittleRabbit");
            if (i >= count) child.SetCurrentHP(0);
            group.Add(child);
        }
        combat.RegisterEnemies(group);
        var plan = rabbit.GetPlannedStep();
        Assert.AreEqual(count >= 3 ? "enemy.elite.maul" : "enemy.elite.summon", plan.stepNameKey);
        if (count < 3) Assert.AreEqual("LittleRabbit", plan.primaryStep.summonPrefab.name);
        else Assert.AreSame(player, plan.targets[0]);
    }

    [Test]
    public void WishIsTemporaryAndAppliesWeak()
    {
        var wish = Load("LittleRabbit").pattern.steps[0].temporaryStatus;
        Assert.AreEqual(CardType.Status, wish.cardType);
        Assert.AreEqual(2, wish.timeCostSeconds);
        Assert.AreNotEqual(CardPropertyFlags.None, wish.properties & CardPropertyFlags.Exhaust);
        Assert.AreEqual(StatusEffectType.Weak, wish.appliedEffects[0].statusType);
        Assert.AreEqual(1f, wish.appliedEffects[0].stacks);
        Assert.AreEqual(EffectTargetTag.Player, wish.appliedEffects[0].targetTag);
    }
}
