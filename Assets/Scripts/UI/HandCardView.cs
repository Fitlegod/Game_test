using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class HandCardView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private Image illustration;
    [SerializeField] private TMP_Text nameLabel;

    private Card card;
    private HandCardTooltip tooltip;

    public void Initialize(Card card, HandCardTooltip tooltip)
    {
        this.card = card;
        this.tooltip = tooltip;

        Sprite sprite = card.data.illustration;
        illustration.sprite = sprite;
        illustration.enabled = sprite != null;
        nameLabel.text = card.data.DisplayName;
        nameLabel.enabled = sprite == null;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (tooltip != null) tooltip.ShowHover(card);
    }

    public void OnPointerExit(PointerEventData eventData) => ClearHover();

    private void OnDisable() => ClearHover();

    private void ClearHover()
    {
        if (tooltip != null) tooltip.ClearHover(card);
    }
}
