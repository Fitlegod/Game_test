using System;
using System.Collections.Generic;
using UnityEngine;

internal enum TimelineKind
{
    Action, Damage, Block, Heal, Status, RemoveStatus, Draw, Decay, Rewind,
    Curse, MaxHealth, Purpurus, Triplicity, Hidden, NoEffect, Miss, HealthCost
}

internal readonly struct TimelineLine
{
    internal readonly int Time;
    internal readonly TimelineKind Kind;
    internal readonly bool PlayerSide;
    internal readonly StatusEffectType? Status;
    internal readonly string Text;

    internal TimelineLine(int time, TimelineKind kind, bool playerSide, StatusEffectType? status, string text)
    {
        Time = time;
        Kind = kind;
        PlayerSide = playerSide;
        Status = status;
        Text = text;
    }
}

internal readonly struct TimelineBlock
{
    internal readonly int Remaining;
    internal readonly int Lost;
    internal readonly bool Exact;

    internal TimelineBlock(int remaining, int lost, bool exact = true)
    {
        Remaining = remaining;
        Lost = lost;
        Exact = exact;
    }
}

internal sealed class TimelineWriter
{
    internal readonly CombatManager Combat;
    internal readonly int Time;
    internal readonly TimelineForecast Forecast;
    private readonly List<TimelineLine> lines;
    private readonly Combatant actor;
    private readonly string origin;
    private readonly StatusEffectType? tick;
    internal bool HasLines { get; private set; }
    internal int PlayerDecay { get; private set; }

    internal TimelineWriter(CombatManager combat, int time, IScheduledEvent source, List<TimelineLine> lines, TimelineForecast forecast = null)
    {
        Combat = combat;
        Time = time;
        Forecast = forecast;
        this.lines = lines;
        actor = (Combatant)(source as Enemy) ?? combat.player;
        if (source is PeriodicEffectEvent periodic)
        {
            actor = periodic.Applier ?? periodic.Owner;
            origin = periodic.TimelineName;
            tick = periodic.EffectType;
        }
        else if (source is OneShotEvent oneShot)
            origin = oneShot.TimelineName;
    }

    internal int Health(Combatant unit) => Forecast?.Health(unit) ?? (unit != null ? unit.CurrentHP : 0);
    internal int Block(Combatant unit) => Forecast?.Block(unit) ?? (unit != null ? unit.CurrentBlock : 0);
    internal int Maximum(Combatant unit) => Forecast?.Maximum(unit) ?? (unit != null ? unit.maxHP : 0);
    internal float Stacks(Combatant unit, StatusEffectType type) => Forecast?.Stacks(unit, type) ?? (unit != null ? unit.GetStacks(type) : 0f);

    internal void RecordRewind(int time, int amount) => Write(time, TimelineKind.Rewind, Combat.player, amount, actor, null, null, false);

    internal void DescribeHealthHitEffect(Enemy source, Combatant target, AppliedEffectEntry effect)
    {
        HasLines = true;
        string text = Loc.Format("combat.timeline.onHealthHit", Name(source), Name(target), effect.stacks.ToString("0.##"),
            CardTextHelpers.GetGenitiveName(effect.statusType));
        lines.Add(new TimelineLine(Time, TimelineKind.Status, target is Player, effect.statusType, text));
    }

    internal void Add(TimelineKind kind, Combatant target = null, float amount = 0, Combatant source = null,
        StatusEffectType? status = null, string detail = null, bool random = false)
    {
        HasLines = true;
        if (kind == TimelineKind.Decay && target is Player) PlayerDecay += Mathf.RoundToInt(amount);
        if (Forecast != null)
        {
            Forecast.Apply(kind, target, amount, source ?? actor, status ?? tick, random);
            return;
        }
        Write(Time, kind, target, amount, source ?? actor, status ?? tick, detail, random);
    }

