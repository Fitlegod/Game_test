using TMPro;
using UnityEngine;

public class HandCardTooltip : MonoBehaviour
{
    [SerializeField] private RectTransform panel;
    [SerializeField] private TMP_Text label;

    private CombatManager combat;
    private TargetSelectionManager selection;
    private Card hoveredCard;
    private Card shownCard;
    private Combatant shownTarget;
    private int shownVersion;
    private float measuredWidth;
    private float preferredHeight;

    public void Initialize(CombatManager combat, TargetSelectionManager selection)
    {
        this.combat = combat;
        this.selection = selection;
    }

    public void ShowHover(Card card)
    {
        if (ScreenManager.Instance?.HasOverlay != true) hoveredCard = card;
    }

    public void ClearHover(Card card)
    {
        if (hoveredCard == card) hoveredCard = null;
    }

    private void OnDisable()
    {
        hoveredCard = null;
        Hide();
    }

    private void LateUpdate()
    {
        if (combat == null || selection == null || ScreenManager.Instance?.HasOverlay == true)
        {
            hoveredCard = null;
            Hide();
            return;
        }

        var pending = selection.PendingCard;
        var card = pending != null ? pending : hoveredCard;
        if (card == null || !card.isActiveAndEnabled)
        {
            Hide();
            return;
        }

        var target = pending != null ? selection.HoveredTarget : null;
        if (card != shownCard || target != shownTarget || combat.StateVersion != shownVersion)
        {
            shownCard = card;
            shownTarget = target;
            shownVersion = combat.StateVersion;
            RefreshText(card.instance, target);
            panel.gameObject.SetActive(true);
        }

        PositionAbove((RectTransform)card.transform.parent);
    }

    private void Hide()
    {
        shownCard = null;
        shownTarget = null;
        if (panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
    }

    private void RefreshText(CardInstance card, Combatant target)
    {
        var data = card.data;
        string header = Loc.Format("card.tooltip.header",
            Loc.Get("card.type." + data.cardType), Loc.Get("card.rarity." + data.rarity),
            data.timeCostSeconds, data.effectDelaySeconds);
        string effects = CardTextHelpers.DescribeEffects(card, combat.player, target);
        string properties = CardTextHelpers.DescribeProperties(card);
        label.text = "<b>" + data.DisplayName + "</b>\n" + header;
        if (effects.Length > 0) label.text += "\n" + effects;
        if (properties.Length > 0) label.text += "\n" + properties;
        measuredWidth = 0;
    }

    private void PositionAbove(RectTransform slot)
    {
        const float margin = 12f;
        const float padding = 28f;
        var area = (RectTransform)transform;
        Rect bounds = area.rect;
        float width = Mathf.Min(390f, Mathf.Max(1f, bounds.width - 2 * margin));
        if (width != measuredWidth)
        {
            measuredWidth = width;
            preferredHeight = label.GetPreferredValues(label.text, Mathf.Max(1f, width - padding), 0f).y + padding;
        }
        float height = Mathf.Min(preferredHeight, Mathf.Max(1f, bounds.height - 2 * margin));
        Vector3 top = area.InverseTransformPoint(slot.TransformPoint(new Vector3(slot.rect.center.x, slot.rect.yMax)));
        float x = Mathf.Clamp(top.x, bounds.xMin + margin + width / 2, bounds.xMax - margin - width / 2);
        float y = Mathf.Clamp(top.y + margin, bounds.yMin + margin, bounds.yMax - margin - height);
        panel.sizeDelta = new Vector2(width, height);
        panel.anchoredPosition = new Vector2(x, y);
    }
}
