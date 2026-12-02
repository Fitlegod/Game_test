using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RewardScreen : MonoBehaviour
{
    public Button continueButton;
    [SerializeField] private TMP_Text amountText;
    [SerializeField] private TMP_Text totalText;
    [SerializeField] private RectTransform panel;
    [SerializeField] private GameObject potionOffer;
    [SerializeField] private TMP_Text potionName;
    [SerializeField] private TMP_Text potionDescription;
    [SerializeField] private TMP_Text takeLabel;
    [SerializeField] private Image potionIcon;
    [SerializeField] private Button takePotionButton;

    private MapRunState run;
    private PotionData offeredPotion;
    private readonly Queue<(CardData[] cards, Action onSkip)> offers = new Queue<(CardData[], Action)>();
    private Button chooseCards;
    private Button skipCards;
    private Button rest;
    private Button upgrade;
    private TMP_Text title;
    private GameObject relicOffer;
    private Button takeRelicButton;
    private RelicId? offeredRelic;
    private Action<RelicId> acquireRelic;
    private bool campfire;
    private long shownTotal;

    void Awake()
    {
        title = panel.Find("Title").GetComponent<TMP_Text>();
        relicOffer = Instantiate(potionOffer, panel);
        relicOffer.name = "RelicOffer";
        takeRelicButton = relicOffer.GetComponentInChildren<Button>(true);
        takeRelicButton.name = "TakeRelic";
        ConfigureRelicButton(takeRelicButton, "ui.reward.takeRelic", 16, TakeRelic);
        var skipRelicButton = Instantiate(takeRelicButton, relicOffer.transform);
        skipRelicButton.name = "SkipRelic";
        ConfigureRelicButton(skipRelicButton, "ui.reward.skipRelic", 286, DismissRelic);
        takePotionButton.onClick.AddListener(TakePotion);
        chooseCards = MakeButton("ui.reward.choose", ChooseCards);
        skipCards = MakeButton("ui.reward.skip", SkipCards);
        rest = MakeButton("ui.campfire.rest", () => Rest?.Invoke());
        upgrade = MakeButton("ui.campfire.upgrade", () => Upgrade?.Invoke());
    }

    public DeckPileScreen Picker { get; set; }
    public Action Rest { get; set; }
    public Action Upgrade { get; set; }
    public bool CanLeave => !campfire && !offeredRelic.HasValue && offers.Count == 0;

    public void Show(int amount, PotionData potion, MapRunState state, bool chest,
        RelicId? relic, Sprite relicIcon, Action<RelicId> onTakeRelic, CardData[] battleCards = null)
    {
        campfire = false;
        var localization = title.GetComponent<LocalizedText>();
        if (localization != null) localization.enabled = false;
        title.text = Loc.Get(chest ? "ui.reward.chest" : "ui.reward.title");
        amountText.text = Loc.Format("ui.reward.amount", amount);
        run = state;
        offers.Clear();
        AddCardOffer(battleCards);
        offeredRelic = relic;
        acquireRelic = onTakeRelic;
        if (relic.HasValue)
        {
            relicOffer.transform.Find("PotionName").GetComponent<TMP_Text>().text = Loc.Get("relic." + relic.Value + ".name");
            relicOffer.transform.Find("PotionDescription").GetComponent<TMP_Text>().text = Loc.Get("relic." + relic.Value + ".desc");
            var icon = relicOffer.transform.Find("PotionIcon").GetComponent<Image>();
            icon.sprite = relicIcon;
            icon.color = Color.white;
            icon.preserveAspect = true;
        }
        RefreshTotal();
        offeredPotion = potion;
        RefreshPotionOffer();
        RefreshLayout();
        SelectRewardAction();
    }

    public void ShowCampfire(bool canUpgrade)
    {
        campfire = true;
        run = null;
        offeredPotion = null;
        offeredRelic = null;
        acquireRelic = null;
        title.text = Loc.Get("ui.campfire.title");
        upgrade.interactable = canUpgrade;
        RefreshLayout();
        rest.Select();
    }

    private void Update()
    {
        if (run == null) return;
        if (shownTotal != run.Purpurus) RefreshTotal();
        if (offeredPotion != null && takePotionButton.interactable != run.HasFreePotionSlot)
            RefreshPotionOffer();
    }

    private void RefreshTotal()
    {
        shownTotal = run.Purpurus;
        totalText.text = Loc.Format("ui.reward.total", shownTotal);
    }

    private void TakePotion()
    {
        if (offeredPotion == null || !run.TryStorePotion(offeredPotion)) return;
        offeredPotion = null;
        RefreshPotionOffer();
        RefreshLayout();
        SelectRewardAction();
    }

    private void RefreshPotionOffer()
    {
        potionOffer.SetActive(offeredPotion != null);
        if (offeredPotion == null) return;

        potionName.text = Loc.Get(offeredPotion.nameKey);
        potionDescription.text = Loc.Get(offeredPotion.descriptionKey);
        potionIcon.sprite = offeredPotion.icon;
        potionIcon.color = Color.white;
        takePotionButton.interactable = run.HasFreePotionSlot;
        takeLabel.text = run.HasFreePotionSlot ? Loc.Get("ui.reward.takePotion") : Loc.Get("ui.reward.potionSlotsFull");
    }

    private static void ConfigureRelicButton(Button button, string textKey, float x, UnityEngine.Events.UnityAction action)
    {
        var rect = (RectTransform)button.transform;
        rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 258);
        var label = button.GetComponentInChildren<TMP_Text>(true);
        label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 258);
        label.text = Loc.Get(textKey);
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(action);
    }

    public void AddCardOffer(CardData[] cards, Action onSkip = null)
    {
        if (cards?.Length > 0) offers.Enqueue((cards, onSkip));
    }

    private void TakeRelic()
    {
        if (!offeredRelic.HasValue) return;
        acquireRelic?.Invoke(offeredRelic.Value);
        RefreshTotal();
        DismissRelic();
    }

    private void DismissRelic()
    {
        offeredRelic = null;
        acquireRelic = null;
        RefreshLayout();
        SelectRewardAction();
    }

    private Button MakeButton(string key, UnityEngine.Events.UnityAction onClick)
    {
        var button = Instantiate(continueButton, panel);
        var localizer = button.GetComponentInChildren<LocalizedText>(true);
        if (localizer != null) localizer.enabled = false;
        button.GetComponentInChildren<TMP_Text>().text = Loc.Get(key);
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(onClick);
        return button;
    }

    private void ChooseCards()
    {
        if (offers.Count == 0 || Picker == null) return;
        var cards = Array.ConvertAll(offers.Peek().cards, data => new CardInstance(data));
        Picker.OpenPicker(cards, selected =>
        {
            run.AddCard(selected.data);
            offers.Dequeue();
            RefreshLayout();
            SelectRewardAction();
        });
    }

    private void SkipCards()
    {
        if (offers.Count == 0) return;
        offers.Dequeue().onSkip?.Invoke();
        RefreshLayout();
        SelectRewardAction();
    }

    private void SelectRewardAction()
    {
        if (offeredRelic.HasValue) takeRelicButton.Select();
        else if (CanLeave) continueButton.Select();
        else chooseCards.Select();
    }

    private void RefreshLayout()
    {
        float y = 156;
        var purpurusRow = (RectTransform)amountText.transform.parent;
        Place(purpurusRow, !campfire, 94);
        Place((RectTransform)totalText.transform, !campfire, 44);
        Place((RectTransform)relicOffer.transform, !campfire && offeredRelic.HasValue, 158);
        Place((RectTransform)potionOffer.transform, !campfire && offeredPotion != null, 158);
        Place((RectTransform)chooseCards.transform, !campfire && offers.Count > 0, 54);
        Place((RectTransform)skipCards.transform, !campfire && offers.Count > 0, 54);
        if (!campfire && offers.Count > 0)
        {
            var current = offers.Peek();
            chooseCards.GetComponentInChildren<TMP_Text>().text = current.onSkip == null
                ? Loc.Get("ui.reward.choose")
                : Loc.Format("ui.reward.chooseRarity", Loc.Get("card.rarity." + current.cards[0].rarity));
            skipCards.GetComponentInChildren<TMP_Text>().text = Loc.Get(current.onSkip == null
                ? "ui.reward.skip" : "ui.reward.skipForCurse");
        }
        Place((RectTransform)continueButton.transform, CanLeave, 64);
        Place((RectTransform)rest.transform, campfire, 64);
        Place((RectTransform)upgrade.transform, campfire, 64);
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, y + 12);

        void Place(RectTransform row, bool shown, float height)
        {
            row.gameObject.SetActive(shown);
            if (!shown) return;
            row.anchorMin = row.anchorMax = new Vector2(.5f, 1);
            row.pivot = new Vector2(.5f, 1);
            row.anchoredPosition = new Vector2(0, -y);
            row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            y += height + 12;
        }
    }
}