    internal float OutgoingDamage(InstantActionEntry action, Combatant source, CardEnchantment enchantment, int strengthScale = 1)
    {
        if (action.exactBase) return action.amount;
        int extra = enchantment == CardEnchantment.Versatility ? Mathf.RoundToInt(Stacks(source, StatusEffectType.Toughness)) : 0;
        return Combatant.OutgoingDamage(action.amount + extra, Mathf.RoundToInt(Stacks(source, StatusEffectType.Strength)) * strengthScale,
            Stacks(source, StatusEffectType.Weak) > 0);
    }

    internal int Instant(InstantActionEntry action, Combatant source, Combatant target,
        CardEnchantment enchantment = CardEnchantment.None, bool random = false, float? elementalBonus = null, int strengthScale = 1,
        float damageScale = 1f)
    {
        int value = action.amount;
        switch (action.kind)
        {
            case InstantActionKind.Damage:
                if ((source is Enemy && target is Player defender && defender.HasTalent(CardData.TalentTrigger.AvoidHit)) ||
                    (source is Player attacker && target is Enemy && attacker.HasTalent(CardData.TalentTrigger.DoubleHit)))
                    Forecast?.MarkUncertain();
                float outgoing = OutgoingDamage(action, source, enchantment, strengthScale) * damageScale;
                value = Combatant.IncomingDamage(outgoing + Stacks(target, StatusEffectType.Glow), Stacks(target, StatusEffectType.Vulnerable) > 0f,
                    (enchantment == CardEnchantment.Power ? 1.3f : 1f) * (1f + (elementalBonus ?? 0f)));
                if (Stacks(target, StatusEffectType.Invulnerable) > 0 || Stacks(target, StatusEffectType.Untouchable) > 0) value = 0;
                Add(TimelineKind.Damage, target, value, source, random: random);
                break;
            case InstantActionKind.Block:
                int bonus = enchantment == CardEnchantment.Versatility ? Mathf.RoundToInt(Stacks(source, StatusEffectType.Strength)) : 0;
                float earth = elementalBonus ?? StatusEffectRules.ElementBonus(Stacks(target, StatusEffectType.Earth));
                value = action.exactBase ? action.amount : Combatant.IncomingBlock(action.amount + bonus, Stacks(target, StatusEffectType.Toughness),
                    Stacks(target, StatusEffectType.Frailty) > 0f, (enchantment == CardEnchantment.Defense ? 1.5f : 1f) * (1f + earth));
                Add(TimelineKind.Block, target, value, source, random: random);
                break;
            case InstantActionKind.Heal:
                value = Mathf.FloorToInt(value * (1f + (elementalBonus ?? 0f)));
                Add(TimelineKind.Heal, target, value, source, random: random);
                break;
            case InstantActionKind.Rewind:
                Add(TimelineKind.Rewind, source, value, source);
                break;
        }
        return value;
    }

