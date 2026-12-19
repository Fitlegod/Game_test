using System.Collections.Generic;

public class PlannedStep
{
    public readonly string stepNameKey;
    public readonly EnemyActionTarget target;
    public readonly List<Combatant> targets;
    public readonly List<InstantActionEntry> instantActions;
    public readonly List<AppliedEffectEntry> appliedEffects;
    public readonly IReadOnlyList<InstantActionEntry> selfActions;
    public readonly IReadOnlyList<AppliedEffectEntry> selfEffects;
    public readonly IReadOnlyList<AppliedEffectEntry> healthHitEffects;
    public readonly EnemyActionStep primaryStep;
    public readonly bool usesLimitedStep;
    public readonly CardData curse;

    public PlannedStep(string stepNameKey, EnemyActionTarget target, List<Combatant> targets, List<InstantActionEntry> instantActions,
        List<AppliedEffectEntry> appliedEffects, CardData curse, EnemyActionStep primary = null)
    {
        this.stepNameKey = stepNameKey;
        this.target = target;
        this.targets = targets;
        this.instantActions = instantActions;
        this.appliedEffects = appliedEffects;
        selfActions = (IReadOnlyList<InstantActionEntry>)primary?.selfActions ?? System.Array.Empty<InstantActionEntry>();
        selfEffects = (IReadOnlyList<AppliedEffectEntry>)primary?.selfEffects ?? System.Array.Empty<AppliedEffectEntry>();
        healthHitEffects = (IReadOnlyList<AppliedEffectEntry>)primary?.healthHitEffects ?? System.Array.Empty<AppliedEffectEntry>();
        primaryStep = primary;
        usesLimitedStep = primary != null && primary.hasFallback && primary.maxUses > 0;
        this.curse = curse;
    }
}

// Запасной шаг: срабатывает в момент основного, поэтому без delaySeconds и без собственного запасного
[System.Serializable]
public class EnemyFallbackStep
{
    public string stepNameKey; // ключ в ru.txt: enemy.<паттерн>.<шаг>
    public EnemyActionTarget target;
    public int targetEnemyIndex;
    public List<InstantActionEntry> instantActions = new List<InstantActionEntry>();
    public List<AppliedEffectEntry> appliedEffects = new List<AppliedEffectEntry>();
    public CardData curse;
}

[System.Serializable]
public class EnemyActionStep
{
    public string stepNameKey; // ключ в ru.txt: enemy.<паттерн>.<шаг>
    public int delaySeconds;
    public EnemyActionTarget target;
    public int targetEnemyIndex; // используется только при target == SpecificEnemyIndex
    public List<InstantActionEntry> instantActions = new List<InstantActionEntry>();
    public List<AppliedEffectEntry> appliedEffects = new List<AppliedEffectEntry>();
    public List<InstantActionEntry> selfActions = new List<InstantActionEntry>(); // действия на исполнителя после основных целей
    public List<AppliedEffectEntry> selfEffects = new List<AppliedEffectEntry>(); // эффекты на исполнителя после его мгновенных действий на себя
    public List<AppliedEffectEntry> healthHitEffects = new List<AppliedEffectEntry>();
    [UnityEngine.Min(0)] public int maxUses; // 0 — без ограничения, иначе нужен запасной шаг
    public CardData curse;
    public UnityEngine.GameObject summonPrefab;
    [UnityEngine.Min(0)] public int summonCount;
    [UnityEngine.Min(0)] public int fallbackAtAllies;
    public CardData temporaryStatus;
    public bool hasFallback; // false = при отсутствии цели шаг просто пропускается
    public EnemyFallbackStep fallback; // используется только при hasFallback
}
