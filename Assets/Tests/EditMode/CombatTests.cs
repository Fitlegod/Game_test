using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// Боевое ядро без UI: время, события, откат. Враги/игрок/менеджер создаются в коде, карты играются через настоящий Card.Play.
public class CombatTests
{
    CombatManager cm;
    Player player;
    List<Object> created;

    [SetUp]
    public void SetUp()
    {
        created = new List<Object>();
        cm = Make<CombatManager>();
        player = Make<Player>();
        player.maxHP = 30;
        player.combatManager = cm;
        player.Init();
        cm.ResetForNewCombat(RunRandom.Create("test", "targets"));
        cm.SetPlayer(player);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
    }

    T Make<T>() where T : Component
    {
        var go = new GameObject(typeof(T).Name);
        created.Add(go);
        return go.AddComponent<T>();
    }

    static InstantActionEntry Act(InstantActionKind kind, int amount, EffectTargetTag tag)
        => new InstantActionEntry { kind = kind, amount = amount, hitCount = 1, targetTag = tag };

    [Test]
    public void MonkElementalCardBonusesUseOneFinalRoundingAndDoNotDecay()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 99, 0);
        Spawn(enemy);
        player.SetCurrentHP(5);
        player.AddEffectStacks(StatusEffectType.Fire, 10);
        player.AddEffectStacks(StatusEffectType.Earth, 10);
        player.AddEffectStacks(StatusEffectType.Water, 11);
        player.AddEffectStacks(StatusEffectType.Strength, 2);
        player.AddEffectStacks(StatusEffectType.Toughness, 4);
        player.AddEffectStacks(StatusEffectType.Weak, 1);
        player.AddEffectStacks(StatusEffectType.Frailty, 1);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 1);

        var card = MakeCard(0, 0,
            Act(InstantActionKind.Damage, 13, EffectTargetTag.Enemy),
            Act(InstantActionKind.Block, 11, EffectTargetTag.Player),
            Act(InstantActionKind.Heal, 10, EffectTargetTag.Player));
        card.Play(enemy);
        Assert.That(enemy.CurrentHP, Is.EqualTo(84));
        Assert.That(player.CurrentBlock, Is.EqualTo(11));
        Assert.That(player.CurrentHP, Is.EqualTo(20));
        Advance(12);
        Assert.That(player.GetStacks(StatusEffectType.Fire), Is.EqualTo(10));
        Assert.That(player.GetStacks(StatusEffectType.Earth), Is.EqualTo(10));
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(11));
    }

    [Test]
    public void MonkAirStrikesOneTimePerEnemyWithTheSecondaryTargetsVulnerability()
    {
        int seed = Enumerable.Range(1, 100).First(value => new System.Random(value).Next(2) == 1);
        ResetTargetRandom(seed);
        var primary = MakeEnemy(100, 99, 0);
        var secondary = MakeEnemy(100, 99, 0);
        Spawn(primary, secondary);
        secondary.AddEffectStacks(StatusEffectType.Vulnerable, 2);
        player.AddEffectStacks(StatusEffectType.Air, 5);
        player.AddEffectStacks(StatusEffectType.Fire, 10);
        var hit = Act(InstantActionKind.Damage, 20, EffectTargetTag.Enemy);
        hit.hitCount = 2;

        MakeCard(0, 0, hit).Play(primary);

        Assert.That(primary.CurrentHP, Is.EqualTo(40));
        Assert.That(secondary.CurrentHP, Is.EqualTo(93));
    }

    [TestCase(3, 0, 3)]
    [TestCase(4, 6, 0)]
    [TestCase(11, 7, 7)]
    public void MonkElementalConditionUsesPreSpendStacks(int stacks, int healing, int remaining)
    {
        player.SetCurrentHP(5);
        player.AddEffectStacks(StatusEffectType.Water, stacks);
        var card = MakeCard(0, 0, Act(InstantActionKind.Block, 5, EffectTargetTag.Player));
        card.data.elementalCondition.type = StatusEffectType.Water;
        card.data.elementalCondition.cost = 4;
        card.data.elementalCondition.actions.Add(Act(InstantActionKind.Heal, 5, EffectTargetTag.Player));

        card.Play(null);

        Assert.That(player.CurrentBlock, Is.EqualTo(5));
        Assert.That(player.CurrentHP, Is.EqualTo(5 + healing));
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(remaining));
    }

    [Test]
    public void MonkAirConditionRetargetsBaseDamageAndRewindKeepsTheOriginalStrikes()
    {
        const int seed = 29;
        ResetTargetRandom(seed);
        var first = MakeEnemy(100, 99, 0);
        var second = MakeEnemy(100, 99, 0);
        Spawn(first, second);
        player.AddEffectStacks(StatusEffectType.Air, 6);
        var card = Dmg(20, 1, 1);
        card.data.elementalCondition.cost = 6;
        card.data.elementalCondition.damageToAllEnemies = true;
        card.Play(first);

        var indices = PredictRandomIndices(seed, 2, 3);
        int firstHp = 80 - 6 * indices.Take(2).Count(i => i == 0);
        int secondHp = 80 - 6 * indices.Take(2).Count(i => i == 1);
        Assert.That(first.CurrentHP, Is.EqualTo(firstHp));
        Assert.That(second.CurrentHP, Is.EqualTo(secondHp));
        Assert.That(player.GetStacks(StatusEffectType.Air), Is.Zero);

        RewindCard(2, 1, 1).Play(null);
        Advance(1);
        Assert.That(first.CurrentHP, Is.EqualTo(firstHp));
        Assert.That(second.CurrentHP, Is.EqualTo(secondHp));
        Assert.That(player.GetStacks(StatusEffectType.Air), Is.Zero);
        Assert.That(cm.NextRandomTargetIndex(2), Is.EqualTo(indices[2]));
    }

    private sealed class TalentRolls : System.Random
    {
        private readonly Queue<int> rolls;
        public TalentRolls(params int[] rolls) => this.rolls = new Queue<int>(rolls);
        public int Remaining => rolls.Count;
        public override int Next(int maximum)
        {
            Assert.That(maximum, Is.EqualTo(100));
            Assert.That(rolls, Is.Not.Empty, "Лишняя проверка шанса техники");
            return rolls.Dequeue();
        }
    }

    private Card MakeTalent(CardData.TalentTrigger trigger)
    {
        var card = MakeCard(0, 0);
        card.data.cardType = CardType.Power;
        card.data.talentEffect.trigger = trigger;
        return card;
    }

    private void PlayTalentCopies(CardData.TalentTrigger trigger, int count)
    {
        var talent = MakeTalent(trigger);
        var data = talent.data;
        for (int i = 0; i < count; i++)
        {
            talent.instance = new CardInstance(data);
            talent.Play(null);
        }
    }

    private void UseTalentRolls(TalentRolls rolls)
    {
        cm.ResetForNewCombat(new System.Random(5), rolls);
        cm.SetPlayer(player);
        NoDecay();
    }

    [Test]
    public void DrunkenTechniquesRollEachCopyForEachEnemyHit()
    {
        var rolls = new TalentRolls(80, 70, 20, 70, 55, 80, 5);
        UseTalentRolls(rolls);
        PlayTalentCopies(CardData.TalentTrigger.AvoidHit, 3);
        var enemy = MakeEnemy(30, 1, 4);
        enemy.pattern.steps[0].instantActions[0].hitCount = 3;
        enemy.pattern.steps[0].healthHitEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Weak, stacks = 1 });
        Spawn(enemy);

        Advance(1);

        Assert.That(player.CurrentHP, Is.EqualTo(26));
        Assert.That(player.GetStacks(StatusEffectType.Weak), Is.EqualTo(1));
        Assert.That(rolls.Remaining, Is.Zero);
    }

    [Test]
    public void ShadowTechniquesDoubleOnlyOneHitAndRewindRetainsTheRoll()
    {
        var rolls = new TalentRolls(70, 1, 90, 88);
        UseTalentRolls(rolls);
        PlayTalentCopies(CardData.TalentTrigger.DoubleHit, 2);
        var enemy = MakeEnemy(30, 99, 0);
        Spawn(enemy);
        var hit = Act(InstantActionKind.Damage, 5, EffectTargetTag.Enemy);
        hit.hitCount = 2;

        MakeCard(1, 1, hit).Play(enemy);
        Assert.That(enemy.CurrentHP, Is.EqualTo(15));
        RewindCard(2, 1, 1).Play(null);
        Advance(1);

        Assert.That(enemy.CurrentHP, Is.EqualTo(15));
        Assert.That(rolls.Remaining, Is.Zero);
    }

    [Test]
    public void ElementTechniquesRefundOneActualSpend()
    {
        var rolls = new TalentRolls(90, 1, 90, 90);
        UseTalentRolls(rolls);
        PlayTalentCopies(CardData.TalentTrigger.RefundElement, 2);
        player.AddEffectStacks(StatusEffectType.Water, 5);
        var skill = MakeCard(0, 0);
        skill.data.cardType = CardType.Skill;
        skill.data.elementalCondition.type = StatusEffectType.Water;
        skill.data.elementalCondition.cost = 4;
        skill.data.elementalCondition.actions.Add(Act(InstantActionKind.Block, 1, EffectTargetTag.Player));

        skill.Play(null);
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(5));
        skill.Play(null);
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(1));
        Assert.That(rolls.Remaining, Is.Zero);
    }

    [Test]
    public void SourceRequiresAnElementAndTicksOnlyTheChoiceFromEffectTime()
    {
        var source = MakeTalent(CardData.TalentTrigger.Interval);
        source.data.timeCostSeconds = 1;
        source.data.effectDelaySeconds = 1;
        source.data.talentEffect.chooseElement = true;
        source.data.talentEffect.stacks = 5;
        source.data.talentEffect.interval = 3;

        source.Play(null);
        Assert.That(cm.CurrentTime, Is.Zero);
        source.Play(null, StatusEffectType.Water);
        Advance(2);
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.Zero);
        Advance(1);
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(5));
        Assert.That(player.GetStacks(StatusEffectType.Fire), Is.Zero);
    }

    [Test]
    public void VictoryTalentUsesBlockAndTheRelicPoolAvoidsOwnedAndReservedRelics()
    {
        NoDecay();
        var talent = MakeTalent(CardData.TalentTrigger.VictoryRelics);
        talent.data.talentEffect.selfDamage = 12;
        talent.data.talentEffect.stacks = 2;
        player.GainBlock(5);
        talent.Play(null);

        Assert.That(player.CurrentHP, Is.EqualTo(23));
        Assert.That(player.CurrentBlock, Is.Zero);
        var counter = typeof(Player).GetProperty("BonusRelicCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(counter.GetValue(player), Is.EqualTo(2));

        var run = new MapRunState("reward", 30);
        var random = new System.Random(5);
        run.AcquireRelic(RelicId.PaddedGlove, random);
        var relics = RunRewards.RollBonusRelics(run, random, 30, RelicId.PaddedBracers);
        Assert.That(relics, Has.Length.EqualTo(System.Enum.GetValues(typeof(RelicId)).Length - 2));
        Assert.That(relics.Distinct().Count(), Is.EqualTo(relics.Length));
        CollectionAssert.DoesNotContain(relics, RelicId.PaddedGlove);
        CollectionAssert.DoesNotContain(relics, RelicId.PaddedBracers);
    }


    private static readonly string[] MonkCardIds = { "Strike", "Guard", "Flurry", "Gather", "FlameTongue", "StoneWall", "HealingStream", "WindBreath", "Ignite", "LayOn", "Pour", "BlowAway", "Reflect", "AttackStance", "DefenseStance", "LookAround", "HeadAndShoulder", "DrawStrength", "Fortify", "Empower", "LowKick", "Humiliate", "HealingHands", "Dodge", "Source", "FindWeaknesses", "DrunkenTechnique", "ShadowTechnique", "ElementTechnique", "Arm", "Grab", "GoWithFlow", "Copy", "Training", "BladeHand", "PalmWall", "SeeHidden" };

    private static IEnumerable<TestCaseData> MonkCardVersions()
    {
        foreach (var id in MonkCardIds)
            foreach (bool upgraded in new[] { false, true })
                yield return new TestCaseData(id, upgraded).SetName("MonkCard_" + id + (upgraded ? "_Upgraded" : "_Base"));
    }

    private Card LoadMonkCard(string id, bool upgraded = false)
    {
        var path = "Assets/Data/Cards/Monk" + id + (upgraded ? "_Upgraded" : "") + "_data.asset";
        var data = UnityEditor.AssetDatabase.LoadAssetAtPath<CardData>(path);
        Assert.That(data, Is.Not.Null, path);
        var card = Make<Card>();
        card.Initialize(new CardInstance(data), cm);
        return card;
    }

    [TestCaseSource(nameof(MonkCardVersions))]
    public void MonkCardResolvesThroughItsNormalCast(string id, bool upgraded)
    {
        NoDecay();
        player.maxHP = 100;
        player.SetCurrentHP(60);
        var card = LoadMonkCard(id, upgraded);
        var baseCard = upgraded ? LoadMonkCard(id).data : card.data;
        Assert.That(baseCard.upgradedVersion, Is.Not.Null);
        Assert.That(card.data.DisplayName.EndsWith("+"), Is.EqualTo(upgraded));
        Assert.That(CardTextHelpers.DescribeEffects(card.instance), Is.Not.Empty);
        int hitTime = id is "Reflect" or "Dodge" or "Copy" or "HeadAndShoulder" ? 1 : 99;
        var enemy = MakeEnemy(150, hitTime, 2);
        var second = MakeEnemy(150, 99, 2);
        Spawn(enemy, second);
        if (card.data.elementalCondition.cost > 0)
            player.AddEffectStacks(card.data.elementalCondition.type, card.data.elementalCondition.cost);
        if (id == "GoWithFlow") player.AddEffectStacks(StatusEffectType.Water, 9);
        if (id == "PalmWall") enemy.ApplyStun(-98);
        int cast = card.CastTime;
        var choice = id == "Source" ? StatusEffectType.Earth : id == "Arm" ? StatusEffectType.Poison : (StatusEffectType?)null;

        card.Play(card.RequiresTarget ? enemy : null, choice);
        Assert.That(cm.CurrentTime, Is.EqualTo(cast));
        int through = Mathf.Max(cast, card.EffectDelay) + 2;
        if (id == "BlowAway") through = card.EffectDelay + 5;
        if (id == "Source") through = card.EffectDelay + card.data.talentEffect.interval;
        Advance(through - cm.CurrentTime);
        Assert.That(cm.CurrentTime, Is.EqualTo(through));
        Assert.That(player.CurrentHP, Is.Positive);
    }

    [Test]
    public void MonkDeckHasTenStartingCardsAndThirtyThreeDistinctRewards()
    {
        var monk = UnityEditor.AssetDatabase.LoadAssetAtPath<RunCharacterData>("Assets/Data/Characters/Monk.asset");
        Assert.That(monk.startingDeck.Count, Is.EqualTo(10));
        CollectionAssert.AreEquivalent(new[] { 4, 4, 1, 1 }, monk.startingDeck.GroupBy(card => card).Select(g => g.Count()).ToArray());
        Assert.That(monk.startingDeck.All(card => card.rarity == CardRarity.Starting), Is.True);
        Assert.That(monk.rewardLibrary.Cards.Distinct().Count(), Is.EqualTo(33));
        CollectionAssert.AreEquivalent(new[] { 12, 10, 8, 3 }, monk.rewardLibrary.Cards.GroupBy(card => card.rarity).Select(g => g.Count()).ToArray());
        Assert.That(monk.rewardLibrary.Cards.All(card => card.rarity != CardRarity.Starting && card.upgradedVersion != null), Is.True);
    }

    [Test]
    public void MonkReflectionPreventsTheWholeSeriesButKeepsHealthHitEffects()
    {
        NoDecay();
        player.GainBlock(5);
        var first = MakeEnemy(100, 1, 4, steps: 2);
        var second = MakeEnemy(100, 1, 3, steps: 2);
        first.pattern.steps[1].delaySeconds = 99;
        second.pattern.steps[1].delaySeconds = 99;
        first.pattern.steps[0].instantActions[0].hitCount = 2;
        first.pattern.steps[0].healthHitEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Bleeding, stacks = 1 });
        Spawn(first, second);

        LoadMonkCard("Reflect").Play(null);

        Assert.That(player.CurrentHP, Is.EqualTo(30));
        Assert.That(player.CurrentBlock, Is.EqualTo(5));
        Assert.That(player.GetStacks(StatusEffectType.Bleeding), Is.EqualTo(1));
        Assert.That(first.CurrentHP, Is.EqualTo(92));
        Assert.That(second.CurrentHP, Is.EqualTo(97));
    }

    [Test]
    public void MonkDodgeCancelsPlayerEffectsButKeepsEnemySelfActions()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 1, 5);
        var step = enemy.pattern.steps[0];
        step.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Weak, stacks = 2 });
        step.selfActions.Add(Act(InstantActionKind.Block, 5, EffectTargetTag.Player));
        step.selfEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Strength, stacks = 1 });
        Spawn(enemy);

        LoadMonkCard("Dodge").Play(null);

        Assert.That(player.CurrentHP, Is.EqualTo(30));
        Assert.That(player.GetStacks(StatusEffectType.Weak), Is.Zero);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(5));
        Assert.That(enemy.GetStacks(StatusEffectType.Strength), Is.EqualTo(1));
    }

    [Test]
    public void MonkCopyReappliesEveryHitWithPlayerStrengthAndRedirectsSupport()
    {
        NoDecay();
        player.SetCurrentHP(20);
        player.AddEffectStacks(StatusEffectType.Strength, 2);
        player.AddEffectStacks(StatusEffectType.Toughness, 2);
        var enemy = MakeEnemy(100, 1, 3);
        var step = enemy.pattern.steps[0];
        step.instantActions[0].hitCount = 2;
        step.healthHitEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Bleeding, stacks = 1 });
        step.selfActions.Add(Act(InstantActionKind.Block, 4, EffectTargetTag.Player));
        step.selfActions.Add(Act(InstantActionKind.Heal, 5, EffectTargetTag.Player));
        Spawn(enemy);

        LoadMonkCard("Copy").Play(null);

        Assert.That(enemy.CurrentHP, Is.EqualTo(95));
        Assert.That(enemy.GetStacks(StatusEffectType.Bleeding), Is.Zero, "Ответное лечение снимает два скопированных стака");
        Assert.That(player.CurrentHP, Is.EqualTo(25));
        Assert.That(player.CurrentBlock, Is.Zero);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(5));
        Assert.That(player.GetStacks(StatusEffectType.Toughness), Is.EqualTo(5));
    }

    [Test]
    public void MonkFireAndHealingIncludeDamageAbsorbedByBlock()
    {
        NoDecay();
        player.SetCurrentHP(10);
        var enemy = MakeEnemy(100, 99, 0);
        enemy.GainBlock(30);
        Spawn(enemy);
        LoadMonkCard("Ignite").Play(enemy);
        Advance(1);
        Assert.That(enemy.CurrentHP, Is.EqualTo(100));
        Assert.That(enemy.CurrentBlock, Is.EqualTo(24));
        Assert.That(player.GetStacks(StatusEffectType.Fire), Is.EqualTo(6));

        player.RemoveStacks(StatusEffectType.Fire, 6);
        LoadMonkCard("HealingHands", true).Play(enemy);
        Advance(1);
        Assert.That(enemy.CurrentHP, Is.EqualTo(100));
        Assert.That(player.CurrentHP, Is.EqualTo(12));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MonkExecutionIgnoresInvulnerabilityAndStoresHeartOnlyWithAFreeSlot(bool full)
    {
        var blade = LoadMonkCard("BladeHand");
        var potion = blade.data.monkEffect.potion;
        Assert.That(potion, Is.Not.Null);
        var run = new MapRunState("execution", 30, new[] { blade.instance });
        typeof(Player).GetProperty(nameof(Player.Run)).SetValue(player, run);
        blade.instance = run.CharacterDeck.Single();
        if (full)
        {
            var life = UnityEditor.AssetDatabase.LoadAssetAtPath<PotionData>("Assets/Data/Potions/Life.asset");
            Assert.That(run.TryStorePotion(life) && run.TryStorePotion(life), Is.True);
        }
        var enemy = MakeEnemy(100, 99, 0);
        enemy.SetCurrentHP(40);
        enemy.AddEffectStacks(StatusEffectType.Invulnerable, 10);
        Spawn(enemy);

        blade.Play(enemy);

        Assert.That(cm.Victory, Is.True);
        Assert.That(run.CharacterDeck, Is.Empty);
        if (full) Assert.That(run.GetPotion(0), Is.Not.SameAs(potion));
        else Assert.That(run.GetPotion(0), Is.SameAs(potion));
    }

    [Test]
    public void MonkLayOnCountsEnemyAndBleedingBlockLossButNotDecay()
    {
        var enemy = MakeEnemy(100, 3, 2);
        Spawn(enemy);
        player.GainBlock(20);
        player.AddEffectStacks(StatusEffectType.Bleeding, 1);

        LoadMonkCard("LayOn").Play(null);
        Advance(3);

        Assert.That(player.GetStacks(StatusEffectType.Earth), Is.EqualTo(3));
    }

    [Test]
    public void MonkArmProcsOnBlockedDirectHitsAndBlowAwayButNotAirOrPoison()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 99, 0);
        enemy.GainBlock(20);
        Spawn(enemy);
        LoadMonkCard("Arm", true).Play(null, StatusEffectType.Weak);
        Assert.That(cm.CurrentTime, Is.Zero);
        LoadMonkCard("BlowAway").Play(null);
        LoadMonkCard("Arm", true).Play(null, StatusEffectType.Poison);
        Assert.That(enemy.GetStacks(StatusEffectType.Poison), Is.EqualTo(3));
        player.AddEffectStacks(StatusEffectType.Air, 5);
        LoadMonkCard("Strike").Play(enemy);
        Assert.That(enemy.GetStacks(StatusEffectType.Poison), Is.EqualTo(8));
    }


    private static IEnumerable<TestCaseData> DoubledEnemyDelays()
    {
        yield return new TestCaseData("Cavalry", new[] { 6, 2, 4, 6 }).SetName("DoubledEnemyDelays_Cavalry");
        yield return new TestCaseData("ChimeraDrill", new[] { 4, 6, 8 }).SetName("DoubledEnemyDelays_ChimeraDrill");
        yield return new TestCaseData("ChimeraDrone", new[] { 6, 6, 6, 2 }).SetName("DoubledEnemyDelays_ChimeraDrone");
        yield return new TestCaseData("ChimeraShield", new[] { 4, 8, 2, 4 }).SetName("DoubledEnemyDelays_ChimeraShield");
        yield return new TestCaseData("FieldSpawn", new[] { 4, 6, 4, 8 }).SetName("DoubledEnemyDelays_FieldSpawn");
        yield return new TestCaseData("MiniGolem", new[] { 6, 6, 6 }).SetName("DoubledEnemyDelays_MiniGolem");
        yield return new TestCaseData("TestCursingEnemy", new[] { 4, 4, 4, 4, 4 }).SetName("DoubledEnemyDelays_TestCursingEnemy");
        yield return new TestCaseData("TestEnemy", new[] { 4, 4, 4, 4, 4 }).SetName("DoubledEnemyDelays_TestEnemy");
    }

    [TestCaseSource(nameof(DoubledEnemyDelays))]
    public void EnemyPatternsUseDoubledActionDelays(string patternName, int[] delays)
    {
        var path = "Assets/Data/Enemies/" + patternName + "Pattern.asset";
        var pattern = UnityEditor.AssetDatabase.LoadAssetAtPath<EnemyPatternData>(path);
        Assert.That(pattern, Is.Not.Null, path);
        CollectionAssert.AreEqual(delays, pattern.steps.Select(step => step.delaySeconds).ToArray());
    }

    Enemy SpawnChimera(string prefabName)
    {
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Combat/{prefabName}.prefab");
        Assert.That(prefab, Is.Not.Null, prefabName);
        var instance = Object.Instantiate(prefab);
        created.Add(instance);
        var enemy = instance.GetComponent<Enemy>();
        enemy.combatManager = cm;
        enemy.player = player;
        enemy.Init();
        enemy.ScheduleFirstAction();
        return enemy;
    }

    [Test]
    public void TalentActivatesOnEffectAndTemporaryBonusesExpireSeparately()
    {
        var talent = MakeCard(1, 2);
        talent.data.cardType = CardType.Power;
        talent.data.talentEffect.trigger = CardData.TalentTrigger.AttackPlayed;
        talent.data.talentEffect.status = StatusEffectType.Strength;
        talent.data.talentEffect.duration = 3;
        var attack = MakeCard(1, 0);
        attack.data.cardType = CardType.Attack;
        player.AddEffectStacks(StatusEffectType.Strength, -2);

        talent.Play(null);
        attack.Play(null);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(-2));

        attack.Play(null);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(-1));
        attack.Play(null);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.Zero);

        Advance(1);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(-1));
        Advance(1);
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(-2));
    }

    [Test]
    public void SingleUseCardLeavesTheRunDeckBeforeItsDelayedEffect()
    {
        var card = MakeCard(1, 2, Act(InstantActionKind.Block, 5, EffectTargetTag.Player));
        card.data.properties = CardPropertyFlags.SingleUse;
        var run = new MapRunState("test", 30, new[] { card.instance, card.instance });
        typeof(Player).GetProperty(nameof(Player.Run)).SetValue(player, run);
        card.instance = player.Run.CharacterDeck[0];
        var remaining = player.Run.CharacterDeck[1];
        NoDecay();

        card.Play(null);

        Assert.That(player.Run.CharacterDeck, Is.EqualTo(new[] { remaining }));
        Assert.That(player.CurrentBlock, Is.Zero);
        Advance(1);
        Assert.That(player.CurrentBlock, Is.EqualTo(5));
        Assert.That(player.Run.CharacterDeck, Is.EqualTo(new[] { remaining }));
    }

    [Test]
    public void PeriodicTalentTicksFromEffectTimeAndStopsBetweenBattles()
    {
        var talent = MakeCard(1, 1);
        talent.data.cardType = CardType.Power;
        talent.data.talentEffect.trigger = CardData.TalentTrigger.Interval;
        talent.data.talentEffect.status = StatusEffectType.Toughness;
        talent.data.talentEffect.stacks = 3;
        talent.data.talentEffect.interval = 2;

        talent.Play(null);
        Advance(1);
        Assert.That(player.GetStacks(StatusEffectType.Toughness), Is.Zero);
        Advance(1);
        Assert.That(player.GetStacks(StatusEffectType.Toughness), Is.EqualTo(3));
        Advance(2);
        Assert.That(player.GetStacks(StatusEffectType.Toughness), Is.EqualTo(6));

        cm.ResetForNewCombat(RunRandom.Create("next", "targets"));
        cm.SetPlayer(player);
        Advance(4);
        Assert.That(player.GetStacks(StatusEffectType.Toughness), Is.EqualTo(6));
    }

    [Test]
    public void ChimeraDrillCyclesThroughAttackStrengthAndTwoHits()
    {
        var drill = SpawnChimera("ChimeraDrill");
        var ally = MakeEnemy(30, 99, 0);
        Spawn(drill, ally);

        Advance(4);
        Assert.That(player.CurrentHP, Is.EqualTo(24));
        Advance(6);
        Assert.That(drill.GetStacks(StatusEffectType.Strength), Is.EqualTo(2));
        Assert.That(ally.GetStacks(StatusEffectType.Strength), Is.Zero);
        int hits = 0;
        cm.OnAttack += (source, target, damage, replay) => { if (source == drill && target == player && damage == 6) hits++; };
        Advance(8);
        Assert.That(hits, Is.EqualTo(2));
        Assert.That(player.CurrentHP, Is.EqualTo(12));
        Assert.That(drill.CurrentStepIndex, Is.Zero);
        Assert.That(drill.NextTime, Is.EqualTo(22));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ChimeraShieldBlocksForTheTeamAndHitsWhenAlone(bool allySurvives)
    {
        NoDecay();
        var shield = SpawnChimera("ChimeraShield");
        var ally = MakeEnemy(30, 99, 0);
        var dead = MakeEnemy(30, 99, 0);
        dead.SetCurrentHP(0);
        Spawn(shield, ally, dead);

        Advance(4);
        Assert.That(shield.CurrentBlock, Is.EqualTo(5));
        Assert.That(ally.CurrentBlock, Is.EqualTo(5));
        Assert.That(dead.CurrentBlock, Is.Zero);
        if (!allySurvives) ally.SetCurrentHP(0);
        CollectionAssert.AreEqual(new Combatant[] { allySurvives ? (Combatant)ally : player }, shield.GetPlannedStep().targets);
        Advance(8);
        Assert.That(shield.CurrentBlock, Is.EqualTo(5));
        Assert.That(ally.CurrentBlock, Is.EqualTo(allySurvives ? 11 : 5));
        Assert.That(player.CurrentHP, Is.EqualTo(allySurvives ? 30 : 24));
        Advance(2);
        Assert.That(player.CurrentHP, Is.EqualTo(allySurvives ? 26 : 20));
        Advance(4);
        Assert.That(shield.GetStacks(StatusEffectType.Toughness), Is.EqualTo(2));
        Assert.That(shield.NextTime, Is.EqualTo(22));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ChimeraDroneDebuffsThePlayerAndHealsLivingTeamIncludingSelf(bool allySurvives)
    {
        var drone = SpawnChimera("ChimeraDrone");
        var ally = MakeEnemy(30, 99, 0);
        var dead = MakeEnemy(30, 99, 0);
        drone.SetCurrentHP(10);
        ally.SetCurrentHP(10);
        dead.SetCurrentHP(0);
        Spawn(drone, ally, dead);

        Advance(6);
        Assert.That(player.GetStacks(StatusEffectType.Vulnerable), Is.EqualTo(2));
        Assert.That(player.GetStacks(StatusEffectType.Frailty), Is.EqualTo(2));
        Assert.That(player.CalculateIncomingBlock(10), Is.EqualTo(5));
        Advance(6);
        Assert.That(player.GetStacks(StatusEffectType.Weak), Is.EqualTo(2));
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.EqualTo(-1));
        if (!allySurvives) ally.SetCurrentHP(0);
        CollectionAssert.AreEqual(new Combatant[] { allySurvives ? (Combatant)ally : player }, drone.GetPlannedStep().targets);
        Advance(6);
        Assert.That(drone.GetStacks(StatusEffectType.Strength), Is.Zero);
        Assert.That(ally.GetStacks(StatusEffectType.Strength), Is.EqualTo(allySurvives ? 5 : 0));
        Assert.That(player.CurrentHP, Is.EqualTo(allySurvives ? 30 : 23));
        Advance(2);
        Assert.That(drone.CurrentHP, Is.EqualTo(19));
        Assert.That(ally.CurrentHP, Is.EqualTo(allySurvives ? 19 : 0));
        Assert.That(dead.CurrentHP, Is.Zero);
        Assert.That(drone.NextTime, Is.EqualTo(26));
    }

    Enemy StartEnemyEncounter(string encounterName, int playerHealth = 200)
    {
        var encounter = UnityEditor.AssetDatabase.LoadAssetAtPath<EncounterData>($"Assets/Data/Encounters/{encounterName}.asset");
        Assert.That(encounter, Is.Not.Null);
        var manager = MakeEncounterManager();
        var run = new MapRunState(encounterName, playerHealth);
        var map = new MapData();
        map.nodes.Add(new MapNode { id = 0, type = RoomType.Start, encounter = encounter });
        Assert.That(run.TrySelect(map, 0), Is.True);
        manager.StartEncounter(encounter, RunRandom.ForRoom(run.Seed, 0, "deck"), RunRandom.ForRoom(run.Seed, 0, "targets"), run);
        player = cm.player;
        return cm.Enemies[0];
    }

    [TestCase("CavalryArmoredDrone", 0, 20, 6)]
    [TestCase("MiniGolemDrone", 0, 0, 6)]
    [TestCase("FieldSpawnPair", 12, 12, 4)]
    public void CampfireEncounterSpawnUsesOnlyItsOwnStartingBlockAndPhases(string encounter, int leftBlock, int rightBlock, int nextTime)
    {
        var left = StartEnemyEncounter(encounter);
        var right = cm.Enemies[1];
        Assert.That(cm.CurrentTime, Is.Zero);
        Assert.That(left.CurrentBlock, Is.EqualTo(leftBlock));
        Assert.That(right.CurrentBlock, Is.EqualTo(rightBlock));
        Assert.That(right.NextTime, Is.EqualTo(nextTime));
        if (encounter == "FieldSpawnPair")
        {
            Assert.That(left.NextTime, Is.EqualTo(right.NextTime));
            Assert.That(left.CurrentStepIndex, Is.EqualTo(right.CurrentStepIndex));
            Advance(4);
            Assert.That(player.CurrentHP, Is.EqualTo(170));
            Assert.That(left.CurrentBlock, Is.EqualTo(22));
            Assert.That(right.CurrentBlock, Is.EqualTo(22));
        }
    }

    [Test]
    public void FieldSpawnStartsWithBlockAndRepeatsOnlyTheFourTimedSteps()
    {
        var enemy = StartEnemyEncounter("FieldSpawnSolo");
        Assert.That(enemy.CurrentHP, Is.InRange(65, 74));
        Assert.That(enemy.CurrentHP, Is.EqualTo(enemy.maxHP));
        Assert.That(cm.CurrentTime, Is.Zero);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(12));
        Assert.That(enemy.NextTime, Is.EqualTo(4));

        Advance(4);
        Assert.That(player.CurrentHP, Is.EqualTo(185));
        Assert.That(player.CurrentBlock, Is.Zero);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(22));
        Advance(6);
        Assert.That(player.CurrentHP, Is.EqualTo(175));
        Assert.That(player.GetStacks(StatusEffectType.Vulnerable), Is.EqualTo(3));
        Advance(4);
        Assert.That(enemy.GetStacks(StatusEffectType.Strength), Is.EqualTo(8));
        Assert.That(enemy.CurrentBlock, Is.EqualTo(30));
        var hits = new List<int>();
        cm.OnAttack += (source, target, damage, replay) => { if (source == enemy && target == player) hits.Add(damage); };
        Advance(8);
        CollectionAssert.AreEqual(new[] { 11, 11 }, hits);
        Assert.That(cm.CurrentTime, Is.EqualTo(23));
        Assert.That(enemy.CurrentStepIndex, Is.Zero);
        Assert.That(enemy.NextTime, Is.EqualTo(26));
        Assert.That(enemy.CurrentBlock, Is.EqualTo(30));
        Advance(3);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(40));
    }

    [Test]
    public void FieldSpawnReplaysItsOwnBlockWithoutHittingThePlayerAgain()
    {
        var enemy = StartEnemyEncounter("FieldSpawnSolo");
        Advance(4);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(22));
        RewindCard(6, 0, 0).Play(null);
        Assert.That(cm.CurrentTime, Is.Zero);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(12));
        Assert.That(enemy.NextTime, Is.EqualTo(4));
        Advance(4);
        Assert.That(enemy.CurrentBlock, Is.EqualTo(22));
        Assert.That(player.CurrentHP, Is.EqualTo(185));
    }

    [Test]
    public void CavalryWaitsOnceAndGainsStrengthAfterTheThirdVolley()
    {
        var cavalry = StartEnemyEncounter("CavalrySolo");
        var hits = new List<(int time, int damage)>();
        cm.OnAttack += (source, target, damage, replay) =>
        {
            if (source == cavalry && target == player) hits.Add((cm.EffectTime, damage));
        };

        Assert.That(cavalry.CurrentHP, Is.InRange(56, 65));
        Assert.That(cavalry.CurrentHP, Is.EqualTo(cavalry.maxHP));
        Assert.That(cavalry.NextTime, Is.EqualTo(6));
        Advance(6);
        Assert.That(hits, Is.Empty);
        Assert.That(cavalry.NextTime, Is.EqualTo(8));
        Advance(12);
        CollectionAssert.AreEqual(new[] { (8, 1), (12, 2), (12, 2), (18, 3), (18, 3), (18, 3) }, hits);
        Assert.That(cavalry.GetStacks(StatusEffectType.Strength), Is.EqualTo(3));
        Assert.That(player.GetStacks(StatusEffectType.Strength), Is.Zero);
        Assert.That(cavalry.NextTime, Is.EqualTo(20));

        hits.Clear();
        Advance(14);
        CollectionAssert.AreEqual(new[] { (20, 4), (24, 5), (24, 5), (30, 6), (30, 6), (30, 6), (32, 7) }, hits);
        Assert.That(cavalry.GetStacks(StatusEffectType.Strength), Is.EqualTo(6));
    }

    [Test]
    public void CavalryReplaysStrengthGainWithoutHittingThePlayerAgain()
    {
        var cavalry = StartEnemyEncounter("CavalrySolo");
        Advance(18);
        Assert.That(player.CurrentHP, Is.EqualTo(186));
        Assert.That(cavalry.GetStacks(StatusEffectType.Strength), Is.EqualTo(3));

        RewindCard(8, 0, 0).Play(null);
        Assert.That(cm.CurrentTime, Is.EqualTo(10));
        Assert.That(cavalry.GetStacks(StatusEffectType.Strength), Is.Zero);
        Advance(8);
        Assert.That(cavalry.GetStacks(StatusEffectType.Strength), Is.EqualTo(3));
        Assert.That(player.CurrentHP, Is.EqualTo(186));
        Assert.That(cavalry.NextTime, Is.EqualTo(20));
    }

    [TestCase(0, 188, 8)]
    [TestCase(3, 191, 6)]
    [TestCase(4, 192, 6)]
    [TestCase(12, 200, 0)]
    public void MiniGolemPoisonsOncePerHitThatDamagesHealth(int block, int hp, int poison)
    {
        var left = StartEnemyEncounter("MiniGolemPair");
        var right = cm.Enemies[1];
        Assert.That(left.CurrentHP, Is.InRange(50, 56));
        Assert.That(right.CurrentHP, Is.InRange(50, 56));
        NoDecay();
        player.GainBlock(block);
        Advance(6);
        Assert.That(player.CurrentHP, Is.EqualTo(hp));
        Assert.That(player.GetStacks(StatusEffectType.Poison), Is.EqualTo(poison));
        Assert.That(left.CurrentStepIndex, Is.EqualTo(1));
        Assert.That(right.CurrentStepIndex, Is.Zero);
    }

    [Test]
    public void MiniGolemsHealTheirOwnKindTwiceEachBeforeSwitchingToSelfBuff()
    {
        var left = StartEnemyEncounter("MiniGolemPair", 1000);
        var right = cm.Enemies[1];
        var other = MakeEnemy(30, 99, 0);
        cm.RegisterEnemies(new List<Enemy> { left, right, other });
        left.SetCurrentHP(10);
        right.SetCurrentHP(10);
        other.SetCurrentHP(10);

        Advance(12);
        Assert.That(left.CurrentHP, Is.EqualTo(35));
        Assert.That(right.CurrentHP, Is.EqualTo(35));
        Assert.That(other.CurrentHP, Is.EqualTo(10));
        RewindCard(6, 0, 0).Play(null);
        Assert.That(cm.CurrentTime, Is.EqualTo(6));
        Assert.That(left.CurrentHP, Is.EqualTo(10));
        Assert.That(right.CurrentHP, Is.EqualTo(10));
        Advance(6);
        Assert.That(left.CurrentHP, Is.EqualTo(35));
        Assert.That(right.CurrentHP, Is.EqualTo(35));

        Advance(6);
        Assert.That(left.CurrentHP, Is.EqualTo(left.maxHP));
        left.SetCurrentHP(10);
        right.SetCurrentHP(10);
        Advance(12);
        Assert.That(left.CurrentHP, Is.EqualTo(35));
        Assert.That(right.CurrentHP, Is.EqualTo(35));
        Advance(6);
        Assert.That(right.CurrentHP, Is.EqualTo(right.maxHP));

        left.SetCurrentHP(10);
        right.SetCurrentHP(10);
        Advance(12);
        Assert.That(left.CurrentHP, Is.EqualTo(10));
        Assert.That(right.CurrentHP, Is.EqualTo(10));
        Assert.That(left.CurrentBlock, Is.EqualTo(25));
        Assert.That(left.GetStacks(StatusEffectType.Strength), Is.EqualTo(5));
        Assert.That(right.GetStacks(StatusEffectType.Strength), Is.Zero);
        Advance(6);
        Assert.That(right.CurrentBlock, Is.EqualTo(25));
        Assert.That(right.GetStacks(StatusEffectType.Strength), Is.EqualTo(5));
        Assert.That(other.CurrentHP, Is.EqualTo(10));
    }

    [Test]
    public void RunDamageIncludesBlockAndOverkillButExcludesHostileSources()
    {
        var enemy = MakeEnemy(10, 99, 1);
        var other = MakeEnemy(10, 99, 1);
        cm.RegisterEnemies(new List<Enemy> { enemy, other });
        enemy.GainBlock(5);
        enemy.TakeDamage(2, other);
        enemy.TakeDamage(16, player);
        enemy.TakeDamage(10, player);
        var stat = typeof(CombatManager).GetProperty("DamageToEnemies", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        Assert.AreEqual(0, enemy.CurrentHP);
        Assert.AreEqual(16L, stat.GetValue(cm));
    }

    [TestCase(InstantActionKind.Heal, EnemyActionTarget.LowestHpOtherEnemy, true)]
    [TestCase(InstantActionKind.Heal, EnemyActionTarget.LowestHpOtherEnemy, false)]
    [TestCase(InstantActionKind.Block, EnemyActionTarget.LowestHpOtherEnemy, true)]
    [TestCase(InstantActionKind.Block, EnemyActionTarget.LowestHpOtherEnemy, false)]
    [TestCase(InstantActionKind.Heal, EnemyActionTarget.AllOtherEnemies, false)]
    [TestCase(InstantActionKind.Block, EnemyActionTarget.AllOtherEnemies, false)]
    [TestCase(InstantActionKind.Heal, EnemyActionTarget.SpecificEnemyIndex, false)]
    [TestCase(InstantActionKind.Block, EnemyActionTarget.SpecificEnemyIndex, false)]
    public void AllySupportUsesSelfOnlyWhenTheTargetIsUnavailable(InstantActionKind kind,
        EnemyActionTarget target, bool allyAlive)
    {
        cm.blockDecayBase = 0;
        var actor = MakeEnemyWithSteps(30, (Act(kind, 4, EffectTargetTag.Enemy), target, 1));
        actor.pattern.steps[0].targetEnemyIndex = 1;
        var ally = MakeEnemy(30, 99, 1);
        actor.SetCurrentHP(20);
        ally.SetCurrentHP(allyAlive ? 10 : 0);
        Spawn(actor, ally);

        var plan = actor.GetPlannedStep();
        var recipient = allyAlive ? ally : actor;
        Assert.AreEqual(allyAlive ? target : EnemyActionTarget.Self, plan.target);
        CollectionAssert.AreEqual(new[] { recipient }, plan.targets);
        if (!allyAlive) Assert.AreEqual("combat.telegraph.selfSupport", plan.stepNameKey);

        int hp = recipient.CurrentHP;
        Advance(1);
        Assert.AreEqual(hp + (kind == InstantActionKind.Heal ? 4 : 0), recipient.CurrentHP);
        Assert.AreEqual(kind == InstantActionKind.Block ? 4 : 0, recipient.CurrentBlock);
    }

    [TestCase(EnemyActionTarget.AllOtherEnemies, true)]
    [TestCase(EnemyActionTarget.AllOtherEnemies, false)]
    [TestCase(EnemyActionTarget.LowestHpOtherEnemy, false)]
    [TestCase(EnemyActionTarget.SpecificEnemyIndex, false)]
    public void RallyTargetsTheCasterOnlyWhenNoAllyIsAlive(EnemyActionTarget target, bool allyAlive)
    {
        var actor = MakeEnemy(30, 1, 0);
        var ally = MakeEnemy(30, 99, 0);
        var step = actor.pattern.steps[0];
        step.stepNameKey = "enemy.test.rally_all_allies";
        step.target = target;
        step.targetEnemyIndex = 1;
        step.instantActions.Clear();
        step.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Strength, stacks = 2 });
        if (!allyAlive) ally.SetCurrentHP(0);
        Spawn(actor, ally);

        var plan = actor.GetPlannedStep();
        Assert.AreEqual(allyAlive ? target : EnemyActionTarget.Self, plan.target);
        CollectionAssert.AreEqual(new[] { allyAlive ? ally : actor }, plan.targets);
        if (!allyAlive) Assert.AreEqual("combat.telegraph.selfSupport", plan.stepNameKey);

        Advance(1);
        Assert.AreEqual(allyAlive ? 0f : 2f, actor.GetStacks(StatusEffectType.Strength));
        Assert.AreEqual(allyAlive ? 2f : 0f, ally.GetStacks(StatusEffectType.Strength));
    }

    [Test]
    public void MissingAllyUsesTheConfiguredFallbackWithoutCastingSupport()
    {
        var actor = MakeEnemyWithSteps(30, (Act(InstantActionKind.Block, 4, EffectTargetTag.Enemy),
            EnemyActionTarget.AllOtherEnemies, 1));
        var step = actor.pattern.steps[0];
        step.hasFallback = true;
        step.fallback = new EnemyFallbackStep
        {
            stepNameKey = "enemy.test.strike_player",
            target = EnemyActionTarget.Player,
            instantActions = new List<InstantActionEntry> { Act(InstantActionKind.Damage, 3, EffectTargetTag.Player) }
        };
        Spawn(actor);
        Advance(1);
        Assert.AreEqual(0, actor.CurrentBlock);
        Assert.AreEqual(27, player.CurrentHP);
    }

    Card MakeCard(int cost, int delay, params InstantActionEntry[] actions)
    {
        var data = ScriptableObject.CreateInstance<CardData>();
        created.Add(data);
        data.timeCostSeconds = cost;
        data.effectDelaySeconds = delay;
        data.instantActions = actions.ToList();
        var card = Make<Card>();
        card.instance = new CardInstance(data);
        card.combatManager = cm;
        return card;
    }

    Card Dmg(int amount, int cost, int delay) => MakeCard(cost, delay, Act(InstantActionKind.Damage, amount, EffectTargetTag.Enemy));
    Card RewindCard(int n, int cost, int delay) => MakeCard(cost, delay, Act(InstantActionKind.Rewind, n, EffectTargetTag.Player));

    [Test]
    public void CancelSelectionAfterCombatSkipsDestroyedEnemies()
    {
        var enemy = MakeEnemy(10, 1, 1);
        Spawn(enemy);
        var selection = Make<TargetSelectionManager>();
        selection.combatManager = cm;
        Object.DestroyImmediate(enemy.gameObject);

        Assert.DoesNotThrow(selection.CancelSelection);
    }

    [TestCase(false, false, 1)]
    [TestCase(true, false, 2)]
    [TestCase(false, true, 3)]
    [TestCase(true, true, 6)]
    public void DualityAndTriplicityScheduleIndependentHits(bool duality, bool triplicity, int count)
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        var card = Dmg(4, 0, 0);
        if (duality) Assert.IsTrue(card.instance.TryEnchant(CardEnchantment.Duality));
        if (triplicity) player.ArmTriplicity();
        card.Play(enemy);
        Assert.AreEqual(100 - count * 4, enemy.CurrentHP);
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(duality, (card.instance.EffectiveProperties & CardPropertyFlags.Exhaust) != 0);
    }

    [Test]
    public void SpeedChangesOnlyCastTimeAndOnlyOnItsOwnCopy()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        var card = Dmg(4, 1, 1);
        var other = card.instance.CreateCopy();
        Assert.IsTrue(card.instance.TryEnchant(CardEnchantment.Speed));
        Assert.IsFalse(card.instance.TryEnchant(CardEnchantment.Duality));
        Assert.AreEqual(1, other.CastTime);
        card.Play(enemy);
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(100, enemy.CurrentHP);
        cm.Wait();
        Assert.AreEqual(96, enemy.CurrentHP);
    }

    [Test]
    public void EnchantmentMultipliersApplyBeforeTheOnlyRounding()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 1);
        var attack = Dmg(11, 0, 0);
        Assert.IsTrue(attack.instance.TryEnchant(CardEnchantment.Power));
        attack.Play(enemy);
        Assert.AreEqual(79, enemy.CurrentHP);

        player.AddEffectStacks(StatusEffectType.Frailty, 1);
        var defense = MakeCard(0, 0, Act(InstantActionKind.Block, 7, EffectTargetTag.Player));
        Assert.IsTrue(defense.instance.TryEnchant(CardEnchantment.Defense));
        defense.Play(null);
        Assert.AreEqual(5, player.CurrentBlock);
    }

    [Test]
    public void DamageEqualityUsesTheFirstActualLossOfHealth()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        enemy.GainBlock(4);
        var attack = Dmg(4, 0, 0);
        attack.data.instantActions[0].hitCount = 3;
        Assert.IsTrue(attack.instance.TryEnchant(CardEnchantment.DamageEquality));
        attack.Play(enemy);
        Assert.AreEqual(92, enemy.CurrentHP);
        Assert.AreEqual(4, player.CurrentBlock);
    }

    [Test]
    public void BlockEqualityDealsFixedDamageAfterEachAwardOfBlock()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 1);
        player.AddEffectStacks(StatusEffectType.Toughness, 2);
        var ward = MakeCard(0, 0, Act(InstantActionKind.Block, 4, EffectTargetTag.Player));
        ward.data.instantActions[0].hitCount = 2;
        Assert.IsTrue(ward.instance.TryEnchant(CardEnchantment.BlockEquality));
        Assert.IsTrue(ward.RequiresTarget);
        ward.Play(enemy);
        Assert.AreEqual(88, enemy.CurrentHP);
        Assert.AreEqual(12, player.CurrentBlock);
    }

    [Test]
    public void VersatilityAddsBothStatsToAttackAndBlock()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        player.AddEffectStacks(StatusEffectType.Strength, 2);
        player.AddEffectStacks(StatusEffectType.Toughness, 3);
        var card = MakeCard(0, 0, Act(InstantActionKind.Damage, 8, EffectTargetTag.Enemy),
            Act(InstantActionKind.Block, 8, EffectTargetTag.Player));
        Assert.IsTrue(card.instance.TryEnchant(CardEnchantment.Versatility));
        card.Play(enemy);
        Assert.AreEqual(87, enemy.CurrentHP);
        Assert.AreEqual(13, player.CurrentBlock);
    }

    [Test]
    public void GrowthChangesCurrentTalentAmountsWithoutChangingTemplate()
    {
        var card = MakeCard(0, 0, Act(InstantActionKind.Block, 2, EffectTargetTag.Player));
        card.data.cardType = CardType.Power;
        card.data.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Strength, stacks = 3 });
        Assert.IsTrue(card.instance.TryEnchant(CardEnchantment.Growth));
        card.Play(null);
        Assert.AreEqual(3, player.CurrentBlock);
        Assert.AreEqual(4, player.GetStacks(StatusEffectType.Strength));
        Assert.AreEqual(2, card.data.instantActions[0].amount);
        Assert.AreEqual(3, card.data.appliedEffects[0].stacks);
    }

    [Test]
    public void StrangenessRollsBothTimingsAtEveryEntryToHand()
    {
        var card = Dmg(4, 7, 8);
        Assert.IsTrue(card.instance.TryEnchant(CardEnchantment.Strangeness));
        var random = RunRandom.ForRoom("roll", 7, "card-timing");
        var expected = RunRandom.ForRoom("roll", 7, "card-timing");
        for (int i = 0; i < 8; i++)
        {
            card.Initialize(card.instance, cm, random);
            Assert.AreEqual(expected.Next(4), card.CastTime);
            Assert.AreEqual(expected.Next(4), card.EffectDelay);
        }
        Assert.AreEqual(7, card.data.timeCostSeconds);
        Assert.AreEqual(8, card.data.effectDelaySeconds);
    }

    [Test]
    public void FirstnessPrioritizesBothCopiesAtStartAndAfterReshuffle()
    {
        var deck = Make<DeckManager>();
        var first = Dmg(4, 1, 0).instance;
        var second = first.CreateCopy();
        var normal = first.CreateCopy();
        var restored = first.CreateCopy();
        restored.instanceProperties = CardPropertyFlags.Exhaust;
        Assert.IsTrue(first.TryEnchant(CardEnchantment.Firstness));
        Assert.IsTrue(second.TryEnchant(CardEnchantment.Firstness));
        Assert.IsTrue(restored.TryEnchant(CardEnchantment.Restoration));
        deck.characterDeck.AddRange(new[] { normal, first, second, restored });
        deck.StartCombat(RunRandom.ForRoom("shuffle", 7, "deck"));
        for (int shuffle = 0; shuffle < 2; shuffle++)
        {
            var drawn = Enumerable.Range(0, 4).Select(_ => deck.DrawCard()).ToArray();
            CollectionAssert.AreEquivalent(new[] { first, second }, drawn.Take(2));
            foreach (var card in drawn) deck.Discard(card);
            Assert.IsEmpty(deck.ExhaustPile);
        }
    }

    // Враг бьёт игрока каждые `delay` с; шагов в паттерне `steps` (чтобы видеть индекс шага)
    Enemy MakeEnemy(int hp, int delay, int damage, int steps = 1)
    {
        var enemy = Make<Enemy>();
        enemy.maxHP = hp;
        enemy.combatManager = cm;
        enemy.Init();
        enemy.player = player;
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>();
        created.Add(pattern);
        for (int i = 0; i < steps; i++)
            pattern.steps.Add(new EnemyActionStep
            {
                stepNameKey = "enemy.test.attack_player",
                delaySeconds = delay,
                target = EnemyActionTarget.Player,
                instantActions = new List<InstantActionEntry> { Act(InstantActionKind.Damage, damage, EffectTargetTag.Player) }
            });
        enemy.pattern = pattern;
        enemy.ScheduleFirstAction();
        return enemy;
    }

    // Враг с произвольными шагами (каждый шаг: действие и задержка до следующего)
    Enemy MakeEnemyWithSteps(int hp, params (InstantActionEntry action, EnemyActionTarget target, int delay)[] steps)
    {
        var enemy = Make<Enemy>();
        enemy.maxHP = hp;
        enemy.combatManager = cm;
        enemy.Init();
        enemy.player = player;
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>();
        created.Add(pattern);
        foreach (var st in steps)
            pattern.steps.Add(new EnemyActionStep
            {
                stepNameKey = "enemy.test.attack_player",
                delaySeconds = st.delay,
                target = st.target,
                instantActions = new List<InstantActionEntry> { st.action }
            });
        enemy.pattern = pattern;
        enemy.ScheduleFirstAction();
        return enemy;
    }

    // Как EncounterManager: регистрация врага в расписании и снятие при смерти
    void Spawn(params Enemy[] enemies)
    {
        foreach (var e in enemies)
        {
            var enemy = e;
            cm.RegisterScheduledEvent(enemy);
            enemy.OnDeath += () => cm.UnregisterScheduledEvent(enemy);
        }
        cm.RegisterEnemies(enemies.ToList());
    }

    void Advance(int seconds)
    {
        cm.AdvanceTime(seconds);
        cm.ResolveUpTo();
    }

    PeriodicEffectEvent AddDrawTimer(List<int> draws)
    {
        var timer = new PeriodicEffectEvent(cm.CurrentTime, HandManager.DrawIntervalSeconds, () => draws.Add(cm.CurrentEventTime));
        cm.RegisterScheduledEvent(timer);
        return timer;
    }

    // ---------- Этап 1: целое время ----------

    [Test]
    public void PotionExplosion_OnlyVulnerabilityChangesItsBaseDamage()
    {
        var enemy = MakeEnemy(200, 10, 1);
        Spawn(enemy);
        player.AddEffectStacks(StatusEffectType.Strength, 20, player);
        player.AddEffectStacks(StatusEffectType.Weak, 1, enemy);
        var potion = ScriptableObject.CreateInstance<PotionData>();
        created.Add(potion);
        potion.targetsEnemy = true;
        potion.explosionDamage = 30;
        var run = new MapRunState("test", 50);

        potion.Apply(cm, player, enemy, false, run);
        Assert.AreEqual(170, enemy.CurrentHP);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 3, player);
        enemy.GainBlock(5);
        potion.Apply(cm, player, enemy, false, run);
        Assert.AreEqual(130, enemy.CurrentHP);
        Assert.AreEqual(0, enemy.CurrentBlock);
    }

    [Test]
    public void PotionRewind_ReplaysEnemyEffectAndKeepsPlayerBuffAndConsumedSlots()
    {
        var enemy = MakeEnemy(200, 20, 1);
        Spawn(enemy);
        var strength = ScriptableObject.CreateInstance<PotionData>();
        var explosion = ScriptableObject.CreateInstance<PotionData>();
        created.Add(strength);
        created.Add(explosion);
        strength.effects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Strength, stacks = 3 });
        explosion.targetsEnemy = true;
        explosion.explosionDamage = 30;
        var run = new MapRunState("test", 50);
        run.TryStorePotion(strength);
        run.TryStorePotion(explosion);
        var explosionPasses = new List<bool>();

        Advance(1);
        Assert.IsTrue(run.TryRemovePotion(0, strength));
        cm.RegisterScheduledEvent(new OneShotEvent(cm, cm.CurrentTime, EventGroup.Player,
            isReplay => strength.Apply(cm, player, player, isReplay, run)));
        Assert.IsTrue(run.TryRemovePotion(1, explosion));
        cm.RegisterScheduledEvent(new OneShotEvent(cm, cm.CurrentTime, EventGroup.Player, isReplay =>
        {
            explosionPasses.Add(isReplay);
            explosion.Apply(cm, player, enemy, isReplay, run);
        }));
        Advance(1);
        RewindCard(1, 1, 0).Play(null);

        CollectionAssert.AreEqual(new[] { false, true }, explosionPasses);
        Assert.AreEqual(170, enemy.CurrentHP);
        Assert.AreEqual(3f, player.GetStacks(StatusEffectType.Strength));
        Assert.IsNull(run.GetPotion(0));
        Assert.IsNull(run.GetPotion(1));
    }

    [Test]
    public void RunPotions_HealAndPreserveMaxHealthAndGrantPurpurusOnce()
    {
        var life = ScriptableObject.CreateInstance<PotionData>();
        var restoration = ScriptableObject.CreateInstance<PotionData>();
        var purse = ScriptableObject.CreateInstance<PotionData>();
        created.Add(life);
        created.Add(restoration);
        created.Add(purse);
        life.maxHealthGain = 3;
        restoration.healPercent = 30;
        purse.purpurusGain = 30;
        var run = new MapRunState("test", 50);
        life.ApplyRunEffects(run, null);
        Assert.AreEqual(53, run.MaxHP);
        Assert.AreEqual(53, run.CurrentHP);
        run.SetHealth(30, run.MaxHP);
        restoration.ApplyRunEffects(run, null);
        Assert.AreEqual(45, run.CurrentHP);

        player.maxHP = 53;
        player.SetCurrentHP(50);
        life.Apply(cm, player, player, false, run);
        Assert.AreEqual(56, player.maxHP);
        Assert.AreEqual(53, player.CurrentHP);
        restoration.Apply(cm, player, player, false, run);
        Assert.AreEqual(56, player.CurrentHP);
        run.RecordCombatEnd(player.CurrentHP, player.maxHP, cm.CurrentTime);
        Assert.AreEqual(56, run.MaxHP);
        Assert.AreEqual(56, run.CurrentHP);

        purse.ApplyRunEffects(run, null);
        purse.Apply(cm, player, player, false, run);
        purse.Apply(cm, player, player, true, run);
        Assert.AreEqual(60, run.Purpurus);
    }

    [Test]
    public void HeartOfFogExchangesHealthForMaximumWithoutHealing()
    {
        var heart = UnityEditor.AssetDatabase.LoadAssetAtPath<PotionData>("Assets/Data/Potions/HeartOfFog.asset");
        Assert.That(heart, Is.Not.Null);
        Assert.That(heart.icon, Is.Not.Null);
        Assert.That(heart.rewardOnly, Is.True);

        var run = new MapRunState("test", 30);
        run.SetHealth(24, 30);
        heart.ApplyRunEffects(run, null);
        Assert.That(run.CurrentHP, Is.EqualTo(19));
        Assert.That(run.MaxHP, Is.EqualTo(48));

        player.SetCurrentHP(24);
        player.GainBlock(10);
        player.AddEffectStacks(StatusEffectType.Invulnerable, 5);
        heart.Apply(cm, player, player, isReplay: false, run);
        heart.Apply(cm, player, player, isReplay: true, run);
        Assert.That(player.CurrentHP, Is.EqualTo(19));
        Assert.That(player.maxHP, Is.EqualTo(48));
        Assert.That(player.CurrentBlock, Is.EqualTo(10));
    }

    [Test]
    public void PotionTriplicity_QueuesThreeEffectsAndPaysOneCast()
    {
        var enemy = MakeEnemy(100, 10, 1);
        Spawn(enemy);
        player.ArmTriplicity();
        var effectTimes = new List<int>();
        cm.OnAttack += (_, __, ___, ____) => effectTimes.Add(cm.CurrentEventTime);
        var card = Dmg(4, 2, 1);

        card.Play(enemy);

        Assert.AreEqual(88, enemy.CurrentHP);
        Assert.AreEqual(2, cm.CurrentTime);
        CollectionAssert.AreEqual(new[] { 1, 1, 1 }, effectTimes);
        Assert.IsFalse(player.HasTriplicity);
        Dmg(4, 1, 0).Play(enemy);
        Assert.AreEqual(84, enemy.CurrentHP);
    }

    [Test]
    public void PotionInventory_FullDoesNotOverwriteAndRemovalChecksItsSlot()
    {
        var first = ScriptableObject.CreateInstance<PotionData>();
        var second = ScriptableObject.CreateInstance<PotionData>();
        created.Add(first);
        created.Add(second);
        var run = new MapRunState("test", 50);

        Assert.IsTrue(run.TryStorePotion(first));
        Assert.IsTrue(run.TryStorePotion(second));
        Assert.IsFalse(run.TryStorePotion(first));
        Assert.IsFalse(run.HasFreePotionSlot);
        Assert.IsFalse(run.TryRemovePotion(0, second));
        Assert.IsTrue(run.TryRemovePotion(0, first));
        Assert.IsNull(run.GetPotion(0));
        Assert.AreSame(second, run.GetPotion(1));
    }

    [Test]
    public void A_CardCost2Delay1_FiresAtMark1()
    {
        NoDecay();
        var card = MakeCard(2, 1, Act(InstantActionKind.Block, 5, EffectTargetTag.Player));
        card.Play(null);
        Assert.AreEqual(2, cm.CurrentTime);
        Assert.AreEqual(5, player.CurrentBlock);
        Assert.IsTrue(ActionJournal().Count > 0 && ActionJournal().All(e => e.Time == 1), "эффект сработал на отметке 1, а не 2");
    }

    [Test]
    public void B_Weak_LosesStackAt3And6()
    {
        player.AddEffectStacks(StatusEffectType.Weak, 2);
        Advance(2); Assert.AreEqual(2, player.GetStacks(StatusEffectType.Weak));
        Advance(1); Assert.AreEqual(1, player.GetStacks(StatusEffectType.Weak));
        Advance(2); Assert.AreEqual(1, player.GetStacks(StatusEffectType.Weak));
        Advance(1); Assert.AreEqual(0, player.GetStacks(StatusEffectType.Weak));
    }

    [Test]
    public void C_EnemyWithDelay2_HitsAt2_4_6()
    {
        var enemy = MakeEnemy(30, 2, 5);
        Spawn(enemy);
        Advance(1); Assert.AreEqual(30, player.CurrentHP);
        Advance(1); Assert.AreEqual(25, player.CurrentHP);
        Advance(2); Assert.AreEqual(20, player.CurrentHP);
        Advance(2); Assert.AreEqual(15, player.CurrentHP);
        Assert.AreEqual(8, enemy.NextTime);
    }

    [Test]
    public void D_OneShot_AfterFiring_StaysInListNotPending()
    {
        int fires = 0;
        var ev = new OneShotEvent(cm, 1, 0, _ => fires++);
        cm.RegisterScheduledEvent(ev);
        Advance(1);
        Assert.AreEqual(1, fires);
        Assert.AreEqual(1, ev.NextTime);
        Assert.IsFalse(ev.IsPending);
        Assert.IsTrue(cm.ScheduledEvents.Contains(ev));
        Advance(1);
        Assert.AreEqual(1, fires);
    }

    [Test]
    public void E_DrawTimerEvery2_FiresAt2_4_6()
    {
        var draws = new List<int>();
        AddDrawTimer(draws);
        Advance(7);
        CollectionAssert.AreEqual(new[] { 2, 4, 6 }, draws);
    }

    // ---------- Этап 2: откат ----------

    [Test]
    public void F_MainScenario()
    {
        var enemy = MakeEnemy(30, 2, 5, steps: 2);
        Spawn(enemy);

        Dmg(6, 1, 0).Play(enemy);
        Assert.AreEqual(24, enemy.CurrentHP); Assert.AreEqual(1, cm.CurrentTime);

        Dmg(6, 2, 1).Play(enemy);
        Assert.AreEqual(18, enemy.CurrentHP); Assert.AreEqual(25, player.CurrentHP); Assert.AreEqual(3, cm.CurrentTime);

        RewindCard(2, 1, 0).Play(null);
        Assert.AreEqual(2, cm.CurrentTime);
        Assert.AreEqual(18, enemy.CurrentHP, "карта сработала повторно ровно один раз");
        Assert.AreEqual(25, player.CurrentHP, "удар в 2 ушёл в пустоту");
        Assert.AreEqual(1, enemy.CurrentStepIndex);
        Assert.AreEqual(4, enemy.NextTime);

        MakeCard(2, 1).Play(null); // пустая карта cost 2
        Assert.AreEqual(4, cm.CurrentTime);
        Assert.AreEqual(20, player.CurrentHP, "удар в 4 настоящий");
    }

    [Test]
    public void G_Precision_BlockAndHpRestoredExactly_EnemyAndTicksReturn()
    {
        NoDecay();
        var enemy = MakeEnemy(5, 50, 1);
        Spawn(enemy, MakeEnemy(30, 50, 1)); // второй враг жив: смерть первого не заканчивает бой, откат возможен
        enemy.GainBlock(3);
        enemy.AddEffectStacks(StatusEffectType.Weak, 1);
        var tick = cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Single(p => p.Owner == enemy && p.Priority != 2);

        Dmg(10, 2, 2).Play(enemy);
        Assert.AreEqual(0, enemy.CurrentHP);
        Assert.AreEqual(0, enemy.CurrentBlock);
        Assert.IsFalse(cm.ScheduledEvents.Contains(enemy));
        Assert.IsFalse(cm.ScheduledEvents.Contains(tick));

        RewindCard(2, 1, 1).Play(null); // T=3, R=1
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(5, enemy.CurrentHP);
        Assert.AreEqual(3, enemy.CurrentBlock);
        Assert.IsTrue(cm.ScheduledEvents.Contains(enemy));
        Assert.IsTrue(cm.ScheduledEvents.Contains(tick));
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Weak));
    }

    [Test]
    public void H_Death_Revives_DiesAgainOnReplay_NoVictoryWhileOtherAlive()
    {
        var e1 = MakeEnemy(5, 50, 1);
        var e2 = MakeEnemy(30, 50, 1);
        Spawn(e1, e2);
        int victories = 0;
        cm.OnVictory += () => victories++;

        Dmg(10, 2, 2).Play(e1);
        Assert.AreEqual(0, e1.CurrentHP);
        Assert.AreEqual(0, victories);

        RewindCard(2, 1, 1).Play(null);
        Assert.AreEqual(5, e1.CurrentHP);
        Assert.AreEqual(0, victories);

        Advance(1); // повтор в 2
        Assert.AreEqual(0, e1.CurrentHP);
        Assert.AreEqual(0, victories, "второй враг жив");

        Dmg(100, 1, 0).Play(e2);
        Assert.AreEqual(1, victories);
    }

    [Test]
    public void I_Boundary_RewindBeyondZero()
    {
        MakeCard(1, 1).Play(null); // время 1
        RewindCard(5, 1, 1).Play(null); // T=2, R=0, S=2
        Assert.AreEqual(0, cm.CurrentTime);
    }

    [Test]
    public void K_OwnBlockInInterval_NotDoubledNotRemoved()
    {
        NoDecay();
        MakeCard(1, 0, Act(InstantActionKind.Block, 5, EffectTargetTag.Player)).Play(null);
        RewindCard(2, 1, 1).Play(null); // T=2, R=0
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(5, player.CurrentBlock);
    }

    [Test]
    public void L_RewindDoesNotReplaySelf_ReplayedRewindDoesNothing()
    {
        var enemy = MakeEnemy(30, 50, 1);
        Spawn(enemy);
        Dmg(6, 1, 0).Play(enemy);
        RewindCard(1, 1, 0).Play(null); // T=1, R=0: не зациклилось
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(24, enemy.CurrentHP);

        var rewind = RewindCard(5, 1, 0);
        int journalBefore = cm.Journal.Count;
        Card.ApplyAllEffects(rewind.data, cm, null, isReplay: true);
        Assert.AreEqual(1, cm.CurrentTime, "Откат при повторе ничего не делает");
        Assert.AreEqual(journalBefore, cm.Journal.Count);
    }

    // Добор при откате. Таймер — настоящий PeriodicEffectEvent с HandManager.DrawIntervalSeconds, «рука» — счётчик.
    [Test]
    public void M1_Draw_Cost1()
    {
        var draws = new List<int>();
        var timer = AddDrawTimer(draws);
        Advance(8);
        Assert.AreEqual(4, draws.Count); Assert.AreEqual(10, timer.NextTime);

        RewindCard(3, 1, 1).Play(null); // T=9, R=6, S=3
        Assert.AreEqual(6, cm.CurrentTime);
        Assert.AreEqual(7, timer.NextTime);
        Assert.AreEqual(4, draws.Count);
        Advance(1);
        Assert.AreEqual(5, draws.Count, "ровно одна новая карта");
        Assert.AreEqual(9, timer.NextTime);
    }

    [Test]
    public void M2_Draw_Cost2_FiresInSameResolve()
    {
        var draws = new List<int>();
        var timer = AddDrawTimer(draws);
        Advance(8);
        RewindCard(3, 2, 1).Play(null); // T=9, время 10 → 7
        Assert.AreEqual(7, cm.CurrentTime);
        Assert.AreEqual(5, draws.Count);
        Assert.AreEqual(9, timer.NextTime);
    }

    [Test]
    public void M3_Draw_ScheduledExactlyAtT()
    {
        var draws = new List<int>();
        var timer = AddDrawTimer(draws);
        Advance(9); // добор в 2,4,6,8; следующий 10
        RewindCard(3, 2, 1).Play(null); // T=10, R=7, S=3; время 11 → 8
        Assert.AreEqual(8, cm.CurrentTime);
        Assert.AreEqual(5, draws.Count, "одна карта, без пропуска и дубля");
        Assert.AreEqual(9, timer.NextTime);
    }

    [Test]
    public void M4_Draw_RewindBeyondZero_ShiftsBySNotN()
    {
        var draws = new List<int>();
        var timer = AddDrawTimer(draws);
        MakeCard(2, 0).Play(null); // время 2, добор в 2, следующий 4
        Assert.AreEqual(4, timer.NextTime);
        RewindCard(5, 1, 0).Play(null); // T=2, R=0, S=2
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(2, timer.NextTime);
    }

    [Test]
    public void M5_TwoRewinds_TimerStaysInList_GapsAre2()
    {
        var draws = new List<int>();
        var timer = AddDrawTimer(draws);
        Advance(8);
        RewindCard(3, 1, 1).Play(null);
        RewindCard(3, 1, 1).Play(null);
        Assert.IsTrue(cm.ScheduledEvents.Contains(timer));
        int count = draws.Count;
        for (int i = 0; i < 3; i++)
        {
            Advance(1); Assert.AreEqual(count, draws.Count);
            Advance(1); Assert.AreEqual(++count, draws.Count);
        }
    }

    [Test]
    public void N_Journal_NoEntriesFromR_NothingWrittenDuringUndo()
    {
        var enemy = MakeEnemy(30, 50, 1);
        Spawn(enemy);
        Dmg(1, 1, 0).Play(enemy); // запись в 0 — остаётся

        int writtenDuringUndo = -1;
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 3, 0, _ =>
            cm.Record(enemy, () =>
            {
                int before = cm.Journal.Count;
                cm.Record(enemy, () => { });
                writtenDuringUndo = cm.Journal.Count - before;
            })));
        Dmg(6, 3, 2).Play(enemy); // эффекты в 3 (карта и пробная запись), время 4

        RewindCard(3, 1, 1).Play(null); // T=5, R=2, время 2
        Assert.AreEqual(2, cm.CurrentTime);
        Assert.AreEqual(0, writtenDuringUndo, "во время Undo журнал не пишется");
        Assert.IsTrue(ActionJournal().Count > 0);
        Assert.IsTrue(ActionJournal().All(e => e.Time < 2));
    }

    // Враг A в момент 6 лечит слабейшего союзника на 4; карта Jab с моментом 6 сыграна уже ПОСЛЕ хода A и убивает A.
    // Повтор после отката должен воспроизвести тот же порядок: сначала A, потом карта.
    [Test]
    public void O_Replay_KeepsOriginalOrderOfSameMoment()
    {
        var a = MakeEnemyWithSteps(5, (Act(InstantActionKind.Heal, 4, EffectTargetTag.Enemy), EnemyActionTarget.LowestHpOtherEnemy, 6),
                                      (Act(InstantActionKind.Heal, 4, EffectTargetTag.Enemy), EnemyActionTarget.LowestHpOtherEnemy, 6));
        var b = MakeEnemy(30, 99, 1);
        b.SetCurrentHP(20);
        Spawn(a, b);

        MakeCard(6, 0).Play(null);        // время 6: A ходит в 6 и лечит B
        Dmg(6, 1, 0).Play(a);             // Jab с моментом 6 — после хода A
        int aHp = a.CurrentHP, bHp = b.CurrentHP, aStep = a.CurrentStepIndex, bStep = b.CurrentStepIndex;
        Assert.AreEqual(0, aHp); Assert.AreEqual(24, bHp);

        RewindCard(3, 1, 1).Play(null);   // T=8, R=5: время 5, повтор ещё впереди
        Assert.AreEqual(5, cm.CurrentTime);
        Advance(2);                       // время 7: повтор момента 6
        Assert.AreEqual(aHp, a.CurrentHP);
        Assert.AreEqual(bHp, b.CurrentHP);
        Assert.AreEqual(aStep, a.CurrentStepIndex);
        Assert.AreEqual(bStep, b.CurrentStepIndex);
    }

    // Новая карта в тот же момент, что и повторяемое действие врага: повторяемое — первым, без исключений и циклов
    [Test]
    public void P_NewCardAtSameMomentAsReplay_ReplayFirst()
    {
        var a = MakeEnemyWithSteps(30, (Act(InstantActionKind.Heal, 4, EffectTargetTag.Enemy), EnemyActionTarget.LowestHpOtherEnemy, 6));
        var b = MakeEnemy(30, 99, 1);
        b.SetCurrentHP(29);
        Spawn(a, b);

        MakeCard(6, 0).Play(null);        // A в 6 лечит B: 30
        Assert.AreEqual(30, b.CurrentHP);
        RewindCard(3, 1, 1).Play(null);   // T=7, R=4: B снова 29, ход A в 6 ждёт повтора
        Assert.AreEqual(4, cm.CurrentTime);
        Assert.AreEqual(29, b.CurrentHP);

        Dmg(1, 2, 2).Play(b);             // эффект в 6, время 6: ход A (повтор) первым: 29→30→29
        Assert.AreEqual(29, b.CurrentHP, "повторяемое действие врага — раньше новой карты");
        Assert.AreEqual(6, cm.CurrentTime);
    }

    [Test]
    public void R_RewindFromEnemyAction_DoesNothingAndLogsError()
    {
        var enemy = MakeEnemyWithSteps(30, (Act(InstantActionKind.Rewind, 3, EffectTargetTag.Player), EnemyActionTarget.Self, 2));
        Spawn(enemy);
        LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("Откат можно вызвать только из события карты"));
        Advance(2);
        Assert.AreEqual(2, cm.CurrentTime);
        Assert.AreEqual(30, enemy.CurrentHP);
        Assert.AreEqual(30, player.CurrentHP);
        Assert.AreEqual(1, ActionJournal().Count, "только запись о самом ходе врага");
        Assert.AreSame(enemy, ActionJournal()[0].Source);
    }

    // Враг ходит в интервале несколько раз (в 2 и в 4), карта в 4 — после его хода: порядок обоих ходов должен сохраниться
    [Test]
    public void S_Replay_EnemyActsSeveralTimesInInterval()
    {
        var a = MakeEnemyWithSteps(5, (Act(InstantActionKind.Heal, 4, EffectTargetTag.Enemy), EnemyActionTarget.LowestHpOtherEnemy, 2),
                                      (Act(InstantActionKind.Heal, 4, EffectTargetTag.Enemy), EnemyActionTarget.LowestHpOtherEnemy, 2));
        var b = MakeEnemy(30, 99, 1);
        b.SetCurrentHP(20);
        Spawn(a, b);

        MakeCard(4, 0).Play(null);        // A ходит в 2 и в 4: B 20→24→28
        Dmg(6, 1, 0).Play(a);             // эффект в 4 — после хода A, A умирает
        Assert.AreEqual(0, a.CurrentHP); Assert.AreEqual(28, b.CurrentHP);

        RewindCard(5, 1, 1).Play(null);   // T=6, R=1: время 1
        Assert.AreEqual(1, cm.CurrentTime);
        Advance(4);                       // время 5
        Assert.AreEqual(0, a.CurrentHP);
        Assert.AreEqual(28, b.CurrentHP);
        Assert.AreEqual(5, cm.CurrentTime);
    }

    // Повтор сработал меньше раз, чем первый проход (ход врага ушёл на 9): «залипший» номер не должен обгонять новую карту вне интервала повтора
    [Test]
    public void T_StaleReplayOrder_DoesNotOutrunNewCardOutsideReplayWindow()
    {
        var e = MakeEnemyWithSteps(30, (Act(InstantActionKind.Damage, 5, EffectTargetTag.Player), EnemyActionTarget.Player, 6),
                                       (Act(InstantActionKind.Damage, 5, EffectTargetTag.Player), EnemyActionTarget.Player, 6));
        Spawn(e);
        MakeCard(6, 0).Play(null);        // враг бьёт игрока в 6: 25
        Assert.AreEqual(25, player.CurrentHP);
        RewindCard(3, 1, 1).Play(null);   // T=7, R=4, ReplayUntil=7; ход в 6 ждёт повтора
        Assert.AreEqual(4, cm.CurrentTime);

        var stagger = MakeCard(1, 0);     // оглушение: ход врага 6 → 9
        stagger.data.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = 3, targetTag = EffectTargetTag.Enemy });
        stagger.Play(e);
        Assert.AreEqual(9, e.NextTime);

        var delay = MakeCard(4, 4);       // эффект в 9: ещё одно оглушение на 1
        delay.data.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = 1, targetTag = EffectTargetTag.Enemy });
        delay.Play(e);                    // время 9: карта в 9 первой — враг уходит на 10 и не бьёт
        Assert.AreEqual(10, e.NextTime);
        Assert.AreEqual(25, player.CurrentHP);
    }

    // Повтор с параметрами первого раза: Сила, полученная в интервале (игрок не откатывается), не увеличивает повторный удар
    [Test]
    public void U_Replay_UsesNumbersOfFirstPass()
    {
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        Dmg(8, 1, 0).Play(enemy);                       // 8 урона, Силы нет
        var embark = MakeCard(1, 0);
        embark.data.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Strength, stacks = 3, targetTag = EffectTargetTag.Player });
        embark.Play(null);
        Assert.AreEqual(3, player.GetStacks(StatusEffectType.Strength));
        int afterFirstPass = enemy.CurrentHP;
        Assert.AreEqual(42, afterFirstPass);

        RewindCard(3, 1, 1).Play(null);                 // T=3, R=0: Jab повторяется
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(afterFirstPass, enemy.CurrentHP, "повторный удар — 8, а не 11");
        Assert.AreEqual(3, player.GetStacks(StatusEffectType.Strength), "игрок не откатывается");
    }

    // ---------- Момент эффекта (EffectTime), порядок после оживления, Откат один раз на карту ----------

    Card WithEffect(Card card, StatusEffectType type, float stacks, EffectTargetTag tag)
    {
        card.data.appliedEffects.Add(new AppliedEffectEntry { statusType = type, stacks = stacks, targetTag = tag });
        return card;
    }

    PeriodicEffectEvent TickOf(Combatant owner) => cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Single(p => p.Owner == owner && p.Priority != 2); // без тиков затухания блока (группа 2)
    PeriodicEffectEvent DecayOf(Combatant owner) => cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Single(p => p.Owner == owner && p.Priority == 2);

    [Test]
    public void F2_WeakFromCastCost3_FirstTickCountedFromEffectMoment()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        WithEffect(MakeCard(3, 0), StatusEffectType.Weak, 1, EffectTargetTag.Enemy).Play(enemy); // эффект в 0, каст 0→3
        Assert.AreEqual(3, cm.CurrentTime);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Weak), "стак снят в 3, а не в 6");
    }

    [Test]
    public void H2_EnemyWeakOnPlayerDuringCast_TickFromEnemyMoment()
    {
        var enemy = Make<Enemy>();
        enemy.maxHP = 30; enemy.combatManager = cm; enemy.Init(); enemy.player = player;
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>();
        created.Add(pattern);
        pattern.steps.Add(new EnemyActionStep
        {
            stepNameKey = "enemy.test.attack_player", delaySeconds = 2, target = EnemyActionTarget.Player,
            appliedEffects = new List<AppliedEffectEntry> { new AppliedEffectEntry { statusType = StatusEffectType.Weak, stacks = 1, targetTag = EffectTargetTag.Player } }
        });
        pattern.steps.Add(new EnemyActionStep { stepNameKey = "enemy.test.attack_player", delaySeconds = 99, target = EnemyActionTarget.Self });
        enemy.pattern = pattern;
        enemy.ScheduleFirstAction();
        Spawn(enemy);

        MakeCard(3, 0).Play(null);        // каст 0→3, враг накладывает Слабость в 2
        Assert.AreEqual(1, player.GetStacks(StatusEffectType.Weak));
        Assert.AreEqual(5, TickOf(player).NextTime);
        Advance(1); Assert.AreEqual(1, player.GetStacks(StatusEffectType.Weak));   // 4
        Advance(1); Assert.AreEqual(0, player.GetStacks(StatusEffectType.Weak));   // 5
    }

    [Test]
    public void C2_Replay_WeakTickSameMomentAsFirstPass()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        Advance(2);
        WithEffect(MakeCard(2, 0), StatusEffectType.Weak, 1, EffectTargetTag.Enemy).Play(enemy); // эффект в 2, каст 2→4
        Assert.AreEqual(5, TickOf(enemy).NextTime);

        RewindCard(3, 2, 1).Play(null);   // T=5, R=2, S=3: время 6→3 (не 4)
        Assert.AreEqual(3, cm.CurrentTime);
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Weak));
        Assert.AreEqual(5, TickOf(enemy).NextTime, "тик повтора — от момента 2, а не от времени разбора");
        Advance(2);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Weak));
    }

    [Test]
    public void W_RevivedEnemy_KeepsItsPlaceInTurnOrder()
    {
        var a = MakeEnemy(5, 4, 1);
        var b = MakeEnemy(30, 4, 1);
        Spawn(a, b);
        Dmg(10, 2, 2).Play(a);            // A погибает в 2
        Assert.AreEqual(0, a.CurrentHP);
        RewindCard(3, 1, 1).Play(null);   // T=3, R=0: A жив, повтор удара в 2 ждёт; ReplayUntil=3
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(5, a.CurrentHP);
        MakeCard(1, 0, Act(InstantActionKind.Block, 20, EffectTargetTag.Enemy)).Play(a); // блок, чтобы повтор не убил A
        Advance(3);                       // время 4: повтор в 2, затем общий момент 4
        Assert.Greater(a.CurrentHP, 0);
        var order = cm.Journal.Where(e => e.Time == 4 && e.Source is Enemy).Select(e => e.Source).Distinct().ToList();
        CollectionAssert.AreEqual(new IScheduledEvent[] { a, b }, order, "A ходит раньше B");
    }

    [Test]
    public void S2_StunAfterRewind_DisplayNeverAboveApplied()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        Advance(2);
        WithEffect(MakeCard(3, 0), StatusEffectType.Stun, 3, EffectTargetTag.Enemy).Play(enemy); // эффект в 2, каст 2→5
        Assert.LessOrEqual(enemy.StunDisplay, 3);
        RewindCard(3, 1, 1).Play(null);   // T=6, R=3, S=3: время 3, Оглушение (момент 2) не отменено
        Assert.AreEqual(3, cm.CurrentTime);
        Assert.LessOrEqual(enemy.StunDisplay, 3);
        Assert.AreEqual(2, enemy.StunDisplay);
    }

    [Test]
    public void E_RewindOncePerCard_AndLast()
    {
        var e1 = MakeEnemy(30, 99, 1);
        var e2 = MakeEnemy(30, 99, 1);
        Spawn(e1, e2);
        Advance(5);
        var card = MakeCard(1, 1, Act(InstantActionKind.Rewind, 3, EffectTargetTag.AllEnemies), Act(InstantActionKind.Damage, 5, EffectTargetTag.Enemy));
        card.Play(e1);                    // T=6, R=3: время 6→3 один раз; урон 5 — до переноса
        Assert.AreEqual(3, cm.CurrentTime);
        Assert.AreEqual(25, e1.CurrentHP);
        Assert.AreEqual(30, e2.CurrentHP);

        RewindCard(3, 1, 1).Play(null);   // второй Откат, покрывающий тот же момент
        Assert.AreEqual(25, e1.CurrentHP, "урон карты Отката остаётся и не повторяется: её записи уже вычеркнуты из журнала");
    }

    // ---------- A2: порядок одновременных событий ----------

    // События в порядке срабатывания (по журналу: каждое событие здесь оставляет запись)
    // Журнал без записей тиков затухания блока (группа 2)
    List<UndoEntry> ActionJournal() => cm.Journal.Where(e => e.Source.Priority != 2).ToList();

    List<IScheduledEvent> FiredOrder() => cm.Journal.Select(e => e.Source).Where(s => s.Priority != 2).Distinct().ToList(); // без тиков затухания блока

    // Событие-«карта» на момент t: пишет в лог и видит стаки Слабости игрока
    OneShotEvent LogCard(int t, List<string> log)
    {
        var ev = new OneShotEvent(cm, t, 0, _ => log.Add("card weak=" + player.GetStacks(StatusEffectType.Weak)));
        cm.RegisterScheduledEvent(ev);
        return ev;
    }

    [Test]
    public void A2_1_EnemyWeakOnPlayer_TickBeforeLaterCard()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        var log = new List<string>();
        player.AddEffectStacks(StatusEffectType.Weak, 1, enemy); // тик в 3
        LogCard(3, log);                                         // создана позже тика
        Advance(3);
        CollectionAssert.AreEqual(new[] { "card weak=0" }, log);
    }

    [Test]
    public void A2_2_CardCreatedBeforeEffect_CardBeforeTick()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        var log = new List<string>();
        LogCard(3, log);
        player.AddEffectStacks(StatusEffectType.Weak, 1, enemy);
        Advance(3);
        CollectionAssert.AreEqual(new[] { "card weak=1" }, log);
    }

    [Test]
    public void A2_3_PlayerWeakOnEnemy_TickBeforeEnemyAction()
    {
        var a = MakeEnemy(30, 3, 10);
        Spawn(a);
        a.AddEffectStacks(StatusEffectType.Weak, 1, player);
        var tick = TickOf(a); // после срабатывания тик снимается (стаки кончились)
        Advance(3);
        var order = FiredOrder();
        Assert.AreEqual(2, order.Count);
        Assert.AreSame(tick, order[0]);
        Assert.AreSame(a, order[1]);
        Assert.AreEqual(20, player.CurrentHP, "тик снял Слабость раньше удара");
    }

    [Test]
    public void A2_4_EnemyWeakOnLeftEnemy_ActionTickAction()
    {
        var a = MakeEnemy(30, 3, 10);
        var b = MakeEnemy(30, 3, 10);
        Spawn(a, b);
        a.AddEffectStacks(StatusEffectType.Weak, 1, b);
        var tick = TickOf(a); // после срабатывания тик снимается (стаки кончились)
        Advance(3);
        var order = FiredOrder();
        Assert.AreEqual(3, order.Count);
        Assert.AreSame(a, order[0]);
        Assert.AreSame(tick, order[1]);
        Assert.AreSame(b, order[2]);
    }

    [Test]
    public void A2_5_EnemiesLeftToRight_RegardlessOfRegistrationOrder()
    {
        var a = MakeEnemy(30, 3, 1);
        var b = MakeEnemy(30, 3, 1);
        cm.RegisterScheduledEvent(b); // правый зарегистрирован раньше
        cm.RegisterScheduledEvent(a);
        cm.RegisterEnemies(new List<Enemy> { a, b });
        Advance(3);
        var order = FiredOrder();
        Assert.AreSame(a, order[0]);
        Assert.AreSame(b, order[1]);
    }

    [Test]
    public void A2_6_CardWeakOnEnemyAtItsAttackMoment_AttackWeakened()
    {
        var enemy = MakeEnemy(30, 3, 10);
        Spawn(enemy);
        WithEffect(MakeCard(3, 3), StatusEffectType.Weak, 1, EffectTargetTag.Enemy).Play(enemy); // эффект в 3, атака врага в 3
        Assert.AreEqual(25, player.CurrentHP, "урон 10 ослаблен вдвое");
    }

    [Test]
    public void A2_7_DrawTimerBeforeCardAtSameMoment()
    {
        var log = new List<string>();
        int t = HandManager.DrawIntervalSeconds;
        cm.RegisterScheduledEvent(new PeriodicEffectEvent(0, t, () => log.Add("draw")));
        cm.RegisterScheduledEvent(new OneShotEvent(cm, t, 0, _ => log.Add("card")));
        Advance(t);
        CollectionAssert.AreEqual(new[] { "draw", "card" }, log);
    }

    // Первый проход: Уязвимость от карты игрока в 0 (тик в 3), урон 10 карты, сыгранной в 2 (эффект в 3). Затем Откат на 3 с.
    Enemy VulnScenarioFirstPass(out int hpAfterFirstPass, out PeriodicEffectEvent firstTick)
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        WithEffect(MakeCard(0, 0), StatusEffectType.Vulnerable, 1, EffectTargetTag.Enemy).Play(enemy);
        firstTick = TickOf(enemy);
        Advance(2);
        Dmg(10, 1, 1).Play(enemy);
        hpAfterFirstPass = enemy.CurrentHP;
        return enemy;
    }

    [Test]
    public void A2_8_ReplayKeepsTickBeforeCard_NoVulnerableOnReplayedHit()
    {
        var enemy = VulnScenarioFirstPass(out int hp, out _);
        Assert.AreEqual(20, hp, "в первом проходе тик раньше карты: без ×1.5");
        RewindCard(3, 0, 0).Play(null);
        Assert.AreEqual(0, cm.CurrentTime);
        Advance(3);
        Assert.AreEqual(hp, enemy.CurrentHP);
    }

    [Test]
    public void A2_9_ReplayReusesSameTickObject()
    {
        var enemy = VulnScenarioFirstPass(out _, out var first);
        RewindCard(3, 0, 0).Play(null);
        Assert.AreSame(first, TickOf(enemy)); // до срабатывания: после него тик снимается
        Advance(3);
    }

    [Test]
    public void A2_10_AfterReplayUntil_NewTickObject()
    {
        var enemy = MakeEnemyWithSteps(30, (Act(InstantActionKind.Block, 1, EffectTargetTag.Player), EnemyActionTarget.Self, 2));
        enemy.pattern.steps[0].appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Weak, stacks = 1 });
        Spawn(enemy);
        Advance(2);                       // действие врага в 2: Слабость на себя, тик в 5
        var first = TickOf(enemy);
        RewindCard(3, 0, 0).Play(null);   // R=0, ReplayUntil=2
        Assert.AreEqual(0, cm.CurrentTime);
        WithEffect(MakeCard(0, 0), StatusEffectType.Stun, 3, EffectTargetTag.Enemy).Play(enemy); // действие врага уходит за ReplayUntil
        Assert.Greater(enemy.NextTime, cm.ReplayUntil);
        Advance(enemy.NextTime);
        Assert.AreNotSame(first, TickOf(enemy), "момент наложения позже ReplayUntil — переиспользования нет");
    }

    [Test]
    public void A2_11_DifferentApplier_NewTickInEnemyGroup()
    {
        var a = MakeEnemy(30, 99, 1);
        var b = MakeEnemy(30, 99, 1);
        Spawn(a, b);
        Advance(1);
        WithEffect(MakeCard(0, 0), StatusEffectType.Vulnerable, 1, EffectTargetTag.Enemy).Play(a); // игрок, эффект в 1
        var first = TickOf(a);
        Assert.AreEqual(0, first.Priority);
        Advance(1);
        RewindCard(3, 0, 0).Play(null);   // R=0, ReplayUntil=2
        a.AddEffectStacks(StatusEffectType.Vulnerable, 1, b); // в повторе первым накладывает враг B
        var second = TickOf(a);
        Assert.AreNotSame(first, second);
        Assert.AreEqual(1, second.Priority);
        Advance(1);                        // повтор карты игрока в 1: тик остаётся у врага
        Assert.AreSame(second, TickOf(a));
    }

    // ---------- A5: формулы урона, мёртвая цель, затухание блока ----------

    void NoDecay() { cm.blockDecayBase = 0; cm.blockDecayPerStep = 0; }

    Enemy WeakPlayerVulnerableEnemy(int hp = 50)
    {
        var enemy = MakeEnemy(hp, 99, 1);
        Spawn(enemy);
        player.AddEffectStacks(StatusEffectType.Weak, 1);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 5);
        return enemy;
    }

    [Test]
    public void F1_Damage_SingleRoundingAtEnd()
    {
        var enemy = WeakPlayerVulnerableEnemy();
        Dmg(7, 0, 0).Play(enemy);         // (7 × 0.5) × 1.5 = 5.25 → 5, а не 3 → 4
        Assert.AreEqual(45, enemy.CurrentHP);
    }

    [Test]
    public void F2_Preview_MatchesRealDamage()
    {
        var enemy = WeakPlayerVulnerableEnemy();
        var action = Act(InstantActionKind.Damage, 7, EffectTargetTag.Enemy);
        Assert.AreEqual(5, action.ComputePreviewAmount(player, enemy));
        Assert.AreEqual(3, action.ComputePreviewAmount(player, null), "без цели — исходящее, округлённое вниз");
    }

    [Test]
    public void F3_NegativeStrength_DamageZero_NoHeal()
    {
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        enemy.SetCurrentHP(40);
        player.AddEffectStacks(StatusEffectType.Strength, -5);
        Dmg(3, 0, 0).Play(enemy);
        Assert.AreEqual(40, enemy.CurrentHP);
        Assert.AreEqual(0, Act(InstantActionKind.Damage, 3, EffectTargetTag.Enemy).ComputePreviewAmount(player, enemy));
    }

    [Test]
    public void F4_GainBlockOnDeadTarget_NothingHappensNothingLogged()
    {
        var dead = MakeEnemy(5, 99, 1);
        dead.SetCurrentHP(0);
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 1, 0, _ => dead.GainBlock(5)));
        Advance(1);
        Assert.AreEqual(0, dead.CurrentBlock);
        Assert.AreEqual(0, cm.Journal.Count(e => e.Target == dead));
    }

    [Test]
    public void F5_BlockDecay_FormulaAndTicks()
    {
        Assert.AreEqual(2, cm.BlockDecayAt(1));
        Assert.AreEqual(2, cm.BlockDecayAt(9));
        Assert.AreEqual(3, cm.BlockDecayAt(10));
        Assert.AreEqual(4, cm.BlockDecayAt(25));

        player.GainBlock(100);
        Advance(1); Assert.AreEqual(98, player.CurrentBlock);
        Advance(1); Assert.AreEqual(96, player.CurrentBlock);
        Advance(7); Assert.AreEqual(82, player.CurrentBlock);   // моменты 3..9 по 2
        Advance(1); Assert.AreEqual(79, player.CurrentBlock);   // момент 10 — 3
        Advance(14); Assert.AreEqual(32, player.CurrentBlock);  // 11..19 по 3, 20..24 по 4
        Advance(1); Assert.AreEqual(28, player.CurrentBlock);   // момент 25 — 4

        var other = MakeEnemy(30, 99, 1);
        other.GainBlock(1);
        Spawn(other);
        Advance(1);
        Assert.AreEqual(1, other.CurrentBlock, "время не снимает блок врага");
        Dmg(1, 0, 0).Play(other);
        Assert.AreEqual(0, other.CurrentBlock, "попадание расходует блок врага");
        Assert.AreEqual(30, other.CurrentHP);
    }

    [Test]
    public void F6_DecayAfterAllEventsOfMoment()
    {
        var enemy = MakeEnemy(30, 4, 5);
        Spawn(enemy);
        MakeCard(4, 4, Act(InstantActionKind.Block, 5, EffectTargetTag.Player)).Play(null); // блок и удар врага — в моменте 4
        Assert.AreEqual(4, cm.CurrentTime);
        Assert.AreEqual(30, player.CurrentHP, "удар полностью поглощён");
        Assert.AreEqual(0, player.CurrentBlock);
    }

    [Test]
    public void F6b_DecayHitsLeftoverBlockAfterEnemyHit()
    {
        var enemy = MakeEnemy(30, 4, 3);
        Spawn(enemy);
        MakeCard(4, 4, Act(InstantActionKind.Block, 5, EffectTargetTag.Player)).Play(null);
        Assert.AreEqual(30, player.CurrentHP);
        Assert.AreEqual(0, player.CurrentBlock, "5 − 3 = 2, затем затухание 2 в конце момента 4");
    }

    [Test]
    public void F7_DecaySettingsAreData()
    {
        NoDecay();
        player.GainBlock(10);
        Advance(30);
        Assert.AreEqual(10, player.CurrentBlock);

        cm.blockDecayBase = 5;
        Advance(1); Assert.AreEqual(5, player.CurrentBlock);
        Advance(1); Assert.AreEqual(0, player.CurrentBlock);
    }

    [Test]
    public void F8_Rewind_OnlyPlayerBlockDecaysAndItIsNotRestored()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.GainBlock(20);
        player.GainBlock(20);
        Advance(3);
        Assert.AreEqual(20, enemy.CurrentBlock);
        Assert.AreEqual(14, player.CurrentBlock);

        RewindCard(2, 0, 0).Play(null);   // T=3, R=1, S=2
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(20, enemy.CurrentBlock);
        Assert.AreEqual(14, player.CurrentBlock, "блок игрока не восстанавливается");
        Assert.AreEqual(2, DecayOf(player).NextTime, "следующее затухание игрока — через секунду по его часам");

        Advance(2);
        Assert.AreEqual(20, enemy.CurrentBlock);
        Assert.AreEqual(10, player.CurrentBlock);
    }

    [Test]
    public void F9_Environment_AfterReplayedEventsAndNewOnes()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        player.GainBlock(20);
        var seen = new List<(bool replay, int block)>();
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 2, 0, replay => seen.Add((replay, player.CurrentBlock))));
        Advance(3);
        RewindCard(2, 0, 0).Play(null);   // R=1, ReplayUntil=3: действие в моменте 2 ждёт повтора
        seen.Clear();
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 2, 0, replay => seen.Add((replay, player.CurrentBlock))));
        Assert.AreEqual(14, player.CurrentBlock);
        Advance(1);
        CollectionAssert.AreEqual(new[] { (true, 14), (false, 14) }, seen);
        Assert.AreEqual(12, player.CurrentBlock, "затухание наступает после повтора и нового действия");
    }

    [Test]
    public void F10_Replay_FractionalOutgoingNotRoundedTwice()
    {
        var enemy = WeakPlayerVulnerableEnemy();
        Dmg(7, 1, 0).Play(enemy);         // исходящее 3.5, итог 5
        Assert.AreEqual(45, enemy.CurrentHP);
        player.RemoveStacks(StatusEffectType.Weak, 1);

        RewindCard(1, 0, 0).Play(null);   // T=1, R=0: повтор удара с числом первого прохода
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(45, enemy.CurrentHP, "повтор снова 5, а не 10");
    }

    // ---------- A6–A8: система эффектов ----------

    bool HasTick(Combatant c, StatusEffectType t) => cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Any(p => p.Owner == c && p.EffectType == t);
    PeriodicEffectEvent EffectTick(Combatant c, StatusEffectType t) => cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Single(p => p.Owner == c && p.EffectType == t);

    [Test]
    public void E1_ZeroStacks_TickRemoved_ReapplyStartsNewTick()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Weak, 1);
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Weak));
        Advance(3);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Weak));
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Weak), "тик снят из очереди");
        Advance(2);                       // время 5
        enemy.AddEffectStacks(StatusEffectType.Weak, 1);
        Assert.AreEqual(8, EffectTick(enemy, StatusEffectType.Weak).NextTime);
    }

    [Test]
    public void E2_WeakIsPresenceNotAmount()
    {
        var other = Make<Player>();
        other.combatManager = cm; other.Init();
        player.AddEffectStacks(StatusEffectType.Weak, 1);
        other.AddEffectStacks(StatusEffectType.Weak, 3);
        Assert.AreEqual(5, player.CalculateOutgoingDamage(10));
        Assert.AreEqual(5, other.CalculateOutgoingDamage(10));
    }

    [Test]
    public void E3_Regen3_Heals3_2_1_ThenTickRemoved()
    {
        player.SetCurrentHP(10);
        player.AddEffectStacks(StatusEffectType.Regen, 3);
        Advance(1); Assert.AreEqual(13, player.CurrentHP);
        Advance(1); Assert.AreEqual(15, player.CurrentHP);
        Advance(1); Assert.AreEqual(16, player.CurrentHP);
        Assert.AreEqual(0, player.GetStacks(StatusEffectType.Regen));
        Assert.IsFalse(HasTick(player, StatusEffectType.Regen));
        Advance(2); Assert.AreEqual(16, player.CurrentHP);
    }

    [Test]
    public void E4_Poison_IgnoresBlockAndVulnerable_DecaysByOne()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.GainBlock(10);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 9);
        enemy.AddEffectStacks(StatusEffectType.Poison, 3);
        Advance(1); Assert.AreEqual(27, enemy.CurrentHP);
        Advance(1); Assert.AreEqual(25, enemy.CurrentHP);
        Advance(1); Assert.AreEqual(24, enemy.CurrentHP);
        Assert.AreEqual(10, enemy.CurrentBlock);
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Poison));
    }

    [Test]
    public void E5_Bleeding_BlockAbsorbs_NoVulnerable_DoesNotDecay()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.GainBlock(2);
        enemy.AddEffectStacks(StatusEffectType.Vulnerable, 9);
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 4);
        Advance(3);
        Assert.AreEqual(28, enemy.CurrentHP, "блок 2 поглотил часть удара 4");
        Assert.AreEqual(0, enemy.CurrentBlock);
        Assert.AreEqual(4, enemy.GetStacks(StatusEffectType.Bleeding));
        Advance(3);
        Assert.AreEqual(24, enemy.CurrentHP, "−4 без ×1.5");
    }

    [Test]
    public void E6_HealRemovesBleedingByActualHealed()
    {
        player.AddEffectStacks(StatusEffectType.Bleeding, 5);
        player.SetCurrentHP(20);
        player.Heal(3);
        Assert.AreEqual(2, player.GetStacks(StatusEffectType.Bleeding));
        player.SetCurrentHP(30);
        player.Heal(3);
        Assert.AreEqual(2, player.GetStacks(StatusEffectType.Bleeding), "на полном HP лечение 0");
        player.SetCurrentHP(29);
        player.Heal(3);
        Assert.AreEqual(1, player.GetStacks(StatusEffectType.Bleeding), "вылечено 1");
    }

    [Test]
    public void E7_RegenBeforePoisonAndBleedingOfSameFighter()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Poison, 5, player);     // группа 0, создан первым
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 20, player);
        enemy.AddEffectStacks(StatusEffectType.Regen, 5, enemy);       // группа 1
        Advance(3);
        var order = cm.Journal.Where(e => e.Time == 3 && e.Source is PeriodicEffectEvent p && p.Owner == enemy)
                              .Select(e => ((PeriodicEffectEvent)e.Source).EffectType).Where(t => t != null).Distinct().ToList();
        Assert.AreEqual(StatusEffectType.Regen, order[0]);
        CollectionAssert.Contains(order, StatusEffectType.Poison);
        CollectionAssert.Contains(order, StatusEffectType.Bleeding);
    }

    [Test]
    public void E8_RegenRemovesBleedingBeforeItsHit()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        enemy.SetCurrentHP(20);
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 3);            // тик в 3
        Advance(2);
        enemy.AddEffectStacks(StatusEffectType.Regen, 2);               // первый тик в 3
        Advance(1);
        Assert.AreEqual(21, enemy.CurrentHP, "лечение 2, затем удар 1");
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Bleeding));
    }

    [Test]
    public void E9_Invulnerable_BlocksDamageAndHpLossKeepsBlock_HealAndEffectsWork()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.GainBlock(5);
        enemy.AddEffectStacks(StatusEffectType.Invulnerable, 1);
        enemy.TakeDamage(5);
        enemy.LoseHP(3);
        Assert.AreEqual(30, enemy.CurrentHP);
        Assert.AreEqual(5, enemy.CurrentBlock, "блок не тратится");
        enemy.SetCurrentHP(20);
        enemy.Heal(4);
        Assert.AreEqual(24, enemy.CurrentHP, "лечение проходит");
        enemy.AddEffectStacks(StatusEffectType.Weak, 1);
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Weak), "эффекты накладываются");
        Advance(1);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Invulnerable));
        enemy.TakeDamage(5);
        Assert.AreEqual(0, enemy.CurrentBlock);
        enemy.TakeDamage(4);
        Assert.AreEqual(20, enemy.CurrentHP, "урон снова проходит");
    }

    [Test]
    public void E9b_Invulnerable_BlocksPoisonAndBleedingTicks()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.GainBlock(5);
        enemy.AddEffectStacks(StatusEffectType.Invulnerable, 4);
        enemy.AddEffectStacks(StatusEffectType.Poison, 2);
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 2);
        Advance(3);                       // Отравление в 1, 2; Кровотечение в 3; Неуязвимость ещё 1
        Assert.AreEqual(30, enemy.CurrentHP);
        Assert.AreEqual(5, enemy.CurrentBlock);
    }

    [Test]
    public void E10_StunOnEnemy_ShiftsNextAction()
    {
        var enemy = MakeEnemy(30, 5, 1);
        Spawn(enemy);
        Assert.AreEqual(5, enemy.NextTime);
        new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = 3, targetTag = EffectTargetTag.Enemy }.Apply(cm, player, enemy);
        Assert.AreEqual(8, enemy.NextTime);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Stun), "в словарь стаков не попадает");
    }

    // Враг: в 2 оглушает игрока на 3, в 4 бьёт на 5
    Enemy StunnerEnemy()
    {
        var enemy = Make<Enemy>();
        enemy.maxHP = 30; enemy.combatManager = cm; enemy.Init(); enemy.player = player;
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>();
        created.Add(pattern);
        pattern.steps.Add(new EnemyActionStep
        {
            stepNameKey = "enemy.test.attack_player", delaySeconds = 2, target = EnemyActionTarget.Player,
            appliedEffects = new List<AppliedEffectEntry> { new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = 3, targetTag = EffectTargetTag.Player } }
        });
        pattern.steps.Add(new EnemyActionStep
        {
            stepNameKey = "enemy.test.attack_player", delaySeconds = 2, target = EnemyActionTarget.Player,
            instantActions = new List<InstantActionEntry> { Act(InstantActionKind.Damage, 5, EffectTargetTag.Player) }
        });
        enemy.pattern = pattern;
        enemy.ScheduleFirstAction();
        return enemy;
    }

    [Test]
    public void E11_StunOnPlayer_TimeJumpsEnemiesActDrawRuns()
    {
        var enemy = StunnerEnemy();
        Spawn(enemy);
        var draws = new List<int>();
        AddDrawTimer(draws);
        MakeCard(2, 0).Play(null);        // каст 0→2, в 2 оглушение на 3
        Assert.AreEqual(5, cm.CurrentTime);
        Assert.AreEqual(25, player.CurrentHP, "удар врага в 4 прошёл");
        CollectionAssert.AreEqual(new[] { 2, 4 }, draws, "добор в 4 сработал");
    }

    [Test]
    public void E12a_Rewind_DotTicksUndoneAndReplayed_ZeroedTickReturns()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Poison, 2);
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 2);
        enemy.AddEffectStacks(StatusEffectType.Regen, 1);
        enemy.SetCurrentHP(40);
        Advance(3);                       // Отравление −2, −1; Регенерация +1; Кровотечение −2 (в 3 лечение раньше удара не мешает)
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Poison));
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Regen));
        int hpAfter = enemy.CurrentHP;

        RewindCard(3, 0, 0).Play(null);   // R=0: всё откатывается
        Assert.AreEqual(40, enemy.CurrentHP);
        Assert.AreEqual(2, enemy.GetStacks(StatusEffectType.Poison));
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Regen));
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Poison), "снятый при обнулении тик вернулся");
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Regen));
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Bleeding));

        Advance(3);
        Assert.AreEqual(hpAfter, enemy.CurrentHP, "повтор даёт то же самое");
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Poison));
    }

    [Test]
    public void E12b_Rewind_EnemyStunOnPlayerNotReplayed()
    {
        var enemy = StunnerEnemy();
        Spawn(enemy);
        MakeCard(2, 0).Play(null);        // время 5, HP 25
        RewindCard(4, 0, 0).Play(null);   // T=5, R=1
        Assert.AreEqual(1, cm.CurrentTime);
        Advance(4);                       // повтор действий врага в 2 и 4: на игрока не действует
        Assert.AreEqual(5, cm.CurrentTime);
        Assert.AreEqual(25, player.CurrentHP);
    }

    [Test]
    public void E13_NewCombat_NoEffectsOrTicksOfPreviousFight()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        player.AddEffectStacks(StatusEffectType.Poison, 5);
        player.AddEffectStacks(StatusEffectType.Weak, 2);
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 3);

        cm.ResetForNewCombat(RunRandom.Create("test", "targets"));
        var fresh = Make<Player>();
        fresh.maxHP = 30; fresh.combatManager = cm; fresh.Init();
        cm.SetPlayer(fresh);
        foreach (StatusEffectType t in System.Enum.GetValues(typeof(StatusEffectType)))
            Assert.AreEqual(0, fresh.GetStacks(t), t.ToString());
        Assert.IsFalse(cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Any(p => p.EffectType != null), "тиков прошлого боя нет");
        Advance(5);
        Assert.AreEqual(30, fresh.CurrentHP);
    }

    // ---------- Порядок событий одним ключом ----------

    static string Label(IScheduledEvent s)
    {
        if (s is Enemy e) return e.name;
        if (s is PeriodicEffectEvent p) return (p.Owner == null ? "timer" : p.Owner.name) + ":" + (p.EffectType?.ToString() ?? (p.Priority == 2 ? "decay" : "?"));
        return "card";
    }

    List<string> OrderAt(int time) => cm.Journal.Where(e => e.Time == time).Select(e => Label(e.Source)).Distinct().ToList();

    // Новый бой с новым менеджером и игроком (как SetUp)
    void FreshCombat()
    {
        cm = Make<CombatManager>();
        player = Make<Player>();
        player.maxHP = 30;
        player.combatManager = cm;
        player.Init();
        cm.ResetForNewCombat(RunRandom.Create("test", "targets"));
        cm.SetPlayer(player);
    }

    // Тройка из примера на одном враге в момент 1: R — Регенерация, наложенная врагом на себя (группа 1); P — Отравление от игрока (группа 0);
    // A — действие врага (группа 1, создано раньше R в порядке 0,1,2). order — порядок регистрации [A, R, P].
    Enemy RegisterTriple(int[] order)
    {
        var enemy = MakeEnemy(50, 1, 1);
        enemy.name = "E";
        foreach (int what in order)
        {
            if (what == 0) cm.RegisterScheduledEvent(enemy);
            else if (what == 1) enemy.AddEffectStacks(StatusEffectType.Regen, 5, enemy);
            else enemy.AddEffectStacks(StatusEffectType.Poison, 5, player);
        }
        enemy.OnDeath += () => cm.UnregisterScheduledEvent(enemy);
        cm.RegisterEnemies(new List<Enemy> { enemy });
        return enemy;
    }

    static IEnumerable<int[]> Permutations3()
    {
        int[][] all = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
        return all;
    }

    [Test]
    public void C1_RegenPoisonAction_SameOrderForAllRegistrationOrders()
    {
        foreach (var order in Permutations3())
        {
            FreshCombat();
            RegisterTriple(order);
            Advance(1);
            var fired = OrderAt(1).Where(l => l != "Player:decay" && l != "E:decay").ToList();
            CollectionAssert.AreEqual(new[] { "E:Regen", "E:Poison", "E" }, fired, "порядок регистрации " + string.Join(",", order));
        }
    }

    [Test]
    public void C2_RegenWithoutDamageOverTime_StaysAtA2Place()
    {
        var enemy = MakeEnemy(50, 99, 1);
        enemy.name = "E";
        Spawn(enemy);
        var log = new List<string>();
        enemy.AddEffectStacks(StatusEffectType.Regen, 3, enemy);              // группа 1
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 1, 0, _ => log.Add("card"))); // группа 0, создана позже
        Advance(1);
        CollectionAssert.AreEqual(new[] { "card", "E:Regen" }, OrderAt(1).Where(l => !l.EndsWith(":decay")).ToList());
    }

    [Test]
    public void C3_RegenRightBeforeBleeding_RestByA2()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 3, 1);
        enemy.name = "E";
        Spawn(enemy);                                                   // действие врага A в 3 — создано первым
        enemy.AddEffectStacks(StatusEffectType.Bleeding, 5, enemy);     // тик в 3
        enemy.AddEffectStacks(StatusEffectType.Regen, 5, enemy);        // тики в 1, 2, 3
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 3, 0, _ => { })); // карта игрока в 3
        Advance(3);
        var at3 = OrderAt(3).Where(l => !l.EndsWith(":decay")).ToList();
        CollectionAssert.AreEqual(new[] { "card", "E", "E:Regen", "E:Bleeding" }, at3);
    }

    [Test]
    public void C4_Replay_TripleKeepsOrder()
    {
        FreshCombat();
        RegisterTriple(new[] { 2, 0, 1 });
        Advance(1);
        var first = OrderAt(1).Where(l => !l.EndsWith(":decay")).ToList();
        CollectionAssert.AreEqual(new[] { "E:Regen", "E:Poison", "E" }, first);

        RewindCard(1, 0, 0).Play(null);   // T=1, R=0
        Assert.AreEqual(0, cm.CurrentTime);
        Advance(1);
        var replay = OrderAt(1).Where(l => !l.EndsWith(":decay")).ToList();
        CollectionAssert.AreEqual(first, replay);
    }

    [Test]
    public void C5_RepeatedRegistration_OnlyOnePlayerDecayTick()
    {
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        cm.RegisterEnemies(new List<Enemy> { enemy });  // повторно
        cm.SetPlayer(player);                            // повторно
        Assert.AreEqual(1, cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Count(p => p.Owner == player && p.Priority == 2));
        Assert.AreEqual(0, cm.ScheduledEvents.OfType<PeriodicEffectEvent>().Count(p => p.Owner == enemy && p.Priority == 2));
        player.GainBlock(10);
        enemy.GainBlock(10);
        Advance(1);
        Assert.AreEqual(8, player.CurrentBlock);
        Assert.AreEqual(10, enemy.CurrentBlock);
    }

    [Test]
    public void C6_DeathByPoisonAndByDamage_OneDeathTicksRemovedRealDifferenceUndone()
    {
        // Отравление: HP 2, потеря 5 — в журнале реальная разница 2. Третий враг жив: бой не заканчивается, откат возможен.
        var poisoned = MakeEnemy(2, 99, 1);
        var hit = MakeEnemy(3, 99, 1);
        Spawn(poisoned, hit, MakeEnemy(50, 99, 1));
        int poisonDeaths = 0; poisoned.OnDeath += () => poisonDeaths++;
        int hitDeaths = 0; hit.OnDeath += () => hitDeaths++;
        poisoned.AddEffectStacks(StatusEffectType.Poison, 5);
        poisoned.AddEffectStacks(StatusEffectType.Weak, 1);
        hit.AddEffectStacks(StatusEffectType.Weak, 1);
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 1, 0, _ => hit.TakeDamage(10))); // урон: HP 3, урон 10
        Advance(1);
        Assert.AreEqual(0, poisoned.CurrentHP);
        Assert.AreEqual(1, poisonDeaths);
        Assert.IsFalse(HasTick(poisoned, StatusEffectType.Poison));
        Assert.IsFalse(HasTick(poisoned, StatusEffectType.Weak));
        Assert.AreEqual(0, hit.CurrentHP);
        Assert.AreEqual(1, hitDeaths);
        Assert.IsFalse(HasTick(hit, StatusEffectType.Weak));

        RewindCard(2, 0, 0).Play(null);   // T=1, R=0: оба оживают на реальную разницу
        Assert.AreEqual(2, poisoned.CurrentHP);
        Assert.AreEqual(3, hit.CurrentHP);
        Assert.AreEqual(1, poisonDeaths);
        Assert.AreEqual(1, hitDeaths);
    }

    [Test]
    public void C6b_Invulnerable_BlocksBothLossPaths()
    {
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        int deaths = 0; enemy.OnDeath += () => deaths++;
        enemy.AddEffectStacks(StatusEffectType.Invulnerable, 5);
        enemy.LoseHP(10);
        enemy.TakeDamage(10);
        Assert.AreEqual(5, enemy.CurrentHP);
        Assert.AreEqual(0, deaths);
    }

    // Смешанный момент 3: карта игрока, два врага, Регенерация, Отравление, Кровотечение, Слабость, затухание блока.
    // Порядок регистрации врагов (и их эффектов) меняется, порядок срабатывания — нет.
    List<string> MixedMoment(bool secondEnemyFirst)
    {
        FreshCombat();
        var e1 = MakeEnemy(50, 3, 1); e1.name = "E1";
        var e2 = MakeEnemy(50, 3, 1); e2.name = "E2";
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 3, 0, _ => { }));                // карта игрока в 3
        void Block1() { cm.RegisterScheduledEvent(e1); e1.AddEffectStacks(StatusEffectType.Regen, 5, e1); e1.AddEffectStacks(StatusEffectType.Poison, 5, player); e1.AddEffectStacks(StatusEffectType.Weak, 1, e1); e1.GainBlock(20); }
        void Block2() { cm.RegisterScheduledEvent(e2); e2.AddEffectStacks(StatusEffectType.Bleeding, 5, e2); e2.GainBlock(20); }
        if (secondEnemyFirst) { Block2(); Block1(); } else { Block1(); Block2(); }
        cm.RegisterEnemies(new List<Enemy> { e1, e2 });
        player.GainBlock(20);
        Advance(3);
        return OrderAt(3);
    }

    [Test]
    public void C7_MixedMoment_DeterministicForDifferentRegistrationOrders()
    {
        var a = MixedMoment(false);
        var b = MixedMoment(true);
        CollectionAssert.AreEqual(a, b);
        Assert.AreEqual("card", a[0]);
        Assert.AreEqual("E1:Regen", a[1], "Регенерация встаёт на место Отравления (группа 0, после карты)");
        Assert.AreEqual("E1:Poison", a[2]);
        Assert.AreEqual("Player:decay", a[a.Count - 1], "затухание блока — в конце момента");
    }

    [Test]
    public void C8_RepeatedRegistration_DeathHandlersSubscribedOnce()
    {
        int victories = 0, defeats = 0;
        cm.OnVictory += () => victories++;
        cm.OnDefeat += () => defeats++;

        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        cm.RegisterEnemies(new List<Enemy> { enemy });  // повторно
        enemy.TakeDamage(100);
        Assert.AreEqual(1, victories);

        cm.ResetForNewCombat(RunRandom.Create("next-combat", "targets")); // следующая победа относится к новому бою
        cm.SetPlayer(player);
        cm.SetPlayer(player);                            // повторно
        player.TakeDamage(100);
        Assert.AreEqual(1, defeats);
    }

    // ---------- Конец боя останавливает разбор ----------

    [Test]
    public void K1_VictoryMidCast_LaterPoisonTickDoesNotKillPlayerSecondOutcome()
    {
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        int victories = 0, defeats = 0;
        cm.OnVictory += () => victories++;
        cm.OnDefeat += () => defeats++;
        player.SetCurrentHP(3);
        player.AddEffectStacks(StatusEffectType.Poison, 5);   // тик в 1 был бы смертельным
        Dmg(10, 2, 0).Play(enemy);                             // победа в 0, каст до 2
        Assert.AreEqual(1, victories);
        Assert.AreEqual(0, defeats);
        Assert.AreEqual(3, player.CurrentHP);
        Assert.AreEqual(2, cm.CurrentTime);
    }

    [Test]
    public void K2_RewindAfterVictoryInSameCast_DoesNothing()
    {
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        var card = MakeCard(2, 2, Act(InstantActionKind.Damage, 10, EffectTargetTag.Enemy), Act(InstantActionKind.Rewind, 2, EffectTargetTag.Player));
        card.Play(enemy);                                      // в 2 урон убивает врага, затем Откат
        Assert.AreEqual(0, enemy.CurrentHP, "враг остаётся мёртвым");
        Assert.AreEqual(-1, cm.ReplayUntil);
        Assert.AreEqual(2, cm.CurrentTime);
        Assert.IsTrue(cm.Journal.Count > 0, "журнал не откатан");
    }

    [Test]
    public void K3_DrawTimerAfterVictoryInSameCast_DoesNotFire()
    {
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        var draws = new List<int>();
        AddDrawTimer(draws);                                   // тики в 2 и 4
        Dmg(10, 5, 0).Play(enemy);                             // победа в 0, каст до 5
        CollectionAssert.IsEmpty(draws);
    }

    [Test]
    public void K4_PlayerDeathAfterVictory_NoDefeat()
    {
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        int victories = 0, defeats = 0;
        cm.OnVictory += () => victories++;
        cm.OnDefeat += () => defeats++;
        enemy.TakeDamage(100);
        Assert.AreEqual(1, victories);
        player.TakeDamage(100);
        Assert.AreEqual(0, player.CurrentHP);
        Assert.AreEqual(0, defeats);
    }

    [Test]
    public void K5_NegativeAddToZero_RemovesTick_RewindReturnsTickAndStacks()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        enemy.AddEffectStacks(StatusEffectType.Weak, 2);
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Weak));
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 1, 0, _ => enemy.AddEffectStacks(StatusEffectType.Weak, -2)));
        Advance(1);
        Assert.AreEqual(0, enemy.GetStacks(StatusEffectType.Weak));
        Assert.IsFalse(HasTick(enemy, StatusEffectType.Weak), "тик снят");

        RewindCard(1, 0, 0).Play(null);   // T=1, R=0
        Assert.AreEqual(2, enemy.GetStacks(StatusEffectType.Weak));
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Weak), "тик вернулся");
    }

    [Test]
    public void K6_StunOnPlayerMidCast_AddsToCurrentTime()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        var stun = new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = 3, targetTag = EffectTargetTag.Player };
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 2, 0, _ => stun.Apply(cm, enemy, player)));
        MakeCard(5, 0).Play(null);        // каст 0→5, в 2 Оглушение 3
        Assert.AreEqual(8, cm.CurrentTime);
    }

    // ---------- Мёртвый враг не цель (группа X) ----------

    [Test]
    public void X1_IsValidTarget_FalseForDeadEnemy_TrueForAlive()
    {
        var dead = MakeEnemy(5, 99, 1);
        var alive = MakeEnemy(50, 99, 1);
        Spawn(dead, alive);
        var card = Dmg(3, 1, 0);
        Assert.IsTrue(card.IsValidTarget(dead));
        dead.TakeDamage(10);
        Assert.IsFalse(card.IsValidTarget(dead));
        Assert.IsTrue(card.IsValidTarget(alive));
    }

    [Test]
    public void X2_SelectTarget_OnDeadEnemy_PlaysNothing_CardStaysPending()
    {
        NoDecay();
        var dead = MakeEnemy(5, 99, 1);
        var alive = MakeEnemy(50, 99, 1);
        Spawn(dead, alive);
        dead.TakeDamage(10);
        var tsm = Make<TargetSelectionManager>();
        var card = Dmg(3, 1, 0);
        tsm.SelectCard(card);
        tsm.SetHoveredTarget(dead);
        Assert.IsNull(tsm.HoveredTarget, "превью не на мёртвого");
        tsm.SelectTarget(dead);
        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(50, alive.CurrentHP);
        Assert.AreEqual(0, dead.CurrentHP);
        Assert.AreSame(card, tsm.PendingCard, "карта продолжает ждать цель");
    }

    [Test]
    public void X3_RewindOverDeath_EnemyValidTargetAgain_UntilReplayKillsHimAgain()
    {
        NoDecay();
        var victim = MakeEnemy(5, 99, 1);
        Spawn(victim, MakeEnemy(50, 99, 1));
        MakeCard(3, 2, Act(InstantActionKind.Damage, 10, EffectTargetTag.Enemy)).Play(victim); // смерть в 2, время 3
        Assert.IsFalse(Dmg(1, 1, 0).IsValidTarget(victim));
        RewindCard(3, 1, 1).Play(null);                   // событие в 4, откат на 3 с: R=1, время после отката 1 — смерть в 2 ещё впереди
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.IsTrue(victim.CurrentHP > 0, "враг ожил в том же объекте");
        Assert.IsTrue(Dmg(1, 1, 0).IsValidTarget(victim));
        Advance(1);                                       // повтор удара в 2 убивает его снова
        Assert.IsFalse(Dmg(1, 1, 0).IsValidTarget(victim));
    }

    // ---------- События боя и «Подождать» (группа W) ----------

    [Test]
    public void W1_Wait_AdvancesOneSecond_EnemyActionAndDrawFireInTheirTime()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 1, 2);
        Spawn(enemy);
        var draws = new List<int>();
        AddDrawTimer(draws);
        cm.Wait();
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(28, player.CurrentHP, "действие врага в 1 сработало");
        Assert.AreEqual(0, draws.Count);
        cm.Wait();
        Assert.AreEqual(2, cm.CurrentTime);
        CollectionAssert.AreEqual(new[] { 2 }, draws, "добор сработал в своё время");
    }

    [Test]
    public void W2_Wait_DoesNothingAfterCombatEnd_AndWhileCardAwaitsTarget()
    {
        NoDecay();
        var enemy = MakeEnemy(5, 99, 1);
        Spawn(enemy);
        var tsm = Make<TargetSelectionManager>();
        tsm.combatManager = cm;
        tsm.SelectCard(Dmg(3, 1, 0));            // нужна цель: карта ждёт её
        Assert.IsNotNull(tsm.PendingCard);
        tsm.Wait();
        Assert.AreEqual(0, cm.CurrentTime, "при выбранной карте Подождать игнорируется");
        tsm.CancelSelection();
        tsm.Wait();
        Assert.AreEqual(1, cm.CurrentTime, "без выбранной карты Подождать работает");
        Dmg(10, 1, 0).Play(enemy);               // победа
        int t = cm.CurrentTime;
        cm.Wait();
        Assert.AreEqual(t, cm.CurrentTime, "после конца боя Подождать ничего не делает");
    }

    [Test]
    public void W3_CardPlayedAndCastSeconds_OncePerPlay_WaitDoesNotRaiseThem()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        var played = new List<(CardInstance, Combatant)>();
        var seconds = new List<int>();
        int timeAtPlayed = -1;
        cm.OnCardPlayed += (c, t) => { played.Add((c, t)); timeAtPlayed = cm.CurrentTime; };
        cm.OnCastSeconds += seconds.Add;
        var card = Dmg(1, 2, 0);
        var instance = card.instance;
        card.Play(enemy);
        Assert.AreEqual(1, played.Count);
        Assert.AreSame(instance, played[0].Item1);
        Assert.AreSame(enemy, played[0].Item2);
        Assert.AreEqual(0, timeAtPlayed, "OnCardPlayed — до AdvanceTime");
        CollectionAssert.AreEqual(new[] { 2 }, seconds);
        cm.Wait();
        Assert.AreEqual(1, played.Count);
        Assert.AreEqual(1, seconds.Count);
    }

    [Test]
    public void OnAttack_ReportsCalculatedDamageBeforeInvulnerability()
    {
        var enemy = MakeEnemy(100, 99, 1);
        Spawn(enemy);
        player.AddEffectStacks(StatusEffectType.Invulnerable, 1);
        var reported = new List<int>();
        cm.OnAttack += (source, target, damage, _) =>
        {
            if (source == enemy && target == player) reported.Add(damage);
        };

        Act(InstantActionKind.Damage, 5, EffectTargetTag.Player).Apply(cm, enemy, player);

        Assert.AreEqual(30, player.CurrentHP);
        CollectionAssert.AreEqual(new[] { 5 }, reported);
    }

    [Test]
    public void W4_OnAttack_PerHit_ForBothSides_NotOnSkippedReplayHit()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 2, 1);
        Spawn(enemy);
        var hits = new List<(Combatant src, Combatant dst, int dmg)>();
        cm.OnAttack += (s, t, d, r) => hits.Add((s, t, d));
        var twoHits = MakeCard(1, 0, new InstantActionEntry { kind = InstantActionKind.Damage, amount = 4, hitCount = 2, targetTag = EffectTargetTag.Enemy });
        twoHits.Play(enemy);                     // время 1, два удара
        Assert.AreEqual(2, hits.Count);
        Assert.IsTrue(hits.All(h => h.src == player && h.dst == enemy && h.dmg == 4));
        cm.Wait();                               // в 2 враг бьёт игрока
        Assert.AreEqual(3, hits.Count);
        Assert.AreSame(enemy, hits[2].src);
        Assert.AreSame(player, hits[2].dst);
        RewindCard(2, 1, 0).Play(null);          // откат на 2 с: действие врага в 2 вернётся
        cm.Wait();                               // повтор действия врага в 2: игрока он уже пережил
        Assert.AreEqual(1, hits.Count(h => h.src == enemy && h.dst == player), "повтор действия врага по игроку не вызывает OnAttack");
    }

    // Подписчик «каждая 3-я атака игрока — 2 урона первому живому врагу», счётчик пишется через Record(null, …)
    [Test]
    public void W5_Subscriber_EveryThirdAttack_RewindUndoesCounterAndReaction_ReplayRepeatsIt()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 99, 1);
        Spawn(enemy);
        int attacks = 0;
        var seen = new List<(bool replay, int counterOnEntry, int enemyHp)>();
        cm.OnAttack += (src, dst, dmg, replay) =>
        {
            if (src != player) return;
            seen.Add((replay, attacks, enemy.CurrentHP));
            int prev = attacks;
            attacks++;
            cm.Record(null, () => attacks = prev);
            if (attacks % 3 == 0)
            {
                var first = cm.Enemies.FirstOrDefault(e => e.CurrentHP > 0);
                if (first != null) first.TakeDamage(2);
            }
        };
        Dmg(5, 1, 0).Play(enemy);
        Dmg(5, 1, 0).Play(enemy);
        Dmg(5, 1, 0).Play(enemy);                // третья атака в 2: реакция
        Assert.AreEqual(3, attacks);
        Assert.AreEqual(83, enemy.CurrentHP, "15 урона + реакция 2");
        RewindCard(1, 1, 0).Play(null);          // откат на интервал с третьей атакой
        var replayed = seen.Where(x => x.replay).ToList();
        Assert.AreEqual(1, replayed.Count, "третья атака повторена");
        Assert.AreEqual(2, replayed[0].counterOnEntry, "счётчик откатился");
        Assert.AreEqual(85, replayed[0].enemyHp, "урон третьей атаки и реакции откатились (повторный удар уже нанесён)");
        Assert.AreEqual(3, attacks, "реакция сработала снова");
        Assert.AreEqual(83, enemy.CurrentHP, "итоговое HP то же, что до отката");
    }

    [Test]
    public void W6_Subscriber_BlockOnNonReplayAttack_NotDoubledAfterRewindReplay()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 99, 1);
        Spawn(enemy);
        cm.OnAttack += (src, dst, dmg, replay) => { if (src == player && !replay) player.GainBlock(3); };
        Dmg(1, 1, 0).Play(enemy);
        Assert.AreEqual(3, player.CurrentBlock);
        RewindCard(1, 1, 0).Play(null);
        Assert.AreEqual(99, enemy.CurrentHP, "атака повторена один раз");
        Assert.AreEqual(3, player.CurrentBlock, "блок игрока при повторе не удвоился");
    }

    EncounterManager MakeEncounterManager()
    {
        var em = Make<EncounterManager>();
        em.combatManager = cm;
        em.deckManager = Make<DeckManager>();
        var hand = Make<HandManager>();
        hand.combatManager = cm;
        hand.deckManager = em.deckManager;
        em.handManager = hand;
        var area = new GameObject("Area", typeof(RectTransform)); created.Add(area);
        em.enemiesArea = (RectTransform)area.transform;
        var spawn = new GameObject("Spawn", typeof(RectTransform)); created.Add(spawn);
        em.playerSpawnPoint = (RectTransform)spawn.transform;
        var playerPrefab = new GameObject("PlayerPrefab"); created.Add(playerPrefab);
        playerPrefab.AddComponent<Player>().maxHP = 30;
        em.playerPrefab = playerPrefab;
        return em;
    }

    [Test]
    public void W7_OnCombatStart_OncePerCombat_AfterPlayerAndEnemiesRegistered()
    {
        var em = MakeEncounterManager();
        var enemyPrefab = new GameObject("EnemyPrefab", typeof(RectTransform)); created.Add(enemyPrefab);
        var proto = enemyPrefab.AddComponent<Enemy>();
        proto.maxHP = 20;
        var pattern = ScriptableObject.CreateInstance<EnemyPatternData>(); created.Add(pattern);
        pattern.steps.Add(new EnemyActionStep { stepNameKey = "enemy.test.attack_player", delaySeconds = 99, target = EnemyActionTarget.Player,
            instantActions = new List<InstantActionEntry> { Act(InstantActionKind.Damage, 1, EffectTargetTag.Player) } });
        proto.pattern = pattern;
        var encounter = ScriptableObject.CreateInstance<EncounterData>(); created.Add(encounter);
        encounter.enemyPrefabs.Add(enemyPrefab);

        int starts = 0, enemiesAtStart = -1;
        bool playerAtStart = false;
        cm.OnCombatStart += () => { starts++; enemiesAtStart = cm.Enemies.Count; playerAtStart = cm.player != null && cm.player != player; };
        em.StartEncounter(encounter, RunRandom.Create("test", "deck"), RunRandom.Create("test", "targets"));
        Assert.AreEqual(1, starts);
        Assert.AreEqual(1, enemiesAtStart, "враги уже зарегистрированы");
        Assert.IsTrue(playerAtStart, "игрок боя уже назначен");
        cm.Wait();
        MakeCard(1, 0).Play(null);
        Assert.AreEqual(1, starts, "за бой — один раз");
    }

    // ---------- Парирование (группа Y) и откат с Неуязвимостью (Z) ----------

    // Карта: каст 1, эффект через 1 (эффект в t+1). main — обычное действие; parry добавляется отдельно
    Card ParryCard(InstantActionEntry main, AppliedEffectEntry parryEffect = null, InstantActionEntry parryAction = null)
    {
        var card = MakeCard(1, 1, main);
        if (parryEffect != null) card.data.parryEffects.Add(parryEffect);
        if (parryAction != null) card.data.parryActions.Add(parryAction);
        return card;
    }

    static AppliedEffectEntry Eff(StatusEffectType type, float stacks, EffectTargetTag tag)
        => new AppliedEffectEntry { statusType = type, stacks = stacks, targetTag = tag };

    List<(CardInstance, Enemy, bool)> WatchParry()
    {
        var list = new List<(CardInstance, Enemy, bool)>();
        cm.OnParry += (c, e, r) => list.Add((c, e, r));
        return list;
    }

    [Test]
    public void Y1_SelectedTarget_ParryOnlyFromSelectedEnemyAction()
    {
        NoDecay();
        var a = MakeEnemy(100, 1, 1);          // действует в 1, 2, 3…
        var b = MakeEnemy(100, 99, 1);
        Spawn(a, b);
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy)).Play(b);   // эффект в 1: действует A, не B
        Assert.AreEqual(0, b.GetStacks(StatusEffectType.Weak), "выбран B, а в 1 действует A: Парирования нет");
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy)).Play(a);   // эффект в 2: действует A
        Assert.AreEqual(1, a.GetStacks(StatusEffectType.Weak), "выбран A, он действует в 2: Парирование");
    }

    [Test]
    public void Y2_NoEnemyTarget_ParryFromAnyEnemy()
    {
        NoDecay();
        Spawn(MakeEnemy(100, 99, 1), MakeEnemy(100, 1, 0));
        ParryCard(Act(InstantActionKind.Block, 5, EffectTargetTag.Player), null, Act(InstantActionKind.Block, 5, EffectTargetTag.Player)).Play(null);
        Assert.AreEqual(10, player.CurrentBlock);
    }

    [Test]
    public void Y3_AllEnemies_ParryFromAnyEnemy()
    {
        NoDecay();
        var a = MakeEnemy(100, 99, 1);
        var b = MakeEnemy(100, 1, 1);
        Spawn(a, b);
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.AllEnemies), Eff(StatusEffectType.Weak, 2, EffectTargetTag.AllEnemies)).Play(null);
        Assert.AreEqual(2, a.GetStacks(StatusEffectType.Weak));
        Assert.AreEqual(2, b.GetStacks(StatusEffectType.Weak));
    }

    [Test]
    public void Y4_EnemyAndAllEnemies_OnlySelectedEnemyCounts()
    {
        NoDecay();
        var a = MakeEnemy(100, 99, 1);         // выбранный, не действует
        var b = MakeEnemy(100, 1, 1);          // невыбранный, действует
        Spawn(a, b);
        var card = ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Poison, 4, EffectTargetTag.AllEnemies));
        card.data.instantActions.Add(Act(InstantActionKind.Damage, 1, EffectTargetTag.AllEnemies));
        card.Play(a);
        Assert.AreEqual(0, a.GetStacks(StatusEffectType.Poison));
        Assert.AreEqual(0, b.GetStacks(StatusEffectType.Poison), "выбран A, B действует, но не выбран: Парирования нет");
    }

    [Test]
    public void Y5_CardStunsSelectedEnemy_ParryCountedByOriginalTime()
    {
        NoDecay();
        var a = MakeEnemy(100, 1, 3);
        Spawn(a);
        var card = ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy));
        card.data.appliedEffects.Add(Eff(StatusEffectType.Stun, 3, EffectTargetTag.Enemy));
        card.Play(a);
        Assert.AreEqual(1, a.GetStacks(StatusEffectType.Weak), "условие посчитано до Оглушения");
        Assert.AreEqual(30, player.CurrentHP, "действие врага сдвинуто Оглушением и в 1 не сработало");
        Assert.AreEqual(4, a.NextTime);
    }

    [Test]
    public void Y6_NoParry_ForDeadEnemy_OrEnemyWhoseActionWasStunnedAway()
    {
        NoDecay();
        var dead = MakeEnemy(5, 1, 1);
        var alive = MakeEnemy(100, 1, 1);
        Spawn(dead, alive);
        dead.TakeDamage(10);
        var log = WatchParry();
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy)).Play(dead);
        Assert.AreEqual(0, log.Count, "мёртвый враг не действует");
        // Оглушение (карта) уводит действие alive с 2 на 5: следующая карта в 3 не парирует
        var stun = MakeCard(1, 0, Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy));
        stun.data.appliedEffects.Add(Eff(StatusEffectType.Stun, 3, EffectTargetTag.Enemy));
        stun.Play(alive);                                       // время 2 (после 1+1), действие alive было в 2, теперь в 5
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy)).Play(alive);   // эффект в 3
        Assert.AreEqual(0, alive.GetStacks(StatusEffectType.Weak));
        Assert.AreEqual(0, log.Count);
    }

    [Test]
    public void Y7_EnemyStepWithoutAttack_StillParried()
    {
        NoDecay();
        var enemy = MakeEnemyWithSteps(100, (Act(InstantActionKind.Block, 5, EffectTargetTag.Player), EnemyActionTarget.Self, 1));
        Spawn(enemy);
        var log = WatchParry();
        ParryCard(Act(InstantActionKind.Damage, 1, EffectTargetTag.Enemy), Eff(StatusEffectType.Weak, 1, EffectTargetTag.Enemy)).Play(enemy);
        Assert.AreEqual(1, log.Count);
        Assert.AreEqual(1, enemy.GetStacks(StatusEffectType.Weak));
    }

    [Test]
    public void Y8_RewindAndReplay_ParryAgain_PlayerNotDoubled_FirstPassNumbers()
    {
        NoDecay();
        var a = MakeEnemy(100, 1, 0);
        Spawn(a);
        var log = WatchParry();
        var card = ParryCard(Act(InstantActionKind.Damage, 4, EffectTargetTag.Enemy), null, Act(InstantActionKind.Damage, 2, EffectTargetTag.Enemy));
        card.data.parryActions.Add(Act(InstantActionKind.Block, 3, EffectTargetTag.Player));
        card.Play(a);                                        // эффект в 1 совпал с действием A
        Assert.AreEqual(94, a.CurrentHP);
        Assert.AreEqual(3, player.CurrentBlock);
        Assert.AreEqual(1, log.Count);
        Assert.IsFalse(log[0].Item3);
        Assert.AreSame(a, log[0].Item2);
        player.AddEffectStacks(StatusEffectType.Strength, 5);   // игрок не откатывается: повтор обязан взять числа первого прохода
        RewindCard(2, 1, 1).Play(null);                      // событие в 2, откат на 2 с: время 0, A снова должен действовать в 1
        Assert.AreEqual(100, a.CurrentHP, "урон карты и Парирования откатился");
        Advance(1);                                          // повтор карты в 1, действие A возвращено откатом
        Assert.AreEqual(2, log.Count, "Парирование сработало снова");
        Assert.IsTrue(log[1].Item3, "isReplay");
        Assert.AreEqual(94, a.CurrentHP, "числа первого прохода, а не усиленные Силой");
        Assert.AreEqual(3, player.CurrentBlock, "на игрока при повторе не действует");
    }

    [Test]
    public void Y9_TwoEnemiesActing_OneParry_FirstInList()
    {
        NoDecay();
        var a = MakeEnemy(100, 1, 0);
        var b = MakeEnemy(100, 1, 0);
        Spawn(a, b);
        var log = WatchParry();
        ParryCard(Act(InstantActionKind.Block, 5, EffectTargetTag.Player), null, Act(InstantActionKind.Block, 5, EffectTargetTag.Player)).Play(null);
        Assert.AreEqual(1, log.Count);
        Assert.AreSame(a, log[0].Item2);
        Assert.AreEqual(10, player.CurrentBlock, "эффекты Парирования применены один раз");
    }

    [Test]
    public void Y10_RealAssets_FieldsAndBehaviour()
    {
        NoDecay();
        CardData Load(string file) => Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/" + file));
        var guard = Load("ParryGuard_data.asset");
        var wave = Load("ParryWave_data.asset");
        var strike = Load("ParryStrike_data.asset");
        created.AddRange(new Object[] { guard, wave, strike });
        foreach (var d in new[] { guard, wave, strike })
        {
            Assert.AreEqual(1, d.timeCostSeconds);
            Assert.AreEqual(1, d.effectDelaySeconds);
        }
        Assert.AreEqual(InstantActionKind.Block, guard.instantActions.Single().kind);
        Assert.AreEqual(10, guard.instantActions.Single().amount);
        Assert.AreEqual(EffectTargetTag.Player, guard.instantActions.Single().targetTag);
        Assert.AreEqual((StatusEffectType.Weak, 3f, EffectTargetTag.Enemy), (guard.parryEffects.Single().statusType, guard.parryEffects.Single().stacks, guard.parryEffects.Single().targetTag));
        Assert.AreEqual((InstantActionKind.Damage, 1, EffectTargetTag.AllEnemies), (wave.instantActions.Single().kind, wave.instantActions.Single().amount, wave.instantActions.Single().targetTag));
        Assert.AreEqual((StatusEffectType.Vulnerable, 1f, EffectTargetTag.AllEnemies), (wave.parryEffects.Single().statusType, wave.parryEffects.Single().stacks, wave.parryEffects.Single().targetTag));
        Assert.AreEqual((InstantActionKind.Damage, 13, EffectTargetTag.Enemy), (strike.instantActions.Single().kind, strike.instantActions.Single().amount, strike.instantActions.Single().targetTag));
        Assert.AreEqual((StatusEffectType.Poison, 4f, EffectTargetTag.AllEnemies), (strike.parryEffects.Single().statusType, strike.parryEffects.Single().stacks, strike.parryEffects.Single().targetTag));

        var guardCard = Make<Card>(); guardCard.instance = new CardInstance(guard); guardCard.combatManager = cm;
        Assert.IsTrue(guardCard.RequiresTarget, "цель-враг только в Парировании тоже требует выбора цели");

        var a = MakeEnemy(100, 1, 1);
        Spawn(a);
        Card Play(CardData d, Combatant target) { var c = Make<Card>(); c.instance = new CardInstance(d); c.combatManager = cm; c.Play(target); return c; }
        Play(strike, a);                                      // эффект в 1 совпал с действием A
        Assert.AreEqual(87, a.CurrentHP);
        Assert.IsTrue(a.GetStacks(StatusEffectType.Poison) > 0, "Парирование ядовитого выпада");
        Play(guard, a);                                       // эффект в 2 совпал с действием A
        Assert.AreEqual(3, a.GetStacks(StatusEffectType.Weak));
        Assert.AreEqual(10, player.CurrentBlock);
        Play(wave, null);                                     // эффект в 3 совпал
        Assert.AreEqual(1, a.GetStacks(StatusEffectType.Vulnerable));
    }

    [Test]
    public void Z1_RewindWithInvulnerable_StacksAndTickReturn_DamageStillBlockedOnReplay()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        var invuln = MakeCard(1, 0, Act(InstantActionKind.Damage, 0, EffectTargetTag.Enemy));
        invuln.data.appliedEffects.Add(Eff(StatusEffectType.Invulnerable, 5, EffectTargetTag.Enemy));
        invuln.Play(enemy);                                   // Неуязвимость 5 в 0, время 1
        Dmg(10, 1, 0).Play(enemy);                            // удар в 1 не проходит, время 2
        Assert.AreEqual(50, enemy.CurrentHP);
        RewindCard(3, 1, 1).Play(null);                       // событие в 3, откат на 3 с: время 0; повтор Неуязвимости в 0
        Assert.AreEqual(5, enemy.GetStacks(StatusEffectType.Invulnerable), "стаки откатились и наложены один раз");
        Assert.IsTrue(HasTick(enemy, StatusEffectType.Invulnerable));
        Advance(1);                                           // повтор удара в 1 — Неуязвимость на месте
        Assert.AreEqual(50, enemy.CurrentHP, "при повторе урон снова не проходит");
        Assert.AreEqual(4, enemy.GetStacks(StatusEffectType.Invulnerable));
    }

    // ---------- Версия состояния боя (для UI-кэша текстов) ----------

    [Test]
    public void V1_StateVersion_GrowsOnEveryStateChange()
    {
        NoDecay();
        var enemy = MakeEnemy(50, 99, 1);
        Spawn(enemy);
        int v = cm.StateVersion;
        void Grew(string what) { Assert.Greater(cm.StateVersion, v, what); v = cm.StateVersion; }
        player.GainBlock(3); Grew("блок вне события");
        player.AddEffectStacks(StatusEffectType.Strength, 1); Grew("эффект вне события");
        enemy.SetCurrentHP(40); Grew("SetCurrentHP");
        cm.AdvanceTime(1); Grew("время");
        Dmg(5, 1, 0).Play(enemy); Grew("розыгрыш карты");
        RewindCard(1, 1, 0).Play(null); Grew("откат");
        cm.ResetForNewCombat(RunRandom.Create("test", "targets")); Grew("сброс боя");
    }

    // ---------- Исправления по полной проверке (группа R) ----------

    [Test]
    public void R1_StepDelayZero_ResolveUpToFinishes_EnemyActsEverySecond()
    {
        NoDecay();
        var enemy = MakeEnemy(30, 0, 1);                  // delaySeconds = 0 в данных
        Spawn(enemy);
        Advance(3);                                       // без Max(1, …) ResolveUpTo зациклился бы
        Assert.AreEqual(3, cm.CurrentTime);
        Assert.AreEqual(27, player.CurrentHP, "действия в 1, 2, 3");
    }

    [Test]
    public void R2_ClearingCallersList_DoesNotEmptyCombatManagerEnemies()
    {
        var list = new List<Enemy> { MakeEnemy(30, 99, 1) };
        cm.RegisterEnemies(list);
        list.Clear();
        Assert.AreEqual(1, cm.Enemies.Count);
    }

    [Test]
    public void R3_TwoStuns_DisplayShowsSum_ActionShiftedByBoth()
    {
        NoDecay();
        var enemy = MakeEnemy(100, 2, 1);                 // первое действие в 2
        Spawn(enemy);
        Card Stun(int seconds)
        {
            var card = MakeCard(1, 0, Act(InstantActionKind.Damage, 0, EffectTargetTag.Enemy));
            card.data.appliedEffects.Add(new AppliedEffectEntry { statusType = StatusEffectType.Stun, stacks = seconds, targetTag = EffectTargetTag.Enemy });
            return card;
        }
        int displayAt1 = -1;
        Stun(3).Play(enemy);                              // Оглушение 3 в 0: действие 2 → 5
        cm.RegisterScheduledEvent(new OneShotEvent(cm, 1, EventGroup.Environment, _ => displayAt1 = enemy.StunDisplay)); // читает значение в конце момента 1
        Stun(2).Play(enemy);                              // Оглушение 2 в 1: остаток 2 + 2
        Assert.AreEqual(4, displayAt1, "в момент 1 осталось 2 от первого + 2 нового");
        Assert.AreEqual(7, enemy.NextTime, "действие сдвинуто на 5 (2 → 7)");
    }

    [Test]
    public void R4_HoveringPlayer_DoesNotChangePreview_HoveringAliveEnemyDoes()
    {
        var enemy = MakeEnemy(30, 99, 1);
        Spawn(enemy);
        var tsm = Make<TargetSelectionManager>();
        tsm.SelectCard(Dmg(3, 1, 0));                     // нужна цель-враг: карта ждёт её
        Assert.IsNotNull(tsm.PendingCard);
        tsm.SetHoveredTarget(player);
        Assert.IsNull(tsm.HoveredTarget, "игрок не допустимая цель карты");
        tsm.SetHoveredTarget(enemy);
        Assert.AreSame(enemy, tsm.HoveredTarget);
    }


    // ---------- B2: случайные цели ----------

    static int[] PredictRandomIndices(int seed, int count, int hits)
    {
        var random = new System.Random(seed);
        return Enumerable.Range(0, hits).Select(_ => random.Next(count)).ToArray();
    }

    void ResetTargetRandom(int seed)
    {
        cm.ResetForNewCombat(new System.Random(seed));
        cm.SetPlayer(player);
    }

    static int SeedWithDifferentFirstTwoIndices()
    {
        for (int seed = 1; seed < 10000; seed++)
        {
            var indices = PredictRandomIndices(seed, 2, 2);
            if (indices[0] != indices[1])
                return seed;
        }

        Assert.Fail("Не удалось подобрать seed для двух разных целей");
        return -1;
    }

    Card RandomDamageCard(int amount, int hitCount = 1)
    {
        return MakeCard(1, 1, new InstantActionEntry
        {
            kind = InstantActionKind.Damage,
            amount = amount,
            hitCount = hitCount,
            targetTag = EffectTargetTag.RandomEnemy
        });
    }

    Card RandomParryCard()
    {
        var card = RandomDamageCard(1);
        card.data.parryActions.Add(
            Act(InstantActionKind.Block, 5, EffectTargetTag.Player));
        return card;
    }

    [Test]
    public void B2_1_RandomEnemy_SelectsLivingEnemy()
    {
        NoDecay();

        var dead = MakeEnemy(5, 99, 1);
        var alive = MakeEnemy(50, 99, 1);
        dead.SetCurrentHP(0);
        Spawn(dead, alive);

        RandomDamageCard(5).Play(null);

        Assert.AreEqual(0, dead.CurrentHP, "Мёртвый враг не должен получить урон");
        Assert.AreEqual(45, alive.CurrentHP, "Единственный живой враг должен получить урон");
    }

    [Test]
    public void B2_2_RandomEnemy_NoLivingTargets_DoesNothing()
    {
        NoDecay();

        // В бою пока нет врагов.
        var card = RandomDamageCard(5);

        Assert.DoesNotThrow(() => card.Play(null));
        Assert.AreEqual(1, cm.CurrentTime);
        Assert.AreEqual(0, cm.Enemies.Count);
    }

    [Test]
    public void B2_3_RandomEnemy_MultiHit_RollsTargetForEveryHit()
    {
        NoDecay();

        int seed = SeedWithDifferentFirstTwoIndices();
        ResetTargetRandom(seed);
        var a = MakeEnemy(100, 99, 1);
        var b = MakeEnemy(100, 99, 1);
        Spawn(a, b);

        var expected = PredictRandomIndices(seed, 2, 2);

        Assert.AreNotEqual(expected[0], expected[1],
            "Тестовый seed должен выбирать разные цели");

        RandomDamageCard(1, hitCount: 2).Play(null);

        Assert.AreEqual(99, a.CurrentHP,
            "Первый или второй удар должен попасть в A");
        Assert.AreEqual(99, b.CurrentHP,
            "Первый или второй удар должен попасть в B");
    }

    [Test]
    public void B2_4_RandomEnemy_AppliedEffect_SelectsLivingEnemy()
    {
        NoDecay();

        const int seed = 12345;
        ResetTargetRandom(seed);
        var a = MakeEnemy(100, 99, 1);
        var b = MakeEnemy(100, 99, 1);
        Spawn(a, b);

        int expectedIndex = PredictRandomIndices(seed, 2, 1)[0];

        var card = MakeCard(1, 1);
        card.data.appliedEffects.Add(
            Eff(StatusEffectType.Weak, 2, EffectTargetTag.RandomEnemy));

        card.Play(null);

        var selected = expectedIndex == 0 ? a : b;
        var other = expectedIndex == 0 ? b : a;

        Assert.AreEqual(2, selected.GetStacks(StatusEffectType.Weak),
            "Случайный эффект должен попасть в выбранного врага");
        Assert.AreEqual(0, other.GetStacks(StatusEffectType.Weak),
            "Другой враг не должен получить эффект");
    }

    [Test]
    public void B2_5_RandomEnemy_ParryTriggersWhenSelectedEnemyIsActing()
    {
        NoDecay();

        const int seed = 12345;
        ResetTargetRandom(seed);
        int selectedIndex = PredictRandomIndices(seed, 2, 1)[0];

        // Располагаем действующего врага именно на случайно выбранном индексе.
        var first = MakeEnemy(100, selectedIndex == 0 ? 1 : 99, 0);
        var second = MakeEnemy(100, selectedIndex == 1 ? 1 : 99, 0);
        Spawn(first, second);

        var log = WatchParry();
        RandomParryCard().Play(null);

        Assert.AreEqual(1, log.Count,
            "Парирование должно сработать один раз");
        Assert.AreSame(selectedIndex == 0 ? first : second, log[0].Item2,
            "Парируется именно выбранный случайный враг");
        Assert.AreEqual(5, player.CurrentBlock,
            "Действие Парирования должно примениться");
    }

    [Test]
    public void B2_6_RandomEnemy_ParryDoesNotTriggerWhenActingEnemyWasNotSelected()
    {
        NoDecay();

        const int seed = 12345;
        ResetTargetRandom(seed);
        int selectedIndex = PredictRandomIndices(seed, 2, 1)[0];
        int actingIndex = 1 - selectedIndex;

        var first = MakeEnemy(100, actingIndex == 0 ? 1 : 99, 0);
        var second = MakeEnemy(100, actingIndex == 1 ? 1 : 99, 0);
        Spawn(first, second);

        var log = WatchParry();
        RandomParryCard().Play(null);

        Assert.AreEqual(0, log.Count,
            "Действующий враг не был выбран случайной целью");
        Assert.AreEqual(0, player.CurrentBlock,
            "Действие Парирования не должно примениться");
    }

    [Test]
    public void B2_7_RandomEnemy_ReplayUsesSameTarget()
    {
        NoDecay();

        const int seed = 12345;
        ResetTargetRandom(seed);
        var a = MakeEnemy(100, 99, 1);
        var b = MakeEnemy(100, 99, 1);
        Spawn(a, b);

        var card = RandomDamageCard(5);
        card.Play(null);

        int firstPassA = a.CurrentHP;
        int firstPassB = b.CurrentHP;

        Assert.AreNotEqual(100, firstPassA + firstPassB - 100,
            "Карта должна нанести урон");

        Assert.AreEqual(1,
            (firstPassA < 100 ? 1 : 0) + (firstPassB < 100 ? 1 : 0),
            "При одном ударе должна пострадать ровно одна цель");

        // Откатываем первое срабатывание карты.
        RewindCard(2, 1, 1).Play(null);

        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(100, a.CurrentHP);
        Assert.AreEqual(100, b.CurrentHP);

        // Повторяем событие карты.
        Advance(1);

        Assert.AreEqual(firstPassA, a.CurrentHP,
            "При повторе цель A должна остаться той же");
        Assert.AreEqual(firstPassB, b.CurrentHP,
            "При повторе цель B должна остаться той же");

        var expectedRandom = new System.Random(seed);
        expectedRandom.Next(2);
        Assert.AreEqual(expectedRandom.Next(97), cm.NextRandomTargetIndex(97),
            "Откат не должен расходовать ещё одно число при повторе выбора цели");
    }

    [Test]
    public void B2_8_RandomEnemy_ReplayKeepsCachedNullTarget()
    {
        NoDecay();

        // Первое срабатывание происходит без живых врагов.
        var card = RandomDamageCard(5);
        card.Play(null);

        Assert.AreEqual(1, cm.CurrentTime);

        // Враг появляется уже после первого срабатывания.
        var lateEnemy = MakeEnemy(50, 99, 1);
        Spawn(lateEnemy);

        // Откат возвращает событие карты в очередь.
        RewindCard(2, 1, 1).Play(null);

        Assert.AreEqual(0, cm.CurrentTime);
        Assert.AreEqual(50, lateEnemy.CurrentHP);

        // Повтор не должен выбирать новую цель вместо сохранённого null.
        Advance(1);

        Assert.AreEqual(50, lateEnemy.CurrentHP,
            "Повтор должен сохранить отсутствие цели первого срабатывания");
    }

    [Test]
    public void B2_9_RandomEnemy_DirectApplyAllEffectsWithNullCache_IsSafe()
    {
        NoDecay();

        var data = ScriptableObject.CreateInstance<CardData>();
        created.Add(data);

        data.instantActions.Add(
            Act(InstantActionKind.Damage, 5, EffectTargetTag.RandomEnemy));

        data.parryActions.Add(
            Act(InstantActionKind.Block, 5, EffectTargetTag.Player));

        Assert.DoesNotThrow(() =>
            Card.ApplyAllEffects(data, cm, null));

        Assert.AreEqual(0, player.CurrentBlock,
            "Без действующих врагов Парирование не должно сработать");
    }

}