    private void Write(int time, TimelineKind kind, Combatant target, float amount, Combatant source,
        StatusEffectType? status, string detail, bool random)
    {
        HasLines = true;
        string from = Name(source);
        string to = random ? Loc.Get("combat.timeline.random") : Name(target);
        string number = amount.ToString("0.##");
        string text = kind switch
        {
            TimelineKind.Damage when status == StatusEffectType.Air => Loc.Format("combat.timeline.airDamage", from, to, number),
            TimelineKind.Damage => Loc.Format("combat.timeline.damage", from, to, number),
            TimelineKind.Miss => Loc.Format("combat.timeline.miss", from, to),
            TimelineKind.Block => Loc.Format("combat.timeline.block", from, to, number),
            TimelineKind.Heal => Loc.Format("combat.timeline.heal", from, to, number),
            TimelineKind.Status when status == StatusEffectType.Strength && amount < 0 =>
                Loc.Format("combat.timeline.lowerStrength", from, to, (-amount).ToString("0.##")),
            TimelineKind.Status => Loc.Format(status == StatusEffectType.Strength ? "combat.timeline.strength" : "combat.timeline.status", from, to, number, Effect(status)),
            TimelineKind.RemoveStatus => Loc.Format("combat.timeline.removeStatus", to, number, Effect(status)),
            TimelineKind.Draw => Loc.Format("combat.timeline.draw", detail ?? number),
            TimelineKind.Decay => Loc.Format(Combat.CurrentEvent != null ? "combat.timeline.decayActual" : "combat.timeline.decay", to, number),
            TimelineKind.Rewind => Loc.Format("combat.timeline.rewind", number),
            TimelineKind.Curse => Loc.Format("combat.timeline.curse", from, to, detail),
            TimelineKind.MaxHealth => Loc.Format("combat.timeline.maxHealth", number),
            TimelineKind.HealthCost => Loc.Format("combat.timeline.healthCost", to, number),
            TimelineKind.Purpurus => Loc.Format("combat.timeline.purpurus", amount > 0 ? "+" + number : number),
            TimelineKind.Triplicity => Loc.Get("combat.timeline.triplicity"),
            TimelineKind.Hidden => Loc.Format("combat.timeline.hidden", from),
            TimelineKind.NoEffect => Loc.Format("combat.timeline.noEffect", from),
            _ => detail ?? Loc.Format("combat.timeline.action", from)
        };
        bool periodicResult = status.HasValue && status != StatusEffectType.Air && kind is TimelineKind.Heal or TimelineKind.Damage;
        string label = origin ?? (periodicResult ? Effect(status) : null);
        if (!string.IsNullOrEmpty(label)) text = Loc.Format("combat.timeline.origin", text, label);
        lines.Add(new TimelineLine(time, kind, target is Player || (target == null && !random && source is Player), status, text));
    }

    private static string Effect(StatusEffectType? status) => status.HasValue ? Loc.Get("effect.name." + status.Value) : "";

    private string Name(Combatant unit)
    {
        if (unit is Player player)
            return player.Run?.Character is RunCharacterData character ? Loc.Get(character.nameKey) : Loc.Get("combat.timeline.player");
        if (unit is Enemy enemy)
        {
            if (enemy.DisplayName is string name) return name;
            for (int i = 0; i < Combat.Enemies.Count; i++)
                if (Combat.Enemies[i] == unit) return Loc.Format("combat.timeline.enemy", i + 1);
        }
        return Loc.Get("combat.timeline.environment");
    }
}

internal static class CombatTimeline
{
    internal static bool IsBlind(CombatManager combat) => HandManager.Instance != null &&
        HandManager.Instance.combatManager == combat && HandManager.Instance.CountCurse(CardData.CurseBehavior.Blindness) > 0;

    internal static void Read(CombatManager combat, int from, int through, List<TimelineLine> lines)
    {
        lines.Clear();
        foreach (var line in combat.TimelineHistory)
            if (line.Time >= from && line.Time <= through) lines.Add(line);
        int knowledge = combat.player?.Knowledge ?? 0;
        foreach (var enemy in combat.Enemies)
            if (knowledge > 0 && !IsBlind(combat))
                foreach (var (time, key) in KnownActions(enemy, knowledge, through))
                    if (time >= from)
                    {
                        var writer = new TimelineWriter(combat, time, enemy, lines);
                        writer.Add(TimelineKind.Action, enemy, detail: Loc.Format("combat.timeline.knowledge",
                            enemy.DisplayName ?? Loc.Get("combat.timeline.enemyGeneric"), Loc.Get(key)));
                    }
        foreach (var ev in combat.TimelineQueue(through))
        {
            if (ev.NextTime < from) continue;
            var writer = new TimelineWriter(combat, ev.NextTime, ev, lines);
            Describe(ev, writer);
            if (!writer.HasLines) writer.Add(TimelineKind.NoEffect, ev as Enemy);
        }
    }

