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
    private System.Action<CardInstance> onPick;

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

    public void OpenPicker(IReadOnlyList<CardInstance> cards, System.Action<CardInstance> pick)
    {
        ShowComparison(false);
        onPick = pick;
        ShowTabs(false);
        ShowPile(cards);
        ScreenManager.Instance.OpenOverlay(gameObject);
        cardContainer.GetComponentInChildren<Button>()?.Select();
    }

    public void OpenUpgradePicker(IReadOnlyList<CardInstance> cards, System.Action<CardInstance> upgrade)
    {
        OpenPicker(cards, card =>
        {
            var preview = card.CreateCopy();
            if (!preview.TryUpgrade()) return;

            ShowComparison(true);
            beforeUpgrade.Show(card, showRarity: true);
            afterUpgrade.Show(preview, showRarity: true);
            confirmUpgrade.onClick.RemoveAllListeners();
            confirmUpgrade.onClick.AddListener(() =>
            {
                Close();
                upgrade(card);
            });
            backToPicker.onClick.RemoveAllListeners();
            backToPicker.onClick.AddListener(() => OpenUpgradePicker(cards, upgrade));
            ScreenManager.Instance.OpenOverlay(gameObject);
            confirmUpgrade.Select();
        });
    }

    private void ShowComparison(bool visible)
    {
        if (upgradeComparison == null) return;
        upgradeComparison.SetActive(visible);
        cardContainer.GetComponentInParent<ScrollRect>(true).gameObject.SetActive(!visible);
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
        foreach (Transform child in cardContainer)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        foreach (var instance in pile)
        {
            GameObject obj = Instantiate(cardPreviewPrefab, cardContainer);
            obj.GetComponent<CardPreviewDisplay>().Show(instance, showRarity: onPick != null);
            if (onPick == null) continue;
            var button = obj.AddComponent<Button>();
            button.targetGraphic = obj.GetComponent<Graphic>();
            button.targetGraphic.raycastTarget = true;
            button.onClick.AddListener(() =>
            {
                var pick = onPick;
                onPick = null;
                Close();
                pick?.Invoke(instance);
            });
        }
    }
}
