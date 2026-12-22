using System.Collections.Generic;
using UnityEngine;

public enum EnemyRank { EncounterDefault, Ordinary, Elite, Boss }

public class Enemy : Combatant, IScheduledEvent
{
    public Player player;
    public EnemyPatternData pattern;
    public EnemyRank rank;
    [SerializeField] private string nameKey;
    [SerializeField, Min(0)] private int minSpawnHP;

    internal EncounterManager encounterOwner;
    internal MistGuardian Guardian { get; private set; }
    internal bool CanBeTargeted => CurrentHP > 0 && !IsUntouchable;
    private int currentStepIndex;
    private int nextActionTime;
    private bool curseGranted;
    private readonly Dictionary<int, int> stepUses = new Dictionary<int, int>();

    public int NextTime => nextActionTime;
    public int Priority => EventGroup.Enemies;
    public bool IsPending => CurrentHP > 0 && pattern != null && pattern.steps.Count > 0;
    public int CurrentStepIndex => currentStepIndex;
    internal string SpeciesKey => string.IsNullOrEmpty(nameKey) ? pattern?.name : nameKey;
    public string DisplayName => string.IsNullOrEmpty(nameKey) ? null : Loc.Get(nameKey);

    internal enum Counter { None, Dodge, Reflect }
    private int counterTime = -1;
    private Counter counter;

    internal void SetCounter(Counter value)
    {
        if (IsUntouchable) return;
        int now = combatManager.EffectTime;
        if (counterTime == now && (counter == Counter.Reflect || counter == value)) return;
        int previousTime = counterTime;
        Counter previous = counter;
        combatManager.Record(this, () => { counterTime = previousTime; counter = previous; });
        counterTime = now;
        counter = value;
    }

    private int stunAppliedAt;
    private int stunAmount;

    public void ApplyStun(int seconds)
    {
        if (IsUntouchable) return;
        int prevNext = nextActionTime, prevAt = stunAppliedAt, prevAmount = stunAmount;
        combatManager.Record(this, () => { nextActionTime = prevNext; stunAppliedAt = prevAt; stunAmount = prevAmount; });
        int remaining = StunDisplay; // ещё не истёкшее прежнее Оглушение показывается вместе с новым
        nextActionTime += seconds;
        stunAppliedAt = combatManager.EffectTime;
        stunAmount = remaining + seconds;
    }

    public int StunDisplay => Mathf.Max(0, stunAmount - (combatManager.EffectTime - stunAppliedAt)); // вне событий EffectTime == CurrentTime

    internal void InitForEncounter(System.Random healthRandom, int? startingBlockOverride)
    {
        if (minSpawnHP > 0 && minSpawnHP < maxHP)
        {
            int roll = healthRandom?.Next(minSpawnHP - 1, maxHP) ?? Random.Range(minSpawnHP - 1, maxHP);
            maxHP = roll + 1;
        }
        Init();
        int startingBlock = startingBlockOverride ?? (pattern != null ? pattern.startingBlock : 0);
        if (startingBlock > 0) GainBlock(startingBlock);
    }

    public void ScheduleFirstAction(int alliesBefore = 0)
    {
        if (Guardian == null && TryGetComponent(out MistGuardian guardian))
        {
            Guardian = guardian;
            Guardian.Initialize(this);
        }
        if (pattern == null || pattern.steps.Count == 0)
        {
            Debug.LogError("Враг " + name + ": пустой паттерн, враг не будет действовать", this);
            return;
        }
        currentStepIndex = pattern.GetStartingStepIndex(alliesBefore);
        nextActionTime = combatManager.EffectTime + Mathf.Max(1, pattern.steps[currentStepIndex].delaySeconds);
    }

    internal void EnterGuardianPattern(EnemyPatternData next)
    {
        var previous = pattern;
        int index = currentStepIndex, time = nextActionTime, stunAt = stunAppliedAt, stun = stunAmount;
        combatManager.Record(this, () =>
        {
            pattern = previous;
            currentStepIndex = index;
            nextActionTime = time;
            stunAppliedAt = stunAt;
            stunAmount = stun;
        });
        pattern = next;
        stunAmount = 0;
        ScheduleFirstAction();
    }