    private static System.Collections.Generic.IEnumerable<(int time, string key)> KnownActions(Enemy enemy, int knowledge, int through)
    {
        if (enemy == null || !enemy.IsPending) yield break;
        bool mist = enemy.Guardian != null && enemy.Guardian.InMist;
        var pattern = mist ? enemy.Guardian.RevealedPattern : enemy.pattern;
        int step = mist ? 0 : pattern.GetNextStepIndex(enemy.CurrentStepIndex);
        long time = enemy.NextTime;
        for (int i = 0; i < knowledge; i++)
        {
            var action = pattern.steps[step];
            time += Mathf.Max(1, action.delaySeconds);
            if (time > through) yield break;
            yield return ((int)time, action.stepNameKey);
            step = pattern.GetNextStepIndex(step);
        }
    }

    internal static int KnowledgeHorizon(CombatManager combat)
    {
        int now = combat.CurrentTime;
        if (IsBlind(combat) || (combat.player?.Knowledge ?? 0) <= 0) return now;
        int furthest = now;
        foreach (var enemy in combat.Enemies)
            foreach (var (time, _) in KnownActions(enemy, combat.player.Knowledge, int.MaxValue))
                furthest = Mathf.Max(furthest, time);
        return furthest;
    }

    internal static void Describe(IScheduledEvent ev, TimelineWriter writer, int enemyStep = -1)
    {
        var forecast = writer.Forecast;
        switch (ev)
        {
            case Enemy enemy:
                if (IsBlind(writer.Combat) || writer.Combat.player?.Knowledge < 0)
                {
                    writer.Add(TimelineKind.Hidden, source: enemy);
                    return;
                }
                int stepIndex = enemyStep < 0 ? enemy.CurrentStepIndex : enemyStep;
                if (enemy.Guardian != null && enemy.Guardian.InMist)
                {
                    writer.Add(TimelineKind.Action, enemy, detail: Loc.Get("enemy.guardian.shift"));
                    return;
                }
                var step = enemy.GetPlannedStep(stepIndex, writer.Health, writer.Maximum, forecast?.StepUseCount(enemy, stepIndex),
                    writer.Block(enemy), writer.Stacks(enemy, StatusEffectType.Strength));
                // После призыва будущие участники ещё неизвестны прогнозу.
                if (step.primaryStep?.summonPrefab != null)
                    writer.Add(TimelineKind.Action, enemy, detail: Loc.Get(step.stepNameKey));
                if (step.usesLimitedStep && step.targets.Count > 0) forecast?.ConsumeStepUse(stepIndex);
                foreach (var target in step.targets)
                {
                    if (target is Player && writer.Time <= writer.Combat.ReplayUntil) continue;
                    DescribeEnemyActions(step.instantActions, enemy, target, writer, step.healthHitEffects, stepIndex);
                    DescribeEnemyEffects(step.appliedEffects, enemy, target, writer);
                    if (forecast == null && target is Player && writer.Health(target) > 0 &&
                        step.primaryStep?.temporaryStatus is CardData statusCard)
                        writer.Add(TimelineKind.Action, target,
                            detail: Loc.Format("combat.timeline.statusCard", statusCard.DisplayName));
                    if (step.curse != null && target is Player && writer.Health(target) > 0)
                    {
                        if (forecast == null) writer.Add(TimelineKind.Curse, target, source: enemy, detail: step.curse.DisplayName);
                        else forecast.CurseReceived();
                    }
                }
                DescribeEnemyActions(step.selfActions, enemy, enemy, writer);
                DescribeEnemyEffects(step.selfEffects, enemy, enemy, writer);
                if (forecast == null && enemy.Guardian != null && !writer.HasLines)
                    writer.Add(TimelineKind.Action, enemy, detail: Loc.Get(step.stepNameKey));
                break;
            case OneShotEvent oneShot when oneShot.DescribeTimeline != null:
                oneShot.DescribeTimeline(writer, oneShot.IsReplay);
                break;
            case PeriodicEffectEvent periodic:
                DescribeTick(periodic, writer);
                break;
            default:
                writer.Add(TimelineKind.Action);
                break;
        }
    }

