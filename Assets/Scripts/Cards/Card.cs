using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using MonkEffect = CardData.MonkEffectKind;

public class Card : MonoBehaviour, IPointerClickHandler
{
    private const int SectionActions = 0;
    private const int SectionEffects = 1;
    private const int SectionParryActions = 2;
    private const int SectionParryEffects = 3;
    private const int SectionElementActions = 4;
    private const int SectionElementEffects = 5;

    private static readonly StatusEffectType[] WeaponEffects =
        { StatusEffectType.Poison, StatusEffectType.Stun, StatusEffectType.Bleeding };

    private sealed class ElementalCast
    {
        internal float Fire, Earth, Water, Air;
        internal bool ConditionMet, Executed;
        internal MonkEffect Special;
        internal int StrengthScale = 1;
        internal float DamageScale = 1f;
        internal WarlockCast Warlock;
        internal List<System.Action> CopiedHits;
        internal Dictionary<(int section, int entry, int hit, Combatant target), AppliedEffectEntry[]> ArmedHits;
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

    public bool RequiresTarget => WarlockRules.TargetsEnemy(data.warlockEffect) || data.monkEffect.TargetsEnemy || HasEnemyTarget(data) || HasElementalEnemyTarget(data.elementalCondition) ||
        (instance.HasBlockEquality && data.GivesBlock);

    public int CastTime => Mathf.Max(0, (drawnCastTime ?? instance.CastTime) + (HandManager.Instance != null
        ? HandManager.Instance.CountCurse(CardData.CurseBehavior.Restrained) : 0) - instance.CastDiscount);
    private int BaseEffectDelay => drawnEffectDelay ?? data.effectDelaySeconds;
    internal static float DamageScaleFor(Combatant player) => player != null && player.GetStacks(StatusEffectType.Slow) > 0f ? .5f : 1f;
    public int EffectDelay => DamageScaleFor(combatManager?.player) < 1f ? BaseEffectDelay + (BaseEffectDelay + 1) / 2 : BaseEffectDelay;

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

    public bool IsValidTarget(Combatant target) => target is Enemy enemy && enemy.CanBeTargeted;

    internal IReadOnlyList<StatusEffectType> EffectChoices => data.warlockEffect == WarlockEffect.ChooseStat ? WarlockRules.ChosenStats : data.monkEffect.kind == MonkEffect.Arm
        ? WeaponEffects
        : data.cardType == CardType.Power && data.talentEffect.RequiresElement ? StatusEffectRules.Elements : null;

    public void Play(Combatant target, StatusEffectType? chosenElement = null)
    {
        if (RequiresTarget && !IsValidTarget(target)) return;
        var choices = EffectChoices;
        if (choices != null && (!chosenElement.HasValue || !choices.Contains(chosenElement.Value))) return;
        // Событие не держит ссылку на this: объект карты уничтожается сразу,
        // а эффект может сработать позже.
        CardInstance playedInstance = instance;
        CombatManager cm = combatManager;
        int castTime = CastTime;
        int effectTime = cm.CurrentTime + EffectDelay;
        float damageScale = DamageScaleFor(cm.player);
        var hand = HandManager.Instance;
        if (cm.player != null && hand != null && !hand.BeforePlay(this, cm.player)) return;
        playedInstance.CastDiscount = 0;
        CardData playedData = playedInstance.data;
        if (damageScale < 1f) cm.player.RemoveStacks(StatusEffectType.Slow, 1);
        var warlockCast = CaptureWarlock(playedData, cm);
        bool afterRewind = cm.RewoundSeconds > 0;
        if (afterRewind && playedData.cardType == CardType.Attack && cm.player != null && cm.player.RollWarlockTalent(WarlockEffect.Sword))
            damageScale *= 2f;
        int repeats = cm.player != null && cm.player.ConsumeTriplicity() ? 3 : 1;
        if (playedInstance.Enchantment == CardEnchantment.Duality) repeats *= 2;
        if (cm.player != null && WarlockRules.UsesKnowledge(playedData) && cm.player.RollWarlockTalent(WarlockEffect.Book))
            repeats *= 2;
        for (int i = 0; i < repeats; i++)
            ScheduleEffect(cm, effectTime, playedInstance, playedData, target, chosenElement, damageScale, warlockCast?.ForEffect());
        playedInstance.CombatUses++;

        if (HandManager.Instance != null)
            HandManager.Instance.RemoveFromHand(this);

        bool singleUse = (playedInstance.EffectiveProperties & CardPropertyFlags.SingleUse) != 0;
        cm.RaiseCardPlayed(playedInstance, target);
        cm.player?.OnWarlockCardPlayed(playedData, afterRewind);
        if (singleUse) cm.player?.Run?.RemoveCard(playedInstance);
        cm.AdvanceTime(castTime);
        cm.RaiseCastSeconds(castTime);
        cm.ResolveUpTo();

        if (!singleUse && HandManager.Instance != null)
        {
            bool restored = playedInstance.Enchantment == CardEnchantment.Restoration;
            bool extraUse = playedData.warlockEffect == WarlockEffect.Cleanse &&
                (restored || playedInstance.CombatUses < playedData.warlockAmount);
            HandManager.Instance.deckManager.Discard(playedInstance, ignoreExhaust: extraUse,
                forceExhaust: playedData.cardType == CardType.Power);
        }
    }

