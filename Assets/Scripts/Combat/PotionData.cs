using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewPotion", menuName = "Combat/Potion Data")]
public class PotionData : ScriptableObject
{
    public const int CastSeconds = 1;

    public string nameKey;
    public string descriptionKey;
    public Sprite icon;
    public Color color = Color.white;
    public bool targetsEnemy;
    public List<InstantActionEntry> actions = new List<InstantActionEntry>();
    public List<AppliedEffectEntry> effects = new List<AppliedEffectEntry>();
    [Min(0)] public int cardsToDraw;
    public bool triplicity;
    [Min(0)] public int explosionDamage;
    public bool usableOutsideCombat;
    public bool rewardOnly;
    [Min(0)] public int healthCost;
    [Min(0)] public int maxHealthGain;
    public bool suppressMaxHealthHealing;
    [Range(0, 100)] public int healPercent;
    [Min(0)] public int purpurusGain;

    public void Apply(CombatManager combat, Player player, Combatant target, bool isReplay, MapRunState run)
    {
        if (target == null || target.CurrentHP <= 0 || (targetsEnemy && target.IsUntouchable) || (isReplay && !targetsEnemy)) return;

        foreach (var action in actions) action.Apply(combat, player, target);
        foreach (var effect in effects) effect.Apply(combat, player, target);

        if (explosionDamage > 0)
            target.TakeDamage(target.ApplyIncomingDamageModifiers(explosionDamage), player, null, modifiersApplied: true);

        var hand = HandManager.Instance;
        if (hand != null)
            for (int i = 0; i < cardsToDraw; i++) hand.TryDrawToHand();

        if (triplicity)
        {
            player.ArmTriplicity();
            combat.TimelineLog?.Add(TimelineKind.Triplicity, player);
        }
        if (!isReplay) ApplyRunEffects(run, player);
    }

    internal void DescribeTimeline(TimelineWriter writer, Player player, Combatant target, bool isReplay)
    {
        if (writer.Health(target) <= 0 || (targetsEnemy && writer.Stacks(target, StatusEffectType.Untouchable) > 0) ||
            (isReplay && !targetsEnemy)) return;
        foreach (var action in actions)
            for (int hit = 0; hit < action.hitCount; hit++) writer.Instant(action, player, target);
        foreach (var effect in effects)
            writer.Add(TimelineKind.Status, target, effect.stacks, player, effect.statusType);
        if (explosionDamage > 0)
            writer.Add(TimelineKind.Damage, target, Combatant.IncomingDamage(explosionDamage + writer.Stacks(target, StatusEffectType.Glow),
                writer.Stacks(target, StatusEffectType.Vulnerable) > 0f, 1f), player);
        for (int i = 0; i < cardsToDraw; i++) writer.Add(TimelineKind.Draw, player, 1);
        if (triplicity) writer.Add(TimelineKind.Triplicity, player);
        if (isReplay) return;
        if (purpurusGain > 0) writer.Add(TimelineKind.Purpurus, player, purpurusGain);
        int healing = HealingAmount(writer.Maximum(player) + maxHealthGain);
        if (maxHealthGain > 0) writer.Add(TimelineKind.MaxHealth, player, maxHealthGain);
        if (healthCost > 0) writer.Add(TimelineKind.HealthCost, player, healthCost);
        if (healing > 0) writer.Add(TimelineKind.Heal, player, healing);
    }

    public void ApplyRunEffects(MapRunState run, Player player)
    {
        if (purpurusGain > 0)
        {
            run.GrantPurpurus(purpurusGain);
            player?.combatManager.TimelineLog?.Add(TimelineKind.Purpurus, player, purpurusGain);
        }
        if (maxHealthGain == 0 && healPercent == 0 && healthCost == 0) return;

        int maxHP = player != null ? player.maxHP : run.MaxHP;
        int newMaxHP = maxHP + maxHealthGain;
        int healing = HealingAmount(newMaxHP);
        if (player != null)
        {
            player.maxHP = newMaxHP;
            if (maxHealthGain > 0) player.combatManager.TimelineLog?.Add(TimelineKind.MaxHealth, player, maxHealthGain);
            if (healthCost > 0) player.PayHealthCost(healthCost);
            if (healing > 0) player.Heal(healing);
        }
        else
        {
            run.SetHealth(run.CurrentHP - healthCost, newMaxHP);
            run.Heal(healing);
        }
    }

    private int HealingAmount(int maxHP) =>
        (suppressMaxHealthHealing ? 0 : maxHealthGain) + (int)((long)maxHP * healPercent / 100);
}
