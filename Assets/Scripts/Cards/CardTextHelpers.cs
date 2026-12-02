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
        var lines = new List<string>();
        foreach (var action in data.instantActions)
            lines.Add(DescribeAction(action, source, target));
        foreach (var effect in data.appliedEffects)
            lines.Add(effect.Describe());
        if (data.drawCardsOnPlay > 0)
            lines.Add(Loc.Format("card.draw", data.drawCardsOnPlay));
        foreach (var action in data.parryActions)
            lines.Add(Loc.Format("card.parry", DescribeAction(action, source, target)));
        foreach (var effect in data.parryEffects)
            lines.Add(Loc.Format("card.parry", effect.Describe()));
        if (card.HasBlockEquality)
            lines.Add(Loc.Get("card.enchant.blockEquality"));
        if (data.curseBehavior != CardData.CurseBehavior.None)
            lines.Add(Loc.Get("card.curse." + data.curseBehavior));
        return string.Join("\n", lines);
    }

    public static string DescribeProperties(CardInstance card)
    {
        var properties = card.EffectiveProperties;
        var lines = new List<string>();
        if ((properties & CardPropertyFlags.Exhaust) != 0)
            lines.Add(Loc.Get("card.property.exhaust"));
        if ((properties & CardPropertyFlags.FrontOfDraw) != 0)
            lines.Add(Loc.Get("card.property.frontOfDraw"));
        return string.Join(", ", lines);
    }

    private static string DescribeAction(InstantActionEntry action, Combatant source, Combatant target)
    {
        if (source == null)
            return action.Describe(action.amount);

        var recipient = action.targetTag switch
        {
            EffectTargetTag.Player => source,
            EffectTargetTag.Enemy => target,
            _ => null
        };
        return action.Describe(action.ComputePreviewAmount(source, recipient));
    }
}
