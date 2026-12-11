using System.Collections.Generic;

public class Player : Combatant
{
    public MapRunState Run { get; internal set; }
    public bool HasRelic(RelicId relic) => Run != null && Run.HasRelic(relic);

    private readonly List<CardInstance> activeTalents = new List<CardInstance>();

    internal bool HasTalent(CardData.TalentTrigger trigger) =>
        activeTalents.Exists(card => card.data.talentEffect.trigger == trigger);

    internal bool RollTalent(CardData.TalentTrigger trigger)
    {
        foreach (var card in activeTalents)
        {
            var effect = card.data.talentEffect;
            if (effect.trigger == trigger && combatManager.RollTalentChance(effect.chance + card.EffectBonus))
                return true;
        }
        return false;
    }

    internal int BonusRelicCount
    {
        get
        {
            int count = 0;
            foreach (var card in activeTalents)
                if (card.data.talentEffect.trigger == CardData.TalentTrigger.VictoryRelics)
                    count += card.data.talentEffect.stacks + card.EffectBonus;
            return count;
        }
    }

    private readonly List<AppliedEffectEntry> armedHits = new List<AppliedEffectEntry>();
    private readonly List<System.Action<int>> blockLossMonitors = new List<System.Action<int>>();
    private int palmWalls;

    internal void ResetTalents()
    {
        activeTalents.Clear();
        armedHits.Clear();
        blockLossMonitors.Clear();
        palmWalls = 0;
    }

    private void AtEndOfWindow(int seconds, System.Action onEnd, string name, bool afterEnemies = false)
    {
        combatManager.RegisterScheduledEvent(new PeriodicEffectEvent(combatManager.EffectTime, seconds, onEnd,
            this, this, afterEnemies) { RunOnce = true, TimelineName = name });
    }

    internal void ArmHit(StatusEffectType type, int amount, int seconds, string name)
    {
        var effect = new AppliedEffectEntry { statusType = type, stacks = amount };
        armedHits.Add(effect);
        AtEndOfWindow(seconds, () => armedHits.Remove(effect), name, afterEnemies: true);
    }

    internal AppliedEffectEntry[] SnapshotArmedHits() => armedHits.Count == 0 ? null : armedHits.ToArray();

    internal void ApplyArmedHit(Combatant target)
    {
        foreach (var effect in armedHits) effect.Apply(combatManager, this, target);
    }

    internal void WatchBlockLoss(int seconds, string name)
    {
        int lost = 0;
        System.Action<int> record = amount => lost += amount;
        blockLossMonitors.Add(record);
        AtEndOfWindow(seconds, () =>
        {
            blockLossMonitors.Remove(record);
            if (lost > 0) AddEffectStacks(StatusEffectType.Earth, lost, this);
        }, name, afterEnemies: true);
    }

    internal void RecordAttackBlockLoss(int amount)
    {
        foreach (var record in blockLossMonitors) record(amount);
    }

    internal void BeginPalmWall(int seconds, string name)
    {
        palmWalls++;
        AtEndOfWindow(seconds, () => palmWalls--, name, afterEnemies: true);
    }

    internal void OnEnemyHit()
    {
        if (palmWalls > 0 && GetStacks(StatusEffectType.Invulnerable) > 0f)
            AddEffectStacks(StatusEffectType.Bleeding, palmWalls, this);
    }

    internal void ActivateTalent(CardInstance card, StatusEffectType? chosenElement)
    {
        if (card?.data.cardType != CardType.Power || CurrentHP <= 0 || combatManager.IsOver ||
            activeTalents.Contains(card)) return;

        var effect = card.data.talentEffect;
        if (effect.trigger == CardData.TalentTrigger.None) return;
        if (effect.RequiresElement && (!chosenElement.HasValue || !StatusEffectRules.IsElement(chosenElement.Value))) return;

        activeTalents.Add(card);
        if (effect.selfDamage > 0) TakeDamage(effect.selfDamage + card.EffectBonus);
        if (effect.trigger != CardData.TalentTrigger.Interval || CurrentHP <= 0) return;

        var status = effect.RequiresElement ? chosenElement.Value : effect.status;
        var tick = new PeriodicEffectEvent(combatManager.EffectTime, System.Math.Max(1, effect.interval),
            () => ApplyTalentEffect(card, status), this, this)
        {
            TimelineName = card.data.DisplayName,
            DescribeTimeline = writer => writer.Add(TimelineKind.Status, this, effect.stacks + card.EffectBonus, this, status)
        };
        combatManager.RegisterScheduledEvent(tick);
    }

    internal void TriggerTalentsFor(CardType playedType)
    {
        var trigger = playedType switch
        {
            CardType.Attack => CardData.TalentTrigger.AttackPlayed,
            CardType.Skill => CardData.TalentTrigger.SkillPlayed,
            _ => CardData.TalentTrigger.None
        };
        if (trigger == CardData.TalentTrigger.None) return;

        foreach (var talent in activeTalents)
            if (talent.data.talentEffect.trigger == trigger)
                ApplyTalentEffect(talent, talent.data.talentEffect.status);
    }

    private void ApplyTalentEffect(CardInstance card, StatusEffectType status)
    {
        var effect = card.data.talentEffect;
        int stacks = effect.stacks + card.EffectBonus;
        new AppliedEffectEntry { statusType = status, stacks = stacks }.Apply(combatManager, this, this);
        if (effect.duration <= 0 || status is not (StatusEffectType.Strength or StatusEffectType.Toughness)) return;

        // Тик игрока сохраняет оставшееся время при откате вместе с прочими таймерами игрока.
        combatManager.RegisterScheduledEvent(new PeriodicEffectEvent(combatManager.EffectTime, effect.duration,
            () => AddEffectStacks(status, -stacks, this), this, this)
        {
            RunOnce = true,
            TimelineName = card.data.DisplayName,
            DescribeTimeline = writer => writer.Add(TimelineKind.Status, this, -stacks, this, status)
        });
    }

    public bool HasTriplicity { get; private set; }

    public void ArmTriplicity() => HasTriplicity = true;

    public bool ConsumeTriplicity()
    {
        bool armed = HasTriplicity;
        HasTriplicity = false;
        return armed;
    }
}
