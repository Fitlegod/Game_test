using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[CreateAssetMenu(fileName = "NewCard", menuName = "Cards/Card Data")]
public class CardData : ScriptableObject
{
    public enum CurseBehavior { None, Lost, Restrained, Exhaustion, Blindness, Fear, Pain, Greed }

    public enum TalentTrigger
    {
        None, AttackPlayed, SkillPlayed, Interval, AvoidHit, DoubleHit, RefundElement, VictoryRelics
    }

    [System.Serializable]
    public sealed class TalentEffect
    {
        public TalentTrigger trigger;
        public StatusEffectType status;
        [Min(1)] public int stacks = 1;
        [Min(0)] public int duration;
        [Min(1)] public int interval = 1;
        public bool chooseElement;
        [Range(0, 100)] public int chance = 30;
        [Min(0)] public int selfDamage;

        internal bool RequiresElement => trigger == TalentTrigger.Interval && chooseElement;
        internal bool UsesChance => trigger is TalentTrigger.AvoidHit or TalentTrigger.DoubleHit or TalentTrigger.RefundElement;
    }

    public enum MonkEffectKind
    {
        None, Gather, FlameTongue, HealingStream, WindBreath, Ignite, LayOn, BlowAway, Reflect,
        ParryElements, DrawStrength, HealingHands, Dodge, FindWeaknesses, Arm, Grab, GoWithFlow,
        Copy, Training, BladeHand, PalmWall
    }

    [System.Serializable]
    public sealed class MonkEffect
    {
        public MonkEffectKind kind;
        [Min(0)] public int amount;
        [Min(0)] public int secondaryAmount;
        [Min(0)] public int duration;
        public PotionData potion;

        internal bool UsesParry => kind is MonkEffectKind.Reflect or MonkEffectKind.ParryElements or MonkEffectKind.Dodge or MonkEffectKind.Copy;
        internal bool TargetsEnemy => kind == MonkEffectKind.DrawStrength;
    }

    [System.Flags]
    public enum UpgradeFields
    {
        None = 0,
        Name = 1 << 0,
        Type = 1 << 1,
        Rarity = 1 << 2,
        Illustration = 1 << 3,
        CastTime = 1 << 4,
        EffectDelay = 1 << 5,
        InstantActions = 1 << 6,
        DrawCards = 1 << 7,
        AppliedEffects = 1 << 8,
        ParryActions = 1 << 9,
        ParryEffects = 1 << 10,
        Properties = 1 << 11,
        ElementalCondition = 1 << 12,
        TalentEffect = 1 << 13,
        MonkEffect = 1 << 14,
        HealAfterRewind = 1 << 15,
        Warlock = 1 << 16
    }

    [System.Serializable]
    public sealed class ElementalCondition
    {
        public StatusEffectType type = StatusEffectType.Air;
        [Min(0)] public int cost;
        public bool damageToAllEnemies;
        public List<InstantActionEntry> actions = new List<InstantActionEntry>();
        public List<AppliedEffectEntry> effects = new List<AppliedEffectEntry>();
        internal bool Enabled => cost > 0 && StatusEffectRules.IsElement(type);
    }

    [Header("Основное")]
    [SerializeField, FormerlySerializedAs("nameKey")] private string localNameKey;
    [SerializeField, FormerlySerializedAs("cardType")] private CardType localCardType;
    [SerializeField, FormerlySerializedAs("rarity")] private CardRarity localRarity;
    [SerializeField, FormerlySerializedAs("illustration")] private Sprite localIllustration;

    [Header("Время")]
    [SerializeField, FormerlySerializedAs("timeCostSeconds")] private int localTimeCostSeconds;
    [SerializeField, FormerlySerializedAs("effectDelaySeconds")] private int localEffectDelaySeconds;

    [Header("Улучшение")]
    public CardData upgradedVersion;
    [SerializeField] private CardData baseVersion;
    internal CardData BaseVersion => baseVersion;
    [SerializeField, Tooltip("Поля, которые улучшенная карта берёт из этого ассета. Остальные наследуются.")]
    private UpgradeFields overrides;

    [Header("Разовые действия")]
    [SerializeField, FormerlySerializedAs("instantActions")] private List<InstantActionEntry> localInstantActions = new List<InstantActionEntry>();

    [SerializeField, Min(0)] private int localHealAfterRewind;
    [SerializeField] private WarlockEffect localWarlockEffect;
    [SerializeField, Min(0)] private int localWarlockAmount;
    [SerializeField] private CardData localWarlockCurse;
    public CardData warlockCurse
    {
        get => Source(UpgradeFields.Warlock).localWarlockCurse;
        set => localWarlockCurse = value;
    }

    public WarlockEffect warlockEffect
    {
        get => Source(UpgradeFields.Warlock).localWarlockEffect;
        set => localWarlockEffect = value;
    }

    public int warlockAmount
    {
        get => Source(UpgradeFields.Warlock).localWarlockAmount;
        set => localWarlockAmount = value;
    }

    [Header("Добор карт")]
    [SerializeField, FormerlySerializedAs("drawCardsOnPlay")] private int localDrawCardsOnPlay;

