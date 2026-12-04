using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

public class MapGeneratorTests
{
    const int SeedCount = 1000;
    static readonly int[] FixedRows = { 1, 5, 10, 12, 19, 20 };

    MapGenerationConfig config;
    EncounterData normalA, normalB, elite, boss;
    List<MapData> maps;

    static MapGenerationConfig MakeConfig(out EncounterData nA, out EncounterData nB, out EncounterData el, out EncounterData bo)
    {
        nA = ScriptableObject.CreateInstance<EncounterData>();
        nB = ScriptableObject.CreateInstance<EncounterData>();
        el = ScriptableObject.CreateInstance<EncounterData>();
        bo = ScriptableObject.CreateInstance<EncounterData>();
        var c = ScriptableObject.CreateInstance<MapGenerationConfig>();
        void Q(RoomType t, int n, int m) => c.quotas.Add(new RoomQuota { roomType = t, count = n, minRow = m });
        Q(RoomType.Enemy, 33, 2); Q(RoomType.Elite, 21, 5); Q(RoomType.Event, 16, 2);
        Q(RoomType.CardMerchant, 2, 2); Q(RoomType.EnchantMerchant, 2, 2); Q(RoomType.RiskyEvent, 10, 2);
        c.normalEncounters.Add(nA); c.normalEncounters.Add(nB);
        c.eliteEncounters.Add(el); c.bossEncounters.Add(bo);
        return c;
    }

    [OneTimeSetUp]
    public void Setup()
    {
        config = MakeConfig(out normalA, out normalB, out elite, out boss);
        maps = Enumerable.Range(0, SeedCount).Select(i => MapGenerator.Generate("seed" + i, config)).ToList();
    }

    static List<MapNode> Row(MapData m, int r) => m.nodes.Where(n => n.row == r).ToList();
    static List<MapNode> FreeNodes(MapData m) => m.nodes.Where(n => !FixedRows.Contains(n.row)).ToList();
    void ForAll(Action<MapData> check) { foreach (var m in maps) check(m); }

    [Test]
    public void CampfireEncounterPoolsUseTheRequestedCompositionsAndKeepTheRoomQuotas()
    {
        var liveConfig = UnityEditor.AssetDatabase.LoadAssetAtPath<MapGenerationConfig>("Assets/Data/Map/DefaultMapConfig.asset");
        var ordinary = new HashSet<string>[]
        {
            new() { "ChimeraDrill,ChimeraShield", "ChimeraDrill,ChimeraDrone", "MiniGolemBiped" },
            new() { "FieldSpawn", "ChimeraDrill,ChimeraShield,ChimeraDrone", "MiniGolemBiped,MiniGolemQuadruped" },
            new() { "Cavalry", "MiniGolemBiped,MiniGolemQuadruped,ChimeraShield", "FieldSpawn,FieldSpawn" }
        };
        var approach = new HashSet<string>[]
        {
            new() { "MiniGolemBiped,ChimeraShield", "MiniGolemBiped,ChimeraDrone" },
            new() { "FieldSpawn,ChimeraShield" },
            new() { "Cavalry,ChimeraDrone" }
        };
        var seenOrdinary = ordinary.Select(_ => new HashSet<string>()).ToArray();
        var seenApproach = approach.Select(_ => new HashSet<string>()).ToArray();
        for (int i = 0; i < 120; i++)
        {
            var map = MapGenerator.Generate("f2-" + i, liveConfig);
            foreach (int row in new[] { 4, 11, 18 })
                Assert.That(Row(map, row).All(x => x.type == RoomType.Enemy), Is.True, $"{map.seed}, row {row}");
            foreach (var quota in liveConfig.quotas)
                Assert.That(FreeNodes(map).Count(x => x.type == quota.roomType), Is.EqualTo(quota.count), map.seed);
            foreach (var node in map.nodes.Where(x => x.type is RoomType.Enemy or RoomType.Start))
            {
                int stage = MapGenerator.CampfiresPassed(node.row);
                string composition = string.Join(",", node.encounter.enemyPrefabs.Select(prefab => prefab.name));
                bool beforeCampfire = node.row is 4 or 11 or 18;
                Assert.That(beforeCampfire ? approach[stage] : ordinary[stage], Does.Contain(composition), $"{map.seed}, row {node.row}");
                (beforeCampfire ? seenApproach : seenOrdinary)[stage].Add(composition);
            }
        }
        for (int stage = 0; stage < 3; stage++)
        {
            CollectionAssert.AreEquivalent(ordinary[stage], seenOrdinary[stage]);
            CollectionAssert.AreEquivalent(approach[stage], seenApproach[stage]);
        }
    }

