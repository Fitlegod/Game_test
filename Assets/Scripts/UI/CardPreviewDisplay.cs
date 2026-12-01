using UnityEngine;
using TMPro;

public class CardPreviewDisplay : MonoBehaviour
{
    public TMP_Text nameLabel;
    public TMP_Text effectLabel;
    public TMP_Text propertiesLabel;

    public void Show(CardInstance instance)
    {
        CardData data = instance.data;
        if (nameLabel != null) nameLabel.text = data.DisplayName;

        if (effectLabel != null) effectLabel.text = CardTextHelpers.DescribeEffects(instance);
        if (propertiesLabel != null) propertiesLabel.text = CardTextHelpers.DescribeProperties(instance);
    }
}
