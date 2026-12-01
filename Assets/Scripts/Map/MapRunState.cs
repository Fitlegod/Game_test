using System;
using System.Collections.Generic;
using UnityEngine;

public class MapRunState
{
    public const int PotionSlotCount = 2;
    private const int RoomRevealDistance = 3;
    private readonly PotionData[] potions = new PotionData[PotionSlotCount];
    private readonly List<CardInstance> characterDeck = new List<CardInstance>();
    private readonly HashSet<int> visited = new HashSet<int>();

    public MapRunState(string seed, int maxHP, IEnumerable<CardInstance> startingDeck = null, GameObject playerPrefab = null)
    {
        Seed = seed ?? throw new ArgumentNullException(nameof(seed));
        PlayerPrefab = playerPrefab;
        SetHealth(maxHP, maxHP);
        if (startingDeck != null)
            foreach (var card in startingDeck) characterDeck.Add(card.CreateCopy());
    }

    public string Seed { get; }
    public GameObject PlayerPrefab { get; }
    public IReadOnlyList<CardInstance> CharacterDeck => characterDeck;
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
