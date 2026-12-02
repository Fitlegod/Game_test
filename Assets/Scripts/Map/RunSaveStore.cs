using System;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class RunCheckpoint
{
    [Serializable]
    public sealed class CardCopy
    {
        public string id;
        public CardPropertyFlags properties;
        public bool blockEquality;
    }

    public const int CurrentVersion = 1;
    public int version;
    public string seed;
    public string character;
    public int room;
    public int[] visited;
    public int hp;
    public int maxHP;
    public long purpurus;
    public long earned;
    public int completedCombats;
    public long combatSeconds;
    public double playSeconds;
    public RelicId[] relics;
    public string[] potions;
    public CardCopy[] deck;

    public bool IsValid => version == CurrentVersion && !string.IsNullOrEmpty(seed) &&
        !string.IsNullOrEmpty(character) && room >= 0 && visited != null &&
        hp > 0 && hp <= maxHP && purpurus >= 0 && earned >= purpurus &&
        completedCombats >= 0 && combatSeconds >= 0 && playSeconds >= 0 &&
        relics != null && potions?.Length == MapRunState.PotionSlotCount && deck != null;
}

public sealed class RunSaveStore
{
    [Serializable]
    private sealed class Profile
    {
        public bool warlockUnlocked;
    }

    private readonly string runPath;
    private readonly string profilePath;

    public RunSaveStore(string directory)
    {
        runPath = Path.Combine(directory, "run.json");
        profilePath = Path.Combine(directory, "profile.json");
    }

    public bool HasRunFile => File.Exists(runPath);
    public bool IsWarlockUnlocked => Read<Profile>(profilePath)?.warlockUnlocked == true;

    public RunCheckpoint ReadRun()
    {
        var checkpoint = Read<RunCheckpoint>(runPath);
        return checkpoint?.IsValid == true ? checkpoint : null;
    }

    public bool WriteRun(RunCheckpoint checkpoint) => Write(runPath, checkpoint);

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
