using System.Collections.Generic;
using UnityEngine;

public enum EnemyRank { EncounterDefault, Ordinary, Elite, Boss }

public class Enemy : Combatant, IScheduledEvent
{
    public Player player;
    public EnemyPatternData pattern;
    public EnemyRank rank;

    private int currentStepIndex;
    private int nextActionTime;
    private bool curseGranted;

    public int NextTime => nextActionTime;
    public int Priority => EventGroup.Enemies;
    public bool IsPending => CurrentHP > 0 && pattern != null && pattern.steps.Count > 0;
    public int CurrentStepIndex => currentStepIndex;

    private int stunAppliedAt;
    private int stunAmount;

    public void ApplyStun(int seconds)
    {
        int prevNext = nextActionTime, prevAt = stunAppliedAt, prevAmount = stunAmount;
        combatManager.Record(this, () => { nextActionTime = prevNext; stunAppliedAt = prevAt; stunAmount = prevAmount; });
        int remaining = StunDisplay; // ещё не истёкшее прежнее Оглушение показывается вместе с новым
        nextActionTime += seconds;
        stunAppliedAt = combatManager.EffectTime;
        stunAmount = remaining + seconds;
    }

    public int StunDisplay => Mathf.Max(0, stunAmount - (combatManager.EffectTime - stunAppliedAt)); // вне событий EffectTime == CurrentTime

    public void ScheduleFirstAction()
    {
        if (pattern == null || pattern.steps.Count == 0)
        {
            Debug.LogError("Враг " + name + ": пустой паттерн, враг не будет действовать", this);
            return;
        }
        nextActionTime = combatManager.CurrentTime + Mathf.Max(1, pattern.steps[0].delaySeconds); // задержка >= 1: иначе ResolveUpTo зациклится
    }

    public void Trigger()
    {
        if (CurrentHP <= 0) return;

        int prevIndex = currentStepIndex, prevNext = nextActionTime;
        int order = combatManager.CurrentFireOrder;
        combatManager.Record(this, () => { currentStepIndex = prevIndex; nextActionTime = prevNext; combatManager.PushReplayOrder(this, order); });

        // Повтор после отката: действие в прошлом, игрок его уже пережил
        bool skipPlayer = nextActionTime <= combatManager.ReplayUntil;
        var plan = GetPlannedStep();
        foreach (var target in plan.targets)
        {
            if (skipPlayer && target is Player) continue;
            foreach (var action in plan.instantActions)
                action.Apply(combatManager, this, target);
            foreach (var effect in plan.appliedEffects)
                effect.Apply(combatManager, this, target);
            if (target is Player recipient && recipient.CurrentHP > 0 && recipient.Run != null &&
                plan.curse != null && plan.curse.cardType == CardType.Curse)
            {
                curseGranted = true;
                recipient.Run.AddCard(plan.curse, recipient);
                combatManager.Touch();
                if (HandManager.Instance != null)
                    HandManager.Instance.deckManager.Discard(new CardInstance(plan.curse), ignoreExhaust: true);
            }
        }
        currentStepIndex = (currentStepIndex + 1) % pattern.steps.Count;
        nextActionTime += Mathf.Max(1, pattern.steps[currentStepIndex].delaySeconds);
    }

    // Основной шаг, самонаведение лечения и блока или запасной шаг при отсутствии цели.
    // Единственное место, где это решается, — и Trigger, и телеграф берут план отсюда.
    public PlannedStep GetPlannedStep()
    {
        var step = pattern.steps[currentStepIndex];
        var plan = PlanStep(step.stepNameKey, step.target, step.targetEnemyIndex, step.instantActions, step.appliedEffects, step.curse);
        if (plan.targets.Count == 0 && step.hasFallback)
        {
            var fb = step.fallback;
            return PlanStep(fb.stepNameKey, fb.target, fb.targetEnemyIndex, fb.instantActions, fb.appliedEffects, fb.curse);
        }
        return plan;
    }

    private PlannedStep PlanStep(string nameKey, EnemyActionTarget target, int index, List<InstantActionEntry> actions,
        List<AppliedEffectEntry> effects, CardData curse)
    {
        var targets = ResolveTargets(target, index);
        if (targets.Count == 0 && target == EnemyActionTarget.LowestHpOtherEnemy && CurrentHP > 0 &&
            actions.Count > 0 && actions.TrueForAll(action => action.kind is InstantActionKind.Heal or InstantActionKind.Block))
        {
            targets.Add(this);
            target = EnemyActionTarget.Self;
            nameKey = "combat.telegraph.selfSupport";
        }
        return new PlannedStep(nameKey, target, targets, actions, effects, curseGranted ? null : curse);
    }

    public List<Combatant> ResolveTargets(EnemyActionTarget target, int specificIndex)
    {
        switch (target)
        {
            case EnemyActionTarget.Self:
                return new List<Combatant> { this };

            case EnemyActionTarget.Player:
                return player != null && player.CurrentHP > 0 ? new List<Combatant> { player } : new List<Combatant>();

            case EnemyActionTarget.AllOtherEnemies:
                {
                    var result = new List<Combatant>();
                    foreach (var enemy in combatManager.Enemies)
                        if (enemy != this && enemy.CurrentHP > 0)
                            result.Add(enemy);
                    return result;
                }

            case EnemyActionTarget.LowestHpOtherEnemy:
                {
                    Enemy lowest = null;
                    float lowestRatio = float.PositiveInfinity;
                    foreach (var enemy in combatManager.Enemies)
                    {
                        if (enemy == null || enemy == this || enemy.CurrentHP <= 0) continue;
                        float ratio = (float)enemy.CurrentHP / enemy.maxHP;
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
                    if (specificIndex >= 0 && specificIndex < enemies.Count && enemies[specificIndex].CurrentHP > 0)
                        return new List<Combatant> { enemies[specificIndex] };
                    return new List<Combatant>();
                }

            default:
                return new List<Combatant>();
        }
    }
}