    private static void DescribeEnemyActions(IReadOnlyList<InstantActionEntry> actions, Enemy enemy, Combatant target, TimelineWriter writer,
        IReadOnlyList<AppliedEffectEntry> healthHitEffects = null, int step = -1)
    {
        bool forecastHitEffects = writer.Forecast != null && healthHitEffects?.Count > 0;
        bool guardianPoison = target is Player && enemy.Guardian != null && enemy.Guardian.HasPoisonOnHit(step);
        bool guardianStun = target is Player && enemy.Guardian != null && enemy.Guardian.HasStunOnBlock(step);
        foreach (var action in actions)
            for (int hit = 0; hit < action.hitCount; hit++)
            {
                int before = writer.Health(target);
                if (before <= 0) break;
                int block = writer.Block(target);
                writer.Instant(action, enemy, target);
                if (writer.Forecast == null || action.kind != InstantActionKind.Damage) continue;
                if (writer.Health(target) < before)
                {
                    if (forecastHitEffects) DescribeEnemyEffects(healthHitEffects, enemy, target, writer);
                    if (guardianPoison && writer.Health(target) > 0)
                        writer.Add(TimelineKind.Status, target, 2, enemy, StatusEffectType.Poison);
                }
                else if (guardianStun && writer.Block(target) < block)
                    writer.Forecast.MarkUncertain();
            }
        if (writer.Forecast != null) return;
        if (healthHitEffects != null)
            foreach (var effect in healthHitEffects)
                writer.DescribeHealthHitEffect(enemy, target, effect);
        if (guardianPoison)
            writer.DescribeHealthHitEffect(enemy, target, new AppliedEffectEntry { statusType = StatusEffectType.Poison, stacks = 2 });
        if (guardianStun)
            writer.Add(TimelineKind.Action, target, source: enemy, detail: Loc.Get("enemy.guardian.stunOnBlock"));
    }

    private static void DescribeEnemyEffects(IReadOnlyList<AppliedEffectEntry> effects, Enemy enemy, Combatant target, TimelineWriter writer)
    {
        foreach (var effect in effects)
            if (writer.Health(target) > 0) writer.Add(TimelineKind.Status, target, effect.stacks, enemy, effect.statusType);
    }

    private static void DescribeTick(PeriodicEffectEvent tick, TimelineWriter writer)
    {
        if (tick.DescribeTimeline != null)
        {
            tick.DescribeTimeline(writer);
            return;
        }
        Combatant owner = tick.Owner;
        if (tick.Priority == EventGroup.Environment && owner is Player player)
        {
            int amount = Mathf.Max(0, writer.Combat.PlayerBlockDecayAt(writer.Time, player));
            writer.Add(TimelineKind.Decay, player, amount);
            return;
        }
        if (owner == null)
        {
            writer.Add(TimelineKind.Draw, writer.Combat.player, 1);
            return;
        }
        if (!tick.EffectType.HasValue)
        {
            writer.Add(TimelineKind.Action, owner);
            return;
        }
        var status = tick.EffectType.Value;
        int stacks = Mathf.RoundToInt(writer.Stacks(owner, status));
        if (status == StatusEffectType.Regen)
            writer.Add(TimelineKind.Heal, owner, stacks, status: status);
        if (StatusEffectRules.IsDamageOverTime(status))
            writer.Add(TimelineKind.Damage, owner, writer.Stacks(owner, StatusEffectType.Invulnerable) > 0 ? 0 : stacks + writer.Stacks(owner, StatusEffectType.Glow), status: status);
        if (status != StatusEffectType.Bleeding)
            writer.Add(TimelineKind.RemoveStatus, owner, 1, status: status);
    }
}

