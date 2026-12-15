using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    [Header("Volume")]
    [Range(0f, 1f)] public float masterVolume = 1f;
    [Range(0f, 1f)] public float uiVolume = 0.6f;
    [Range(0f, 1f)] public float combatVolume = 0.85f;
    [Range(0f, 1f)] public float cardVolume = 0.7f;
    [Range(0f, 1f)] public float clockVolume = 0.4f;
    [Range(0f, 1f)] public float ambienceVolume = 0.45f;

    private AudioSource sfxSource;
    private AudioSource ambienceSource;

    private readonly Dictionary<string, AudioClip> clips =
        new Dictionary<string, AudioClip>();

    private readonly Dictionary<string, float> lastPlayed =
        new Dictionary<string, float>();

    // Отдельный генератор, не влияющий на сид забега.
    private readonly System.Random audioRandom =
        new System.Random();

    private int lastCard = -1;
    private int lastDamage = -1;
    private bool secondTick;
    private bool campfireActive;

    private MapManager mapManager;

    private static readonly string[] CardSounds =
    {
        "card_take_1",
        "card_take_2",
        "card_take_3"
    };

    private static readonly string[] DamageSounds =
    {
        "taking_damage_1",
        "taking_damage_2"
    };

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            enabled = false;
            return;
        }

        Instance = this;

        sfxSource = CreateSource(false);
        ambienceSource = CreateSource(true);

        foreach (AudioClip clip in Resources.LoadAll<AudioClip>("SFX"))
        {
            clips[clip.name] = clip;
        }

        Debug.Log($"AudioManager: загружено звуков: {clips.Count}");
    }

    private void Start()
    {
        mapManager = FindFirstObjectByType<MapManager>();

        // Подключаем звуки к существующим кнопкам.
        foreach (Button button in FindObjectsByType<Button>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None))
        {
            AttachButton(button);
        }
    }

    private AudioSource CreateSource(bool loop)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();

        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.volume = 1f;

        return source;
    }

    private void Update()
    {
        ambienceSource.volume = ambienceVolume * masterVolume;

        bool atCampfire =
            mapManager != null &&
            mapManager.RunState != null &&
            mapManager.CurrentMap != null &&
            mapManager.RunState.CurrentNodeId.HasValue &&
            ScreenManager.Instance != null &&
            ScreenManager.Instance.CurrentScreenId ==
                ScreenManager.Reward &&
            mapManager.CurrentMap.Node(
                mapManager.RunState.CurrentNodeId.Value
            ).type == RoomType.Campfire;

        SetCampfire(atCampfire);
    }

    public static void AttachButton(Button button)
    {
        if (button == null) return;

        if (!button.TryGetComponent<UIButtonSound>(out _))
        {
            button.gameObject.AddComponent<UIButtonSound>();
        }
    }

    private bool Play(
        string soundName,
        float volume,
        float cooldown = 0f)
    {
        if (!isActiveAndEnabled || masterVolume <= 0f)
            return false;

        if (!clips.TryGetValue(soundName, out AudioClip clip))
        {
            if (!lastPlayed.ContainsKey(soundName))
            {
                Debug.LogWarning(
                    $"AudioManager: не найден звук {soundName}"
                );

                lastPlayed[soundName] = Time.unscaledTime;
            }

            return false;
        }

        float now = Time.unscaledTime;

        if (lastPlayed.TryGetValue(soundName, out float previous)
            && now - previous < cooldown)
        {
            return false;
        }

        lastPlayed[soundName] = now;

        sfxSource.PlayOneShot(
            clip,
            Mathf.Clamp01(volume * masterVolume)
        );

        return true;
    }

    private int NextVariant(int count, int previous)
    {
        if (count <= 1) return 0;

        if (previous < 0)
            return audioRandom.Next(count);

        int next = audioRandom.Next(count - 1);

        return next >= previous ? next + 1 : next;
    }

    private float lastCardTime = -1f;
    private float lastDamageTime = -1f;
    private float lastTickTime = -1f;

    public void PlayCardTake()
    {
        if (Time.unscaledTime - lastCardTime < 0.06f)
            return;

        int index = NextVariant(CardSounds.Length, lastCard);

        if (Play(CardSounds[index], cardVolume))
        {
            lastCard = index;
            lastCardTime = Time.unscaledTime;
        }
    }

    public void PlayTakingDamage()
    {
        if (Time.unscaledTime - lastDamageTime < 0.07f)
            return;

        int index = NextVariant(DamageSounds.Length, lastDamage);

        if (Play(DamageSounds[index], combatVolume))
        {
            lastDamage = index;
            lastDamageTime = Time.unscaledTime;
        }
    }

    public void PlayClockTick()
    {
        if (Time.unscaledTime - lastTickTime < 0.08f)
            return;

        string soundName = secondTick
            ? "clock_tick_2"
            : "clock_tick_1";

        if (Play(soundName, clockVolume))
        {
            secondTick = !secondTick;
            lastTickTime = Time.unscaledTime;
        }
    }

    public void PlayBlock()
    {
        Play("block", combatVolume, 0.07f);
    }

    public void PlayCombatHit()
    {
        Play("combat_hit", combatVolume, 0.06f);
    }

    public void PlayPurchase()
    {
        Play("successful_purchase", uiVolume, 0.1f);
    }

    public void PlayClick()
    {
        Play("ui_click", uiVolume, 0.04f);
    }

    public void PlayHover()
    {
        Play("ui_hover", uiVolume, 0.07f);
    }

    public void PlayError()
    {
        Play("ui_error", uiVolume, 0.15f);
    }

    private void SetCampfire(bool active)
    {
        if (campfireActive == active)
            return;

        campfireActive = active;

        if (!active)
        {
            ambienceSource.Stop();
            return;
        }

        if (clips.TryGetValue("campfire", out AudioClip clip))
        {
            ambienceSource.clip = clip;
            ambienceSource.Play();
        }
        else
        {
            Debug.LogWarning("AudioManager: не найден campfire");
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }
}