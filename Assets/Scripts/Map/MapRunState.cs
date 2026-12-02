using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class MapRunState
{
    public const int PotionSlotCount = 2;
    private const int RoomRevealDistance = 3;
    private readonly PotionData[] potions = new PotionData[PotionSlotCount];
    private readonly List<CardInstance> characterDeck = new List<CardInstance>();
    private readonly HashSet<int> visited = new HashSet<int>();
    private readonly List<RelicId> relics = new List<RelicId>();

    public MapRunState(string seed, int maxHP, IEnumerable<CardInstance> startingDeck = null,
        GameObject playerPrefab = null, RunCharacterData character = null)
    {
        Seed = seed ?? throw new ArgumentNullException(nameof(seed));
        PlayerPrefab = playerPrefab;
        Character = character;
        SetHealth(maxHP, maxHP);
        if (startingDeck != null)
            foreach (var card in startingDeck) characterDeck.Add(card.CreateCopy());
    }

    public string Seed { get; }
    public GameObject PlayerPrefab { get; }
    public RunCharacterData Character { get; }
    public IReadOnlyList<CardInstance> CharacterDeck => characterDeck;
    public IReadOnlyList<RelicId> Relics => relics;
    public int? CurrentNodeId { get; private set; }
    public IReadOnlyCollection<int> Visited => visited;
    public bool IsFinished { get; private set; }
    public bool IsDefeated { get; private set; }
    public int CurrentHP { get; private set; }
    public int MaxHP { get; private set; }
    public long Purpurus { get; private set; }
    public long TotalPurpurusEarned { get; private set; }
    public int CompletedCombats { get; private set; }
    public long CombatSeconds { get; private set; }
    public double PlaySeconds { get; private set; }

    public void SetHealth(int currentHP, int maxHP)
    {
        if (maxHP <= 0) throw new ArgumentOutOfRangeException(nameof(maxHP));
        MaxHP = maxHP;
        CurrentHP = Mathf.Clamp(currentHP, 0, maxHP);
    }

    public void Heal(int amount)
    {
        if (amount <= 0 || CurrentHP == 0) return;
        if (HasRelic(RelicId.HerbalBandages)) amount++;
        SetHealth(CurrentHP + amount, MaxHP);
    }

    public void AddCard(CardData data, Player player = null)
    {
        characterDeck.Add(new CardInstance(data));
        if (data.cardType != CardType.Curse) return;

        if (player != null)
        {
            if (HasRelic(RelicId.CursedRosary))
            {
                player.maxHP += 5;
                player.combatManager.Touch();
            }
            if (HasRelic(RelicId.SilverRosary)) player.Heal(10);
            return;
        }

        if (HasRelic(RelicId.CursedRosary)) SetHealth(CurrentHP, MaxHP + 5);
        if (HasRelic(RelicId.SilverRosary)) Heal(10);
    }

    public bool HasRelic(RelicId relic) => relics.Contains(relic);

    public bool AcquireRelic(RelicId relic, System.Random random)
    {
        if (HasRelic(relic)) return false;
        relics.Add(relic);
        switch (relic)
        {
            case RelicId.PolishedIngot:
                GrantPurpurus(300);
                break;
            case RelicId.FabricDye:
                UpgradeRandomCards(random, CardType.Skill, CardType.Power);
                break;
            case RelicId.Whetstone:
                UpgradeRandomCards(random, CardType.Attack);
                break;
            case RelicId.SewingKit:
                var candidates = characterDeck.Where(card => !card.HasBlockEquality && card.data.GivesBlock).ToList();
                if (candidates.Count > 0) candidates[random.Next(candidates.Count)].AddBlockEquality();
                break;
        }
        return true;
    }

    private void UpgradeRandomCards(System.Random random, params CardType[] types)
    {
        var candidates = characterDeck.Where(card => card.CanUpgrade && types.Contains(card.data.cardType)).ToList();
        for (int i = 0; i < 2 && candidates.Count > 0; i++)
        {
            int index = random.Next(candidates.Count);
            candidates[index].TryUpgrade();
            candidates.RemoveAt(index);
        }
    }

    public void RecordCombatEnd(int currentHP, int maxHP, int seconds)
    {
        SetHealth(currentHP, maxHP);
        CompletedCombats++;
        CombatSeconds += seconds;
    }

    internal void TrackPlayTime(double seconds) => PlaySeconds += seconds;

    public bool HasVisited(int id) => visited.Contains(id);

    public void MarkWon() => IsFinished = true;

    public void MarkDefeated()
    {
        IsFinished = true;
        IsDefeated = true;
    }

    public bool HasFreePotionSlot => Array.IndexOf(potions, null) >= 0;

    public PotionData GetPotion(int slot) => slot >= 0 && slot < potions.Length ? potions[slot] : null;

    public bool TryStorePotion(PotionData potion)
    {
        int slot = Array.IndexOf(potions, null);
        if (potion == null || slot < 0) return false;
        potions[slot] = potion;
        return true;
    }

    public bool TryRemovePotion(int slot, PotionData expected)
    {
        if (expected == null || GetPotion(slot) != expected) return false;
        potions[slot] = null;
        return true;
    }

    public void GrantPurpurus(int amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        Purpurus += amount;
        TotalPurpurusEarned += amount;
    }

    public bool TrySpendPurpurus(long amount)
    {
        if (amount < 0 || amount > Purpurus) return false;
        Purpurus -= amount;
        return true;
    }

    internal RunCheckpoint CaptureCheckpoint() => new RunCheckpoint
    {
        version = RunCheckpoint.CurrentVersion,
        seed = Seed,
        character = Character.id,
        room = CurrentNodeId.Value,
        visited = visited.OrderBy(id => id).ToArray(),
        hp = CurrentHP,
        maxHP = MaxHP,
        purpurus = Purpurus,
        earned = TotalPurpurusEarned,
        completedCombats = CompletedCombats,
        combatSeconds = CombatSeconds,
        playSeconds = PlaySeconds,
        relics = relics.ToArray(),
        potions = potions.Select(potion => potion != null ? potion.nameKey : null).ToArray(),
        deck = characterDeck.Select(card => new RunCheckpoint.CardCopy
        {
            id = card.data.nameKey,
            properties = card.instanceProperties,
            blockEquality = card.HasBlockEquality
        }).ToArray()
    };

    internal static MapRunState RestoreCheckpoint(RunCheckpoint checkpoint, MapData map, RunCharacterData character,
        IEnumerable<CardData> curses, IEnumerable<PotionData> potionCatalog)
    {
        if (checkpoint.room >= map.nodes.Count || !map.Node(checkpoint.room).IsCombat ||
            !checkpoint.visited.Contains(checkpoint.room) ||
            checkpoint.visited.Any(id => id < 0 || id >= map.nodes.Count) ||
            checkpoint.relics.Any(relic => !Enum.IsDefined(typeof(RelicId), relic))) return null;

        var cards = new Dictionary<string, CardData>(StringComparer.Ordinal);
        foreach (var card in character.startingDeck.Concat(character.rewardLibrary.Cards).Concat(curses))
        {
            if (card == null) continue;
            cards[card.nameKey] = card;
            if (card.upgradedVersion != null) cards[card.upgradedVersion.nameKey] = card.upgradedVersion;
        }

        var run = new MapRunState(checkpoint.seed, checkpoint.maxHP, playerPrefab: character.playerPrefab, character: character);
        foreach (var entry in checkpoint.deck)
        {
            if (entry == null || entry.id == null || !cards.TryGetValue(entry.id, out var card)) return null;
            var copy = new CardInstance(card) { instanceProperties = entry.properties };
            if (entry.blockEquality) copy.AddBlockEquality();
            run.characterDeck.Add(copy);
        }
        for (int i = 0; i < checkpoint.potions.Length; i++)
        {
            string id = checkpoint.potions[i];
            if (string.IsNullOrEmpty(id)) continue;
            var potion = potionCatalog.FirstOrDefault(candidate => candidate != null && candidate.nameKey == id);
            if (potion == null) return null;
            run.potions[i] = potion;
        }
        run.relics.AddRange(checkpoint.relics.Distinct());
        run.visited.UnionWith(checkpoint.visited);
        run.CurrentNodeId = checkpoint.room;
        run.SetHealth(checkpoint.hp, checkpoint.maxHP);
        run.Purpurus = checkpoint.purpurus;
        run.TotalPurpurusEarned = checkpoint.earned;
        run.CompletedCombats = checkpoint.completedCombats;
        run.CombatSeconds = checkpoint.combatSeconds;
        run.PlaySeconds = checkpoint.playSeconds;
        return run;
    }

    public HashSet<int> GetRevealedNodeIds(MapData map)
    {
        var revealed = new HashSet<int>(visited);
        var start = CurrentNodeId ?? map.nodes.Find(node => node.type == RoomType.Start).id;
        var frontier = new Queue<(int id, int distance)>();
        revealed.Add(start);
        frontier.Enqueue((start, 0));
        while (frontier.Count > 0)
        {
            var (id, distance) = frontier.Dequeue();
            if (distance == RoomRevealDistance) continue;

            foreach (var edge in map.edges)
                if (edge.fromId == id && revealed.Add(edge.toId))
                    frontier.Enqueue((edge.toId, distance + 1));
        }
        return revealed;
    }

    public List<MapNode> GetSelectableNodes(MapData map)
    {
        var result = new List<MapNode>();
        if (IsFinished) return result;
        if (CurrentNodeId == null)
        {
            result.Add(map.nodes.Find(n => n.type == RoomType.Start));
            return result;
        }
        foreach (var e in map.edges)
            if (e.fromId == CurrentNodeId.Value) result.Add(map.Node(e.toId));
        return result;
    }

    public bool TrySelect(MapData map, int nodeId)
    {
        if (!GetSelectableNodes(map).Exists(n => n.id == nodeId)) return false;
        CurrentNodeId = nodeId;
        visited.Add(nodeId);
        return true;
    }
}
