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
    private float baseHeight;
    private long shownTotal;

    void Awake()
    {
        baseHeight = panel.sizeDelta.y;
        takePotionButton.onClick.AddListener(TakePotion);
    }

    public void Show(int amount, PotionData potion, MapRunState state)
    {
        amountText.text = Loc.Format("ui.reward.amount", amount);
        run = state;
        RefreshTotal();
        offeredPotion = potion;
        RefreshPotionOffer();
        continueButton.Select();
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
        continueButton.Select();
    }

    private void RefreshPotionOffer()
    {
        potionOffer.SetActive(offeredPotion != null);
        float height = baseHeight + (offeredPotion != null ? ((RectTransform)potionOffer.transform).sizeDelta.y + 24 : 0);
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        if (offeredPotion == null) return;

        potionName.text = Loc.Get(offeredPotion.nameKey);
        potionDescription.text = Loc.Get(offeredPotion.descriptionKey);
        potionIcon.sprite = offeredPotion.icon;
        potionIcon.color = offeredPotion.color;
        takePotionButton.interactable = run.HasFreePotionSlot;
        takeLabel.text = run.HasFreePotionSlot ? Loc.Get("ui.reward.takePotion") : Loc.Get("ui.reward.potionSlotsFull");
    }
}