    [Test]
    public void CampfireEncounterPoolsPreserveLegacyMapsAndRegenerateNewMatchesFromSeed()
    {
        var liveConfig = UnityEditor.AssetDatabase.LoadAssetAtPath<MapGenerationConfig>("Assets/Data/Map/DefaultMapConfig.asset");
        var legacyConfig = UnityEngine.Object.Instantiate(liveConfig);
        try
        {
            legacyConfig.campfireEncounters.Clear();
            const string seed = "f2-continued-run";
            var legacyCheckpoint = JsonUtility.FromJson<RunCheckpoint>("{\"version\":3,\"seed\":\"f2-continued-run\"}");
            Assert.That(legacyCheckpoint.useCampfireEncounters, Is.False);
            Assert.That(Signature(MapGenerator.Generate(legacyCheckpoint.seed, liveConfig, legacyCheckpoint.useCampfireEncounters)),
                Is.EqualTo(Signature(MapGenerator.Generate(seed, legacyConfig))));
            Assert.That(Signature(MapGenerator.Generate(seed, liveConfig)),
                Is.EqualTo(Signature(MapGenerator.Generate(seed, liveConfig, true))));
        }
        finally { UnityEngine.Object.DestroyImmediate(legacyConfig); }
    }

    [Test]
    public void RowSizes()
    {
        ForAll(m =>
        {
            Assert.AreEqual(1, Row(m, 1).Count, m.seed);
            Assert.AreEqual(RoomType.Start, Row(m, 1)[0].type, m.seed);
            Assert.AreEqual(1, Row(m, 20).Count, m.seed);
            Assert.AreEqual(RoomType.Boss, Row(m, 20)[0].type, m.seed);
            for (int r = 2; r <= 19; r++)
                Assert.That(Row(m, r).Count, Is.InRange(5, 7), m.seed + " row " + r);
        });
    }

    [Test]
    public void FreeRowsHaveExactly84Nodes()
    {
        ForAll(m => Assert.AreEqual(84, FreeNodes(m).Count, m.seed));
    }

    [Test]
    public void NoForbiddenEmptyPairs()
    {
        ForAll(m =>
        {
            for (int r = 2; r <= 19; r++)
            {
                var cols = Row(m, r).Select(n => n.col).ToList();
                Assert.IsFalse(!cols.Contains(1) && !cols.Contains(2), m.seed + " row " + r + " {1,2} empty");
                Assert.IsFalse(!cols.Contains(6) && !cols.Contains(7), m.seed + " row " + r + " {6,7} empty");
            }
        });
    }

    [Test]
    public void StartAndBossConnections()
    {
        ForAll(m =>
        {
            int start = Row(m, 1)[0].id, bossId = Row(m, 20)[0].id;
            foreach (var n in Row(m, 2)) Assert.IsTrue(m.edges.Any(e => e.fromId == start && e.toId == n.id), m.seed);
            foreach (var n in Row(m, 19)) Assert.IsTrue(m.edges.Any(e => e.fromId == n.id && e.toId == bossId), m.seed);
        });
    }

    [Test]
    public void MiddleEdgesGoToNextRowWithinOneColumn()
    {
        ForAll(m =>
        {
            foreach (var e in m.edges)
            {
                var a = m.Node(e.fromId); var b = m.Node(e.toId);
                if (a.row < 2 || b.row > 19) continue;
                Assert.AreEqual(a.row + 1, b.row, m.seed);
                Assert.LessOrEqual(Math.Abs(a.col - b.col), 1, m.seed);
            }
        });
    }