internal sealed class TimelineForecast
{
    private sealed class Unit
    {
        internal int Hp;
        internal int MaxHp;
        internal int Block;
        internal readonly Dictionary<StatusEffectType, float> Effects = new Dictionary<StatusEffectType, float>();

        internal Unit(Combatant actor)
        {
            Hp = actor.CurrentHP;
            MaxHp = actor.maxHP;
            Block = actor.CurrentBlock;
            foreach (StatusEffectType effect in Enum.GetValues(typeof(StatusEffectType)))
            {
                float value = actor.GetStacks(effect);
                if (value != 0f) Effects.Add(effect, value);
            }
        }
    }

    private sealed class Beat
    {
        internal IScheduledEvent Event;
        internal int Time;
        internal int Step;
        internal bool Original;
        internal int Serial;
        internal Dictionary<int, int> StepUses;
    }

    private readonly CombatManager combat;
    private readonly int through;
    private readonly Dictionary<Combatant, Unit> units = new Dictionary<Combatant, Unit>();
    private readonly List<Beat> queue = new List<Beat>();
    private Beat playing;
    private int serial;
    private int lost;
    private bool exact = true;
    internal void MarkUncertain() => exact = false;

    internal int StepUseCount(Enemy enemy, int stepIndex) => enemy.StepUseCount(stepIndex) + SimulatedStepUses(stepIndex);

    internal void ConsumeStepUse(int stepIndex)
    {
        playing.StepUses ??= new Dictionary<int, int>();
        playing.StepUses[stepIndex] = SimulatedStepUses(stepIndex) + 1;
    }

    private int SimulatedStepUses(int stepIndex) => playing.StepUses != null && playing.StepUses.TryGetValue(stepIndex, out int uses) ? uses : 0;

    private TimelineForecast(CombatManager combat, int through)
    {
        this.combat = combat;
        this.through = through;
        units.Add(combat.player, new Unit(combat.player));
        foreach (var enemy in combat.Enemies)
            if (enemy != null) units.Add(enemy, new Unit(enemy));
        foreach (var ev in combat.TimelineQueue(through))
            queue.Add(new Beat { Event = ev, Time = ev.NextTime, Step = (ev as Enemy)?.CurrentStepIndex ?? -1, Original = true, Serial = serial++ });
    }

    internal static TimelineBlock At(CombatManager combat, int time)
    {
        if (time <= combat.CurrentTime)
        {
            if (combat.TimelineBlocks.TryGetValue(time, out var saved))
                return time == combat.CurrentTime && combat.player != null ? new TimelineBlock(combat.player.CurrentBlock, saved.Lost) : saved;
            if (time == combat.CurrentTime && combat.player != null) return new TimelineBlock(combat.player.CurrentBlock, 0);
            return new TimelineBlock(0, 0, false);
        }
        if (combat.player == null || combat.IsOver) return new TimelineBlock(0, 0, false);
        return new TimelineForecast(combat, time).Run();
    }

    private TimelineBlock Run()
    {
        while (exact && queue.Count > 0 && Health(combat.player) > 0 && BattleCanContinue())
        {
            int best = 0;
            var order = Key(queue[0]);
            for (int i = 1; i < queue.Count; i++)
            {
                var candidate = Key(queue[i]);
                int cmp = candidate.CompareTo(order);
                if (cmp < 0 || (cmp == 0 && queue[i].Serial < queue[best].Serial))
                {
                    best = i;
                    order = candidate;
                }
            }

            playing = queue[best];
            queue.RemoveAt(best);
            if (playing.Time > through) break;
            var ev = playing.Event;
            var owner = ev as Combatant ?? (ev as PeriodicEffectEvent)?.Owner;
            if (owner != null && Health(owner) <= 0) continue;
            if (ev is PeriodicEffectEvent tick && tick.EffectType is StatusEffectType status && Stacks(owner, status) <= 0) continue;

            var writer = new TimelineWriter(combat, playing.Time, ev, null, this);
            CombatTimeline.Describe(ev, writer, playing.Step);
            if (ev is Enemy enemy && Health(enemy) > 0)
            {
                playing.Step = enemy.pattern.GetNextStepIndex(playing.Step);
                ScheduleAgain(Mathf.Max(1, enemy.pattern.steps[playing.Step].delaySeconds));
            }
            else if (ev is PeriodicEffectEvent periodic && !periodic.RunOnce && (owner == null || Health(owner) > 0) &&
                (!periodic.EffectType.HasValue || Stacks(owner, periodic.EffectType.Value) > 0))
                ScheduleAgain(Mathf.Max(1, periodic.Interval));
        }
        return new TimelineBlock(units[combat.player].Block, lost, exact);
    }

