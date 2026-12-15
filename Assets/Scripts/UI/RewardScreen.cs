using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class RewardScreen : MonoBehaviour
{
    public Button continueButton;
    [SerializeField] private TMP_Text amountText;
    [SerializeField] private RectTransform panel;
    [SerializeField] private GameObject potionOffer;
    [SerializeField] private TMP_Text potionName;
    [SerializeField] private TMP_Text potionDescription;
    [SerializeField] private TMP_Text takeLabel;
    [SerializeField] private Image potionIcon;
    [SerializeField] private Button takePotionButton;

    private MapRunState run;
    private PotionData offeredPotion;
    private readonly Queue<PotionData> extraPotions = new Queue<PotionData>();
    private readonly Queue<(CardData[] cards, bool required, bool curseOnSkip)> offers = new();
    private Button chooseCards;
    private Button skipCards;
    private Button rest;
    private Button upgrade;
    private TMP_Text title;
    private GameObject relicOffer;
    private Button takeRelicButton;
    private Button skipRelicButton;
    private RelicId? offeredRelic;
    private readonly Queue<RelicId> extraRelics = new Queue<RelicId>();
    private Func<RelicId, Sprite> findRelicIcon;
    private bool requiredRelic;
    private Action<RelicId> acquireRelic;
    private bool campfire;
    private long shopBalance;
    private RunShop shop;
    private Action<RelicId> onShopRelic;
    private readonly List<Button> shopButtons = new List<Button>();

    void Awake()
    {
        title = panel.Find("Title").GetComponent<TMP_Text>();
        var localization = title.GetComponent<LocalizedText>();
        if (localization != null) localization.enabled = false;
        relicOffer = Instantiate(potionOffer, panel);
        relicOffer.name = "RelicOffer";
        takeRelicButton = relicOffer.GetComponentInChildren<Button>(true);
        takeRelicButton.name = "TakeRelic";
        ConfigureRelicButton(takeRelicButton, "ui.reward.takeRelic", 16, TakeRelic);
        skipRelicButton = Instantiate(takeRelicButton, relicOffer.transform);
        skipRelicButton.name = "SkipRelic";
        ConfigureRelicButton(skipRelicButton, "ui.reward.skipRelic", 286, SkipRelic);
        takePotionButton.onClick.AddListener(TakePotion);
        chooseCards = MakeButton("ui.reward.choose", ChooseCards);
        skipCards = MakeButton("ui.reward.skip", SkipCards);
        rest = MakeButton("ui.campfire.rest", () => Rest?.Invoke());
        upgrade = MakeButton("ui.campfire.upgrade", () => Upgrade?.Invoke());
    }

    public DeckPileScreen Picker { get; set; }
    public Action Rest { get; set; }
    public Action Upgrade { get; set; }
    internal Action<Action> CommitChoice { get; set; }
    internal Action<CardRarity> SkipForCurse { get; set; }
    internal bool HasPendingRewards => offeredPotion != null || offeredRelic.HasValue || offers.Count > 0;
    internal RunShop CurrentShop => shop;
    public bool CanLeave => !campfire && !offeredRelic.HasValue && offers.Count == 0;

    private int rewardAmount;
    private string rewardTitle;

    internal void Show(MapRunState state, RunCheckpoint.PendingReward reward, Func<string, CardData> findCard,
        Func<string, PotionData> findPotion, Func<RelicId, Sprite> relicIcon, Action<RelicId> onTakeRelic)
    {
        campfire = false;
        shop = null;
        SetContinueLabel("ui.reward.continue");
        rewardTitle = reward.title;
        title.text = Loc.Get(rewardTitle);
        rewardAmount = reward.amount;
        if (rewardAmount >= 0) amountText.text = Loc.Format("ui.reward.amount", rewardAmount);
        run = state;
        RestoreCardOffers(reward.cardOffers, findCard);
        extraRelics.Clear();
        foreach (var id in reward.extraRelics ?? Array.Empty<int>()) extraRelics.Enqueue((RelicId)id);
        offeredRelic = reward.relic < 0 ? NextRelicOffer() : (RelicId?)reward.relic;
        requiredRelic = reward.relic >= 0 && reward.requiredRelic;
        acquireRelic = onTakeRelic;
        findRelicIcon = relicIcon;
        RefreshRelicOffer();
        extraPotions.Clear();
        foreach (var potion in reward.potions) extraPotions.Enqueue(findPotion(potion));
        offeredPotion = extraPotions.Count > 0 ? extraPotions.Dequeue() : null;
        RefreshPotionOffer();
        RefreshLayout();
        SelectRewardAction();
    }

    internal RunCheckpoint.PendingReward Capture() => new()
    {
        amount = rewardAmount,
        title = rewardTitle,
        relic = offeredRelic.HasValue ? (int)offeredRelic.Value : -1,
        requiredRelic = requiredRelic,
        extraRelics = extraRelics.Select(relic => (int)relic).ToArray(),
        potions = offeredPotion == null ? Array.Empty<string>() :
            new[] { offeredPotion.nameKey }.Concat(extraPotions.Select(potion => potion.nameKey)).ToArray(),
        cardOffers = offers.Select(offer => new RunCheckpoint.CardOffer
        {
            cards = offer.cards.Select(card => card.nameKey).ToArray(),
            required = offer.required,
            curseOnSkip = offer.curseOnSkip
        }).ToArray()
    };

    private void RestoreCardOffers(RunCheckpoint.CardOffer[] saved, Func<string, CardData> findCard)
    {
        offers.Clear();
        foreach (var offer in saved) AddCardOffer(Array.ConvertAll(offer.cards, findCard.Invoke), offer.required, offer.curseOnSkip);
    }

    public void ShowCampfire(bool canUpgrade)
    {
        campfire = true;
        shop = null;
        run = null;
        offeredPotion = null;
        extraPotions.Clear();
        offeredRelic = null;
        extraRelics.Clear();
        acquireRelic = null;
        title.text = Loc.Get("ui.campfire.title");
        upgrade.interactable = canUpgrade;
        RefreshLayout();
        rest.Select();
    }

    internal void ShowShop(MapRunState state, RunShop currentShop, Action<RelicId> onRelic,
        RunCheckpoint.CardOffer[] pendingCards, Func<string, CardData> findCard)
    {
        campfire = false;
        SetContinueLabel("ui.reward.continue");
        run = state;
        shop = currentShop;
        onShopRelic = onRelic;
        RestoreCardOffers(pendingCards, findCard);
        offeredRelic = null;
        extraRelics.Clear();
        requiredRelic = false;
        offeredPotion = null;
        extraPotions.Clear();
        acquireRelic = null;
        title.text = Loc.Get(shop.IsEnchantmentShop ? "ui.shop.enchantTitle" : "ui.shop.cardTitle");
        for (int i = shopButtons.Count; i < shop.Offers.Count; i++)
        {
            int index = i;
            var button = MakeButton(null, () => OpenPurchase(shop.Offers[index]));
            button.name = "ShopOffer" + index;
            var trigger = button.gameObject.AddComponent<EventTrigger>();
            var hover = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            hover.callback.AddListener(evt =>
            {
                if (shop == null || index >= shop.Offers.Count) return;
                var offer = shop.Offers[index];
                var description = ShopDescription(offer);
                if (description.Length > 0)
                    EffectTooltip.Instance?.ShowContent(ShopName(offer), description, ((PointerEventData)evt).position);
            });
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => EffectTooltip.Instance?.Hide());
            trigger.triggers.Add(hover);
            trigger.triggers.Add(exit);
            shopButtons.Add(button);
        }
        RefreshShop();
        RefreshLayout();
        continueButton.Select();
    }

    public void SetContinueLabel(string key)
    {
        var localizer = continueButton.GetComponentInChildren<LocalizedText>(true);
        if (localizer != null) localizer.locKey = key;
        continueButton.GetComponentInChildren<TMP_Text>(true).text = Loc.Get(key);
    }

    private void Update()
    {
        if (run == null) return;
        if (shop != null && shopBalance != run.Purpurus) RefreshShop();
        if (offeredPotion != null && takePotionButton.interactable != run.HasFreePotionSlot)
            RefreshPotionOffer();
    }

    private void RefreshShop()
    {
        shopBalance = run.Purpurus;
        for (int i = 0; i < shop.Offers.Count; i++)
        {
            var offer = shop.Offers[i];
            var button = shopButtons[i];
            button.interactable = shop.CanStartPurchase(offer);
            string price = shop.IsPurchased(offer) ? Loc.Get("ui.shop.sold") : offer.Discount == 0
                ? Loc.Format("ui.shop.price", offer.Price)
                : Loc.Format("ui.shop.discount", offer.OriginalPrice, offer.Price, offer.Discount);
            button.GetComponentInChildren<TMP_Text>(true).text = Loc.Format("ui.shop.offer", ShopName(offer), price);
        }
    }

    private void OpenPurchase(RunShop.Offer offer)
    {
        if (!shop.CanStartPurchase(offer) || offers.Count > 0) return;
        EffectTooltip.Instance?.Hide();
        var currentShop = shop;
        if (!offer.RequiresCard)
        {
            Purchase(null);
            return;
        }

        Action<CardInstance> preview = null;
        if (offer.Kind == RunShop.Goods.Upgrade) preview = card => card.TryUpgrade();
        if (offer.Kind == RunShop.Goods.Enchantment) preview = card => card.TryEnchant(offer.Enchantment);
        Picker.OpenChangePicker(shop.EligibleCards(offer), preview, Purchase, "ui.shop.confirm." + offer.Kind, offer.Price);

        void Purchase(CardInstance card)
        {
            if (shop != currentShop || !isActiveAndEnabled || !shop.TryBuy(offer, card)) return;
            //Аудио для успешной покупки
            AudioManager.Instance?.PlayPurchase();
            if (offer.Kind == RunShop.Goods.Relic) onShopRelic?.Invoke(offer.Relic);
            SaveChoice();
        }
    }

    private static string ShopName(RunShop.Offer offer) => offer.Kind switch
    {
        RunShop.Goods.Card => Loc.Format("ui.shop.card", offer.Card.DisplayName, Loc.Get("card.rarity." + offer.Card.rarity)),
        RunShop.Goods.Enchantment => Loc.Get("card.enchant." + offer.Enchantment + ".name"),
        RunShop.Goods.Relic => Loc.Get("relic." + offer.Relic + ".name"),
        _ => Loc.Get("ui.shop." + offer.Kind)
    };

    private static string ShopDescription(RunShop.Offer offer)
    {
        if (offer.Kind == RunShop.Goods.Enchantment) return Loc.Get("card.enchant." + offer.Enchantment + ".desc");
        if (offer.Kind == RunShop.Goods.Relic) return Loc.Get("relic." + offer.Relic + ".desc");
        if (offer.Kind != RunShop.Goods.Card) return "";
        var card = new CardInstance(offer.Card);
        return CardTextHelpers.DescribeTiming(card) + "\n" + CardTextHelpers.DescribeEffects(card);
    }

    private void TakePotion()
    {
        if (offeredPotion == null || !run.TryStorePotion(offeredPotion)) return;
        offeredPotion = extraPotions.Count > 0 ? extraPotions.Dequeue() : null;
        SaveChoice();
    }

    private void RefreshPotionOffer()
    {
        potionOffer.SetActive(offeredPotion != null);
        if (offeredPotion == null) return;

        potionName.text = extraPotions.Count > 0
            ? Loc.Format("ui.reward.potionCount", Loc.Get(offeredPotion.nameKey), extraPotions.Count + 1)
            : Loc.Get(offeredPotion.nameKey);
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

    internal void AddCardOffer(CardData[] cards, bool required = false, bool curseOnSkip = false)
    {
        if (cards?.Length > 0) offers.Enqueue((cards, required, curseOnSkip));
    }

    private void TakeRelic()
    {
        if (!offeredRelic.HasValue) return;
        acquireRelic?.Invoke(offeredRelic.Value);
        DismissRelic();
    }

    private void SkipRelic()
    {
        if (!requiredRelic && offeredRelic.HasValue) DismissRelic();
    }

    private RelicId? NextRelicOffer() => extraRelics.Count > 0 ? extraRelics.Dequeue() : null;

    private void DismissRelic()
    {
        offeredRelic = NextRelicOffer();
        requiredRelic = false;
        if (!offeredRelic.HasValue) acquireRelic = null;
        RefreshRelicOffer();
        SaveChoice();
    }

    private void RefreshRelicOffer()
    {
        if (offeredRelic is not RelicId relic) return;
        relicOffer.transform.Find("PotionName").GetComponent<TMP_Text>().text = Loc.Get("relic." + relic + ".name");
        relicOffer.transform.Find("PotionDescription").GetComponent<TMP_Text>().text = Loc.Get("relic." + relic + ".desc");
        var icon = relicOffer.transform.Find("PotionIcon").GetComponent<Image>();
        icon.sprite = findRelicIcon?.Invoke(relic);
        icon.color = Color.white;
        icon.preserveAspect = true;
    }

    private Button MakeButton(string key, UnityEngine.Events.UnityAction onClick)
    {
        var button = Instantiate(continueButton, panel);
        var localizer = button.GetComponentInChildren<LocalizedText>(true);
        if (localizer != null) localizer.enabled = false;
        button.GetComponentInChildren<TMP_Text>(true).text = key != null ? Loc.Get(key) : "";
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(onClick);

        //Озвучка доп. кнопок
        AudioManager.AttachButton(button);
        return button;
    }

    private void ChooseCards()
    {
        if (offers.Count == 0 || Picker == null || (requiredRelic && offeredRelic.HasValue)) return;
        var cards = Array.ConvertAll(offers.Peek().cards, data => new CardInstance(data));
        Picker.OpenPicker(cards, selected =>
        {
            run.AddCard(selected.data);
            offers.Dequeue();
            SaveChoice();
        });
    }

    private void SkipCards()
    {
        if (offers.Count == 0 || offers.Peek().required || (requiredRelic && offeredRelic.HasValue)) return;
        var skipped = offers.Dequeue();
        if (skipped.curseOnSkip) SkipForCurse?.Invoke(skipped.cards[0].rarity);
        SaveChoice();
    }

    private void SaveChoice()
    {
        if (CommitChoice == null) RefreshChoices();
        else CommitChoice(RefreshChoices);
    }

    private void RefreshChoices()
    {
        RefreshPotionOffer();
        if (shop != null) RefreshShop();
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
        Place(purpurusRow, !campfire && shop == null && rewardAmount >= 0, 94);
        Place((RectTransform)relicOffer.transform, !campfire && offeredRelic.HasValue, 158);
        Place((RectTransform)potionOffer.transform, !campfire && offeredPotion != null, 158);
        skipRelicButton.gameObject.SetActive(!requiredRelic);
        bool showCards = !campfire && offers.Count > 0 && !(requiredRelic && offeredRelic.HasValue);
        Place((RectTransform)chooseCards.transform, showCards, 54);
        Place((RectTransform)skipCards.transform, showCards && !offers.Peek().required, 54);
        if (!campfire && offers.Count > 0)
        {
            var current = offers.Peek();
            chooseCards.GetComponentInChildren<TMP_Text>().text = !current.curseOnSkip
                ? Loc.Get("ui.reward.choose")
                : Loc.Format("ui.reward.chooseRarity", Loc.Get("card.rarity." + current.cards[0].rarity));
            skipCards.GetComponentInChildren<TMP_Text>().text = Loc.Get(!current.curseOnSkip
                ? "ui.reward.skip" : "ui.reward.skipForCurse");
        }
        for (int i = 0; i < shopButtons.Count; i++)
            Place((RectTransform)shopButtons[i].transform, shop != null && offers.Count == 0 && i < shop.Offers.Count, 54);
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
