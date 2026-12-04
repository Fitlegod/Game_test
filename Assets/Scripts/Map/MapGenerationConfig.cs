using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class RoomQuota
{
    public RoomType roomType;
    public int count;
    public int minRow;
}

[Serializable]
public class EncounterChoice
{
    public List<EncounterData> variants = new List<EncounterData>();
}

[Serializable]
public class CampfireEncounterPools
{
    public List<EncounterChoice> ordinary = new List<EncounterChoice>();
    public List<EncounterChoice> approach = new List<EncounterChoice>();
}

[CreateAssetMenu(fileName = "MapGenerationConfig", menuName = "Map/Map Generation Config")]
public class MapGenerationConfig : ScriptableObject
{
    public const int FreeRoomCount = 84;

    public List<RoomQuota> quotas = new List<RoomQuota>();
    public float extraEdgeChance = 0.3f;
    public int minFiveRows = 4, maxFiveRows = 5;
    public List<EncounterData> normalEncounters = new List<EncounterData>();
    public List<CampfireEncounterPools> campfireEncounters = new List<CampfireEncounterPools>();
    public List<EncounterData> eliteEncounters = new List<EncounterData>();
    public List<EncounterData> bossEncounters = new List<EncounterData>();

    public int QuotaSum
    {
        get { int s = 0; foreach (var q in quotas) s += q.count; return s; }
    }

    // Общая проверка для OnValidate (лог) и MapGenerator (исключение).
    public string Validate()
    {
        if (minFiveRows < 0 || maxFiveRows > 7 || minFiveRows > maxFiveRows)
            return "MapGenerationConfig: требуется 0 <= minFiveRows <= maxFiveRows <= 7";
        if (!(extraEdgeChance >= 0 && extraEdgeChance <= 1))
            return "MapGenerationConfig: extraEdgeChance должен быть от 0 до 1";
        if (quotas == null || quotas.Exists(q => q == null || q.count < 0 || q.minRow < 1 || q.minRow > 20 ||
            !Enum.IsDefined(typeof(RoomType), q.roomType) ||
            q.roomType == RoomType.Start || q.roomType == RoomType.Boss ||
            q.roomType == RoomType.Campfire || q.roomType == RoomType.Chest))
            return "MapGenerationConfig: проверьте тип, количество и minRow в квотах свободных комнат";
        if (QuotaSum != FreeRoomCount)
            return "MapGenerationConfig: сумма квот = " + QuotaSum + ", должна быть " + FreeRoomCount;
        if (!HasEncounters(normalEncounters) || !HasEncounters(eliteEncounters) || !HasEncounters(bossEncounters))
            return "MapGenerationConfig: списки normalEncounters/eliteEncounters/bossEncounters должны содержать энкаунтеры без пустых ссылок";
        if (campfireEncounters?.Count > 0 && (campfireEncounters.Count != MapGenerator.CampfireCount ||
            campfireEncounters.Exists(pool => pool == null || !HasChoices(pool.ordinary) || !HasChoices(pool.approach))))
            return "MapGenerationConfig: для каждого костра нужны непустые пулы обычных боёв и боёв прямо перед костром";
        return null;
    }

    private static bool HasChoices(List<EncounterChoice> choices) =>
        choices != null && choices.Count > 0 && !choices.Exists(choice => choice == null || !HasEncounters(choice.variants));

    private static bool HasEncounters(List<EncounterData> encounters) =>
        encounters != null && encounters.Count > 0 && !encounters.Exists(encounter => encounter == null);

    void OnValidate()
    {
        string error = Validate();
        if (error != null) Debug.LogError(error, this);
    }
}