    [Test]
    public void DegreesInRange()
    {
        ForAll(m =>
        {
            foreach (var n in m.nodes.Where(n => n.row >= 2 && n.row <= 19))
                Assert.That(m.edges.Count(e => e.fromId == n.id), Is.InRange(1, 3), m.seed + " out " + n.id);
            foreach (var n in m.nodes.Where(n => n.row >= 2))
                Assert.GreaterOrEqual(m.edges.Count(e => e.toId == n.id), 1, m.seed + " in " + n.id);
            Assert.AreEqual(m.edges.Count, m.edges.Select(e => (e.fromId, e.toId)).Distinct().Count(), m.seed + " duplicates");
        });
    }

    [Test]
    public void EveryNodeReachableFromStartAndReachesBoss()
    {
        ForAll(m =>
        {
            var fwd = Reach(m, Row(m, 1)[0].id, e => e.fromId, e => e.toId);
            var back = Reach(m, Row(m, 20)[0].id, e => e.toId, e => e.fromId);
            Assert.AreEqual(m.nodes.Count, fwd.Count, m.seed + " from start");
            Assert.AreEqual(m.nodes.Count, back.Count, m.seed + " to boss");
        });
    }

    static HashSet<int> Reach(MapData m, int from, Func<MapEdge, int> src, Func<MapEdge, int> dst)
    {
        var seen = new HashSet<int> { from };
        var q = new Queue<int>(); q.Enqueue(from);
        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            foreach (var e in m.edges)
                if (src(e) == cur && seen.Add(dst(e))) q.Enqueue(dst(e));
        }
        return seen;
    }

    [Test]
    public void CampfireAndChestRows()
    {
        ForAll(m =>
        {
            foreach (int r in new[] { 5, 12, 19 })
                Assert.IsTrue(Row(m, r).All(n => n.type == RoomType.Campfire), m.seed + " row " + r);
            Assert.IsTrue(Row(m, 10).All(n => n.type == RoomType.Chest), m.seed);
        });
    }

    [Test]
    public void FreeRoomTypeCountsMatchQuotas()
    {
        ForAll(m =>
        {
            var free = FreeNodes(m);
            foreach (var q in config.quotas)
                Assert.AreEqual(q.count, free.Count(n => n.type == q.roomType), m.seed + " " + q.roomType);
        });
    }

    [Test]
    public void NoTypeAboveItsMinRow()
    {
        ForAll(m =>
        {
            foreach (var q in config.quotas)
                Assert.IsFalse(m.nodes.Any(n => n.type == q.roomType && n.row < q.minRow), m.seed + " " + q.roomType);
            Assert.IsFalse(m.nodes.Any(n => n.type == RoomType.Elite && n.row <= 4), m.seed);
        });
    }

    [Test]
    public void EncountersMatchNodeType()
    {
        ForAll(m =>
        {
            foreach (var n in m.nodes)
            {
                switch (n.type)
                {
                    case RoomType.Start: case RoomType.Enemy:
                        Assert.That(n.encounter == normalA || n.encounter == normalB, m.seed + " " + n.type); break;
                    case RoomType.Elite: Assert.AreSame(elite, n.encounter, m.seed); break;
                    case RoomType.Boss: Assert.AreSame(boss, n.encounter, m.seed); break;
                    default: Assert.IsNull(n.encounter, m.seed + " " + n.type); break;
                }
            }
        });
    }

    static string Signature(MapData m) =>
        string.Join(";", m.nodes.Select(n => n.row + "," + n.col + "," + n.type + "," + n.encounter?.GetInstanceID())) + "|" +
        string.Join(";", m.edges.Select(e => e.fromId + ">" + e.toId));

    [Test]
    public void SameSeedIsDeterministicDifferentSeedsDiffer()
    {
        Assert.AreEqual(Signature(MapGenerator.Generate("abc", config)), Signature(MapGenerator.Generate("abc", config)));
        int same = 0;
        for (int i = 0; i + 1 < maps.Count; i++)
            if (Signature(maps[i]) == Signature(maps[i + 1])) same++;
        Assert.AreEqual(0, same, "одинаковых карт у соседних сидов");
    }

    [Test]
    public void RoomRewardStreamDependsOnSeedAndRoom()
    {
        var encounter = maps[0].nodes[0].encounter;
        int[] Rewards(string seed, int roomId)
        {
            var random = RunRandom.ForRoom(seed, roomId, "purpurus");
            return Enumerable.Range(0, 20).Select(_ => encounter.RollPurpurusReward(random)).ToArray();
        }

        var expected = Rewards("seed-a", 1);
        var otherStream = RunRandom.ForRoom("seed-a", 1, "potions");
        for (int i = 0; i < 30; i++) otherStream.Next();

        CollectionAssert.AreEqual(expected, Rewards("seed-a", 1));
        CollectionAssert.AreNotEqual(expected, Rewards("seed-b", 1));
        CollectionAssert.AreNotEqual(expected, Rewards("seed-a", 2));
        Assert.That(expected, Is.All.InRange(encounter.minPurpurus, encounter.maxPurpurus));
    }

    [Test]
    public void RejectsInvalidRowsQuotasAndMissingEncounters()
    {
        var c = MakeConfig(out _, out _, out _, out _);
        c.maxFiveRows = 8;
        StringAssert.Contains("maxFiveRows", c.Validate());
        c.maxFiveRows = 5;
        c.quotas[0].minRow = 0;
        StringAssert.Contains("minRow", c.Validate());
        c.quotas[0].minRow = 2;
        c.normalEncounters[0] = null;
        StringAssert.Contains("normalEncounters", c.Validate());
    }

    [Test]
    public void DefeatFinishesRunAndDisablesFollowingRooms()
    {
        var map = maps[0];
        var run = new MapRunState(map.seed, 50);
        Assert.IsTrue(run.TrySelect(map, map.nodes[0].id));
        int nextId = run.GetSelectableNodes(map)[0].id;
        run.MarkDefeated();
        Assert.IsTrue(run.IsFinished && run.IsDefeated);
        CollectionAssert.IsEmpty(run.GetSelectableNodes(map));
        Assert.IsFalse(run.TrySelect(map, nextId));
    }

    [Test]
    public void QuotaSumNot84Throws()
    {
        var c = MakeConfig(out _, out _, out _, out _);
        c.quotas[0].count = 34;
        var ex = Assert.Throws<InvalidOperationException>(() => MapGenerator.Generate("x", c));
        StringAssert.Contains("85", ex.Message);
    }

    [Test]
    public void InfeasibleMinRowThrowsWithDetails()
    {
        var c = MakeConfig(out _, out _, out _, out _);
        c.quotas.Clear();
        c.quotas.Add(new RoomQuota { roomType = RoomType.Elite, count = 80, minRow = 5 });
        c.quotas.Add(new RoomQuota { roomType = RoomType.Enemy, count = 4, minRow = 2 });
        var ex = Assert.Throws<InvalidOperationException>(() => MapGenerator.Generate("x", c));
        StringAssert.Contains("Elite", ex.Message);
        StringAssert.Contains("сид x", ex.Message);
    }

    [Test]
    public void NavigationStartsAtStartThenOnlySuccessors()
    {
        var m = maps[0];
        var run = new MapRunState(m.seed, 50);
        var first = run.GetSelectableNodes(m);
        Assert.AreEqual(1, first.Count);
        Assert.AreEqual(RoomType.Start, first[0].type);

        Assert.IsFalse(run.TrySelect(m, Row(m, 2)[0].id)); // не Start
        Assert.IsNull(run.CurrentNodeId);
        Assert.AreEqual(0, run.Visited.Count);

        Assert.IsTrue(run.TrySelect(m, first[0].id));
        var expected = m.edges.Where(e => e.fromId == first[0].id).Select(e => e.toId).OrderBy(x => x).ToList();
        CollectionAssert.AreEqual(expected, run.GetSelectableNodes(m).Select(n => n.id).OrderBy(x => x).ToList());

        var notSuccessor = Row(m, 4)[0].id;
        Assert.IsFalse(run.TrySelect(m, notSuccessor));
        Assert.AreEqual(first[0].id, run.CurrentNodeId);
        Assert.AreEqual(1, run.Visited.Count);
    }

    [Test]
    public void FogKeepsPreviouslyRevealedRoomsWithoutMakingThemSelectable()
    {
        var map = new MapData
        {
            nodes = new List<MapNode>
            {
                new MapNode { id = 0, type = RoomType.Start },
                new MapNode { id = 1 },
                new MapNode { id = 2 },
                new MapNode { id = 3 },
                new MapNode { id = 4 },
                new MapNode { id = 5 },
                new MapNode { id = 6 }
            },
            edges = new List<MapEdge>
            {
                new MapEdge { fromId = 0, toId = 1 },
                new MapEdge { fromId = 0, toId = 2 },
                new MapEdge { fromId = 1, toId = 3 },
                new MapEdge { fromId = 2, toId = 4 },
                new MapEdge { fromId = 3, toId = 5 },
                new MapEdge { fromId = 5, toId = 6 }
            }
        };
        var run = new MapRunState("fog", 50);
        CollectionAssert.AreEquivalent(new[] { 0, 1, 2, 3, 4, 5 }, run.GetRevealedNodeIds(map));

        Assert.IsTrue(run.TrySelect(map, 0));
        Assert.IsTrue(run.TrySelect(map, 1));
        CollectionAssert.AreEquivalent(new[] { 0, 1, 2, 3, 4, 5, 6 }, run.GetRevealedNodeIds(map));
        CollectionAssert.AreEqual(new[] { 3 }, run.GetSelectableNodes(map).Select(node => node.id));
    }

    [TestCase(RoomType.Enemy)]
    [TestCase(RoomType.Event)]
    [TestCase(RoomType.Chest)]
    [TestCase(RoomType.CardMerchant)]
    [TestCase(RoomType.EnchantMerchant)]
    [TestCase(RoomType.Campfire)]
    public void CheckpointRestoresAnyRoomAndPreviouslyRevealedBranches(RoomType type)
    {
        var character = UnityEditor.AssetDatabase.LoadAssetAtPath<RunCharacterData>("Assets/Data/Characters/Monk.asset");
        var run = new MapRunState("checkpoint", 75, character: character);
        var map = new MapData();
        map.nodes.Add(new MapNode { id = 0, type = RoomType.Start });
        map.nodes.Add(new MapNode { id = 1, type = type });
        map.nodes.Add(new MapNode { id = 2, type = RoomType.Event });
        map.edges.Add(new MapEdge { fromId = 0, toId = 1 });
        map.edges.Add(new MapEdge { fromId = 0, toId = 2 });
        Assert.IsTrue(run.TrySelect(map, 0));
        Assert.IsTrue(run.TrySelect(map, 1));
        run.GrantPurpurus(50);

        var method = typeof(MapRunState).GetMethod("RestoreCheckpoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var capture = typeof(MapRunState).GetMethod("CaptureCheckpoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var checkpoint = (RunCheckpoint)capture.Invoke(run, null);
        Assert.IsTrue(checkpoint.useCampfireEncounters);
        var restored = (MapRunState)method.Invoke(null, new object[] { checkpoint, map, character,
            System.Array.Empty<CardData>(), System.Array.Empty<PotionData>(), null });

        Assert.IsNotNull(restored);
        Assert.AreEqual(1, restored.CurrentNodeId);
        Assert.AreEqual(50, restored.Purpurus);
        Assert.IsFalse(restored.HasVisited(2));
        CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, restored.GetRevealedNodeIds(map));
        Assert.IsEmpty(restored.GetSelectableNodes(map));
        Assert.IsTrue(((RunCheckpoint)capture.Invoke(restored, null)).useCampfireEncounters);

        checkpoint.version = 3;
        checkpoint.useCampfireEncounters = false;
        var legacy = (MapRunState)method.Invoke(null, new object[] { checkpoint, map, character,
            Array.Empty<CardData>(), Array.Empty<PotionData>(), null });
        Assert.That(((RunCheckpoint)capture.Invoke(legacy, null)).useCampfireEncounters, Is.False);
    }

    [Test]
    public void PurpurusTracksBalanceAndLifetimeEarningsSeparately()
    {
        var run = new MapRunState("wallet", 50);
        run.GrantPurpurus(30);
        Assert.IsFalse(run.TrySpendPurpurus(31));
        Assert.IsFalse(run.TrySpendPurpurus(-1));
        Assert.AreEqual(30, run.Purpurus);
        Assert.IsTrue(run.TrySpendPurpurus(30));
        Assert.AreEqual(0, run.Purpurus);
        run.GrantPurpurus(9);
        Assert.AreEqual(9, run.Purpurus);
        Assert.AreEqual(39, run.TotalPurpurusEarned);
    }

    [Test]
    public void EventSelectionIsSeededAndRespectsCharacterAndRisk()
    {
        var choose = typeof(MapManager).GetMethod("ChooseEvent", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static);
        foreach (var type in new[] { RoomType.Event, RoomType.RiskyEvent })
        {
            var node = new MapNode { id = 21, type = type };
            foreach (var character in new[] { "monk", "warlock" })
            {
                var choices = Enumerable.Range(0, 100).Select(i =>
                {
                    object[] args = { "event" + i, node, character };
                    var result = choose.Invoke(null, args);
                    Assert.AreEqual(result, choose.Invoke(null, args));
                    return result.ToString();
                }).ToArray();
                CollectionAssert.Contains(choices, type == RoomType.Event
                    ? character == "monk" ? "Statue" : "Wealth"
                    : character == "monk" ? "MonkFog" : "WarlockFog");
                CollectionAssert.DoesNotContain(choices, type == RoomType.Event
                    ? character == "monk" ? "Wealth" : "Statue"
                    : character == "monk" ? "WarlockFog" : "MonkFog");
                CollectionAssert.DoesNotContain(choices, type == RoomType.Event ? "Guards" : "Cart");
            }
        }
    }

    [Test]
    public void SecretShopDiscountMultipliesTheVisibleDiscount()
    {
        var run = new MapRunState("market", 75);
        var standard = new RunShop(run, 8, true, Array.Empty<CardData>());
        var secret = new RunShop(run, 8, true, Array.Empty<CardData>(), halfPrice: true);
        for (int i = 0; i < standard.Offers.Count; i++)
        {
            var offer = standard.Offers[i];
            Assert.AreEqual(offer.Discount, secret.Offers[i].Discount);
            Assert.AreEqual(offer.OriginalPrice / 2, secret.Offers[i].OriginalPrice);
            Assert.AreEqual(offer.OriginalPrice * (100 - offer.Discount) / 200, secret.Offers[i].Price);
        }
    }

    [Test]
    public void RoomCheckpointKeepsTheNextStepAndOnlyTheRemainingRewards()
    {
        var saved = new RunCheckpoint
        {
            progress = new RunCheckpoint.RoomProgress
            {
                stage = RunCheckpoint.RoomStage.Reward,
                eventId = "MonkFog",
                outcome = "event.MonkFog.helpResult",
                reward = new RunCheckpoint.PendingReward
                {
                    cardOffers = new[] { new RunCheckpoint.CardOffer { cards = new[] { "card.jab.name" }, required = true } }
                }
            }
        };
        var restored = JsonUtility.FromJson<RunCheckpoint>(JsonUtility.ToJson(saved)).progress;
        Assert.AreEqual(RunCheckpoint.RoomStage.Reward, restored.stage);
        Assert.AreEqual("MonkFog", restored.eventId);
        Assert.AreEqual("event.MonkFog.helpResult", restored.outcome);
        Assert.AreEqual(-1, restored.reward.relic);
        Assert.IsTrue(restored.reward.cardOffers.Single().required);
        CollectionAssert.AreEqual(new[] { "card.jab.name" }, restored.reward.cardOffers.Single().cards);
    }

    [TestCase(4, RoomType.Enemy, 60, 30, 10, 0, 0)]
    [TestCase(5, RoomType.Enemy, 60, 30, 10, 0, 0)]
    [TestCase(6, RoomType.Enemy, 50, 40, 10, 0, 10)]
    [TestCase(11, RoomType.Enemy, 50, 40, 10, 0, 10)]
    [TestCase(13, RoomType.Enemy, 40, 40, 20, 0, 25)]
    [TestCase(4, RoomType.Elite, 50, 30, 15, 5, 25)]
    [TestCase(6, RoomType.Elite, 40, 40, 10, 10, 35)]
    [TestCase(18, RoomType.Elite, 20, 30, 30, 20, 50)]
    public void RewardRarityAndUpgradeUseSeparateRolls(int row, RoomType type,
        int common, int uncommon, int rare, int legendary, int upgradeChance)
    {
        var templates = new CardData[4];
        var upgrades = new CardData[4];
        try
        {
            for (int i = 0; i < templates.Length; i++)
            {
                templates[i] = ScriptableObject.CreateInstance<CardData>();
                upgrades[i] = ScriptableObject.CreateInstance<CardData>();
                templates[i].rarity = upgrades[i].rarity = (CardRarity)i;
                templates[i].upgradedVersion = upgrades[i];
            }
            var counts = new int[4];
            int upgraded = 0;
            var node = new MapNode { row = row, type = type };
            for (int i = 0; i < 100; i++)
            {
                var random = new QualityRolls(i, (i + 53) % 100);
                var set = RunRewards.RollBattleCards(templates, node, random);
                Assert.AreEqual(3, set.Length);
                foreach (var card in set)
                {
                    counts[(int)card.rarity]++;
                    if (upgrades.Contains(card)) upgraded++;
                }
            }
            CollectionAssert.AreEqual(new[] { common * 3, uncommon * 3, rare * 3, legendary * 3 }, counts);
            Assert.AreEqual(upgradeChance * 3, upgraded);
        }
        finally
        {
            foreach (var card in templates) UnityEngine.Object.DestroyImmediate(card);
            foreach (var card in upgrades) UnityEngine.Object.DestroyImmediate(card);
        }
    }

    [TestCase(49, true)]
    [TestCase(50, false)]
    public void BossRewardsHaveThreeDistinctLegendaryTemplatesAndIndependentUpgrades(int roll, bool upgraded)
    {
        var library = UnityEditor.AssetDatabase.LoadAssetAtPath<CardLibrary>("Assets/Data/Cards/RunRewardLibrary.asset");
        var cards = RunRewards.RollBattleCards(library.Cards, new MapNode { row = 20, type = RoomType.Boss }, new QualityRolls(roll, roll));
        Assert.AreEqual(3, cards.Length);
        CollectionAssert.AllItemsAreUnique(cards);
        Assert.IsTrue(cards.All(card => card.rarity == CardRarity.Legendary));
        Assert.IsTrue(cards.All(card => library.Cards.Any(template => (upgraded ? template.upgradedVersion : template) == card)));
    }

    [Test]
    public void RunSaveStoreReplacesCheckpointAndKeepsUnlockAfterDeletingRun()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "out-of-time-run-" + System.Guid.NewGuid().ToString("N"));
        var store = new RunSaveStore(folder);
        try
        {
            Assert.IsNull(store.ReadRun());
            Assert.IsFalse(store.IsWarlockUnlocked);
            Assert.IsTrue(store.UnlockWarlock());
            var snapshot = new RunCheckpoint
            {
                version = RunCheckpoint.CurrentVersion,
                seed = "путь",
                runId = "test-run",
                character = "monk",
                room = 0,
                visited = new[] { 0 },
                hp = 75,
                maxHP = 75,
                purpurus = 50,
                earned = 50,
                damageDealt = 135,
                ordinaryKills = 2,
                eliteKills = 1,
                potions = new string[MapRunState.PotionSlotCount],
                relics = System.Array.Empty<RelicId>(),
                deck = new[] { new RunCheckpoint.CardCopy { id = "card.jab.name" } }
            };
            Assert.IsTrue(store.WriteRun(snapshot));
            Assert.AreEqual(75, new RunSaveStore(folder).ReadRun().hp);
            store.WritePlayTime(snapshot.runId, 73.5);
            var reopened = new RunSaveStore(folder);
            Assert.AreEqual(73.5, reopened.ReadPlayTime(snapshot.runId));
            Assert.AreEqual(0, reopened.ReadPlayTime("a-different-run"));
            Assert.AreEqual(0, reopened.ReadRun().playSeconds);
            Assert.AreEqual(135, reopened.ReadRun().damageDealt);
            Assert.AreEqual(2, reopened.ReadRun().ordinaryKills);
            Assert.AreEqual(1, reopened.ReadRun().eliteKills);
            snapshot.hp = 60;
            Assert.IsTrue(store.WriteRun(snapshot));
            Assert.AreEqual(60, new RunSaveStore(folder).ReadRun().hp);
            snapshot.version++;
            Assert.IsTrue(store.WriteRun(snapshot));
            Assert.IsNull(store.ReadRun());
            Assert.IsTrue(store.DeleteRun());
            Assert.IsFalse(store.HasRunFile);
            Assert.IsTrue(new RunSaveStore(folder).IsWarlockUnlocked);
        }
        finally
        {
            foreach (string file in new[] { "run.json", "run.json.tmp", "profile.json", "profile.json.tmp",
                "run-clock.json", "run-clock.json.tmp" })
                System.IO.File.Delete(System.IO.Path.Combine(folder, file));
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder);
        }
    }

    [Test]
    public void CardShopUsesSeededPricesAndTracksIndependentServices()
    {
        var library = UnityEditor.AssetDatabase.LoadAssetAtPath<CardLibrary>("Assets/Data/Characters/MonkRewards.asset");
        var initial = library.Cards.Where(card => card.upgradedVersion != null).Take(3).Select(card => new CardInstance(card));
        var run = new MapRunState("shop", 75, initial);
        var shop = new RunShop(run, 8, false, library.Cards);
        var repeat = new RunShop(run, 8, false, library.Cards);
        Assert.AreEqual(7, shop.Offers.Count);
        for (int i = 0; i < 5; i++)
        {
            var offer = shop.Offers[i];
            Assert.AreSame(repeat.Offers[i].Card, offer.Card);
            Assert.AreEqual(repeat.Offers[i].Price, offer.Price);
            if (i < 4) Assert.AreEqual((CardRarity)i, offer.Card.rarity);
        }
        var discounted = shop.Offers[4];
        Assert.AreEqual(30, discounted.Discount);
        Assert.AreEqual(discounted.OriginalPrice * 70 / 100, discounted.Price);
        Assert.IsFalse(shop.TryBuy(shop.Offers[0]));
        run.GrantPurpurus(500);
        var first = run.CharacterDeck[0];
        var second = run.CharacterDeck[1];
        Assert.IsFalse(shop.TryBuy(shop.Offers[5], first.CreateCopy()));
        Assert.AreEqual(500, run.Purpurus);
        Assert.IsTrue(shop.TryBuy(shop.Offers[5], first));
        Assert.IsFalse(shop.TryBuy(shop.Offers[5], second));
        var nextShop = new RunShop(run, 9, false, library.Cards);
        Assert.AreEqual(150, nextShop.Offers[5].Price);
        Assert.AreEqual(100, nextShop.Offers[6].Price);
        Assert.IsTrue(shop.TryBuy(shop.Offers[6], second));
        Assert.AreEqual(300, run.Purpurus);
        Assert.AreEqual(150, new RunShop(run, 10, false, library.Cards).Offers[6].Price);
    }

    [Test]
    public void EnchantShopHasOneDiscountAndExcludesOwnedRelics()
    {
        var run = new MapRunState("shop", 75);
        run.AcquireRelic(RelicId.PaddedGlove, new System.Random(0));
        var shop = new RunShop(run, 8, true, System.Array.Empty<CardData>());
        var enchantments = shop.Offers.Where(offer => offer.Kind == RunShop.Goods.Enchantment).ToArray();
        var relics = shop.Offers.Where(offer => offer.Kind == RunShop.Goods.Relic).ToArray();
        Assert.AreEqual(4, enchantments.Select(offer => offer.Enchantment).Distinct().Count());
        Assert.AreEqual(1, enchantments.Count(offer => offer.Discount == 50));
        foreach (var offer in enchantments) Assert.That(offer.OriginalPrice, Is.InRange(150, 200));
        Assert.AreEqual(3, relics.Select(offer => offer.Relic).Distinct().Count());
        foreach (var offer in relics)
        {
            Assert.That(offer.Price, Is.InRange(190, 250));
            Assert.AreNotEqual(RelicId.PaddedGlove, offer.Relic);
        }
        run.GrantPurpurus(1000);
        Assert.IsTrue(shop.TryBuy(relics[0]));
        Assert.IsTrue(run.HasRelic(relics[0].Relic));
        Assert.IsFalse(shop.TryBuy(relics[0]));
    }

    private sealed class QualityRolls : System.Random
    {
        private readonly int rarity;
        private readonly int upgrade;
        private bool nextIsRarity = true;

        public QualityRolls(int rarity, int upgrade)
        {
            this.rarity = rarity;
            this.upgrade = upgrade;
        }

        public override int Next(int maxValue)
        {
            if (maxValue != 100) return 0;
            int value = nextIsRarity ? rarity : upgrade;
            nextIsRarity = !nextIsRarity;
            return value;
        }
    }
}
