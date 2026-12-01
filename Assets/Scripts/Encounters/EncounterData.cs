using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewEncounter", menuName = "Encounters/Encounter Data")]
public class EncounterData : ScriptableObject
{
    public List<GameObject> enemyPrefabs = new List<GameObject>();
    [Min(0)] public int minPurpurus = 10;
    [Min(0)] public int maxPurpurus = 20;

    public int RollPurpurusReward()
    {
        int min = Mathf.Max(0, minPurpurus);
        int max = Mathf.Max(min, maxPurpurus);
        // Сдвиг включает верхнюю границу, не увеличивая max на единицу.
        return Random.Range(min - 1, max) + 1;
    }
}