    public void Trigger()
    {
        if (CurrentHP <= 0) return;

        int prevIndex = currentStepIndex, prevNext = nextActionTime;
        int order = combatManager.CurrentFireOrder;
        combatManager.Record(this, () => { currentStepIndex = prevIndex; nextActionTime = prevNext; combatManager.PushReplayOrder(this, order); });

        if (Guardian != null && Guardian.InMist)
        {
            Guardian.Reveal();
            return;
        }

        var actingPattern = pattern;
        player?.BeforeEnemyAction(this);
        if (CurrentHP <= 0 || pattern != actingPattern || combatManager.IsOver) return;
        // Повтор после отката: действие в прошлом, игрок его уже пережил
        bool skipPlayer = nextActionTime <= combatManager.ReplayUntil;
        var plan = GetPlannedStep();
        var primary = plan.primaryStep;
        if (primary != null && primary.summonPrefab != null && encounterOwner != null)
        {
            int summoned = encounterOwner.Summon(this, primary.summonPrefab, primary.summonCount);
            if (summoned > 0)
                combatManager.TimelineLog?.Add(TimelineKind.Action, this,
                    detail: Loc.Format("combat.timeline.summon", Loc.Get(plan.stepNameKey), summoned));
        }
        Counter counterThisTurn = counterTime == nextActionTime ? counter : Counter.None;
        if (plan.usesLimitedStep && plan.targets.Count > 0)
        {
            int used = StepUseCount(prevIndex);
            combatManager.Record(this, () => stepUses[prevIndex] = used);
            stepUses[prevIndex] = used + 1;
        }
        foreach (var target in plan.targets)
        {
            bool targetedPlayer = target is Player;
            bool reflects = targetedPlayer && counterThisTurn == Counter.Reflect;
            if (targetedPlayer && (counterThisTurn == Counter.Dodge || (skipPlayer && !reflects))) continue;
            System.Action onHealthHit = null;
            if (plan.healthHitEffects.Count > 0 || (targetedPlayer && Guardian != null && Guardian.HasPoisonOnHit(prevIndex)))
                onHealthHit = () =>
                {
                    foreach (var effect in plan.healthHitEffects)
                        effect.Apply(combatManager, this, target);
                    if (targetedPlayer && Guardian != null && Guardian.HasPoisonOnHit(prevIndex))
                        target.AddEffectStacks(StatusEffectType.Poison, 2, this);
                };
            System.Action onBlocked = null;
            if (targetedPlayer && Guardian != null && Guardian.HasStunOnBlock(prevIndex))
                onBlocked = () => Guardian.ApplyBlockedHitStun(target);
            int hypotheticalBlock = target.CurrentBlock;
            foreach (var action in plan.instantActions)
            {
                if (reflects && action.kind == InstantActionKind.Damage)
                    ReflectHits(action, target, ref hypotheticalBlock, skipPlayer ? null : onHealthHit,
                        skipPlayer ? null : onBlocked);
                else if (!(skipPlayer && targetedPlayer))
                    action.Apply(combatManager, this, target, onHealthHit: onHealthHit, onBlocked: onBlocked);
            }
            if (skipPlayer && targetedPlayer) continue;
            foreach (var effect in plan.appliedEffects)
                effect.Apply(combatManager, this, target);
            if (target is Player && target.CurrentHP > 0 && primary?.temporaryStatus != null &&
                primary.temporaryStatus.cardType == CardType.Status && HandManager.Instance != null)
            {
                // Только боевой сброс. В постоянную колоду забега карту не добавляем.
                HandManager.Instance.deckManager.Discard(new CardInstance(primary.temporaryStatus), ignoreExhaust: true);
                combatManager.TimelineLog?.Add(TimelineKind.Action, target,
                    detail: Loc.Format("combat.timeline.statusCard", primary.temporaryStatus.DisplayName));
                combatManager.Touch();
            }
            if (target is Player recipient && recipient.CurrentHP > 0 && recipient.Run != null &&
                plan.curse != null && plan.curse.cardType == CardType.Curse)
            {
                curseGranted = true;
                combatManager.TimelineLog?.Add(TimelineKind.Curse, recipient, detail: plan.curse.DisplayName);
                recipient.Run.AddCard(plan.curse, recipient);
                combatManager.Touch();
                if (HandManager.Instance != null)
                    HandManager.Instance.deckManager.Discard(new CardInstance(plan.curse), ignoreExhaust: true);
            }
        }
        if (CurrentHP > 0)
        {
            foreach (var action in plan.selfActions)
                action.Apply(combatManager, this, this);
            foreach (var effect in plan.selfEffects)
                effect.Apply(combatManager, this, this);
        }
        if (Guardian != null && combatManager.TimelineLog?.HasLines == false)
            combatManager.TimelineLog.Add(TimelineKind.Action, this, detail: Loc.Get(plan.stepNameKey));

        if (pattern != actingPattern) return; // ответный удар мог открыть следующую фазу
        currentStepIndex = pattern.GetNextStepIndex(currentStepIndex);
        nextActionTime += Mathf.Max(1, pattern.steps[currentStepIndex].delaySeconds);
    }

    private void ReflectHits(InstantActionEntry attack, Combatant target, ref int block,
        System.Action onHealthHit, System.Action onBlocked)
    {
        bool protectedByInvulnerability = target.GetStacks(StatusEffectType.Invulnerable) > 0f;
        for (int i = 0; i < attack.hitCount; i++)
        {
            int amount = attack.ComputePreviewAmount(this, target);
            if (!protectedByInvulnerability)
            {
                int absorbed = Mathf.Min(block, amount);
                block -= absorbed;
                if (amount > absorbed) onHealthHit?.Invoke();
                else if (absorbed > 0) onBlocked?.Invoke();
            }
            TakeDamage(amount, target);
        }
    }

    // Основной шаг, самонаведение лечения и блока или запасной шаг при отсутствии цели.
    // Единственное место, где это решается, — и Trigger, и телеграф берут план отсюда.
    public PlannedStep GetPlannedStep() => GetPlannedStep(currentStepIndex, null, null);

