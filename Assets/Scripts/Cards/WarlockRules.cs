using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum WarlockEffect
{
    None, BagDamage, Fog, Kick, FoeKnowledge, Memory, BagBlock, LethalRewind,
    Inheritance, Hurry, ChooseStat, DoubleEffects, Cane, Cleanse, RewindDamage,
    AfterRewindDamage, Erudition, PaidCleanse, Illuminate, Sword, Shield, Needle,
    Hourglass, Book, Scales, LethalGold, Sleeve, ApplySkills
}

internal sealed class WarlockCast
{
    internal sealed class LethalTrigger
    {
        internal bool Applied;
    }

    internal LethalTrigger Lethal = new LethalTrigger();
    internal long Purpurus;
    internal bool AfterRewind;
    internal int RequestedRewind;
    internal WarlockCast ForEffect() => new WarlockCast
    {
        Purpurus = Purpurus,
        AfterRewind = AfterRewind,
        Lethal = Lethal
    };

    internal InstantActionEntry Attack;
    internal List<float> BlockEqualityHits;
    internal List<(Enemy target, StatusEffectType status)> Debuffs;
}

internal static class WarlockRules
{
    private static readonly StatusEffectType[] Statuses = (StatusEffectType[])Enum.GetValues(typeof(StatusEffectType));
    // Замедление действует на карты игрока, у врагов этот эффект ничего не меняет.
    private static readonly StatusEffectType[] EnemyDebuffs =
    {
        StatusEffectType.Weak, StatusEffectType.Frailty, StatusEffectType.Vulnerable,
        StatusEffectType.Poison, StatusEffectType.Bleeding, StatusEffectType.Stun, StatusEffectType.Glow
    };
    internal static readonly StatusEffectType[] ChosenStats = { StatusEffectType.Strength, StatusEffectType.Toughness };

    internal static bool TargetsEnemy(WarlockEffect effect) => effect is WarlockEffect.Memory or WarlockEffect.DoubleEffects
        or WarlockEffect.AfterRewindDamage or WarlockEffect.RewindDamage or WarlockEffect.BagDamage;

    internal static bool GivesBlock(WarlockEffect effect) => effect is WarlockEffect.BagBlock or WarlockEffect.Hurry or WarlockEffect.Sleeve;

    internal static bool UsesPurpurus(WarlockEffect effect) => effect is WarlockEffect.BagDamage or WarlockEffect.BagBlock
        or WarlockEffect.Inheritance or WarlockEffect.PaidCleanse or WarlockEffect.Illuminate or WarlockEffect.LethalGold or WarlockEffect.Scales;

    internal static bool UsesKnowledge(CardData card) =>
        card.appliedEffects.Exists(entry => entry.statusType == StatusEffectType.Knowledge) ||
        card.warlockEffect is WarlockEffect.FoeKnowledge or WarlockEffect.Memory or WarlockEffect.Erudition
            or WarlockEffect.Book or WarlockEffect.ApplySkills;

    internal static bool OngoingTalent(WarlockEffect effect) => effect is WarlockEffect.FoeKnowledge or WarlockEffect.Erudition
        or WarlockEffect.Sword or WarlockEffect.Shield or WarlockEffect.Needle or WarlockEffect.Hourglass
        or WarlockEffect.Book or WarlockEffect.Scales or WarlockEffect.ApplySkills;

    internal static bool BeneficialType(StatusEffectType type) => type is StatusEffectType.Strength
        or StatusEffectType.Toughness or StatusEffectType.Regen or StatusEffectType.Invulnerable
        or StatusEffectType.Fire or StatusEffectType.Earth or StatusEffectType.Water or StatusEffectType.Air
        or StatusEffectType.Knowledge or StatusEffectType.Untouchable;

    private static bool Harmful(Combatant unit, StatusEffectType type)
    {
        float amount = unit.GetStacks(type);
        return (amount > 0 && !BeneficialType(type)) || (amount < 0 && BeneficialType(type));
    }

    private static float Stacks(Combatant unit, StatusEffectType type) =>
        type == StatusEffectType.Stun && unit is Enemy enemy ? enemy.StunDisplay : unit.GetStacks(type);

    private static int Count(Combatant unit) => Statuses.Count(type => Stacks(unit, type) != 0f);

