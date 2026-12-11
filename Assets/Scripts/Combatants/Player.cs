using System.Collections.Generic;

public class Player : Combatant
{
    public MapRunState Run { get; internal set; }
    public bool HasRelic(RelicId relic) => Run != null && Run.HasRelic(relic);

    private readonly List<CardInstance> activeTalents = new List<CardInstance>();

    internal void ActivateTalent(CardInstance card)
    {
        if (card?.data.cardType != CardType.Power || card.data.talentEffect.trigger == CardData.TalentTrigger.None ||
            activeTalents.Contains(card) || CurrentHP <= 0 || combatManager.IsOver) return;

        activeTalents.Add(card);
        var effect = card.data.talentEffect;
        if (effect.trigger != CardData.TalentTrigger.Interval) return;

        var tick = new PeriodicEffectEvent(combatManager.EffectTime, System.Math.Max(1, effect.interval),
            () => ApplyTalentEffect(card), this, this)
        {
            TimelineName = card.data.DisplayName,
            DescribeTimeline = writer => writer.Add(TimelineKind.Status, this, effect.stacks + card.EffectBonus, this, effect.status)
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
                ApplyTalentEffect(talent);
    }

    private void ApplyTalentEffect(CardInstance card)
    {
        var effect = card.data.talentEffect;
        int stacks = effect.stacks + card.EffectBonus;
        new AppliedEffectEntry { statusType = effect.status, stacks = stacks }.Apply(combatManager, this, this);
        if (effect.duration <= 0 || effect.status is not (StatusEffectType.Strength or StatusEffectType.Toughness)) return;

        // Тик игрока сохраняет оставшееся время при откате вместе с прочими таймерами игрока.
        combatManager.RegisterScheduledEvent(new PeriodicEffectEvent(combatManager.EffectTime, effect.duration,
            () => AddEffectStacks(effect.status, -stacks, this), this, this)
        {
            RunOnce = true,
            TimelineName = card.data.DisplayName,
            DescribeTimeline = writer => writer.Add(TimelineKind.Status, this, -stacks, this, effect.status)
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