    internal int StepUseCount(int stepIndex) => stepUses.TryGetValue(stepIndex, out int count) ? count : 0;

    internal PlannedStep GetPlannedStep(int stepIndex, System.Func<Combatant, int> health,
        System.Func<Combatant, int> maximum, int? used = null, int? simulatedBlock = null, float? simulatedStrength = null)
    {
        var step = pattern.steps[stepIndex];
        if (Guardian != null)
            step = Guardian.ResolveStep(stepIndex, step, simulatedBlock ?? CurrentBlock,
                simulatedStrength ?? GetStacks(StatusEffectType.Strength));
        int allies = 0;
        if (step.fallbackAtAllies > 0)
            foreach (var other in combatManager.Enemies)
                if (other != null && other != this && (health?.Invoke(other) ?? other.CurrentHP) > 0)
                    allies++;
        bool crowded = step.fallbackAtAllies > 0 && allies >= step.fallbackAtAllies;
        if (!step.hasFallback || (!crowded && (step.maxUses <= 0 || (used ?? StepUseCount(stepIndex)) < step.maxUses)))
        {
            var plan = PlanStep(step.stepNameKey, step.target, step.targetEnemyIndex, step.instantActions, step.appliedEffects,
                step.curse, health, maximum, step);
            if (plan.targets.Count > 0 || !step.hasFallback) return plan;
        }
        var fb = step.fallback;
        return PlanStep(fb.stepNameKey, fb.target, fb.targetEnemyIndex, fb.instantActions, fb.appliedEffects, fb.curse, health, maximum);
    }

    private PlannedStep PlanStep(string nameKey, EnemyActionTarget target, int index, List<InstantActionEntry> actions,
        List<AppliedEffectEntry> effects, CardData curse, System.Func<Combatant, int> health,
        System.Func<Combatant, int> maximum, EnemyActionStep primary = null)
    {
        var targets = ResolveTargets(target, index, health, maximum);
        bool targetsAllies = target is EnemyActionTarget.AllOtherEnemies or EnemyActionTarget.LowestHpOtherEnemy
            or EnemyActionTarget.SpecificEnemyIndex;
        if (targets.Count == 0 && (health?.Invoke(this) ?? CurrentHP) > 0 && primary?.hasFallback != true && targetsAllies &&
            (actions.Count > 0 || effects.Count > 0) &&
            actions.TrueForAll(action => action.amount > 0 && (action.kind is InstantActionKind.Heal or InstantActionKind.Block)) &&
            effects.TrueForAll(effect => effect.stacks > 0 && effect.IsPositive()))
        {
            targets.Add(this);
            target = EnemyActionTarget.Self;
            nameKey = "combat.telegraph.selfSupport";
        }
        return new PlannedStep(nameKey, target, targets, actions, effects, curseGranted ? null : curse, primary);
    }

    public List<Combatant> ResolveTargets(EnemyActionTarget target, int specificIndex) => ResolveTargets(target, specificIndex, null, null);

    private List<Combatant> ResolveTargets(EnemyActionTarget target, int specificIndex,
        System.Func<Combatant, int> health, System.Func<Combatant, int> maximum)
    {
        int Hp(Combatant unit) => health?.Invoke(unit) ?? unit.CurrentHP;
        switch (target)
        {
            case EnemyActionTarget.Self:
                return new List<Combatant> { this };

            case EnemyActionTarget.Player:
                return player != null && Hp(player) > 0 ? new List<Combatant> { player } : new List<Combatant>();

            case EnemyActionTarget.AllEnemies:
            case EnemyActionTarget.AllOtherEnemies:
            case EnemyActionTarget.SamePatternEnemies:
                {
                    var result = new List<Combatant>();
                    foreach (var enemy in combatManager.Enemies)
                        if (enemy != null && Hp(enemy) > 0 &&
                            (target != EnemyActionTarget.AllOtherEnemies || enemy != this) &&
                            (target != EnemyActionTarget.SamePatternEnemies || enemy.pattern == pattern))
                            result.Add(enemy);
                    return result;
                }

            case EnemyActionTarget.LowestHpOtherEnemy:
                {
                    Enemy lowest = null;
                    float lowestRatio = float.PositiveInfinity;
                    foreach (var enemy in combatManager.Enemies)
                    {
                        if (enemy == null || enemy == this || Hp(enemy) <= 0) continue;
                        float ratio = (float)Hp(enemy) / (maximum?.Invoke(enemy) ?? enemy.maxHP);
                        if (ratio < lowestRatio)
                        {
                            lowestRatio = ratio;
                            lowest = enemy;
                        }
                    }
                    return lowest != null ? new List<Combatant> { lowest } : new List<Combatant>();
                }

            case EnemyActionTarget.SpecificEnemyIndex:
                {
                    var enemies = combatManager.Enemies;
                    if (specificIndex >= 0 && specificIndex < enemies.Count)
                    {
                        var enemy = enemies[specificIndex];
                        if (enemy != null && Hp(enemy) > 0) return new List<Combatant> { enemy };
                    }
                    return new List<Combatant>();
                }

            default:
                return new List<Combatant>();
        }
    }
}
