[System.Serializable]
public class CardInstance
{
    public CardData data;
    public CardPropertyFlags instanceProperties;
    [UnityEngine.SerializeField] private bool blockEquality;

    public CardInstance(CardData data)
    {
        this.data = data;
    }

    public CardPropertyFlags EffectiveProperties =>
        data.properties | instanceProperties;

    public bool CanUpgrade =>
        data != null && data.cardType != CardType.Curse && data.HasValidUpgrade;

    public bool HasBlockEquality => blockEquality;
    public void AddBlockEquality() => blockEquality = true;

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
            blockEquality = blockEquality
        };
    }
}