    internal static int Units(long purpurus, int unit) => (int)Math.Min(int.MaxValue / 32L, purpurus / Math.Max(1, unit));

    internal static int Value(CardData data, CardInstance card) => data.warlockAmount + (card?.EffectBonus ?? 0);

    internal static InstantActionEntry Attack(CardData data, InstantActionEntry action, Player player, Combatant target,
        WarlockCast cast, CombatManager combat, int amount)
    {
        var kind = data.warlockEffect;
        if (cast == null || kind is not (WarlockEffect.BagDamage or WarlockEffect.Kick or WarlockEffect.Cane
            or WarlockEffect.RewindDamage or WarlockEffect.AfterRewindDamage)) return action;
        if (cast.Attack != null) return cast.Attack;
        int basis = kind switch
        {
            WarlockEffect.BagDamage => Units(cast.Purpurus, amount),
            WarlockEffect.Kick => action.amount + Mathf.RoundToInt(Statuses.Where(BeneficialType).Sum(type => player.GetStacks(type))) * amount,
            WarlockEffect.RewindDamage => (int)Math.Min(int.MaxValue / 4L, combat.RewoundSeconds * (long)amount),
            WarlockEffect.AfterRewindDamage => cast.AfterRewind ? amount : 0,
            _ => action.amount
        };
        return cast.Attack = new InstantActionEntry
        {
            kind = action.kind, amount = basis, targetTag = action.targetTag,
            hitCount = kind == WarlockEffect.Cane && target != null ? 1 + Count(target)
                : kind == WarlockEffect.AfterRewindDamage && !cast.AfterRewind ? 0 : action.hitCount
        };
    }

    internal static void Resolve(CardData data, CardInstance card, CombatManager combat, Combatant target,
        StatusEffectType? choice, bool replay, bool parried, WarlockCast cast, float earth, float damageScale)
    {
        if (cast == null || combat.IsOver) return;
        var player = combat.player;
        int amount = Value(data, card);
        if (replay && cast.BlockEqualityHits != null)
            foreach (float block in cast.BlockEqualityHits) BlockEqualityHit(block);
        switch (data.warlockEffect)
        {
            case WarlockEffect.Fog:
            case WarlockEffect.Inheritance:
                ApplyFog(combat, data.warlockEffect, cast, amount, replay);
                break;
            case WarlockEffect.Memory when !replay:
                player.AddEffectStacks(StatusEffectType.Knowledge,
                    1 + (target is Enemy familiar && player.Run?.KnowsEnemy(familiar) == true ? amount : 0), player);
                break;
            case WarlockEffect.Hurry:
                int portions = (parried ? 1 : 0) + (!replay && cast.AfterRewind ? 1 : 0);
                for (int i = 0; i < portions; i++) GiveBlock(amount);
                break;
            case WarlockEffect.BagBlock when !replay:
                GiveBlock(Units(cast.Purpurus, amount));
                break;
            case WarlockEffect.ChooseStat when !replay && choice.HasValue:
                player.AddEffectStacks(choice.Value, amount, player);
                break;
            case WarlockEffect.DoubleEffects when target is Enemy enemy && enemy.CanBeTargeted:
                foreach (var type in Statuses)
                {
                    float stacks = Stacks(enemy, type);
                    if (stacks == 0) continue;
                    if (type == StatusEffectType.Stun) new AppliedEffectEntry { statusType = type, stacks = stacks }.Apply(combat, player, enemy);
                    else enemy.AddEffectStacks(type, stacks, player);
                }
                break;
            case WarlockEffect.Cleanse when !replay:
                foreach (var type in Statuses)
                    if (Harmful(player, type)) RemoveDebuff(player, type, Math.Abs(player.GetStacks(type)));
                break;
            case WarlockEffect.PaidCleanse when !replay:
                int remove = Units(cast.Purpurus, amount);
                var debuffs = Statuses.Where(type => Harmful(player, type)).ToList();
                while (remove-- > 0 && debuffs.Count != 0)
                {
                    int index = combat.NextRandomTargetIndex(debuffs.Count);
                    var type = debuffs[index];
                    RemoveDebuff(player, type, 1);
                    if (!Harmful(player, type)) debuffs.RemoveAt(index);
                }
                break;
            case WarlockEffect.Illuminate when target is Enemy illuminated && illuminated.CanBeTargeted:
                int glow = Units(cast.Purpurus, amount);
                if (glow != 0) illuminated.AddEffectStacks(StatusEffectType.Glow, glow, player);
                break;
            case WarlockEffect.Sleeve when !replay:
                GiveBlock((int)Math.Min(int.MaxValue / 4L, 10 + combat.RewoundSeconds * (long)amount));
                player.WarlockBlockDecayReduction += 5;
                combat.Touch();
                break;
            default:
                if (!replay && OngoingTalent(data.warlockEffect)) player.ActivateWarlockTalent(card);
                break;
        }

        void GiveBlock(int basis)
        {
            var enchantment = card?.Enchantment ?? CardEnchantment.None;
            float block = new InstantActionEntry { kind = InstantActionKind.Block, amount = basis }
                .ApplySingleHit(combat, player, player, enchantment: enchantment, elementalBonus: earth);
            if (replay || enchantment != CardEnchantment.BlockEquality) return;
            cast.BlockEqualityHits ??= new List<float>();
            cast.BlockEqualityHits.Add(block);
            BlockEqualityHit(block);
        }

        void BlockEqualityHit(float block)
        {
            if (block > 0 && target is Enemy chosen && chosen.CanBeTargeted)
                chosen.TakeDamage(Mathf.FloorToInt(block * damageScale), player);
        }
    }

