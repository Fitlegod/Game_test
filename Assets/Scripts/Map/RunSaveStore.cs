using System;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class RunCheckpoint
{
    public enum RoomStage { Entry, Event, EventBattle, Reward, Shop, Map, Victory, Defeat }
    public enum EventStep { Intro, TalkAgain, TalkLast, Elements, Remove, Upgrade, Outcome, CartBeforeBattle }
    public enum BattleReward { Standard, Cart, Guards }

    [Serializable]
    public sealed class RoomProgress
    {
        public RoomStage stage;
        public string eventId;
        public EventStep step;
        public string outcome;
        public string outcomeNote;
        public int upgradesLeft;
        public RoomType roomType;
        public BattleReward specialBattle;
        public PendingReward reward;
        public RunShop.SavedOffer[] shop;
    }

    [Serializable]
    public sealed class PendingReward
    {
        public int amount = -1;
        public string title;
        public int relic = -1;
        public bool requiredRelic;
        public int[] extraRelics = Array.Empty<int>();
        public string[] potions = Array.Empty<string>();
        public CardOffer[] cardOffers = Array.Empty<CardOffer>();
    }

    [Serializable]
    public sealed class CardOffer
    {
        public string[] cards;
        public bool required;
        public bool curseOnSkip;
    }

    [Serializable]
    public sealed class CardCopy
    {
        public string id;
        public CardPropertyFlags properties;
        public bool blockEquality;
        public CardEnchantment enchantment;
        public bool starting;
        public int plays;
    }

    public const int CurrentVersion = 4;
    public int version;
    public bool useCampfireEncounters;
    public string seed;
    public string runId;
    public string character;
    public int room;
    public int[] visited;
    public string[] knownEnemies;
    public int hp;
    public int maxHP;
    public long purpurus;
    public long earned;
    public int completedCombats;
    public int cardRemovals;
    public int cardUpgrades;
    public long combatSeconds;
    public double playSeconds;
    public long damageDealt;
    public int ordinaryKills;
    public int eliteKills;
    public RelicId[] relics;
    public string[] potions;
    public CardCopy[] deck;
    public RoomProgress progress;

    public bool IsValid => version >= 1 && version <= CurrentVersion && !string.IsNullOrEmpty(seed) &&
        !string.IsNullOrEmpty(character) && room >= 0 && visited != null &&
        maxHP > 0 && hp >= 0 && (hp > 0 || progress?.stage == RoomStage.Defeat) &&
        hp <= maxHP && purpurus >= 0 && earned >= purpurus &&
        completedCombats >= 0 && cardRemovals >= 0 && cardUpgrades >= 0 && combatSeconds >= 0 && playSeconds >= 0 &&
        damageDealt >= 0 && ordinaryKills >= 0 && eliteKills >= 0 &&
        relics != null && potions?.Length == MapRunState.PotionSlotCount && deck != null;
}

public sealed class RunSaveStore
{
    [Serializable]
    private sealed class Profile
    {
        public bool warlockUnlocked;
    }

    [Serializable]
    private sealed class RunClock
    {
        public string id;
        public double seconds;
    }

    private readonly string runPath;
    private readonly string profilePath;
    private readonly string clockPath;

    public RunSaveStore(string directory)
    {
        runPath = Path.Combine(directory, "run.json");
        profilePath = Path.Combine(directory, "profile.json");
        clockPath = Path.Combine(directory, "run-clock.json");
    }

    public bool HasRunFile => File.Exists(runPath);
    public bool IsWarlockUnlocked => Read<Profile>(profilePath)?.warlockUnlocked == true;

    public RunCheckpoint ReadRun()
    {
        var checkpoint = Read<RunCheckpoint>(runPath);
        if (checkpoint?.IsValid != true) return null;
        if (string.IsNullOrEmpty(checkpoint.runId))
            checkpoint.runId = "legacy-" + File.GetLastWriteTimeUtc(runPath).Ticks + "-" + checkpoint.seed;
        return checkpoint;
    }

    public bool WriteRun(RunCheckpoint checkpoint) => Write(runPath, checkpoint);

    public double ReadPlayTime(string id)
    {
        var clock = Read<RunClock>(clockPath);
        return clock != null && clock.id == id ? clock.seconds : 0;
    }

    public void WritePlayTime(string id, double seconds) =>
        Write(clockPath, new RunClock { id = id, seconds = seconds });

    public bool UnlockWarlock() =>
        IsWarlockUnlocked || Write(profilePath, new Profile { warlockUnlocked = true });

    public bool DeleteRun()
    {
        try
        {
            File.Delete(runPath);
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            Debug.LogWarning(error.Message);
            return false;
        }
    }

    private static T Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonUtility.FromJson<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
        {
            Debug.LogWarning(error.Message);
            return null;
        }
    }

    private static bool Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(value));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            Debug.LogWarning(error.Message);
            return false;
        }
    }
}
