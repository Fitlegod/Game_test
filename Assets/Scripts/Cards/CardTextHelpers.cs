using System.Collections.Generic;

public static class CardTextHelpers
{
    // Суффикс с ведущим пробелом или пустая строка; вставляется в фразу как {1}
    public static string HitCountSuffix(int hitCount)
    {
        if (hitCount <= 1) return "";
        if (hitCount == 2) return " " + Loc.Get("card.hits.twice");
        if (hitCount <= 4) return " " + Loc.Format("card.hits.few", hitCount);
        return " " + Loc.Format("card.hits.many", hitCount);
    }

    public static string GetGenitiveName(StatusEffectType type) => Loc.Get("effect.genitive." + type);

    public static string DescribeEffects(CardInstance card, Combatant source = null, Combatant target = null)
    {
        var data = card.data;
        int effectBonus = card.EffectBonus;
        var lines = new List<string>();
        bool dynamicOnly = data.warlockEffect is WarlockEffect.BagDamage or WarlockEffect.Kick or WarlockEffect.RewindDamage
            or WarlockEffect.AfterRewindDamage;
        if (!dynamicOnly)
            foreach (var action in data.instantActions)
                lines.Add(DescribeAction(action, card, source, target));
        if (data.warlockEffect != WarlockEffect.None)
        {
            int amount = WarlockRules.Value(data, card);
            long purpurus = (source as Player)?.Run?.Purpurus ?? 0;
            int units = WarlockRules.Units(purpurus, amount);
            lines.Add(Loc.Format("card.warlock.effect." + data.warlockEffect, amount, units));
            if (data.warlockEffect == WarlockEffect.BagDamage && source != null)
            {
                var hit = new InstantActionEntry { kind = InstantActionKind.Damage, amount = units, targetTag = EffectTargetTag.Enemy };
                int damage = hit.ComputePreviewAmount(source, target, card.Enchantment, Card.DamageScaleFor(source));
                lines.Add(Loc.Format("card.warlock.bagDamagePreview", damage));
            }
        }
        if (data.healAfterRewind > 0)
        {
            var heal = new InstantActionEntry { kind = InstantActionKind.Heal, amount = data.healAfterRewind };
            lines.Add(Loc.Format("card.warlock.healAfterRewind", DescribeAction(heal, card, source, target)));
        }
        foreach (var effect in data.appliedEffects)
            lines.Add(effect.Describe(effectBonus));
        if (data.drawCardsOnPlay > 0)
            lines.Add(Loc.Format("card.draw", data.drawCardsOnPlay + effectBonus));
        foreach (var action in data.parryActions)
            lines.Add(Loc.Format("card.parry", DescribeAction(action, card, source, target)));
        foreach (var effect in data.parryEffects)
            lines.Add(Loc.Format("card.parry", effect.Describe(effectBonus)));
        var talent = data.talentEffect;
        if (data.cardType == CardType.Power && talent.trigger != CardData.TalentTrigger.None)
        {
            if (talent.selfDamage > 0) lines.Add(Loc.Format("card.talent.selfDamage", talent.selfDamage + effectBonus));
            if (talent.UsesChance)
                lines.Add(Loc.Format("card.talent." + talent.trigger, System.Math.Min(100, talent.chance + effectBonus)));
            else if (talent.trigger == CardData.TalentTrigger.VictoryRelics)
                lines.Add(Loc.Format("card.talent.VictoryRelics", talent.stacks + effectBonus));
            else if (talent.RequiresElement)
                lines.Add(Loc.Format("card.talent.chooseElement", talent.stacks + effectBonus, talent.interval));
            else
            {
                string effect = new AppliedEffectEntry { statusType = talent.status, stacks = talent.stacks }.Describe(effectBonus);
                lines.Add(Loc.Format("card.talent." + talent.trigger, effect, talent.interval));
            }
            if (talent.duration > 0) lines.Add(Loc.Format("card.talent.duration", talent.duration));
        }
        var special = data.monkEffect;
        if (special.kind is not (CardData.MonkEffectKind.None or CardData.MonkEffectKind.FlameTongue or
            CardData.MonkEffectKind.HealingStream or CardData.MonkEffectKind.WindBreath))
            lines.Add(Loc.Format("card.monk.effect." + special.kind, special.amount, special.secondaryAmount, special.duration));
        var condition = data.elementalCondition;
        if (condition.Enabled)
        {
            var outcomes = new List<string>();
            if (special.kind is CardData.MonkEffectKind.FlameTongue or CardData.MonkEffectKind.HealingStream or CardData.MonkEffectKind.WindBreath)
                outcomes.Add(Loc.Format("card.monk.effect." + special.kind, special.amount));
            if (special.kind == CardData.MonkEffectKind.HealingHands)
                outcomes.Add(Loc.Get("card.monk.effect.HealingHandsCondition"));
            if (condition.damageToAllEnemies) outcomes.Add(Loc.Get("card.elemental.allEnemies"));
            foreach (var action in condition.actions) outcomes.Add(DescribeAction(action, card, source, target));
            foreach (var effect in condition.effects) outcomes.Add(effect.Describe(effectBonus));
            if (outcomes.Count > 0)
                lines.Add(Loc.Format("card.elemental.condition", Loc.Get("effect.name." + condition.type),
                    condition.cost, string.Join(". ", outcomes)));
        }
        if (card.Enchantment != CardEnchantment.None)
        {
            string key = "card.enchant." + card.Enchantment;
            lines.Add(Loc.Format("card.enchant.applied", Loc.Get(key + ".name"), Loc.Get(key + ".desc")));
        }
        if (data.curseBehavior != CardData.CurseBehavior.None)
            lines.Add(Loc.Get("card.curse." + data.curseBehavior));
        return string.Join("\n", lines);
    }

    public static string DescribeTiming(CardInstance card)
    {
        if (card.Enchantment == CardEnchantment.Strangeness)
        {
            string range = Loc.Get("card.timing.range");
            return Loc.Format("card.timing", range, range);
        }
        return Loc.Format("card.timing", card.CastTime, card.data.effectDelaySeconds);
    }

    public static string DescribeProperties(CardInstance card)
    {
        var properties = card.EffectiveProperties;
        var lines = new List<string>();
        if ((properties & CardPropertyFlags.SingleUse) != 0)
            lines.Add(Loc.Get("card.property.singleUse"));
        else if (card.data.warlockEffect == WarlockEffect.Cleanse && (properties & CardPropertyFlags.Exhaust) != 0)
            lines.Add(Loc.Format("card.warlock.cleanseUses", card.data.warlockAmount));
        else if (card.data.cardType == CardType.Power || (properties & CardPropertyFlags.Exhaust) != 0)
            lines.Add(Loc.Get("card.property.exhaust"));
        if ((properties & CardPropertyFlags.FrontOfDraw) != 0)
            lines.Add(Loc.Get("card.property.frontOfDraw"));
        return string.Join(", ", lines);
    }

    private static string DescribeAction(InstantActionEntry original, CardInstance card, Combatant source, Combatant target)
    {
        var action = original.WithNumericBonus(card.EffectBonus);
        var recipient = action.targetTag switch
        {
            EffectTargetTag.Player => source,
            EffectTargetTag.Enemy => target,
            _ => null
        };
        return action.Describe(action.ComputePreviewAmount(source, recipient, card.Enchantment, Card.DamageScaleFor(source)));
    }
}
