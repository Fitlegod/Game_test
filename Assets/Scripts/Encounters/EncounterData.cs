using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewEncounter", menuName = "Encounters/Encounter Data")]
public class EncounterData : ScriptableObject
{
    [System.Serializable]
    public struct StartingBlockOverride
    {
        [Min(0)] public int enemyIndex;
        [Min(0)] public int amount;
    }

    public List<GameObject> enemyPrefabs = new List<GameObject>();
    public List<StartingBlockOverride> startingBlockOverrides = new List<StartingBlockOverride>();
    [Min(0)] public int minPurpurus = 10;
    [Min(0)] public int maxPurpurus = 20;

    internal int? GetStartingBlockOverride(int enemyIndex)
    {
        foreach (var entry in startingBlockOverrides)
            if (entry.enemyIndex == enemyIndex) return entry.amount;
        return null;
    }

    public int RollPurpurusReward(System.Random random)
    {
        int min = Mathf.Max(0, minPurpurus);
        int max = Mathf.Max(min, maxPurpurus);
        // Сдвиг включает верхнюю границу, не увеличивая max на единицу.
        return random.Next(min - 1, max) + 1;
    }
}
