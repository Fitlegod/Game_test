using UnityEngine;

public enum InstantActionKind
{
    Damage,
    Block,
    Heal,
    Rewind // amount = на сколько секунд откатить бой; hitCount игнорируется
}

[System.Serializable]
public class InstantActionEntry
{
    public InstantActionKind kind;
    public int amount;
    public int hitCount = 1;
    public EffectTargetTag targetTag;
    internal bool exactBase;

    public float Apply(CombatManager combatManager, Combatant source, Combatant target, float? outgoingOverride = null,
        System.Action onHealthHit = null, System.Action onBlocked = null)
    {
        if (kind == InstantActionKind.Rewind)
        {
            combatManager.Rewind(amount);
            return amount;
        }

        float outgoing = amount;
        for (int i = 0; i < hitCount; i++)
            outgoing = ApplySingleHit(combatManager, source, target, outgoingOverride, onHealthHit: onHealthHit, onBlocked: onBlocked);

        return outgoing;
    }

    // Применяет ровно одно попадание. Используется картами с RandomEnemy,
    // чтобы выбирать цель заново перед каждым ударом.
    // Apply() выше сохраняет прежнее поведение для действий врагов.
    public float ApplySingleHit(CombatManager combatManager, Combatant source, Combatant target, float? outgoingOverride = null,
        CardEnchantment enchantment = CardEnchantment.None, System.Action onHealthHit = null, float? elementalBonus = null,
        System.Action<int> onDamage = null, int strengthScale = 1, bool allowPlayerWindow = true,
        System.Collections.Generic.IReadOnlyList<AppliedEffectEntry> replayedArmed = null,
        System.Action onBlocked = null, float damageScale = 1f)
    {
        if (kind == InstantActionKind.Rewind)
        {
            combatManager.Rewind(amount);
            return amount;
        }

        switch (kind)
        {
            case InstantActionKind.Damage:
                if (target.CurrentHP <= 0 || !target.CanReceiveEffectFrom(source)) return 0f;
                if (source is Enemy && target is Player defender && defender.RollTalent(CardData.TalentTrigger.AvoidHit))
                {
                    combatManager.TimelineLog?.Add(TimelineKind.Miss, target, source: source);
                    return 0f;
                }
                float damageOutgoing = outgoingOverride ?? (OutgoingDamage(source, enchantment, strengthScale) * damageScale);
                if (!outgoingOverride.HasValue && source is Player attacker && target is Enemy &&
                    attacker.RollTalent(CardData.TalentTrigger.DoubleHit))
                    damageOutgoing *= 2f;
                int finalDamage = target.ApplyIncomingDamageModifiers(damageOutgoing,
                    DamageMultiplier(enchantment) * (1f + (elementalBonus ?? 0f)));
                int hpBefore = target.CurrentHP;
                int blockBefore = target.CurrentBlock;
                bool invulnerable = target.GetStacks(StatusEffectType.Invulnerable) > 0f;
                if (source is Enemy && target is Player player) player.OnEnemyHit();
                if (!invulnerable && finalDamage > 0) onDamage?.Invoke(finalDamage);
                target.TakeDamage(finalDamage, source, null, modifiersApplied: true);
                if (!invulnerable && source is Player attackerOnHit && target is Enemy && target.CurrentHP > 0)
                {
                    if (allowPlayerWindow) attackerOnHit.ApplyArmedHit(target);
                    else if (replayedArmed != null)
                        foreach (var effect in replayedArmed) effect.Apply(combatManager, source, target);
                }
                bool hitHealth = target.CurrentHP < hpBefore;
                if (hpBefore > 0) combatManager.RaiseAttack(source, target, finalDamage);
                if (hitHealth) onHealthHit?.Invoke();
                else if (target.CurrentBlock < blockBefore) onBlocked?.Invoke();
                Debug.Log("Наносит " + finalDamage + " урона (база " + amount + ") цели " + target.name);
                return damageOutgoing;

            case InstantActionKind.Block:
                Combatant blockRecipient = target ?? source;
                if (!blockRecipient.CanReceiveEffectFrom(source)) return 0f;
                float blockOutgoing = outgoingOverride ?? IncomingBlock(source, blockRecipient, enchantment, elementalBonus);
                int finalBlock = (int)blockOutgoing;
                blockRecipient.GainBlock(finalBlock);
                Debug.Log("Даёт " + finalBlock + " блока цели " + blockRecipient.name + " (база " + amount + ")");
                return blockOutgoing;

            case InstantActionKind.Heal:
                Combatant healRecipient = target ?? source;
                if (!healRecipient.CanReceiveEffectFrom(source)) return 0f;
                int healing = Mathf.FloorToInt(amount * (1f + (elementalBonus ?? 0f)));
                healRecipient.Heal(healing);
                Debug.Log("Лечит " + healing + " HP цели " + healRecipient.name);
                return healing;

            default:
                return amount;
        }
    }

    public int ComputePreviewAmount(Combatant source, Combatant recipient, CardEnchantment enchantment = CardEnchantment.None,
        float damageScale = 1f)
    {
        switch (kind)
        {
            case InstantActionKind.Damage:
                if (recipient != null && !recipient.CanReceiveEffectFrom(source)) return 0;
                float dmg = OutgoingDamage(source, enchantment) * damageScale;
                float multiplier = DamageMultiplier(enchantment) *
                    (1f + StatusEffectRules.ElementBonus(source?.GetStacks(StatusEffectType.Fire) ?? 0f));
                return recipient != null ? recipient.ApplyIncomingDamageModifiers(dmg, multiplier)
                    : Mathf.Max(0, Mathf.FloorToInt(dmg * multiplier));
            case InstantActionKind.Block:
                return IncomingBlock(source, recipient, enchantment);
            case InstantActionKind.Heal:
                return Mathf.FloorToInt(amount * (1f + StatusEffectRules.ElementBonus(source?.GetStacks(StatusEffectType.Water) ?? 0f)));
            default:
                return amount;
        }
    }