    private static void RemoveDebuff(Combatant unit, StatusEffectType type, float amount)
    {
        float before = unit.GetStacks(type);
        if (before < 0) unit.AddEffectStacks(type, Math.Min(amount, -before), unit);
        else unit.RemoveStacks(type, amount);
    }

    private static void ApplyFog(CombatManager combat, WarlockEffect kind, WarlockCast cast, int amount, bool replay)
    {
        if (cast.Debuffs == null)
        {
            if (replay) return;
            cast.Debuffs = new List<(Enemy, StatusEffectType)>();
            var targets = combat.Enemies.Where(enemy => enemy.CanBeTargeted).ToArray();
            if (targets.Length == 0) return;
            if (kind == WarlockEffect.Fog)
                foreach (var enemy in targets)
                    for (int i = 0; i < amount; i++) Remember(enemy);
            else
                for (int i = 0, count = Units(cast.Purpurus, amount); i < count; i++)
                    Remember(targets[combat.NextRandomTargetIndex(targets.Length)]);
        }
        foreach (var (target, status) in cast.Debuffs)
            if (target.CanBeTargeted)
                new AppliedEffectEntry { statusType = status, stacks = 1 }.Apply(combat, combat.player, target);

        void Remember(Enemy target) => cast.Debuffs.Add((target, EnemyDebuffs[combat.NextRandomTargetIndex(EnemyDebuffs.Length)]));
    }

    internal static void OnLethal(CardData card, CombatManager combat, WarlockCast cast, bool replay, int goldStacks)
    {
        if (replay || cast.Lethal.Applied) return;
        switch (card.warlockEffect)
        {
            case WarlockEffect.LethalRewind:
                cast.Lethal.Applied = true;
                cast.RequestedRewind = card.warlockAmount;
                break;
            case WarlockEffect.LethalGold:
                cast.Lethal.Applied = true;
                int total = 0;
                for (int i = 0; i < goldStacks; i++) total += 20 + combat.NextRandomTargetIndex(6);
                if (total > 0) combat.player.GrantWarlockGold(total);
                break;
        }
    }

    internal static int StackCount(Enemy enemy) => Statuses.Sum(type => Mathf.FloorToInt(Mathf.Abs(Stacks(enemy, type))));

    internal static void NeedleTick(Player player)
    {
        int count = Count(player);
        var eligible = Statuses.Where(type => BeneficialType(type) && player.GetStacks(type) > 0).ToArray();
        if (eligible.Length == 0) return;
        for (int i = 0; i < count; i++)
            if (player.combatManager.RollTalentChance(30))
                player.AddEffectStacks(eligible[player.combatManager.NextRandomTargetIndex(eligible.Length)], 1, player);
    }
}