    [Header("Накладываемые эффекты")]
    [SerializeField, FormerlySerializedAs("appliedEffects")] private List<AppliedEffectEntry> localAppliedEffects = new List<AppliedEffectEntry>();

    [Header("Парирование")]
    [SerializeField, FormerlySerializedAs("parryActions")] private List<InstantActionEntry> localParryActions = new List<InstantActionEntry>();
    [SerializeField, FormerlySerializedAs("parryEffects")] private List<AppliedEffectEntry> localParryEffects = new List<AppliedEffectEntry>();

    [Header("Стихийное условие")]
    [SerializeField] private ElementalCondition localElementalCondition = new ElementalCondition();
    public ElementalCondition elementalCondition => Source(UpgradeFields.ElementalCondition).localElementalCondition;

    [Header("Свойства карты")]
    [SerializeField, FormerlySerializedAs("properties")] private CardPropertyFlags localProperties;
    public CurseBehavior curseBehavior;

    [Header("Талант")]
    [SerializeField] private TalentEffect localTalentEffect = new TalentEffect();
    public TalentEffect talentEffect => Source(UpgradeFields.TalentEffect).localTalentEffect;

    [SerializeField] private MonkEffect localMonkEffect = new MonkEffect();
    public MonkEffect monkEffect => Source(UpgradeFields.MonkEffect).localMonkEffect;

    public bool GivesBlock => WarlockRules.GivesBlock(warlockEffect) || instantActions.Exists(IsPlayerBlock) || parryActions.Exists(IsPlayerBlock) ||
        (elementalCondition.Enabled && elementalCondition.actions.Exists(IsPlayerBlock));
    private static bool IsPlayerBlock(InstantActionEntry action) =>
        action.kind == InstantActionKind.Block && action.targetTag == EffectTargetTag.Player;

    public string nameKey
    {
        get => Source(UpgradeFields.Name).localNameKey;
        set => localNameKey = value;
    }

    public CardType cardType
    {
        get => Source(UpgradeFields.Type).localCardType;
        set => localCardType = value;
    }

    public CardRarity rarity
    {
        get => Source(UpgradeFields.Rarity).localRarity;
        set => localRarity = value;
    }

    public Sprite illustration
    {
        get => Source(UpgradeFields.Illustration).localIllustration;
        set => localIllustration = value;
    }

    public int timeCostSeconds
    {
        get => Source(UpgradeFields.CastTime).localTimeCostSeconds;
        set => localTimeCostSeconds = value;
    }

    public int effectDelaySeconds
    {
        get => Source(UpgradeFields.EffectDelay).localEffectDelaySeconds;
        set => localEffectDelaySeconds = value;
    }

    public List<InstantActionEntry> instantActions
    {
        get => Source(UpgradeFields.InstantActions).localInstantActions;
        set => localInstantActions = value;
    }

    public int healAfterRewind
    {
        get => Source(UpgradeFields.HealAfterRewind).localHealAfterRewind;
        set => localHealAfterRewind = value;
    }

    public int drawCardsOnPlay
    {
        get => Source(UpgradeFields.DrawCards).localDrawCardsOnPlay;
        set => localDrawCardsOnPlay = value;
    }

    public List<AppliedEffectEntry> appliedEffects
    {
        get => Source(UpgradeFields.AppliedEffects).localAppliedEffects;
        set => localAppliedEffects = value;
    }

    public List<InstantActionEntry> parryActions
    {
        get => Source(UpgradeFields.ParryActions).localParryActions;
        set => localParryActions = value;
    }

    public List<AppliedEffectEntry> parryEffects
    {
        get => Source(UpgradeFields.ParryEffects).localParryEffects;
        set => localParryEffects = value;
    }

    public CardPropertyFlags properties
    {
        get => Source(UpgradeFields.Properties).localProperties;
        set => localProperties = value;
    }

    public string DisplayName => Loc.Get(nameKey);

    internal bool HasValidUpgrade =>
        baseVersion == null && upgradedVersion != null && upgradedVersion != this &&
        upgradedVersion.upgradedVersion == null &&
        (upgradedVersion.baseVersion == null || upgradedVersion.baseVersion == this);

    private CardData Source(UpgradeFields field) =>
        baseVersion != null && (overrides & field) == 0 ? baseVersion : this;

    void OnValidate()
    {
        if (!string.IsNullOrEmpty(nameKey) && !Loc.Has(nameKey))
            Debug.LogWarning(name + ": нет строки для ключа названия [" + nameKey + "]", this);

        if (timeCostSeconds < 0)
            Debug.LogWarning(name + ": timeCostSeconds должен быть >= 0 (сейчас " + timeCostSeconds + ")", this);

        if (effectDelaySeconds < 0)
            Debug.LogWarning(name + ": effectDelaySeconds должен быть >= 0 (сейчас " + effectDelaySeconds + ")", this);

        if (baseVersion == this || (baseVersion != null && baseVersion.baseVersion != null))
            Debug.LogWarning(name + ": базовой должна быть другая карта без родителя", this);

        if (upgradedVersion != null && !HasValidUpgrade)
            Debug.LogWarning(name + ": проверьте ссылку на улучшенную версию и её базовую карту", this);
    }
}
