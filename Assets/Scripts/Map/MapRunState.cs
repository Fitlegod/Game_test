using System;
using System.Collections.Generic;

public class MapRunState
{
    public const int PotionSlotCount = 2;
    private readonly PotionData[] potions = new PotionData[PotionSlotCount];

    public MapRunState(string seed)
    {
        Seed = seed ?? throw new ArgumentNullException(nameof(seed));
    }

    public string Seed { get; }
    public int? CurrentNodeId;
    public HashSet<int> Visited = new HashSet<int>();
    public bool IsFinished;
    public bool IsDefeated { get; private set; }
    public long Purpurus { get; private set; }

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
        Visited.Add(nodeId);
        return true;
    }
}