    public InstantActionEntry WithNumericBonus(int bonus) => bonus == 0 ? this : new InstantActionEntry
    {
        kind = kind, targetTag = targetTag, amount = amount + bonus,
        hitCount = hitCount > 1 ? hitCount + bonus : hitCount
    };

    internal InstantActionEntry WithHits(int count) => new InstantActionEntry
    {
        kind = kind, targetTag = targetTag, amount = amount, hitCount = count
    };

    internal InstantActionEntry AgainstAllEnemies() => new InstantActionEntry
    {
        kind = kind, amount = amount, hitCount = hitCount, targetTag = EffectTargetTag.AllEnemies
    };

    private float OutgoingDamage(Combatant source, CardEnchantment enchantment, int strengthScale = 1)
    {
        if (exactBase) return amount;
        int extra = enchantment == CardEnchantment.Versatility && source != null
            ? Mathf.RoundToInt(source.GetStacks(StatusEffectType.Toughness)) : 0;
        if (source == null) return amount;
        if (strengthScale != 1)
            extra += (strengthScale - 1) * Mathf.RoundToInt(source.GetStacks(StatusEffectType.Strength));
        return source.CalculateOutgoingDamage(amount + extra);
    }

    private static float DamageMultiplier(CardEnchantment enchantment) => enchantment == CardEnchantment.Power ? 1.3f : 1f;

    private int IncomingBlock(Combatant source, Combatant recipient, CardEnchantment enchantment, float? earthBonus = null)
    {
        if (exactBase) return amount;
        float multiplier = enchantment == CardEnchantment.Defense ? 1.5f : 1f;
        int extra = enchantment == CardEnchantment.Versatility && source != null
            ? Mathf.RoundToInt(source.GetStacks(StatusEffectType.Strength)) : 0;
        return recipient != null ? recipient.CalculateIncomingBlock(amount + extra, multiplier, earthBonus)
            : Mathf.Max(0, Mathf.FloorToInt((amount + extra) * multiplier));
    }

    public string Describe(int displayValue)
    {
        return Loc.Format("card.action." + kind + "." + TagGroup(targetTag), displayValue, CardTextHelpers.HitCountSuffix(hitCount));
    }

    // Enemy / AllEnemies / Player (всё остальное — действие на себя)
    public static string TagGroup(EffectTargetTag tag)
    {
        if (tag == EffectTargetTag.Enemy) return "Enemy";
        if (tag == EffectTargetTag.AllEnemies) return "AllEnemies";
        if (tag == EffectTargetTag.RandomEnemy) return "RandomEnemy";
        return "Player";
    }
}

[System.Serializable]
public class AppliedEffectEntry
{
    public StatusEffectType statusType;
    public float stacks;
    public EffectTargetTag targetTag;

    public void Apply(CombatManager combatManager, Combatant source, Combatant target, float bonus = 0)
    {
        if (!target.CanReceiveEffectFrom(source)) return;
        float appliedStacks = stacks + bonus;
        if (statusType == StatusEffectType.Stun)
        {
            combatManager.TimelineLog?.Add(TimelineKind.Status, target, appliedStacks, source, statusType);
            // Расходуется сразу, в словарь стаков не попадает: враг откладывает действие, игрок «проваливается» вперёд во времени
            int seconds = Mathf.RoundToInt(appliedStacks);
            if (target is Enemy enemy)
                enemy.ApplyStun(seconds);
            else if (target is Player && seconds > 0)
                combatManager.AdvanceTime(seconds);
            Debug.Log("Накладывает Оглушение на " + appliedStacks + " сек. цели " + target.name);
            return;
        }

        target.AddEffectStacks(statusType, appliedStacks, source);
        Debug.Log("Применяет " + appliedStacks + " стаков " + statusType + " цели " + target.name);
    }

    public bool IsPositive() => IsPositive(stacks);

    private bool IsPositive(float amount)
    {
        switch (statusType)
        {
            case StatusEffectType.Strength:
            case StatusEffectType.Regen:
            case StatusEffectType.Invulnerable:
            case StatusEffectType.Untouchable:
            case StatusEffectType.Fire:
            case StatusEffectType.Earth:
            case StatusEffectType.Water:
            case StatusEffectType.Air:
            case StatusEffectType.Knowledge:
                return true;
            case StatusEffectType.Toughness:
                return amount >= 0;
            default:
                return false;
        }
    }

    public string Describe(float bonus = 0)
    {
        string name = CardTextHelpers.GetGenitiveName(statusType);
        float amount = stacks + bonus;
        string n = amount.ToString("0.##");
        return Loc.Format("card.effect." + (IsPositive(amount) ? "positive." : "negative.") + InstantActionEntry.TagGroup(targetTag), n, name);
    }
}

[System.Flags]
public enum CardPropertyFlags
{
    None = 0,
    Exhaust = 1 << 0,
    FrontOfDraw = 1 << 1,
    SingleUse = 1 << 2
}