    private static WarlockCast CaptureWarlock(CardData data, CombatManager combat) =>
        data.warlockEffect == WarlockEffect.None ? null : new WarlockCast
        {
            Purpurus = combat.player?.Run?.Purpurus ?? 0,
            AfterRewind = combat.RewoundSeconds > 0
        };

    private static void ScheduleEffect(CombatManager cm, int effectTime, CardInstance playedInstance, CardData playedData,
        Combatant target, StatusEffectType? chosenElement, float damageScale, WarlockCast warlockCast)
    {
        // Числа первого срабатывания сохраняются для повтора после отката.
        var memo = new Dictionary<(int section, int entry, int hit, Combatant target), float>();

        // Случайные цели сохраняются отдельно от чисел.
        // Наличие ключа означает, что выбор уже состоялся, даже если значение null.
        var randomTargets = new Dictionary<(int section, int entry, int hit), Enemy>();
        var elements = new ElementalCast { DamageScale = damageScale, Warlock = warlockCast };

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
        var special = data.monkEffect;
        if (special.kind is not (MonkEffect.None or MonkEffect.FlameTongue or MonkEffect.HealingStream or
            MonkEffect.WindBreath or MonkEffect.Grab)) writer.Forecast?.MarkUncertain();
        var warlock = original.Warlock;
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
        int strengthScale = special.kind == MonkEffect.Grab ? special.amount : 1;
        if (!replay && special.kind == MonkEffect.Grab) fire *= strengthScale;
        if (elemental && special.kind == MonkEffect.WindBreath) air = special.amount / 100f;
        var airTriggers = !replay && air > 0 ? new List<(Combatant target, float outgoing)>() : null;
        var parryCandidates = data.parryActions.Count > 0 || data.parryEffects.Count > 0 || data.warlockEffect == WarlockEffect.Hurry
            ? writer.Combat.Enemies.Where(enemy => writer.Health(enemy) > 0 && (writer.Forecast?.EnemyActsAt(enemy, writer.Time)
                ?? (enemy.IsPending && enemy.NextTime == writer.Time))).ToList() : null;

        DescribeActions(data.instantActions, elemental && condition.damageToAllEnemies, mainActions: true);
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
                var living = writer.Combat.Enemies.Where(enemy => writer.Health(enemy) > 0 &&
                    writer.Stacks(enemy, StatusEffectType.Untouchable) <= 0).Take(2).ToArray();
                if (living.Length == 0) break;
                Enemy target = living.Length == 1 ? living[0] : null;
                int value = writer.Stacks(target, StatusEffectType.Invulnerable) > 0 ? 0 :
                    Combatant.IncomingDamage(hit.outgoing * air + writer.Stacks(target, StatusEffectType.Glow), writer.Stacks(target, StatusEffectType.Vulnerable) > 0, 1f);
                writer.Add(TimelineKind.Damage, target, value, player, StatusEffectType.Air, random: target == null);
            }
        }
        if (replay && original.AirStrikes != null)
        {
            foreach (var strike in original.AirStrikes)
            {
                if (writer.Health(strike.enemy) <= 0) continue;
                int value = writer.Stacks(strike.enemy, StatusEffectType.Invulnerable) > 0 ? 0 :
                    Combatant.IncomingDamage(strike.outgoing + writer.Stacks(strike.enemy, StatusEffectType.Glow), writer.Stacks(strike.enemy, StatusEffectType.Vulnerable) > 0, 1f);
                writer.Add(TimelineKind.Damage, strike.enemy, value, player, StatusEffectType.Air);
            }
        }
        if (!replay && elemental) writer.Add(TimelineKind.RemoveStatus, player, condition.cost, player, condition.type);

