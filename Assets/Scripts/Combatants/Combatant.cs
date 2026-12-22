using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public abstract class Combatant : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    public int maxHP = 30;
    public int CurrentHP { get; protected set; }
    public int CurrentBlock { get; private set; }
    internal bool IsUntouchable => GetStacks(StatusEffectType.Untouchable) > 0f;
    internal bool CanReceiveEffectFrom(Combatant source) => !IsUntouchable || source == this;
    public CombatManager combatManager;

    private Dictionary<StatusEffectType, float> effectStacks = new Dictionary<StatusEffectType, float>();
    private Dictionary<StatusEffectType, PeriodicEffectEvent> activeScheduledEffects = new Dictionary<StatusEffectType, PeriodicEffectEvent>();
    private Dictionary<StatusEffectType, PeriodicEffectEvent> undoneTicks = new Dictionary<StatusEffectType, PeriodicEffectEvent>(); // тики, отменённые откатом: при повторе возвращаются тем же объектом

    // Явная инициализация при спавне: Awake не вызывается под неактивным родителем, поэтому HP нельзя ставить там.
    public void Init()
    {
        CurrentHP = maxHP;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left) TargetSelectionManager.Instance.SelectTarget(this);
    }

    public void OnPointerEnter(PointerEventData eventData) => TargetSelectionManager.Instance.SetHoveredTarget(this);
    public void OnPointerExit(PointerEventData eventData) => TargetSelectionManager.Instance.ClearHoveredTarget(this);

    public float GetStacks(StatusEffectType type)
    {
        return effectStacks.TryGetValue(type, out float value) ? value : 0f;
    }

    public void AddEffectStacks(StatusEffectType type, float amount, Combatant applier = null)
    {
        if (CurrentHP <= 0 || !CanReceiveEffectFrom(applier)) return;

        float before = GetStacks(type);
        float after = before + amount;
        effectStacks[type] = StatusEffectRules.IsElement(type) ? Mathf.Max(0f, after) : after;
        float added = effectStacks[type] - before;
        combatManager.Record(this, () => effectStacks[type] = GetStacks(type) - added);
        if (added != 0f) combatManager.TimelineLog?.Add(TimelineKind.Status, this, added, applier, type);
        if (added > 0f && type == StatusEffectType.Knowledge && this is Player learner) learner.OnKnowledgeGained(added);

        if (effectStacks[type] <= 0f)
        {
            RemoveTickIfExhausted(type); // стаки доведены до 0 отрицательным наложением: тик не нужен
            return;
        }

        if (!activeScheduledEffects.ContainsKey(type) &&
            StatusEffectRules.TryGetPeriodicBehavior(type, out int interval, out var action))
        {
            PeriodicEffectEvent periodicEvent;
            // Тик, отменённый откатом, при повторе возвращается тем же объектом: сохраняет номер создания и номера повтора
            if (undoneTicks.TryGetValue(type, out periodicEvent) && periodicEvent.Applier == applier && combatManager.EffectTime <= combatManager.ReplayUntil)
                periodicEvent.Restart(combatManager.EffectTime);
            else
                periodicEvent = new PeriodicEffectEvent(combatManager.EffectTime, interval, () => action(this), this, applier, false, type);
            undoneTicks.Remove(type);
            activeScheduledEffects[type] = periodicEvent;
            combatManager.Record(this, () => { activeScheduledEffects.Remove(type); undoneTicks[type] = periodicEvent; });
            combatManager.RegisterScheduledEvent(periodicEvent);
        }
    }

    public void ClearAllScheduledEvents()
    {
        foreach (var kvp in activeScheduledEffects)
        {
            var type = kvp.Key;
            var periodicEvent = kvp.Value;
            combatManager.Record(this, () => activeScheduledEffects[type] = periodicEvent);
            combatManager.UnregisterScheduledEvent(periodicEvent);
        }
        activeScheduledEffects.Clear();
    }

    public void RemoveStacks(StatusEffectType type, float amount)
    {
        float before = GetStacks(type);
        effectStacks[type] = Mathf.Max(0f, before - amount);
        float removed = before - effectStacks[type];
        combatManager.Record(this, () => effectStacks[type] = GetStacks(type) + removed);
        if (removed > 0f) combatManager.TimelineLog?.Add(TimelineKind.RemoveStatus, this, removed, status: type);

        RemoveTickIfExhausted(type);
    }

    // Стаки кончились — тик эффекта снимается (с записью в журнал); повторное наложение создаст новый
    private void RemoveTickIfExhausted(StatusEffectType type)
    {
        if (GetStacks(type) > 0f || !activeScheduledEffects.TryGetValue(type, out var tick)) return;
        activeScheduledEffects.Remove(type);
        combatManager.Record(this, () => activeScheduledEffects[type] = tick);
        combatManager.UnregisterScheduledEvent(tick);
    }

    // Урон = (База + Сила) × Слабость × Уязвимость цели, округление вниз один раз в конце (ApplyIncomingDamageModifiers)
    public float CalculateOutgoingDamage(int baseDamage) => OutgoingDamage(baseDamage,
        GetStacks(StatusEffectType.Strength), GetStacks(StatusEffectType.Weak) > 0);

    internal static float OutgoingDamage(int baseDamage, float strength, bool weak) =>
        (baseDamage + Mathf.RoundToInt(strength)) * (weak ? .5f : 1f);

    public int ApplyIncomingDamageModifiers(float damage, float finalMultiplier = 1f) =>
        IncomingDamage(damage + GetStacks(StatusEffectType.Glow), GetStacks(StatusEffectType.Vulnerable) > 0, finalMultiplier);

    internal static int IncomingDamage(float damage, bool vulnerable, float multiplier) =>
        Mathf.Max(0, Mathf.FloorToInt((vulnerable ? damage * 1.5f : damage) * multiplier));

    public int CalculateIncomingBlock(int baseAmount, float finalMultiplier = 1f, float? earthBonus = null) => IncomingBlock(baseAmount,
        GetStacks(StatusEffectType.Toughness), GetStacks(StatusEffectType.Frailty) > 0,
        finalMultiplier * (1f + (earthBonus ?? StatusEffectRules.ElementBonus(GetStacks(StatusEffectType.Earth)))));

    internal static int IncomingBlock(int baseAmount, float toughness, bool frail, float multiplier) =>
        Mathf.Max(0, Mathf.FloorToInt((baseAmount + Mathf.RoundToInt(toughness)) * (frail ? .5f : 1f) * multiplier));

    public void Heal(int amount)
    {
        if (CurrentHP <= 0) return;
        if (amount > 0 && this is Player player && player.HasRelic(RelicId.HerbalBandages)) amount++;
        int before = CurrentHP;
        CurrentHP = Mathf.Min(maxHP, CurrentHP + amount);
        int healed = CurrentHP - before;
        combatManager.Record(this, () => CurrentHP -= healed);
        combatManager.TimelineLog?.Add(TimelineKind.Heal, this, healed);
        if (healed > 0 && GetStacks(StatusEffectType.Glow) > 0) RemoveStacks(StatusEffectType.Glow, healed);
        if (healed > 0 && GetStacks(StatusEffectType.Bleeding) > 0)
            RemoveStacks(StatusEffectType.Bleeding, healed); // лечение снимает столько Кровотечения, сколько реально вылечено
    }

    // Потеря HP в обход блока (Отравление). Неуязвимость защищает и от неё.
    public void LoseHP(int amount, Combatant source = null)
    {
        if (CurrentHP <= 0 || amount <= 0 || IsUntouchable || GetStacks(StatusEffectType.Invulnerable) > 0) return;
        amount += Mathf.RoundToInt(GetStacks(StatusEffectType.Glow));
        combatManager.TimelineLog?.Add(TimelineKind.Damage, this, amount);
        ConsumeGlow();
        RecordPlayerDamage(amount, source);
        ReduceHP(amount, 0);
    }

    internal void Execute(Combatant source, float damageScale = 1f)
    {
        if (CurrentHP <= 0 || IsUntouchable) return;
        int damage = Mathf.FloorToInt(CurrentHP * damageScale);
        combatManager.TimelineLog?.Add(TimelineKind.Damage, this, damage, source);
        RecordPlayerDamage(damage, source);
        ReduceHP(damage, 0);
    }

    internal void PayHealthCost(int amount)
    {
        if (amount <= 0 || CurrentHP <= 0) return;
        combatManager.TimelineLog?.Add(TimelineKind.HealthCost, this, amount);
        ReduceHP(amount, 0);
    }

    public void GainBlock(int amount)
    {
        if (CurrentHP <= 0) return;
        CurrentBlock += amount;

        //Аудио для получения очков блока
        if (amount > 0 && combatManager.EffectTime > combatManager.ReplayUntil)
        {
            AudioManager.Instance?.PlayBlock();
        }

        combatManager.Record(this, () => CurrentBlock -= amount);
        combatManager.TimelineLog?.Add(TimelineKind.Block, this, amount);
    }

    // Затухание блока: снимает не больше, чем есть; в журнал — реальная разница
    public void DecayBlock(int amount)
    {
        if (CurrentHP <= 0 || amount <= 0 || CurrentBlock <= 0)
        {
            combatManager.TimelineLog?.Add(TimelineKind.Decay, this, 0);
            return;
        }
        int removed = Mathf.Min(CurrentBlock, amount);
        CurrentBlock -= removed;
        combatManager.Record(this, () => CurrentBlock += removed);
        combatManager.TimelineLog?.Add(TimelineKind.Decay, this, removed);
    }

    public void SetCurrentHP(int hp)
    {
        CurrentHP = Mathf.Clamp(hp, 0, maxHP);
        if (combatManager != null) combatManager.Touch(); // меняет HP в обход журнала
    }

    public event System.Action OnDeath;

    public virtual void TakeDamage(int amount, Combatant source = null) => TakeDamage(amount, source, null);

    internal void TakeDamage(int amount, Combatant source, StatusEffectType? origin, bool modifiersApplied = false)
    {
        if (IsUntouchable) return;
        if (!modifiersApplied && amount > 0) amount += Mathf.RoundToInt(GetStacks(StatusEffectType.Glow));
        if (CurrentHP > 0) combatManager.TimelineLog?.Add(TimelineKind.Damage, this,
            GetStacks(StatusEffectType.Invulnerable) > 0 ? 0 : Mathf.Max(0, amount), source, origin);
        if (CurrentHP <= 0 || amount <= 0 || GetStacks(StatusEffectType.Invulnerable) > 0) return; // Неуязвимость: ни урона, ни траты блока

        ConsumeGlow();
        RecordPlayerDamage(amount, source);
        int absorbed = Mathf.Min(CurrentBlock, amount);
        CurrentBlock -= absorbed;
        if (absorbed > 0 && this is Player owner && (source is Enemy || origin == StatusEffectType.Bleeding))
            owner.RecordAttackBlockLoss(absorbed);
        ReduceHP(amount - absorbed, absorbed);
        if (absorbed == amount && source is Enemy && this is Player player && player.HasRelic(RelicId.SpikedShield))
            source.TakeDamage(4, player);
    }

    private void ConsumeGlow()
    {
        if (GetStacks(StatusEffectType.Glow) > 0f) RemoveStacks(StatusEffectType.Glow, 1);
    }

    private void RecordPlayerDamage(int amount, Combatant source)
    {
        if (this is Enemy enemy && (source ?? (combatManager.CurrentEvent as PeriodicEffectEvent)?.Applier) is Player)
            combatManager.RecordEnemyDamage(enemy, amount);
    }

    // Общий хвост TakeDamage и LoseHP: снять HP, записать в журнал реальную разницу (и поглощённый блок), при 0 HP — смерть
    private void ReduceHP(int amount, int absorbedBlock)
    {
        int hpBefore = CurrentHP;
        var guardian = (this as Enemy)?.Guardian;
        CurrentHP = Mathf.Max(0, CurrentHP - amount);
        int hpLost = hpBefore - CurrentHP;

        //Аудио
        if (AudioManager.Instance != null && combatManager.EffectTime > combatManager.ReplayUntil)
        {

            if (hpLost > 0)
            {
                if (this is Player)
                    AudioManager.Instance.PlayTakingDamage();
                else if (this is Enemy)
                    AudioManager.Instance.PlayCombatHit();
            }
        }

        combatManager.Record(this, () => { CurrentBlock += absorbedBlock; CurrentHP += hpLost; });

        if (hpLost > 0 && CurrentHP > 0 && guardian != null && CurrentHP <= guardian.HealthFloor)
            guardian.ReachPhaseFloor();

        if (CurrentHP == 0)
        {
            ClearAllScheduledEvents();
            if (this is Enemy enemy)
            {
                combatManager.player?.Run?.RecordEnemyKill(enemy);
                combatManager.BeforeEnemyDeath?.Invoke(enemy);
            }
            OnDeath?.Invoke();
        }
    }
}
