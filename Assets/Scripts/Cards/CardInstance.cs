[System.Serializable]
public class CardInstance
{
    public CardData data;
    public CardPropertyFlags instanceProperties;
    internal bool IsStarting { get; set; }
    internal int PlayCount { get; set; }
    internal int CastDiscount { get; set; }
    internal int CombatUses { get; set; }
    [UnityEngine.SerializeField] private bool blockEquality;
    [UnityEngine.SerializeField] private CardEnchantment enchantment;

    public CardInstance(CardData data)
    {
        this.data = data;
    }

    public CardPropertyFlags EffectiveProperties
    {
        get
        {
            var properties = data.properties | instanceProperties;
            if (Enchantment == CardEnchantment.Restoration) properties &= ~CardPropertyFlags.Exhaust;
            if (Enchantment == CardEnchantment.Duality) properties |= CardPropertyFlags.Exhaust;
            return properties;
        }
    }

    public bool CanUpgrade =>
        data != null && data.cardType != CardType.Curse && data.HasValidUpgrade;

    public CardEnchantment Enchantment => blockEquality ? CardEnchantment.BlockEquality : enchantment;
    public bool HasBlockEquality => Enchantment == CardEnchantment.BlockEquality;
    public void AddBlockEquality() => TryEnchant(CardEnchantment.BlockEquality);

    public bool CanEnchant(CardEnchantment value)
    {
        if (data == null || Enchantment != CardEnchantment.None) return false;
        return value switch
        {
            CardEnchantment.Speed or CardEnchantment.Strangeness or CardEnchantment.Firstness or CardEnchantment.Duality => true,
            CardEnchantment.Power or CardEnchantment.DamageEquality => data.cardType == CardType.Attack,
            CardEnchantment.Defense or CardEnchantment.BlockEquality => data.GivesBlock,
            CardEnchantment.Growth => data.cardType == CardType.Power,
            CardEnchantment.Restoration => (EffectiveProperties & CardPropertyFlags.Exhaust) != 0,
            CardEnchantment.Versatility => data.cardType == CardType.Attack || data.GivesBlock,
            _ => false
        };
    }

    public bool TryEnchant(CardEnchantment value)
    {
        if (!CanEnchant(value)) return false;
        enchantment = value;
        return true;
    }

    internal void RestoreEnchantment(CardEnchantment value) => enchantment = value;

    public int CastTime => Enchantment == CardEnchantment.Speed
        ? System.Math.Max(0, data.timeCostSeconds - 1) : data.timeCostSeconds;
    internal int EffectBonus => Enchantment == CardEnchantment.Growth ? 1 : 0;

    public bool TryUpgrade()
    {
        if (!CanUpgrade)
            return false;

        data = data.upgradedVersion;
        return true;
    }

    public CardInstance CreateCopy()
    {
        return new CardInstance(data)
        {
            instanceProperties = instanceProperties,
            blockEquality = blockEquality,
            enchantment = enchantment
        };
    }
}

public enum CardEnchantment
{
    None, Speed, Power, Defense, Growth, Strangeness, Restoration, Firstness,
    DamageEquality, BlockEquality, Versatility, Duality
}
