using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class PotionSlotView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Button button;
    [SerializeField] private Image bottle;
    [SerializeField] private Image liquid;

    private Sprite emptyIcon;
    private Color emptyColor;
    private PotionData potion;
    private bool showingTooltip;

    public void Show(PotionData value)
    {
        if (emptyIcon == null)
        {
            emptyIcon = bottle.sprite;
            emptyColor = bottle.color;
        }
        if (potion == value && button.interactable == (value != null)) return;

        HideTooltip();
        potion = value;
        button.interactable = value != null;
        bottle.sprite = value != null && value.icon != null ? value.icon : emptyIcon;
        bottle.color = value != null ? Color.white : emptyColor;
        liquid.enabled = value != null && bottle.sprite == emptyIcon;
        if (liquid.enabled) liquid.color = value.color;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (potion == null || EffectTooltip.Instance == null) return;
        var slot = (RectTransform)transform;
        var anchor = RectTransformUtility.WorldToScreenPoint(eventData.enterEventCamera,
            slot.TransformPoint(new Vector3(slot.rect.xMax, slot.rect.center.y, 0)));
        EffectTooltip.Instance.ShowContent(Loc.Get(potion.nameKey), Loc.Get(potion.descriptionKey), anchor);
        showingTooltip = true;
    }

    public void OnPointerExit(PointerEventData eventData) => HideTooltip();

    void OnDisable() => HideTooltip();

    public void HideTooltip()
    {
        if (!showingTooltip) return;
        showingTooltip = false;
        if (EffectTooltip.Instance != null) EffectTooltip.Instance.Hide();
    }
}