    private bool BattleCanContinue()
    {
        if (combat.Enemies.Count == 0) return true;
        foreach (var enemy in combat.Enemies)
            if (Health(enemy) > 0) return true;
        return false;
    }

    private void ScheduleAgain(int interval)
    {
        playing.Original = false;
        playing.Time += interval;
        if (playing.Time <= through) queue.Add(playing);
    }

    private CombatManager.OrderKey Key(Beat beat)
    {
        var key = combat.TimelineOrder(beat.Event, beat.Time, beat.Original);
        if (beat.Event is not PeriodicEffectEvent regen || regen.EffectType != StatusEffectType.Regen)
            return key;

        foreach (var other in queue)
        {
            if (other.Time != beat.Time || other.Event is not PeriodicEffectEvent damage ||
                damage.Owner != regen.Owner || damage.EffectType is not StatusEffectType type ||
                !StatusEffectRules.IsDamageOverTime(type) || Stacks(damage.Owner, type) <= 0) continue;
            var candidate = combat.TimelineOrder(other.Event, other.Time, other.Original);
            if (candidate.CompareTo(key) < 0) key = candidate;
        }
        var fields = key.Fields;
        fields.Item8 = 0;
        return new CombatManager.OrderKey(fields);
    }

    internal int Health(Combatant actor) => actor != null && units.TryGetValue(actor, out var unit) ? unit.Hp : 0;
    internal int Maximum(Combatant actor) => actor != null && units.TryGetValue(actor, out var unit) ? unit.MaxHp : 0;
    internal float Stacks(Combatant actor, StatusEffectType type) =>
        actor != null && units.TryGetValue(actor, out var unit) && unit.Effects.TryGetValue(type, out var stacks) ? stacks : 0f;

    internal int Block(Combatant actor) => actor != null && units.TryGetValue(actor, out var unit) ? unit.Block : 0;

    internal bool EnemyActsAt(Enemy enemy, int time) => queue.Exists(beat => ReferenceEquals(beat.Event, enemy) && beat.Time == time);

    internal void CurseReceived()
    {
        // Чётки меняют здоровье и могут повлиять на цель следующих действий.
        if (combat.player.HasRelic(RelicId.CursedRosary) || combat.player.HasRelic(RelicId.SilverRosary)) exact = false;
    }

