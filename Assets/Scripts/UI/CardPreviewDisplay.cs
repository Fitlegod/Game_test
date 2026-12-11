using UnityEngine;
using TMPro;

public class CardPreviewDisplay : MonoBehaviour
{
    public TMP_Text nameLabel;
    public TMP_Text effectLabel;
    public TMP_Text propertiesLabel;

    public void Show(CardInstance instance, bool showRarity = false, bool showTiming = false)
    {
        CardData data = instance.data;
        if (nameLabel != null)
            nameLabel.text = showRarity && data.rarity != CardRarity.Starting ? data.DisplayName + "\n" + Loc.Get("card.rarity." + data.rarity) : data.DisplayName;

        if (effectLabel != null)
        {
            string effects = CardTextHelpers.DescribeEffects(instance);
            effectLabel.text = showTiming ? CardTextHelpers.DescribeTiming(instance) + "\n" + effects : effects;
        }
        if (propertiesLabel != null) propertiesLabel.text = CardTextHelpers.DescribeProperties(instance);
    }
}
