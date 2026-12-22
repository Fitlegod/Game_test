using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Enemy))]
public sealed class MistGuardian : MonoBehaviour
{
    private enum Phase { Spider, Tardigrade, Panther, Bull, Human }

    [SerializeField] private EnemyPatternData mistPattern;
    [SerializeField] private EnemyPatternData[] phasePatterns;
    [SerializeField] private Image art;
    [SerializeField] private Sprite[] formSprites;

    private static readonly string[] FormKeys = { "spider", "tardigrade", "panther", "bull", "human" };
    private Enemy enemy;
    private Phase phase;
    private float savedToughness;
    private float savedStrength;

    internal bool InMist { get; private set; }
    internal EnemyPatternData RevealedPattern => phasePatterns[(int)phase];
    internal string FormNameKey => "enemy.guardian.form." + (InMist ? "mist" : FormKeys[(int)phase]);
    internal int HealthFloor => ((int)Phase.Human - (int)phase) * 100;

    internal void Initialize(Enemy owner)
    {
        enemy = owner;
        phase = Phase.Spider;
        InMist = true;
        enemy.pattern = mistPattern;
        enemy.AddEffectStacks(StatusEffectType.Untouchable, 1, enemy);
        UpdateArt();
    }

    internal void ReachPhaseFloor()
    {
        if (InMist || phase == Phase.Human) return;

        float oldStrength = savedStrength, oldToughness = savedToughness;
        enemy.combatManager.Record(enemy, () => { savedStrength = oldStrength; savedToughness = oldToughness; });
        if (phase == Phase.Tardigrade)
            savedToughness = RemoveAll(StatusEffectType.Toughness);
        if (phase == Phase.Panther)
            savedStrength = RemoveAll(StatusEffectType.Strength);

        int phaseFromHealth = (enemy.maxHP - enemy.CurrentHP) / 100;
        SwitchForm((Phase)Mathf.Clamp(phaseFromHealth, (int)phase + 1, (int)Phase.Human), true);
        enemy.AddEffectStacks(StatusEffectType.Untouchable, 1, enemy);
    }

    internal void Reveal()
    {
        SwitchForm(phase, false);
        enemy.RemoveStacks(StatusEffectType.Untouchable, 1);
        enemy.combatManager.TimelineLog?.Add(TimelineKind.Action, enemy,
            detail: Loc.Format("enemy.guardian.transform", Loc.Get(FormNameKey)));
    }

    private float RemoveAll(StatusEffectType type)
    {
        float amount = enemy.GetStacks(type);
        if (amount > 0f) enemy.RemoveStacks(type, amount);
        else if (amount < 0f) enemy.AddEffectStacks(type, -amount, enemy);
        return amount;
    }

    private void SwitchForm(Phase next, bool mist)
    {
        var previous = phase;
        bool wasMist = InMist;
        enemy.combatManager.Record(enemy, () =>
        {
            phase = previous;
            InMist = wasMist;
            UpdateArt();
        });
        phase = next;
        InMist = mist;
        enemy.EnterGuardianPattern(mist ? mistPattern : phasePatterns[(int)phase]);
        UpdateArt();
    }

    private void UpdateArt()
    {
        if (art != null) art.sprite = formSprites[InMist ? 0 : (int)phase + 1];
    }

    internal EnemyActionStep ResolveStep(int index, EnemyActionStep step, int block, float strength)
    {
        if (InMist) return step;
        if (phase == Phase.Tardigrade && index is 1 or 2)
        {
            return new EnemyActionStep
            {
                stepNameKey = step.stepNameKey,
                target = step.target,
                instantActions = { new InstantActionEntry
                {
                    kind = index == 1 ? InstantActionKind.Block : InstantActionKind.Damage,
                    amount = block,
                    exactBase = true
                } }
            };
        }

        if (phase == Phase.Panther && index == 2)
            return AddStat(step, StatusEffectType.Strength, strength);
        if (phase == Phase.Human && index == 0)
            return AddStat(step, StatusEffectType.Strength, savedStrength);
        if (phase == Phase.Human && index == 1)
            return AddStat(step, StatusEffectType.Toughness, savedToughness);
        return step;
    }

    private static EnemyActionStep AddStat(EnemyActionStep step, StatusEffectType status, float amount) => new EnemyActionStep
    {
        stepNameKey = step.stepNameKey,
        target = step.target,
        appliedEffects = { new AppliedEffectEntry { statusType = status, stacks = amount } }
    };

    internal bool HasPoisonOnHit(int index) => !InMist && phase == Phase.Human && index >= 3;
    internal bool HasStunOnBlock(int index) => !InMist && phase == Phase.Human && index >= 4;

    internal void ApplyBlockedHitStun(Combatant target)
    {
        enemy.combatManager.TimelineLog?.Add(TimelineKind.Status, target, 1, enemy, StatusEffectType.Stun);
        enemy.combatManager.AdvanceTime(1);
    }
}