    internal void Apply(TimelineKind kind, Combatant target, float amount, Combatant source, StatusEffectType? status, bool random)
    {
        if (random || kind is TimelineKind.Hidden or TimelineKind.Action or TimelineKind.Rewind)
        {
            exact = false;
            return;
        }
        if (target == null || !units.TryGetValue(target, out var unit) || unit.Hp <= 0) return;
        if (source != target && Stacks(target, StatusEffectType.Untouchable) > 0 &&
            kind is TimelineKind.Block or TimelineKind.Heal or TimelineKind.Status) return;
        int n = Mathf.RoundToInt(amount);
        switch (kind)
        {
            case TimelineKind.Block:
                unit.Block += n;
                break;
            case TimelineKind.Decay:
                int removed = Mathf.Min(unit.Block, n);
                unit.Block -= removed;
                if (target is Player && playing.Time == through) lost += removed;
                break;
            case TimelineKind.Damage:
                Damage(target, n, source, status == StatusEffectType.Poison);
                break;
            case TimelineKind.Heal:
                if (n > 0 && target is Player healer && healer.HasRelic(RelicId.HerbalBandages)) n++;
                int restored = Mathf.Min(unit.MaxHp, unit.Hp + n) - unit.Hp;
                unit.Hp += restored;
                if (restored > 0 && unit.Effects.TryGetValue(StatusEffectType.Glow, out float glow))
                    unit.Effects[StatusEffectType.Glow] = Mathf.Max(0, glow - restored);
                if (restored > 0 && unit.Effects.TryGetValue(StatusEffectType.Bleeding, out float bleeding))
                    unit.Effects[StatusEffectType.Bleeding] = Mathf.Max(0, bleeding - restored);
                break;
            case TimelineKind.MaxHealth:
                unit.MaxHp += n;
                break;
            case TimelineKind.HealthCost:
                unit.Hp = Mathf.Max(0, unit.Hp - n);
                break;
            case TimelineKind.Status when status.HasValue:
                if (status.Value == StatusEffectType.Stun)
                {
                    if (target is Enemy enemy) DelayEnemy(enemy, n);
                    break;
                }
                float before = Stacks(target, status.Value);
                float after = before + amount;
                unit.Effects[status.Value] = StatusEffectRules.IsElement(status.Value) ? Mathf.Max(0f, after) : after;
                if (before <= 0f && after > 0f && HasNoTick(target, status.Value) &&
                    StatusEffectRules.TryGetPeriodicBehavior(status.Value, out int interval, out _))
                {
                    var tick = new PeriodicEffectEvent(playing.Time, interval, null, target, source, effectType: status);
                    if (tick.NextTime <= through) queue.Add(new Beat { Event = tick, Time = tick.NextTime, Serial = serial++ });
                }
                break;
            case TimelineKind.RemoveStatus when status.HasValue:
                unit.Effects[status.Value] = Mathf.Max(0f, Stacks(target, status.Value) - amount);
                break;
        }
    }

    private bool HasNoTick(Combatant owner, StatusEffectType effect)
    {
        if (playing.Event is PeriodicEffectEvent current && current.Owner == owner && current.EffectType == effect) return false;
        return !queue.Exists(beat => beat.Event is PeriodicEffectEvent tick && tick.Owner == owner && tick.EffectType == effect);
    }

    private void DelayEnemy(Enemy enemy, int seconds)
    {
        if (ReferenceEquals(playing.Event, enemy)) playing.Time += seconds;
        else
            foreach (var beat in queue)
                if (ReferenceEquals(beat.Event, enemy)) beat.Time += seconds;
    }

    private void Damage(Combatant target, int amount, Combatant source, bool bypassBlock)
    {
        if (Stacks(target, StatusEffectType.Invulnerable) > 0 || Stacks(target, StatusEffectType.Untouchable) > 0 || amount <= 0) return;
        var unit = units[target];
        int absorbed = bypassBlock ? 0 : Mathf.Min(unit.Block, amount);
        unit.Block -= absorbed;
        if (unit.Effects.TryGetValue(StatusEffectType.Glow, out float glow) && glow > 0)
            unit.Effects[StatusEffectType.Glow] = Mathf.Max(0, glow - 1);
        int remaining = Mathf.Max(0, unit.Hp - amount + absorbed);
        var guardian = (target as Enemy)?.Guardian;
        if (guardian != null && guardian.HealthFloor > 0 && remaining <= guardian.HealthFloor)
            MarkUncertain();
        unit.Hp = remaining;
        if (absorbed == amount && source is Enemy && target is Player player && player.HasRelic(RelicId.SpikedShield))
            Damage(source, 4, player, false);
    }
}
