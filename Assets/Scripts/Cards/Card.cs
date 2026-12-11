using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

public class Card : MonoBehaviour, IPointerClickHandler
{
    private const int SectionActions = 0;
    private const int SectionEffects = 1;
    private const int SectionParryActions = 2;
    private const int SectionParryEffects = 3;
    private const int SectionElementActions = 4;
    private const int SectionElementEffects = 5;

    private sealed class ElementalCast
    {
        internal float Fire, Earth, Water, Air;
        internal bool ConditionMet;
        internal List<(Enemy enemy, float outgoing)> PrimaryHits;
        internal List<(Enemy enemy, float outgoing)> AirStrikes;
    }
    private int? drawnCastTime;
    private int? drawnEffectDelay;
    public CardInstance instance;
    public CombatManager combatManager;
    public CardData data => instance.data;

    public void Initialize(CardInstance card, CombatManager combat, System.Random timingRandom = null)
    {
        instance = card;
        combatManager = combat;
        if (card.Enchantment == CardEnchantment.Strangeness)
        {
            if (timingRandom == null) throw new System.ArgumentNullException(nameof(timingRandom));
            drawnCastTime = timingRandom.Next(4);
            drawnEffectDelay = timingRandom.Next(4);
        }
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left) TargetSelectionManager.Instance.SelectCard(this);
    }

    public bool RequiresTarget => HasEnemyTarget(data) || HasElementalEnemyTarget(data.elementalCondition) ||
        (instance.HasBlockEquality && data.GivesBlock);

    public int CastTime => (drawnCastTime ?? instance.CastTime) + (HandManager.Instance != null
        ? HandManager.Instance.CountCurse(CardData.CurseBehavior.Restrained) : 0);
    public int EffectDelay => drawnEffectDelay ?? data.effectDelaySeconds;

    // Цель-враг (выбранный) в любом из четырёх списков, включая Парирование
    private static bool HasEnemyTarget(CardData d) =>
        d.instantActions.Exists(a => a.targetTag == EffectTargetTag.Enemy) ||
        d.appliedEffects.Exists(e => e.targetTag == EffectTargetTag.Enemy) ||
        d.parryActions.Exists(a => a.targetTag == EffectTargetTag.Enemy) ||
        d.parryEffects.Exists(e => e.targetTag == EffectTargetTag.Enemy);

    private static bool HasElementalEnemyTarget(CardData.ElementalCondition condition) => condition.Enabled &&
        (condition.actions.Exists(action => action.targetTag == EffectTargetTag.Enemy) ||
         condition.effects.Exists(effect => effect.targetTag == EffectTargetTag.Enemy));

    private static InstantActionEntry ElementalBaseAction(InstantActionEntry action, bool hitsAllEnemies) =>
        hitsAllEnemies && action.kind == InstantActionKind.Damage &&
        action.targetTag is EffectTargetTag.Enemy or EffectTargetTag.RandomEnemy
            ? action.AgainstAllEnemies() : action;

    // Парирование использует снимок действующих врагов до эффектов и цели, выбранные обычными эффектами.
    private static Enemy FindParriedEnemy(
        CardData data,
        List<Enemy> actingEnemies,
        Combatant chosenTarget,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets)
    {
        // Приоритет 1: явно выбранный враг.
        if (HasEnemyTarget(data))
            return actingEnemies.FirstOrDefault(e => e == chosenTarget);

        // Приоритет 2: AllEnemies — достаточно любого действующего врага.
        bool hasAllEnemies =
            data.instantActions.Any(a => a.targetTag == EffectTargetTag.AllEnemies) ||
            data.appliedEffects.Any(e => e.targetTag == EffectTargetTag.AllEnemies) ||
            data.parryActions.Any(a => a.targetTag == EffectTargetTag.AllEnemies) ||
            data.parryEffects.Any(e => e.targetTag == EffectTargetTag.AllEnemies);

        if (hasAllEnemies)
            return actingEnemies.FirstOrDefault();

        // Приоритет 3: RandomEnemy — только если случайный выбор карты
        // действительно затронул хотя бы одного действующего врага.
        bool hasRandomEnemy =
            data.instantActions.Any(a => a.targetTag == EffectTargetTag.RandomEnemy) ||
            data.appliedEffects.Any(e => e.targetTag == EffectTargetTag.RandomEnemy);

        if (hasRandomEnemy)
        {
            var selectedTargets = new HashSet<Enemy>();

            if (randomTargets != null)
            {
                foreach (var pair in randomTargets)
                    if (pair.Key.section == SectionActions || pair.Key.section == SectionEffects)
                        if (pair.Value != null)
                            selectedTargets.Add(pair.Value);
            }

            return actingEnemies.FirstOrDefault(e => selectedTargets.Contains(e));
        }

        // Нет специальных тегов целей — достаточно любого действующего врага.
        return actingEnemies.FirstOrDefault();
    }

    public bool IsValidTarget(Combatant target) => target is Enemy && target.CurrentHP > 0; // мёртвый враг остаётся в списке (оживает при откате), но целью не бывает

    internal bool RequiresElementChoice => data.cardType == CardType.Power && data.talentEffect.RequiresElement;

    public void Play(Combatant target, StatusEffectType? chosenElement = null)
    {
        if (RequiresElementChoice && (!chosenElement.HasValue || !StatusEffectRules.IsElement(chosenElement.Value))) return;
        // Событие не держит ссылку на this: объект карты уничтожается сразу,
        // а эффект может сработать позже.
        CardInstance playedInstance = instance;
        CombatManager cm = combatManager;
        int castTime = CastTime;
        var hand = HandManager.Instance;
        if (cm.player != null && hand != null && !hand.BeforePlay(this, cm.player)) return;
        CardData playedData = playedInstance.data;
        int effectTime = cm.CurrentTime + EffectDelay;
        int repeats = cm.player != null && cm.player.ConsumeTriplicity() ? 3 : 1;
        if (playedInstance.Enchantment == CardEnchantment.Duality) repeats *= 2;
        for (int i = 0; i < repeats; i++)
            ScheduleEffect(cm, effectTime, playedInstance, playedData, target, chosenElement);

        if (HandManager.Instance != null)
            HandManager.Instance.RemoveFromHand(this);

        bool singleUse = (playedInstance.EffectiveProperties & CardPropertyFlags.SingleUse) != 0;
        cm.RaiseCardPlayed(playedInstance, target);
        if (singleUse) cm.player?.Run?.RemoveCard(playedInstance);
        cm.AdvanceTime(castTime);
        cm.RaiseCastSeconds(castTime);
        cm.ResolveUpTo();

        if (!singleUse && HandManager.Instance != null)
            HandManager.Instance.deckManager.Discard(playedInstance,
                forceExhaust: playedData.cardType == CardType.Power);
    }

    private static void ScheduleEffect(CombatManager cm, int effectTime, CardInstance playedInstance, CardData playedData,
        Combatant target, StatusEffectType? chosenElement)
    {
        // Числа первого срабатывания сохраняются для повтора после отката.
        var memo = new Dictionary<(int section, int entry, int hit, Combatant target), float>();

        // Случайные цели сохраняются отдельно от чисел.
        // Наличие ключа означает, что выбор уже состоялся, даже если значение null.
        var randomTargets = new Dictionary<(int section, int entry, int hit), Enemy>();
        var elements = new ElementalCast();

        cm.RegisterScheduledEvent(new OneShotEvent(
            cm,
            effectTime,
            priority: EventGroup.Player,
            isReplay => ResolveEffects(
                playedData,
                cm,
                target,
                isReplay,
                memo,
                playedInstance,
                randomTargets,
                elements,
                chosenElement))
        {
            TimelineName = playedData.DisplayName,
            DescribeTimeline = (writer, isReplay) => DescribeTimeline(writer, playedInstance, playedData, target, isReplay, elements)
        });
    }

    private static void DescribeTimeline(TimelineWriter writer, CardInstance card, CardData data, Combatant chosen,
        bool replay, ElementalCast original)
    {
        var player = writer.Combat.player;
        if (replay && writer.Forecast != null)
        {
            writer.Add(TimelineKind.Action, player);
            return;
        }

        int bonus = card.EffectBonus;
        var enchantment = card.Enchantment;
        var talent = data.talentEffect;
        if (!replay && data.cardType == CardType.Power && talent.trigger != CardData.TalentTrigger.None)
        {
            if (talent.selfDamage > 0)
                writer.Add(TimelineKind.Damage, player,
                    writer.Stacks(player, StatusEffectType.Invulnerable) > 0f ? 0 : talent.selfDamage + bonus);
            if (talent.UsesChance) writer.Forecast?.MarkUncertain();
        }
        bool damageEquality = enchantment == CardEnchantment.DamageEquality && !replay;
        var condition = data.elementalCondition;
        bool elemental = replay ? original.ConditionMet : condition.Enabled && writer.Stacks(player, condition.type) >= condition.cost;
        float fire = replay ? original.Fire : StatusEffectRules.ElementBonus(writer.Stacks(player, StatusEffectType.Fire));
        float earth = replay ? original.Earth : StatusEffectRules.ElementBonus(writer.Stacks(player, StatusEffectType.Earth));
        float water = replay ? original.Water : StatusEffectRules.ElementBonus(writer.Stacks(player, StatusEffectType.Water));
        float air = StatusEffectRules.ElementBonus(writer.Stacks(player, StatusEffectType.Air));
        var airTriggers = !replay && air > 0 ? new List<(Combatant target, float outgoing)>() : null;
        var parryCandidates = data.parryActions.Count > 0 || data.parryEffects.Count > 0
            ? writer.Combat.Enemies.Where(enemy => writer.Health(enemy) > 0 && (writer.Forecast?.EnemyActsAt(enemy, writer.Time)
                ?? (enemy.IsPending && enemy.NextTime == writer.Time))).ToList() : null;

        DescribeActions(data.instantActions, elemental && condition.damageToAllEnemies);
        DescribeEffects(data.appliedEffects);
        if (!replay && data.drawCardsOnPlay > 0)
            for (int i = 0; i < data.drawCardsOnPlay + bonus; i++) writer.Add(TimelineKind.Draw, player, 1);

        if (parryCandidates != null && FindParriedEnemy(data, parryCandidates, chosen, null) != null)
        {
            DescribeActions(data.parryActions);
            DescribeEffects(data.parryEffects);
        }
        else if (parryCandidates?.Count > 0 && (data.instantActions.Exists(a => a.targetTag == EffectTargetTag.RandomEnemy) ||
            data.appliedEffects.Exists(e => e.targetTag == EffectTargetTag.RandomEnemy)))
            writer.Add(TimelineKind.Action, player, detail: Loc.Get("combat.timeline.parryUnknown"));

        if (elemental)
        {
            DescribeActions(condition.actions);
            DescribeEffects(condition.effects);
        }
        if (airTriggers != null)
        {
            foreach (var hit in airTriggers)
            {
                var living = writer.Combat.Enemies.Where(enemy => writer.Health(enemy) > 0).Take(2).ToArray();
                if (living.Length == 0) break;
                Enemy target = living.Length == 1 ? living[0] : null;
                int value = writer.Stacks(target, StatusEffectType.Invulnerable) > 0 ? 0 :
                    Combatant.IncomingDamage(hit.outgoing * air, writer.Stacks(target, StatusEffectType.Vulnerable) > 0, 1f);
                writer.Add(TimelineKind.Damage, target, value, player, StatusEffectType.Air, random: target == null);
            }
        }
        if (replay && original.AirStrikes != null)
        {
            foreach (var strike in original.AirStrikes)
            {
                if (writer.Health(strike.enemy) <= 0) continue;
                int value = writer.Stacks(strike.enemy, StatusEffectType.Invulnerable) > 0 ? 0 :
                    Combatant.IncomingDamage(strike.outgoing, writer.Stacks(strike.enemy, StatusEffectType.Vulnerable) > 0, 1f);
                writer.Add(TimelineKind.Damage, strike.enemy, value, player, StatusEffectType.Air);
            }
        }
        if (!replay && elemental) writer.Add(TimelineKind.RemoveStatus, player, condition.cost, player, condition.type);

        var rewind = data.instantActions.Find(action => action.kind == InstantActionKind.Rewind);
        if (!replay && rewind != null) writer.Instant(rewind.WithNumericBonus(bonus), player, player);

        IEnumerable<Combatant> Targets(EffectTargetTag tag)
        {
            switch (tag)
            {
                case EffectTargetTag.Player: return new Combatant[] { player };
                case EffectTargetTag.Enemy: return chosen != null ? new[] { chosen } : System.Array.Empty<Combatant>();
                case EffectTargetTag.AllEnemies: return writer.Combat.Enemies;
                case EffectTargetTag.RandomEnemy:
                    var living = writer.Combat.Enemies.Where(e => writer.Health(e) > 0).Take(2).ToArray();
                    if (living.Length == 1) return living;
                    if (living.Length > 1) return new Combatant[] { null };
                    break;
            }
            return System.Array.Empty<Combatant>();
        }

        void DescribeActions(List<InstantActionEntry> actions, bool hitsAllEnemies = false)
        {
            foreach (var original in actions)
            {
                if (original.kind == InstantActionKind.Rewind) continue;
                var action = ElementalBaseAction(original.WithNumericBonus(bonus), hitsAllEnemies);
                foreach (var target in Targets(action.targetTag))
                    for (int hit = 0; hit < action.hitCount; hit++)
                    {
                        if ((target != null && writer.Health(target) <= 0) || (replay && target is Player)) continue;
                        int before = writer.Health(target);
                        float? elementalBonus = action.kind switch
                        {
                            InstantActionKind.Damage => fire,
                            InstantActionKind.Block when target is Player => earth,
                            InstantActionKind.Heal => water,
                            _ => null
                        };
                        int value = writer.Instant(action, player, target, enchantment, target == null, elementalBonus);
                        if (airTriggers != null && action.kind == InstantActionKind.Damage &&
                            (target is Enemy || target == null) && value > 0 && !airTriggers.Exists(entry => entry.target == target))
                            airTriggers.Add((target, writer.OutgoingDamage(action, player, enchantment)));
                        if (enchantment == CardEnchantment.BlockEquality && action.kind == InstantActionKind.Block &&
                            target is Player && writer.Health(chosen) > 0)
                            writer.Add(TimelineKind.Damage, chosen, value, player);
                        if (!damageEquality || action.kind != InstantActionKind.Damage || target is not Enemy) continue;
                        int dealt = writer.Forecast != null ? before - writer.Health(target) : Mathf.Min(before, Mathf.Max(0, value - target.CurrentBlock));
                        if (dealt <= 0) continue;
                        writer.Add(TimelineKind.Block, player, dealt, player);
                        damageEquality = false;
                    }
            }
        }

        void DescribeEffects(List<AppliedEffectEntry> effects)
        {
            foreach (var effect in effects)
                foreach (var target in Targets(effect.targetTag))
                    if ((target == null || writer.Health(target) > 0) && !(replay && target is Player))
                        writer.Add(TimelineKind.Status, target, effect.stacks + bonus, player, effect.statusType, random: target == null);
        }
    }

    public static void ApplyAllEffects(
        CardData data,
        CombatManager combatManager,
        Combatant chosenTarget,
        bool isReplay = false,
        Dictionary<(int section, int entry, int hit, Combatant target), float> memo = null,
        CardInstance card = null,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets = null)
        => ResolveEffects(data, combatManager, chosenTarget, isReplay, memo, card, randomTargets, new ElementalCast());

    private static void ResolveEffects(
        CardData data,
        CombatManager combatManager,
        Combatant chosenTarget,
        bool isReplay,
        Dictionary<(int section, int entry, int hit, Combatant target), float> memo,
        CardInstance card,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets,
        ElementalCast elements,
        StatusEffectType? chosenElement = null)
    {
        // Снимок действующих врагов делается до любых эффектов карты.
        int t = combatManager.CurrentEventTime;
        var actingEnemies = data.parryActions.Count > 0 || data.parryEffects.Count > 0
            ? combatManager.Enemies.Where(e => e.CurrentHP > 0 && e.IsPending && e.NextTime == t).ToList()
            : null;

        InstantActionEntry rewind = null;
        int effectBonus = card?.EffectBonus ?? 0;
        var enchantment = card?.Enchantment ?? CardEnchantment.None;
        bool grantDamageEquality = enchantment == CardEnchantment.DamageEquality && !isReplay;
        var player = combatManager.player;
        var condition = data.elementalCondition;
        if (!isReplay)
        {
            elements.Fire = StatusEffectRules.ElementBonus(player.GetStacks(StatusEffectType.Fire));
            elements.Earth = StatusEffectRules.ElementBonus(player.GetStacks(StatusEffectType.Earth));
            elements.Water = StatusEffectRules.ElementBonus(player.GetStacks(StatusEffectType.Water));
            elements.Air = StatusEffectRules.ElementBonus(player.GetStacks(StatusEffectType.Air));
            elements.ConditionMet = condition.Enabled && player.GetStacks(condition.type) >= condition.cost;
            if (elements.Air > 0f) elements.PrimaryHits = new List<(Enemy, float)>();
        }

        // Сначала обычные разовые действия.
        for (int i = 0; i < data.instantActions.Count; i++)
        {
            var action = ElementalBaseAction(data.instantActions[i].WithNumericBonus(effectBonus),
                elements.ConditionMet && condition.damageToAllEnemies);

            if (action.kind == InstantActionKind.Rewind)
            {
                if (rewind == null)
                    rewind = action;
                continue;
            }

            grantDamageEquality = ApplyAction(
                action,
                SectionActions,
                i,
                combatManager,
                chosenTarget,
                isReplay,
                memo,
                randomTargets,
                enchantment, grantDamageEquality, elements);
        }

        // Затем обычные накладываемые эффекты.
        for (int i = 0; i < data.appliedEffects.Count; i++)
        {
            ApplyEffect(
                data.appliedEffects[i],
                SectionEffects,
                i,
                combatManager,
                chosenTarget,
                isReplay,
                randomTargets, effectBonus);
        }

        if (!isReplay && data.drawCardsOnPlay > 0 && HandManager.Instance != null)
            for (int i = 0; i < data.drawCardsOnPlay + effectBonus; i++)
                HandManager.Instance.TryDrawToHand();

        // Проверка Парирования использует снимок врагов и уже сделанные случайные выборы.
        Enemy parried = actingEnemies != null ? FindParriedEnemy(data, actingEnemies, chosenTarget, randomTargets) : null;

        if (parried != null)
        {
            combatManager.RaiseParry(card, parried);

            for (int i = 0; i < data.parryActions.Count; i++)
            {
                var action = data.parryActions[i].WithNumericBonus(effectBonus);

                if (action.kind == InstantActionKind.Rewind)
                    continue;

                grantDamageEquality = ApplyAction(
                    action,
                    SectionParryActions,
                    i,
                    combatManager,
                    chosenTarget,
                    isReplay,
                    memo,
                    randomTargets,
                    enchantment, grantDamageEquality, elements);
            }

            for (int i = 0; i < data.parryEffects.Count; i++)
            {
                ApplyEffect(
                    data.parryEffects[i],
                    SectionParryEffects,
                    i,
                    combatManager,
                    chosenTarget,
                    isReplay,
                    randomTargets, effectBonus);
            }
        }

        if (elements.ConditionMet)
        {
            for (int i = 0; i < condition.actions.Count; i++)
            {
                var action = condition.actions[i].WithNumericBonus(effectBonus);
                if (action.kind == InstantActionKind.Rewind) continue;
                grantDamageEquality = ApplyAction(action, SectionElementActions, i, combatManager, chosenTarget,
                    isReplay, memo, randomTargets, enchantment, grantDamageEquality, elements);
            }
            for (int i = 0; i < condition.effects.Count; i++)
                ApplyEffect(condition.effects[i], SectionElementEffects, i, combatManager, chosenTarget,
                    isReplay, randomTargets, effectBonus);
        }

        if (!isReplay && elements.PrimaryHits?.Count > 0)
        {
            elements.AirStrikes = new List<(Enemy, float)>(elements.PrimaryHits.Count);
            foreach (var primary in elements.PrimaryHits)
            {
                var destination = GetRandomTarget(combatManager, null, default);
                if (destination == null) break;
                var strike = (destination, primary.outgoing * elements.Air);
                elements.AirStrikes.Add(strike);
                ApplyAirStrike(strike);
            }
            elements.PrimaryHits = null;
        }
        else if (isReplay && elements.AirStrikes != null)
        {
            foreach (var strike in elements.AirStrikes) ApplyAirStrike(strike);
        }

        if (!isReplay && elements.ConditionMet)
        {
            float spent = player.GetStacks(condition.type);
            player.RemoveStacks(condition.type, condition.cost);
            spent -= player.GetStacks(condition.type);
            if (spent > 0 && player.RollTalent(CardData.TalentTrigger.RefundElement))
                player.AddEffectStacks(condition.type, spent, player);
        }

        if (!isReplay && combatManager.player != null)
            combatManager.player.ActivateTalent(card, chosenElement);

        // Откат остаётся последним действием карты и не повторяется.
        if (rewind != null && !isReplay)
            rewind.Apply(combatManager, combatManager.player, combatManager.player);

        void ApplyAirStrike((Enemy enemy, float outgoing) strike)
        {
            if (strike.enemy.CurrentHP > 0)
                strike.enemy.TakeDamage(strike.enemy.ApplyIncomingDamageModifiers(strike.outgoing), player, StatusEffectType.Air);
        }
    }

    private static bool ApplyAction(
        InstantActionEntry action,
        int section,
        int entryIndex,
        CombatManager combatManager,
        Combatant chosenTarget,
        bool isReplay,
        Dictionary<(int section, int entry, int hit, Combatant target), float> memo,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets,
        CardEnchantment enchantment,
        bool grantDamageEquality,
        ElementalCast elements)
    {
        if (action.targetTag == EffectTargetTag.RandomEnemy)
        {
            // Для RandomEnemy новая цель выбирается перед каждым попаданием.
            for (int hit = 0; hit < action.hitCount; hit++)
            {
                var target = GetRandomTarget(combatManager, randomTargets, (section, entryIndex, hit));
                if (target != null) ApplyHit(target, hit);
            }
        }
        else
        {
            foreach (var target in ResolveTargets(combatManager, action.targetTag, chosenTarget))
                for (int hit = 0; hit < action.hitCount; hit++) ApplyHit(target, hit);
        }
        return grantDamageEquality;

        void ApplyHit(Combatant target, int hit)
        {
            if (target.CurrentHP <= 0) return;
            var key = (section, entryIndex, hit, target);
            float? remembered = isReplay && memo != null && memo.TryGetValue(key, out float previous)
                ? previous : (float?)null;
            bool blockEquality = enchantment == CardEnchantment.BlockEquality && action.kind == InstantActionKind.Block && target is Player;
            if (isReplay && target is Player)
            {
                if (blockEquality && remembered > 0) chosenTarget?.TakeDamage((int)remembered.Value, combatManager.player);
                return;
            }

            int before = target.CurrentHP;
            int block = target.CurrentBlock;
            float? elementalBonus = action.kind switch
            {
                InstantActionKind.Damage => elements.Fire,
                InstantActionKind.Block when target is Player => elements.Earth,
                InstantActionKind.Heal => elements.Water,
                _ => null
            };
            float outgoing = action.ApplySingleHit(combatManager, combatManager.player, target, remembered,
                enchantment, elementalBonus: elementalBonus);
            if (!isReplay && memo != null) memo[key] = outgoing;
            if (blockEquality && outgoing > 0) chosenTarget?.TakeDamage((int)outgoing, combatManager.player);
            if (!isReplay && elements.PrimaryHits != null && action.kind == InstantActionKind.Damage && target is Enemy enemy &&
                (target.CurrentHP < before || target.CurrentBlock < block) && !elements.PrimaryHits.Exists(entry => entry.enemy == enemy))
                elements.PrimaryHits.Add((enemy, outgoing));
            if (grantDamageEquality && action.kind == InstantActionKind.Damage && target is Enemy && target.CurrentHP < before)
            {
                combatManager.player.GainBlock(before - target.CurrentHP);
                grantDamageEquality = false;
            }
        }
    }

    private static void ApplyEffect(
        AppliedEffectEntry effect,
        int section,
        int entryIndex,
        CombatManager combatManager,
        Combatant chosenTarget,
        bool isReplay,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets,
        int bonus)
    {
        if (effect.targetTag == EffectTargetTag.RandomEnemy)
        {
            Enemy target = GetRandomTarget(
                combatManager,
                randomTargets,
                (section, entryIndex, 0));

            if (target != null)
                effect.Apply(combatManager, combatManager.player, target, bonus);

            return;
        }

        foreach (var target in ResolveTargets(combatManager, effect.targetTag, chosenTarget))
            if (!(isReplay && target is Player))
                effect.Apply(combatManager, combatManager.player, target, bonus);
    }

    private static Enemy GetRandomTarget(
    CombatManager combatManager,
    Dictionary<(int section, int entry, int hit), Enemy> randomTargets,
    (int section, int entry, int hit) key)
    {
        if (randomTargets != null && randomTargets.TryGetValue(key, out Enemy remembered))
            return remembered;

        int livingCount = 0;
        foreach (var enemy in combatManager.Enemies)
            if (enemy.CurrentHP > 0) livingCount++;

        Enemy selected = null;
        if (livingCount > 0)
        {
            int index = combatManager.NextRandomTargetIndex(livingCount);
            foreach (var enemy in combatManager.Enemies)
            {
                if (enemy.CurrentHP <= 0 || index-- != 0) continue;
                selected = enemy;
                break;
            }
        }

        if (randomTargets != null)
            randomTargets[key] = selected;

        return selected;
    }

    private static List<Combatant> ResolveTargets(CombatManager combatManager, EffectTargetTag tag, Combatant chosenTarget)
    {
        switch (tag)
        {
            case EffectTargetTag.Player:
                return new List<Combatant> { combatManager.player };
            case EffectTargetTag.Enemy:
                return chosenTarget != null ? new List<Combatant> { chosenTarget } : new List<Combatant>();
            case EffectTargetTag.AllEnemies:
                return combatManager.Enemies.Where(e => e.CurrentHP > 0).Cast<Combatant>().ToList();
            case EffectTargetTag.RandomEnemy:
                return new List<Combatant>();
            default:
                return new List<Combatant>();
        }
    }

}
