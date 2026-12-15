using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    [Header("Volume")]
    [Range(0f, 1f)] public float masterVolume = 0.8f;
    [Range(0f, 1f)] public float uiVolume = 0.35f;
    [Range(0f, 1f)] public float combatVolume = 0.7f;
    [Range(0f, 1f)] public float cardVolume = 0.4f;
    [Range(0f, 1f)] public float clockVolume = 0.2f;
    [Range(0f, 1f)] public float ambienceVolume = 0.3f;

    [Header("Sound Queue")]
    [Range(1, 6)]
    public int maxSimultaneousSounds = 3;

    [Range(0.02f, 0.3f)]
    public float soundInterval = 0.10f;

    [Range(0.1f, 1f)]
    public float maxQueueAge = 0.35f;

    [Header("Sound Cooldowns")]
    [Range(0f, 1f)] public float damageCooldown = 0.20f;
    [Range(0f, 1f)] public float hitCooldown = 0.15f;
    [Range(0f, 1f)] public float blockCooldown = 0.20f;
    [Range(0f, 1f)] public float cardCooldown = 0.12f;
    [Range(0f, 1f)] public float clockCooldown = 0.25f;
    [Range(0f, 1f)] public float hoverCooldown = 0.12f;
    [Range(0f, 1f)] public float clickCooldown = 0.08f;
    [Range(0f, 1f)] public float errorCooldown = 0.30f;
    [Range(0f, 1f)] public float purchaseCooldown = 0.30f;

    private AudioSource[] combatSources;
    private AudioSource uiSource;
    private AudioSource ambienceSource;

    private readonly Dictionary<string, AudioClip> clips =
        new Dictionary<string, AudioClip>();

    private readonly Dictionary<string, float> lastPlayed =
        new Dictionary<string, float>();

    private readonly List<SoundRequest> soundQueue =
        new List<SoundRequest>();

    private readonly System.Random audioRandom =
        new System.Random();

    private MapManager mapManager;

    private int lastCard = -1;
    private int lastDamage = -1;

    private bool secondTick;
    private bool campfireActive;

    private float nextSoundTime;
    private int currentUiPriority;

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

    private enum SoundType
    {
        Damage,
        Hit,
        Block,
        Card,
        Clock,
        Purchase
    }

    private struct SoundRequest
    {
        public SoundType type;
        public int priority;
        public float requestTime;

        public SoundRequest(
            SoundType type,
            int priority,
            float requestTime)
        {
            this.type = type;
            this.priority = priority;
            this.requestTime = requestTime;
        }
    }

    // ========================================
    // INITIALIZATION
    // ========================================

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            enabled = false;
            return;
        }

        Instance = this;

        // Создаём ограниченный пул источников звука.
        combatSources = new AudioSource[6];

        for (int i = 0; i < combatSources.Length; i++)
        {
            combatSources[i] = CreateSource(false);
        }

        uiSource = CreateSource(false);
        ambienceSource = CreateSource(true);

        foreach (AudioClip clip in Resources.LoadAll<AudioClip>("SFX"))
        {
            clips[clip.name] = clip;
        }

        Debug.Log(
            $"AudioManager: загружено звуков: {clips.Count}"
        );
    }

    private void Start()
    {
        mapManager = FindFirstObjectByType<MapManager>();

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

    public static void AttachButton(Button button)
    {
        if (button == null) return;

        if (!button.TryGetComponent<UIButtonSound>(out _))
        {
            button.gameObject.AddComponent<UIButtonSound>();
        }
    }

    // ========================================
    // UPDATE
    // ========================================

    private void Update()
    {
        UpdateCampfire();

        if (masterVolume <= 0f)
        {
            soundQueue.Clear();

            foreach (AudioSource source in combatSources)
            {
                if (source.isPlaying)
                    source.Stop();
            }

            if (uiSource.isPlaying)
                uiSource.Stop();
        }
    }

    private void LateUpdate()
    {
        ProcessSoundQueue();
    }

    // ========================================
    // SOUND QUEUE
    // ========================================

    private void QueueSound(SoundType type, int priority)
    {
        if (!isActiveAndEnabled || masterVolume <= 0f)
            return;

        float now = Time.unscaledTime;

        string key = type.ToString();

        if (IsOnCooldown(key, GetCooldown(type)))
            return;

        // Не добавляем несколько одинаковых звуков в очередь.
        for (int i = 0; i < soundQueue.Count; i++)
        {
            if (soundQueue[i].type != type)
                continue;

            if (now - soundQueue[i].requestTime <= maxQueueAge)
                return;

            soundQueue.RemoveAt(i);
            break;
        }

        soundQueue.Add(
            new SoundRequest(type, priority, now)
        );
    }

    private void ProcessSoundQueue()
    {
        if (soundQueue.Count == 0)
            return;

        float now = Time.unscaledTime;

        // Удаляем устаревшие запросы.
        for (int i = soundQueue.Count - 1; i >= 0; i--)
        {
            if (now - soundQueue[i].requestTime > maxQueueAge)
            {
                soundQueue.RemoveAt(i);
            }
        }

        if (soundQueue.Count == 0 || now < nextSoundTime)
            return;

        AudioSource source = GetFreeSource();

        if (source == null)
            return;

        // Выбираем наиболее приоритетный звук.
        int bestIndex = 0;

        for (int i = 1; i < soundQueue.Count; i++)
        {
            if (soundQueue[i].priority >
                soundQueue[bestIndex].priority)
            {
                bestIndex = i;
            }
        }

        SoundRequest request = soundQueue[bestIndex];

        soundQueue.RemoveAt(bestIndex);

        // При насыщенном бое пропускаем тиканье.
        if (request.type == SoundType.Clock &&
            (GetPlayingCount() >= 2 ||
             now - request.requestTime > 0.20f))
        {
            return;
        }

        if (PlayQueuedSound(source, request.type))
        {
            lastPlayed[request.type.ToString()] = now;

            nextSoundTime = now + soundInterval;
        }
    }

    private AudioSource GetFreeSource()
    {
        if (GetPlayingCount() >= maxSimultaneousSounds)
            return null;

        foreach (AudioSource source in combatSources)
        {
            if (!source.isPlaying)
                return source;
        }

        return null;
    }

    private int GetPlayingCount()
    {
        int count = 0;

        foreach (AudioSource source in combatSources)
        {
            if (source.isPlaying)
                count++;
        }

        return count;
    }

    private bool PlayQueuedSound(
        AudioSource source,
        SoundType type)
    {
        string clipName;
        float volume;

        switch (type)
        {
            case SoundType.Damage:

                lastDamage = NextVariant(
                    DamageSounds.Length,
                    lastDamage
                );

                clipName = DamageSounds[lastDamage];
                volume = combatVolume;
                break;

            case SoundType.Hit:

                clipName = "combat_hit";
                volume = combatVolume;
                break;

            case SoundType.Block:

                clipName = "block";
                volume = combatVolume;
                break;

            case SoundType.Card:

                lastCard = NextVariant(
                    CardSounds.Length,
                    lastCard
                );

                clipName = CardSounds[lastCard];
                volume = cardVolume;
                break;

            case SoundType.Clock:

                clipName = secondTick
                    ? "clock_tick_2"
                    : "clock_tick_1";

                secondTick = !secondTick;

                volume = clockVolume;
                break;

            case SoundType.Purchase:

                clipName = "successful_purchase";
                volume = uiVolume;
                break;

            default:
                return false;
        }

        if (!clips.TryGetValue(clipName, out AudioClip clip))
        {
            Debug.LogWarning(
                $"AudioManager: не найден звук {clipName}"
            );

            return false;
        }

        if (volume <= 0f)
            return false;

        source.clip = clip;
        source.volume = Mathf.Clamp01(volume * masterVolume);

        source.Play();

        return true;
    }

    // ========================================
    // COOLDOWNS
    // ========================================

    private float GetCooldown(SoundType type)
    {
        switch (type)
        {
            case SoundType.Damage:
                return damageCooldown;

            case SoundType.Hit:
                return hitCooldown;

            case SoundType.Block:
                return blockCooldown;

            case SoundType.Card:
                return cardCooldown;

            case SoundType.Clock:
                return clockCooldown;

            case SoundType.Purchase:
                return purchaseCooldown;

            default:
                return 0f;
        }
    }

    private bool IsOnCooldown(string key, float cooldown)
    {
        if (!lastPlayed.TryGetValue(key, out float previous))
            return false;

        return Time.unscaledTime - previous < cooldown;
    }

    private int NextVariant(int count, int previous)
    {
        if (count <= 1)
            return 0;

        if (previous < 0)
            return audioRandom.Next(count);

        int next = audioRandom.Next(count - 1);

        return next >= previous ? next + 1 : next;
    }

    // ========================================
    // COMBAT SOUNDS
    // ========================================

    public void PlayTakingDamage()
    {
        QueueSound(SoundType.Damage, 100);
    }

    public void PlayCombatHit()
    {
        QueueSound(SoundType.Hit, 90);
    }

    public void PlayBlock()
    {
        QueueSound(SoundType.Block, 80);
    }

    public void PlayCardTake()
    {
        QueueSound(SoundType.Card, 50);
    }

    public void PlayClockTick()
    {
        QueueSound(SoundType.Clock, 10);
    }

    public void PlayPurchase()
    {
        QueueSound(SoundType.Purchase, 95);
    }

    // ========================================
    // UI SOUNDS
    // ========================================

    private void PlayUI(
        string soundName,
        float cooldown,
        int priority)
    {
        if (!isActiveAndEnabled ||
            masterVolume <= 0f ||
            uiVolume <= 0f)
            return;

        if (IsOnCooldown(soundName, cooldown))
            return;

        if (!clips.TryGetValue(soundName, out AudioClip clip))
        {
            Debug.LogWarning(
                $"AudioManager: не найден звук {soundName}"
            );

            return;
        }

        // Наведение не должно перебивать клик или ошибку.
        if (uiSource.isPlaying &&
            priority < currentUiPriority)
            return;

        uiSource.Stop();

        uiSource.clip = clip;
        uiSource.volume = Mathf.Clamp01(
            uiVolume * masterVolume
        );

        uiSource.Play();

        currentUiPriority = priority;
        lastPlayed[soundName] = Time.unscaledTime;
    }

    public void PlayClick()
    {
        PlayUI("ui_click", clickCooldown, 2);
    }

    public void PlayHover()
    {
        PlayUI("ui_hover", hoverCooldown, 1);
    }

    public void PlayError()
    {
        PlayUI("ui_error", errorCooldown, 3);
    }

    // ========================================
    // AMBIENCE
    // ========================================

    private void UpdateCampfire()
    {
        ambienceSource.volume =
            ambienceVolume * masterVolume;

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
            Debug.LogWarning(
                "AudioManager: не найден campfire"
            );
        }
    }

    // ========================================
    // CLEANUP
    // ========================================

    public void ClearSoundQueue()
    {
        soundQueue.Clear();
        nextSoundTime = 0f;
    }

    private void OnDisable()
    {
        ClearSoundQueue();

        if (combatSources != null)
        {
            foreach (AudioSource source in combatSources)
            {
                if (source != null)
                    source.Stop();
            }
        }

        if (uiSource != null)
            uiSource.Stop();

        if (ambienceSource != null)
            ambienceSource.Stop();

        campfireActive = false;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }
}