        if (warlock != null)
        {
            switch (data.warlockEffect)
            {
                case WarlockEffect.BagBlock:
                    DescribeWarlockBlock(WarlockRules.Units(warlock.Purpurus, WarlockRules.Value(data, card)));
                    break;
                case WarlockEffect.Hurry:
                    int block = WarlockRules.Value(data, card);
                    if (warlock.AfterRewind) DescribeWarlockBlock(block);
                    if (parryCandidates?.Count > 0) DescribeWarlockBlock(block);
                    break;
                case WarlockEffect.Sleeve:
                    long sleeveBase = 10 + writer.Combat.RewoundSeconds * (long)WarlockRules.Value(data, card);
                    DescribeWarlockBlock((int)System.Math.Min(int.MaxValue / 4L, sleeveBase));
                    writer.Forecast?.MarkUncertain();
                    break;
                case WarlockEffect.Illuminate when writer.Health(chosen) > 0:
                    int glow = WarlockRules.Units(warlock.Purpurus, WarlockRules.Value(data, card));
                    if (glow > 0) writer.Add(TimelineKind.Status, chosen, glow, player, StatusEffectType.Glow);
                    break;
                case WarlockEffect.BagDamage or WarlockEffect.RewindDamage or WarlockEffect.AfterRewindDamage:
                    break;
                default:
                    writer.Add(TimelineKind.Action, player, detail: data.DisplayName);
                    writer.Forecast?.MarkUncertain();
                    break;
            }
        }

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
                    var living = writer.Combat.Enemies.Where(e => writer.Health(e) > 0 &&
                        writer.Stacks(e, StatusEffectType.Untouchable) <= 0).Take(2).ToArray();
                    if (living.Length == 1) return living;
                    if (living.Length > 1) return new Combatant[] { null };
                    break;
            }
            return System.Array.Empty<Combatant>();
        }

        void DescribeActions(List<InstantActionEntry> actions, bool hitsAllEnemies = false, bool mainActions = false)
        {
            foreach (var entry in actions)
            {
                if (entry.kind == InstantActionKind.Rewind) continue;
                var action = ElementalBaseAction(entry.WithNumericBonus(bonus), hitsAllEnemies);
                if (mainActions && warlock != null && action.kind == InstantActionKind.Damage)
                    action = WarlockRules.Attack(data, action, player, chosen, warlock.ForEffect(),
                        writer.Combat, WarlockRules.Value(data, card));
                if (mainActions && elemental && special.kind == MonkEffect.HealingStream && action.kind == InstantActionKind.Heal)
                    continue;
                if (mainActions && elemental && special.kind == MonkEffect.FlameTongue && action.kind == InstantActionKind.Damage)
                    action = action.WithHits(action.hitCount * 2);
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
                        int value = writer.Instant(action, player, target, enchantment, target == null, elementalBonus, strengthScale, original.DamageScale);
                        if (airTriggers != null && action.kind == InstantActionKind.Damage &&
                            (target is Enemy || target == null) && value > 0 && !airTriggers.Exists(entry => entry.target == target))
                            airTriggers.Add((target, writer.OutgoingDamage(action, player, enchantment, strengthScale) * original.DamageScale));
                        if (enchantment == CardEnchantment.BlockEquality && action.kind == InstantActionKind.Block &&
                            target is Player && writer.Health(chosen) > 0)
                            writer.Add(TimelineKind.Damage, chosen, Mathf.FloorToInt(value * original.DamageScale), player);
                        if (!damageEquality || action.kind != InstantActionKind.Damage || target is not Enemy) continue;
                        int dealt = writer.Forecast != null ? before - writer.Health(target) : Mathf.Min(before, Mathf.Max(0, value - target.CurrentBlock));
                        if (dealt <= 0) continue;
                        writer.Add(TimelineKind.Block, player, dealt, player);
                        damageEquality = false;
                    }
            }
        }

        void DescribeWarlockBlock(int basis)
        {
            var block = new InstantActionEntry { kind = InstantActionKind.Block, amount = basis };
            int value = writer.Instant(block, player, player, enchantment, elementalBonus: earth);
            if (enchantment == CardEnchantment.BlockEquality && writer.Health(chosen) > 0)
                writer.Add(TimelineKind.Damage, chosen, Mathf.FloorToInt(value * original.DamageScale), player);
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
        => ResolveEffects(data, combatManager, chosenTarget, isReplay, memo, card, randomTargets, new ElementalCast { Warlock = CaptureWarlock(data, combatManager) });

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
        var beforeDeath = combatManager.BeforeEnemyDeath;
        var player = combatManager.player;
        var special = data.monkEffect;
        bool warlockLethal = !isReplay && elements.Warlock != null &&
            data.warlockEffect is WarlockEffect.LethalGold or WarlockEffect.LethalRewind;
        int goldStacks = data.warlockEffect == WarlockEffect.LethalGold && chosenTarget is Enemy victim ? WarlockRules.StackCount(victim) : 0;
        if (!isReplay && (special.kind is MonkEffect.DrawStrength or MonkEffect.BladeHand || warlockLethal))
        {
            combatManager.BeforeEnemyDeath = enemy =>
            {
                beforeDeath?.Invoke(enemy);
                if (enemy != chosenTarget || player == null || player.CurrentHP <= 0) return;
                if (warlockLethal)
                    WarlockRules.OnLethal(data, combatManager, elements.Warlock, isReplay, goldStacks);
                if (special.kind == MonkEffect.DrawStrength)
                    player.AddEffectStacks(StatusEffectType.Strength, special.secondaryAmount, player);
                else if (special.potion != null && player.Run?.TryStorePotion(special.potion) == true)
                    combatManager.Touch();
            };
        }

        try
        {
            ResolveCardActions(data, combatManager, chosenTarget, isReplay, memo, card, randomTargets, elements, chosenElement);
        }
        finally { combatManager.BeforeEnemyDeath = beforeDeath; }
    }

    private static void ResolveCardActions(CardData data, CombatManager combatManager, Combatant chosenTarget, bool isReplay,
        Dictionary<(int section, int entry, int hit, Combatant target), float> memo, CardInstance card,
        Dictionary<(int section, int entry, int hit), Enemy> randomTargets, ElementalCast elements, StatusEffectType? chosenElement)
    {
        var special = data.monkEffect;
        elements.Special = special.kind;
        // Снимок действующих врагов делается до любых эффектов карты.
        int t = combatManager.CurrentEventTime;
        var actingEnemies = data.parryActions.Count > 0 || data.parryEffects.Count > 0 || special.UsesParry || data.warlockEffect == WarlockEffect.Hurry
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
            if (special.kind == MonkEffect.Grab)
            {
                elements.StrengthScale = special.amount;
                elements.Fire *= special.amount;
            }
            if (special.kind == MonkEffect.WindBreath && elements.ConditionMet) elements.Air = special.amount / 100f;
            elements.Executed = special.kind == MonkEffect.BladeHand && chosenTarget != null &&
                (long)chosenTarget.CurrentHP * 100 <= (long)chosenTarget.maxHP * special.amount;
            if (elements.Air > 0f) elements.PrimaryHits = new List<(Enemy, float)>();
        }

        if (elements.Executed && chosenTarget is Enemy executed)
            executed.Execute(player, elements.DamageScale);
        if (special.kind == MonkEffect.DrawStrength && chosenTarget is Enemy drained)
            drained.LoseHP(Mathf.FloorToInt(special.amount * elements.DamageScale), player);

        // Сначала обычные разовые действия.
        for (int i = 0; i < data.instantActions.Count; i++)
        {
            var action = ElementalBaseAction(data.instantActions[i].WithNumericBonus(effectBonus),
                elements.ConditionMet && condition.damageToAllEnemies);

            if (action.kind == InstantActionKind.Damage)
            {
                if (elements.Executed) continue;
                action = WarlockRules.Attack(data, action, player, chosenTarget, elements.Warlock, combatManager, WarlockRules.Value(data, card));
                if (elements.ConditionMet && special.kind == MonkEffect.FlameTongue) action = action.WithHits(action.hitCount * 2);
            }
            if (action.kind == InstantActionKind.Heal && elements.ConditionMet && special.kind == MonkEffect.HealingStream) continue;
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

        ApplyMonkEffect(data, combatManager, chosenTarget, isReplay, elements, actingEnemies, parried, chosenElement);
        WarlockRules.Resolve(data, card, combatManager, chosenTarget, chosenElement, isReplay, parried != null, elements.Warlock, elements.Earth, elements.DamageScale);

        if (!isReplay && elements.ConditionMet)
            SpendElement(player, condition.type, condition.cost);

        if (!isReplay && combatManager.player != null)
            combatManager.player.ActivateTalent(card, chosenElement);

        // Сам Откат не повторяется. Лечение после него живёт на таймлайне отдельным событием.
        int requestedRewind = rewind?.amount ?? elements.Warlock?.RequestedRewind ?? 0;
        if (elements.Warlock != null) elements.Warlock.RequestedRewind = 0;
        if (requestedRewind > 0 && !isReplay)
        {
            int originalTime = combatManager.EffectTime;
            int shift = combatManager.Rewind(requestedRewind);
            if (data.healAfterRewind > 0 && !combatManager.IsOver)
                ScheduleRewindHeal(combatManager, player, originalTime - shift, data, effectBonus, elements.Water);
        }

        void ApplyAirStrike((Enemy enemy, float outgoing) strike)
        {
            if (strike.enemy.CurrentHP > 0)
                strike.enemy.TakeDamage(strike.enemy.ApplyIncomingDamageModifiers(strike.outgoing), player, StatusEffectType.Air, modifiersApplied: true);
        }
    }

    private static void ScheduleRewindHeal(CombatManager combat, Player player, int time, CardData data, int bonus, float water)
    {
        var heal = new InstantActionEntry { kind = InstantActionKind.Heal, amount = data.healAfterRewind + bonus };
        combat.RegisterScheduledEvent(new OneShotEvent(combat, time, EventGroup.Player,
            _ => heal.ApplySingleHit(combat, player, player, elementalBonus: water))
        {
            TimelineName = data.DisplayName,
            DescribeTimeline = (writer, _) => writer.Instant(heal, player, player, elementalBonus: water)
        });
    }

    private static float SpendElement(Player player, StatusEffectType type, float amount)
    {
        float before = player.GetStacks(type);
        player.RemoveStacks(type, amount);
        float spent = before - player.GetStacks(type);
        if (spent > 0 && player.RollTalent(CardData.TalentTrigger.RefundElement))
            player.AddEffectStacks(type, spent, player);
        return spent;
    }

    private static void ApplyMonkEffect(CardData data, CombatManager combat, Combatant target, bool replay,
        ElementalCast cast, List<Enemy> actingEnemies, Enemy parried, StatusEffectType? choice)
    {
        var special = data.monkEffect;
        var player = combat.player;
        switch (special.kind)
        {
            case MonkEffect.Reflect:
            case MonkEffect.Dodge:
                foreach (var enemy in actingEnemies)
                    enemy.SetCounter(special.kind == MonkEffect.Reflect ? Enemy.Counter.Reflect : Enemy.Counter.Dodge);
                return;
            case MonkEffect.Copy:
                if (replay)
                {
                    if (cast.CopiedHits != null)
                        foreach (var action in cast.CopiedHits) action();
                }
                else CopyEnemyActions(combat, actingEnemies, cast, special.amount);
                return;
        }

        if (replay || player == null || player.CurrentHP <= 0) return;
        switch (special.kind)
        {
            case MonkEffect.Gather:
                for (int i = 0; i < special.amount; i++) GiveRandomElement(combat, 1);
                break;
            case MonkEffect.ParryElements when parried != null:
                GiveRandomElement(combat, special.amount);
                break;
            case MonkEffect.LayOn:
                player.WatchBlockLoss(special.duration, data.DisplayName);
                break;
            case MonkEffect.BlowAway:
                ScheduleBlowAway(combat, data);
                break;
            case MonkEffect.FindWeaknesses when target is Enemy enemy:
                int count = CountDebuffs(enemy);
                for (int i = 0; i < count; i++) HandManager.Instance?.TryDrawToHand();
                break;
            case MonkEffect.Arm when choice.HasValue:
                int stacks = choice.Value == StatusEffectType.Poison ? special.amount : special.secondaryAmount;
                player.ArmHit(choice.Value, stacks, special.duration, data.DisplayName);
                break;
            case MonkEffect.GoWithFlow:
                float spent = SpendElement(player, StatusEffectType.Water, player.GetStacks(StatusEffectType.Water));
                int regeneration = Mathf.FloorToInt(spent / 2f);
                int returned = Mathf.FloorToInt(spent * special.amount / 100f);
                if (regeneration > 0) player.AddEffectStacks(StatusEffectType.Regen, regeneration, player);
                if (returned > 0) player.AddEffectStacks(StatusEffectType.Water, returned, player);
                break;
            case MonkEffect.Training:
                DrawAndDiscount(combat, special.amount);
                break;
            case MonkEffect.PalmWall:
                player.BeginPalmWall(special.duration, data.DisplayName);
                break;
        }
    }

    private static void GiveRandomElement(CombatManager combat, int amount)
    {
        var elements = StatusEffectRules.Elements;
        var type = elements[combat.NextRandomTargetIndex(elements.Length)];
        combat.player.AddEffectStacks(type, amount, combat.player);
    }

    private static int CountDebuffs(Enemy enemy)
    {
        int count = enemy.StunDisplay > 0 ? 1 : 0;
        foreach (var status in new[] { StatusEffectType.Weak, StatusEffectType.Frailty, StatusEffectType.Vulnerable,
            StatusEffectType.Poison, StatusEffectType.Bleeding })
            if (enemy.GetStacks(status) > 0f) count++;
        if (enemy.GetStacks(StatusEffectType.Strength) < 0f) count++;
        if (enemy.GetStacks(StatusEffectType.Toughness) < 0f) count++;
        return count;
    }

    private static void DrawAndDiscount(CombatManager combat, int selected)
    {
        var hand = HandManager.Instance;
        if (hand == null) return;
        var drawn = new List<CardInstance>();
        for (int slot = 0; slot < HandManager.MaxHandSize; slot++)
        {
            if (hand.GetCardInSlot(slot) != null) continue;
            if (!hand.TryDrawToHand()) break;
            drawn.Add(hand.GetCardInSlot(slot).instance);
        }
        while (selected > 0 && drawn.Count > 0)
        {
            int index = combat.NextRandomTargetIndex(drawn.Count);
            drawn[index].CastDiscount++;
            drawn.RemoveAt(index);
            selected--;
        }
    }

    private static void ScheduleBlowAway(CombatManager combat, CardData data)
    {
        var special = data.monkEffect;
        var player = combat.player;
        var action = new InstantActionEntry { kind = InstantActionKind.Damage, amount = special.amount };
        for (int i = 1; i <= special.duration; i++)
        {
            Enemy recipient = null;
            float outgoing = 0f, fire = 0f;
            AppliedEffectEntry[] armed = null;
            combat.RegisterScheduledEvent(new OneShotEvent(combat, combat.EffectTime + i, EventGroup.Player, replay =>
            {
                if (!replay)
                {
                    recipient = GetRandomTarget(combat, null, default);
                    fire = StatusEffectRules.ElementBonus(player.GetStacks(StatusEffectType.Fire));
                    armed = player.SnapshotArmedHits();
                }
                if (recipient == null || recipient.CurrentHP <= 0) return;
                outgoing = action.ApplySingleHit(combat, player, recipient, replay ? outgoing : (float?)null,
                    onHealthHit: replay ? null : () => player.AddEffectStacks(StatusEffectType.Air, special.secondaryAmount, player),
                    elementalBonus: fire,
                    allowPlayerWindow: !replay, replayedArmed: replay ? armed : null);
            })
            {
                TimelineName = data.DisplayName,
                DescribeTimeline = (writer, _) => writer.Forecast?.MarkUncertain()
            });
        }
    }

    private static void CopyEnemyActions(CombatManager combat, List<Enemy> enemies, ElementalCast cast, int bonus)
    {
        var player = combat.player;
        int copied = 0;
        cast.CopiedHits = new List<System.Action>();
        foreach (var enemy in enemies)
        {
            if (enemy.CurrentHP <= 0) continue;
            var plan = enemy.GetPlannedStep();
            foreach (var originalTarget in plan.targets)
            {
                foreach (var action in plan.instantActions)
                    CopyAction(action, originalTarget, enemy, plan.healthHitEffects);
                foreach (var effect in plan.appliedEffects) CopyEffect(effect, originalTarget, enemy);
            }
            foreach (var action in plan.selfActions) CopyAction(action, enemy, enemy, System.Array.Empty<AppliedEffectEntry>());
            foreach (var effect in plan.selfEffects) CopyEffect(effect, enemy, enemy);
        }
        int stacks = (copied / 2) * bonus;
        if (stacks > 0)
        {
            player.AddEffectStacks(StatusEffectType.Strength, stacks, player);
            player.AddEffectStacks(StatusEffectType.Toughness, stacks, player);
        }

        void CopyAction(InstantActionEntry action, Combatant original, Enemy enemy, IReadOnlyList<AppliedEffectEntry> onHit)
        {
            if (action.kind == InstantActionKind.Rewind) return;
            if (action.kind == InstantActionKind.Damage && original is not Player) return;
            Combatant recipient = action.kind == InstantActionKind.Damage ? enemy : player;
            for (int i = 0; i < action.hitCount && recipient.CurrentHP > 0; i++)
            {
                copied++;
                void ApplyHitEffects(bool count)
                {
                    foreach (var effect in onHit)
                    {
                        effect.Apply(combat, player, recipient);
                        if (count) copied++;
                    }
                }
                float? element = action.kind == InstantActionKind.Damage ? cast.Fire :
                    action.kind == InstantActionKind.Heal ? cast.Water : (float?)null;
                var armed = action.kind == InstantActionKind.Damage ? player.SnapshotArmedHits() : null;
                float outgoing = action.ApplySingleHit(combat, player, recipient, elementalBonus: element,
                    onHealthHit: () => ApplyHitEffects(true));
                if (recipient is Enemy)
                    cast.CopiedHits.Add(() =>
                    {
                        if (recipient.CurrentHP > 0)
                            action.ApplySingleHit(combat, player, recipient, outgoing,
                                onHealthHit: () => ApplyHitEffects(false), elementalBonus: element, allowPlayerWindow: false, replayedArmed: armed);
                    });
            }
        }

        void CopyEffect(AppliedEffectEntry effect, Combatant original, Enemy enemy)
        {
            if (original is not Player && !effect.IsPositive()) return;
            Combatant recipient = original is Player && !effect.IsPositive() ? enemy : player;
            if (recipient.CurrentHP <= 0) return;
            copied++;
            effect.Apply(combat, player, recipient);
            if (recipient is Enemy)
                cast.CopiedHits.Add(() => effect.Apply(combat, player, recipient));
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
                if (blockEquality && remembered > 0) chosenTarget?.TakeDamage(Mathf.FloorToInt(remembered.Value * elements.DamageScale), combatManager.player);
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
            var player = combatManager.player;
            System.Action<int> onDamage = null;
            if (!isReplay && action.kind == InstantActionKind.Damage && target is Enemy)
            {
                if (elements.Special == MonkEffect.Ignite)
                    onDamage = damage => player.AddEffectStacks(StatusEffectType.Fire, damage, player);
                if (elements.Special == MonkEffect.HealingHands)
                    onDamage = damage => player.Heal(Mathf.FloorToInt(damage *
                        (elements.ConditionMet ? 1f : .5f) * (1f + elements.Water)));
            }
            AppliedEffectEntry[] armed = null;
            if (action.kind == InstantActionKind.Damage && target is Enemy)
            {
                if (isReplay) elements.ArmedHits?.TryGetValue(key, out armed);
                else
                {
                    armed = player.SnapshotArmedHits();
                    if (armed != null)
                    {
                        elements.ArmedHits ??= new Dictionary<(int, int, int, Combatant), AppliedEffectEntry[]>();
                        elements.ArmedHits[key] = armed;
                    }
                }
            }
            float outgoing = action.ApplySingleHit(combatManager, player, target, remembered,
                enchantment, elementalBonus: elementalBonus, onDamage: onDamage, strengthScale: elements.StrengthScale,
                allowPlayerWindow: !isReplay, replayedArmed: isReplay ? armed : null, damageScale: elements.DamageScale);
            if (!isReplay && memo != null) memo[key] = outgoing;
            if (blockEquality && outgoing > 0) chosenTarget?.TakeDamage(Mathf.FloorToInt(outgoing * elements.DamageScale), combatManager.player);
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
            if (enemy.CanBeTargeted) livingCount++;

        Enemy selected = null;
        if (livingCount > 0)
        {
            int index = combatManager.NextRandomTargetIndex(livingCount);
            foreach (var enemy in combatManager.Enemies)
            {
                if (!enemy.CanBeTargeted || index-- != 0) continue;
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
