using System;
using System.Collections.Generic;
using System.Linq;

public enum RelicId
{
    PolishedIngot, PaddedGlove, PaddedBracers, OldLantern, SpikedShield, HerbalBandages,
    DaggerKit, FabricDye, Whetstone, SewingKit, SilverRosary, CursedRosary, HistoryBook
}

public static class RunRewards
{
    private static readonly (int common, int uncommon, int rare, int upgraded)[] normal =
        { (60, 30, 10, 0), (50, 40, 10, 10), (40, 40, 20, 25) };
    private static readonly (int common, int uncommon, int rare, int upgraded)[] elite =
        { (50, 30, 15, 25), (40, 40, 10, 35), (20, 30, 30, 50) };
    private const int BossUpgradeChance = 50;
    internal static readonly CardRarity[] RewardRarities =
        { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare, CardRarity.Legendary };

    private static readonly RelicId[] bossRelics = { RelicId.SpikedShield, RelicId.DaggerKit, RelicId.HistoryBook };

    public static CardData[] RollBattleCards(IEnumerable<CardData> library, MapNode room, Random random,
        bool guaranteedUpgrade = false)
    {
        if (room.type == RoomType.Boss)
            return RollSet(library, random, () => (CardRarity.Legendary, random.Next(100) < BossUpgradeChance));
        var table = room.type == RoomType.Elite ? elite : normal;
        var odds = table[Math.Min(MapGenerator.CampfiresPassed(room.row), table.Length - 1)];
        return RollSet(library, random, () =>
        {
            int roll = random.Next(100);
            var rarity = roll < odds.common ? CardRarity.Common
                : roll < odds.common + odds.uncommon ? CardRarity.Uncommon
                : roll < odds.common + odds.uncommon + odds.rare ? CardRarity.Rare : CardRarity.Legendary;
            return (rarity, guaranteedUpgrade || random.Next(100) < odds.upgraded);
        });
    }

    public static CardData[] RollCards(IEnumerable<CardData> library, Random random, CardRarity rarity) =>
        RollSet(library, random, () => (rarity, false));

    private static CardData[] RollSet(IEnumerable<CardData> library, Random random, Func<(CardRarity rarity, bool upgraded)> roll)
    {
        var libraryCards = library.Where(card => card != null && card.cardType != CardType.Curse && card.cardType != CardType.Status)
            .Distinct().ToArray();
        var used = new HashSet<CardData>();
        var cards = new CardData[3];
        for (int i = 0; i < cards.Length; i++)
        {
            var (rarity, upgraded) = roll();
            var pool = libraryCards.Where(card => card.rarity == rarity && (!upgraded || card.HasValidUpgrade)).ToArray();
            if (pool.Length == 0) throw new InvalidOperationException($"Reward library has no card for {rarity}, upgraded: {upgraded}.");
            var unused = pool.Where(card => !used.Contains(card)).ToArray();
            if (unused.Length > 0) pool = unused;
            var template = pool[random.Next(pool.Length)];
            used.Add(template);
            cards[i] = upgraded ? template.upgradedVersion : template;
        }
        return cards;
    }

    public static RelicId? RollRelic(MapRunState run, Random random, bool boss = false)
    {
        var pool = UnownedRelics(run).ToArray();
        if (boss)
        {
            var strong = bossRelics.Where(pool.Contains).ToArray();
            if (strong.Length > 0) pool = strong;
        }
        return pool.Length == 0 ? null : pool[random.Next(pool.Length)];
    }

    public static RelicId[] RollBonusRelics(MapRunState run, Random random, int count, RelicId? reserved)
    {
        if (count <= 0) return Array.Empty<RelicId>();
        var pool = UnownedRelics(run).Where(relic => relic != reserved).ToList();
        var result = new RelicId[Math.Min(count, pool.Count)];
        for (int i = 0; i < result.Length; i++)
        {
            int index = random.Next(pool.Count);
            result[i] = pool[index];
            pool.RemoveAt(index);
        }
        return result;
    }

    private static IEnumerable<RelicId> UnownedRelics(MapRunState run) =>
        ((RelicId[])Enum.GetValues(typeof(RelicId))).Where(relic => !run.HasRelic(relic));
}
