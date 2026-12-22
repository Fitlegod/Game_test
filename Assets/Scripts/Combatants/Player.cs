using System.Collections.Generic;
using System.Linq;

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
        WarlockBlockDecayReduction = 0;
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

    internal int WarlockBlockDecayReduction { get; set; }
    internal int Knowledge => UnityEngine.Mathf.RoundToInt(GetStacks(StatusEffectType.Knowledge));

    private IEnumerable<CardInstance> WarlockTalents(WarlockEffect effect) =>
        activeTalents.Where(card => card.data.warlockEffect == effect);

    internal bool RollWarlockTalent(WarlockEffect effect) =>
        WarlockTalents(effect).Any(card => combatManager.RollTalentChance(30));

    internal int RewindMultiplier()
    {
        foreach (var card in WarlockTalents(WarlockEffect.Hourglass))
            if (combatManager.RollTalentChance(30)) return WarlockRules.Value(card.data, card);
        return 1;
    }

    internal void OnWarlockCardPlayed(CardData data, bool afterRewind)
    {
        if (data.cardType == CardType.Attack && Knowledge > 0)
            foreach (var talent in WarlockTalents(WarlockEffect.Erudition))
                GainBlock(Knowledge * WarlockRules.Value(talent.data, talent));
        if (afterRewind && data.cardType == CardType.Skill && data.GivesBlock)
            foreach (var talent in WarlockTalents(WarlockEffect.Shield))
                if (combatManager.RollTalentChance(30)) WarlockBlockDecayReduction++;
        if (WarlockRules.UsesPurpurus(data.warlockEffect))
            foreach (var talent in WarlockTalents(WarlockEffect.Scales))
                if (combatManager.RollTalentChance(30)) GrantWarlockGold(10 + combatManager.NextRandomTargetIndex(6));
    }

    internal void ActivateWarlockTalent(CardInstance card)
    {
        if (card == null || activeTalents.Contains(card) || CurrentHP <= 0) return;
        activeTalents.Add(card);
        var data = card.data;
        int amount = WarlockRules.Value(data, card);
        switch (data.warlockEffect)
        {
            case WarlockEffect.Needle:
                combatManager.RegisterScheduledEvent(new PeriodicEffectEvent(combatManager.EffectTime, 1,
                    () => WarlockRules.NeedleTick(this), this, this) { TimelineName = data.DisplayName });
                break;
            case WarlockEffect.Book:
                AddEffectStacks(StatusEffectType.Knowledge, -amount, this);
                break;
            case WarlockEffect.Scales when Run != null:
                if (Run.TrySpendPurpurus(amount))
                {
                    combatManager.TimelineLog?.Add(TimelineKind.Purpurus, this, -amount);
                    combatManager.Touch();
                }
                else if (data.warlockCurse != null)
                {
                    Run.AddCard(data.warlockCurse, this);
                    if (HandManager.Instance != null)
                        HandManager.Instance.deckManager.Discard(new CardInstance(data.warlockCurse), ignoreExhaust: true);
                    combatManager.TimelineLog?.Add(TimelineKind.Curse, this, detail: data.warlockCurse.DisplayName);
                }
                break;
            case WarlockEffect.ApplySkills:
                AddEffectStacks(StatusEffectType.Knowledge, amount, this);
                break;
        }
    }

    internal void OnKnowledgeGained(float gained)
    {
        foreach (var talent in WarlockTalents(WarlockEffect.ApplySkills))
            Heal(UnityEngine.Mathf.RoundToInt(gained * 2));
    }

    internal void BeforeEnemyAction(Enemy enemy)
    {
        if (Knowledge <= 0 || !enemy.CanBeTargeted) return;
        foreach (var talent in WarlockTalents(WarlockEffect.FoeKnowledge))
        {
            if (!enemy.CanBeTargeted || combatManager.IsOver) break;
            var attack = new InstantActionEntry { kind = InstantActionKind.Damage, amount = Knowledge * WarlockRules.Value(talent.data, talent) };
            attack.ApplySingleHit(combatManager, this, enemy);
        }
    }

    internal void GrantWarlockGold(int amount)
    {
        if (Run == null || amount <= 0) return;
        Run.GrantPurpurus(amount);
        combatManager.TimelineLog?.Add(TimelineKind.Purpurus, this, amount);
        combatManager.Touch();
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
