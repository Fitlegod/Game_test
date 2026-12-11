using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class DeckPileScreen : MonoBehaviour
{
    public Transform cardContainer;
    public GameObject cardPreviewPrefab;
    public DeckManager deckManager;

    public Button characterDeckTab;
    public Button drawPileTab;
    public Button discardPileTab;
    public Button exhaustPileTab;
    public Button closeButton;
    [SerializeField] private GameObject upgradeComparison;
    [SerializeField] private CardPreviewDisplay beforeUpgrade;
    [SerializeField] private CardPreviewDisplay afterUpgrade;
    [SerializeField] private Button confirmUpgrade;
    [SerializeField] private Button backToPicker;
    private static readonly StatusEffectType[] Elements =
        { StatusEffectType.Fire, StatusEffectType.Earth, StatusEffectType.Water, StatusEffectType.Air };
    private System.Action<CardInstance> onPick;
    private System.Action<StatusEffectType> onElementPick;
    private readonly List<PreviewRow> previewRows = new List<PreviewRow>();
    private ScrollRect pileScroll;

    private sealed class PreviewRow
    {
        public CardPreviewDisplay display;
        public Button button;
        public bool raycastsInViewer;
        public CardInstance card;
        public StatusEffectType? element;
    }

    void Awake()
    {
        characterDeckTab.onClick.AddListener(() => ShowPile(deckManager.CharacterDeck));
        drawPileTab.onClick.AddListener(() => ShowPile(deckManager.DrawPile));
        discardPileTab.onClick.AddListener(() => ShowPile(deckManager.DiscardPile));
        exhaustPileTab.onClick.AddListener(() => ShowPile(deckManager.ExhaustPile));
        closeButton.onClick.AddListener(Close);
    }

    public void Open() => OpenToPile(PileKind.CharacterDeck);

    public void OpenToPile(PileKind pile)
    {
        ShowComparison(false);
        onPick = null;
        onElementPick = null;
        ShowTabs(true);
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat)
            TargetSelectionManager.Instance?.CancelSelection();
        switch (pile)
        {
            case PileKind.CharacterDeck: ShowPile(deckManager.CharacterDeck); break;
            case PileKind.Draw: ShowPile(deckManager.DrawPile); break;
            case PileKind.Discard: ShowPile(deckManager.DiscardPile); break;
            case PileKind.Exhaust: ShowPile(deckManager.ExhaustPile); break;
        }
        ScreenManager.Instance.OpenOverlay(gameObject);
    }

    public void Close() => ScreenManager.Instance.CloseOverlay(gameObject);

    private void OnDisable()
    {
        onPick = null;
        onElementPick = null;
    }

    internal void OpenElementPicker(System.Action<StatusEffectType> pick)
    {
        ShowComparison(false);
        onPick = null;
        onElementPick = pick;
        ShowTabs(false);
        for (int i = 0; i < Elements.Length; i++)
        {
            if (i == previewRows.Count) previewRows.Add(CreatePreviewRow());
            var row = previewRows[i];
            var element = Elements[i];
            row.element = element;
            row.card = null;
            row.display.nameLabel.text = Loc.Get("effect.name." + element);
            row.display.effectLabel.text = Loc.Get("card.talent.element." + element);
            row.display.propertiesLabel.text = "";
            row.button.targetGraphic.raycastTarget = true;
            row.button.enabled = true;
            row.display.gameObject.SetActive(true);
        }
        HideRowsAfter(Elements.Length);
        ScreenManager.Instance.OpenOverlay(gameObject);
        previewRows[0].button.Select();
    }

    public void OpenPicker(IReadOnlyList<CardInstance> cards, System.Action<CardInstance> pick)
    {
        ShowComparison(false);
        onPick = pick;
        onElementPick = null;
        ShowTabs(false);
        ShowPile(cards);
        ScreenManager.Instance.OpenOverlay(gameObject);
        cardContainer.GetComponentInChildren<Button>()?.Select();
    }

    public void OpenUpgradePicker(IReadOnlyList<CardInstance> cards, System.Action<CardInstance> upgrade)
        => OpenChangePicker(cards, card => card.TryUpgrade(), upgrade, "ui.campfire.confirmUpgrade");

    public void OpenChangePicker(IReadOnlyList<CardInstance> cards, System.Action<CardInstance> previewChange,
        System.Action<CardInstance> confirm, string confirmKey, long? price = null)
    {
        OpenPicker(cards, card =>
        {
            var preview = previewChange != null ? card.CreateCopy() : null;
            if (preview != null) previewChange(preview);
            ShowComparison(true);
            beforeUpgrade.Show(card, showRarity: true, showTiming: true);
            afterUpgrade.gameObject.SetActive(preview != null);
            if (preview != null) afterUpgrade.Show(preview, showRarity: true, showTiming: true);
            foreach (var label in upgradeComparison.GetComponentsInChildren<LocalizedText>(true))
            {
                if (label.locKey != "ui.campfire.beforeUpgrade" && label.locKey != "ui.campfire.afterUpgrade") continue;
                label.enabled = false;
                bool before = label.locKey == "ui.campfire.beforeUpgrade";
                label.gameObject.SetActive(before || preview != null);
                label.GetComponent<TMPro.TMP_Text>().text = Loc.Get(!price.HasValue ? label.locKey
                    : before ? "ui.shop.before" : "ui.shop.after");
            }
            var confirmText = confirmUpgrade.GetComponentInChildren<LocalizedText>(true);
            confirmText.enabled = false;
            confirmText.GetComponent<TMPro.TMP_Text>().text = price.HasValue ? Loc.Format(confirmKey, price.Value) : Loc.Get(confirmKey);
            confirmUpgrade.onClick.RemoveAllListeners();
            confirmUpgrade.onClick.AddListener(() =>
            {
                Close();
                confirm(card);
            });
            backToPicker.onClick.RemoveAllListeners();
            backToPicker.onClick.AddListener(() => OpenChangePicker(cards, previewChange, confirm, confirmKey, price));
            ScreenManager.Instance.OpenOverlay(gameObject);
            confirmUpgrade.Select();
        });
    }

    private void ShowComparison(bool visible)
    {
        if (upgradeComparison == null) return;
        upgradeComparison.SetActive(visible);
        if (pileScroll == null) pileScroll = cardContainer.GetComponentInParent<ScrollRect>(true);
        pileScroll.gameObject.SetActive(!visible);
    }

    private void ShowTabs(bool visible)
    {
        characterDeckTab.gameObject.SetActive(visible);
        drawPileTab.gameObject.SetActive(visible);
        discardPileTab.gameObject.SetActive(visible);
        exhaustPileTab.gameObject.SetActive(visible);
    }

    private void ShowPile(IReadOnlyList<CardInstance> pile)
    {
        bool choosing = onPick != null;
        for (int i = 0; i < pile.Count; i++)
        {
            if (i == previewRows.Count) previewRows.Add(CreatePreviewRow());
            var row = previewRows[i];
            row.card = pile[i];
            row.element = null;
            row.display.Show(row.card, showRarity: choosing);
            row.button.targetGraphic.raycastTarget = choosing || row.raycastsInViewer;
            row.button.enabled = choosing;
            row.display.gameObject.SetActive(true);
        }
        HideRowsAfter(pile.Count);
    }

    private void HideRowsAfter(int visible)
    {
        for (int i = visible; i < previewRows.Count; i++)
        {
            previewRows[i].card = null;
            previewRows[i].element = null;
            previewRows[i].display.gameObject.SetActive(false);
        }
    }

    private PreviewRow CreatePreviewRow()
    {
        var obj = Instantiate(cardPreviewPrefab, cardContainer);
        var button = obj.GetComponent<Button>() ?? obj.AddComponent<Button>();
        button.targetGraphic = obj.GetComponent<Graphic>();
        var row = new PreviewRow
        {
            display = obj.GetComponent<CardPreviewDisplay>(),
            button = button,
            raycastsInViewer = button.targetGraphic.raycastTarget
        };
        button.onClick.AddListener(() =>
        {
            var selectElement = onElementPick;
            if (selectElement != null && row.element is StatusEffectType element)
            {
                Close();
                selectElement(element);
                return;
            }

            var pick = onPick;
            var card = row.card;
            if (pick == null || card == null) return;
            Close();
            pick(card);
        });
        return row;
    }
}
