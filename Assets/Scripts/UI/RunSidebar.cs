using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class RunSidebar : MonoBehaviour
{
    [SerializeField] private TMP_Text healthLabel;
    [SerializeField] private TMP_Text purpurusLabel;
    [SerializeField] private RectTransform combatRoot;
    [SerializeField] private GameObject combatPiles;
    [SerializeField] private PotionSlotView[] potionSlots;
    [SerializeField] private RectTransform potionMenu;
    [SerializeField] private Button usePotionButton;
    [SerializeField] private TMP_Text usePotionLabel;
    [SerializeField] private Button discardPotionButton;
    [SerializeField] private Button pauseButton;
    [SerializeField] private RectTransform relicArea;
    [SerializeField] private Sprite[] relicIcons;

    private MapRunState run;
    private CombatManager combat;
    private System.Action onPause;
    private System.Action onInventoryChanged;
    private RectTransform contentArea;
    private int shownHP = -1;
    private int shownMaxHP = -1;
    private long shownPurpurus = -1;
    private Vector2 fittedSize;
    private int selectedPotionSlot = -1;
    private PotionData menuPotion;
    private string menuScreen;
    private MapRunState relicRun;
    private int shownRelics;

    void Awake()
    {
        for (int i = 0; i < potionSlots.Length; i++)
        {
            int slot = i;
            potionSlots[i].button.onClick.AddListener(() => OpenPotionMenu(slot));
        }
        usePotionButton.onClick.AddListener(UseSelectedPotion);
        discardPotionButton.onClick.AddListener(DiscardSelectedPotion);
        if (pauseButton != null) pauseButton.onClick.AddListener(() => onPause?.Invoke());
    }

    public void Open(MapRunState state, CombatManager combatManager, System.Action pause, System.Action inventoryChanged = null)
    {
        run = state;
        combat = combatManager;
        onPause = pause;
        onInventoryChanged = inventoryChanged;
        contentArea = (RectTransform)combatRoot.parent;
        gameObject.SetActive(true);
        LateUpdate();
    }

    private void LateUpdate()
    {
        FitCombat();

        bool inCombat = ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat;
        if (combatPiles.activeSelf != inCombat) combatPiles.SetActive(inCombat);
        UpdatePotions();
        UpdateRelics();

        Player player = inCombat ? combat.player : null;
        int maxHP = player != null ? player.maxHP : run.MaxHP;
        int hp = player != null ? player.CurrentHP : run.CurrentHP;
        if (hp != shownHP || maxHP != shownMaxHP)
        {
            shownHP = hp;
            shownMaxHP = maxHP;
            healthLabel.text = Loc.Format("ui.run.healthValue", hp, maxHP);
        }

        long purpurus = run.Purpurus;
        if (purpurus != shownPurpurus)
        {
            shownPurpurus = purpurus;
            purpurusLabel.text = purpurus.ToString();
        }
    }

    public Sprite GetRelicIcon(RelicId relic) => relicIcons[(int)relic];

    private void UpdateRelics()
    {
        if (relicArea == null) return;
        if (run != relicRun)
        {
            foreach (Transform child in relicArea) Destroy(child.gameObject);
            relicRun = run;
            shownRelics = 0;
        }
        while (shownRelics < run.Relics.Count)
        {
            RelicId relic = run.Relics[shownRelics++];
            var icon = new GameObject(relic.ToString(), typeof(RectTransform), typeof(Image), typeof(EventTrigger));
            icon.layer = relicArea.gameObject.layer;
            icon.transform.SetParent(relicArea, false);
            var image = icon.GetComponent<Image>();
            image.sprite = GetRelicIcon(relic);
            image.preserveAspect = true;

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(data => EffectTooltip.Instance?.ShowContent(
                Loc.Get("relic." + relic + ".name"), Loc.Get("relic." + relic + ".desc"), ((PointerEventData)data).position));
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => EffectTooltip.Instance?.Hide());
            var trigger = icon.GetComponent<EventTrigger>();
            trigger.triggers.Add(enter);
            trigger.triggers.Add(exit);
        }
    }

    private void UpdatePotions()
    {
        for (int i = 0; i < potionSlots.Length; i++) potionSlots[i].Show(run.GetPotion(i));
        if (selectedPotionSlot < 0) return;

        if (menuScreen != ScreenManager.Instance.CurrentScreenId || run.GetPotion(selectedPotionSlot) != menuPotion)
        {
            ClosePotionMenu();
            return;
        }
        usePotionButton.interactable = !run.IsDefeated && TargetSelectionManager.Instance.CanSelectPotion(menuPotion);
    }

    private void OpenPotionMenu(int slot)
    {
        if (ScreenManager.Instance.HasOverlay) return;
        var potion = run.GetPotion(slot);
        if (potion == null || selectedPotionSlot == slot)
        {
            ClosePotionMenu();
            return;
        }

        TargetSelectionManager.Instance.CancelSelection();
        potionSlots[slot].HideTooltip();
        selectedPotionSlot = slot;
        menuPotion = potion;
        menuScreen = ScreenManager.Instance.CurrentScreenId;
        string useKey = potion.targetsEnemy ? "ui.potion.throw" : potion.purpurusGain > 0 ? "ui.potion.open" : "ui.potion.drink";
        usePotionLabel.text = Loc.Get(useKey);
        usePotionButton.interactable = !run.IsDefeated && TargetSelectionManager.Instance.CanSelectPotion(potion);

        var slotRect = (RectTransform)potionSlots[slot].transform;
        potionMenu.position = slotRect.TransformPoint(new Vector3(slotRect.rect.xMax + 10, slotRect.rect.yMax, 0));
        potionMenu.gameObject.SetActive(true);
    }

    private void ClosePotionMenu()
    {
        selectedPotionSlot = -1;
        menuPotion = null;
        potionMenu.gameObject.SetActive(false);
    }

    public bool TryCancelPotionMenu(Vector2? pointer = null)
    {
        if (selectedPotionSlot < 0) return false;
        if (pointer.HasValue && RectTransformUtility.RectangleContainsScreenPoint(potionMenu, pointer.Value)) return false;
        ClosePotionMenu();
        return true;
    }

    private void OnDisable() => ClosePotionMenu();

    private void UseSelectedPotion()
    {
        if (ScreenManager.Instance.HasOverlay) return;
        int slot = selectedPotionSlot;
        var potion = menuPotion;
        if (potion == null || run.GetPotion(slot) != potion) return;
        bool outsideCombat = ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat;
        ClosePotionMenu();
        TargetSelectionManager.Instance.SelectPotion(run, slot);
        if (outsideCombat && run.GetPotion(slot) != potion) onInventoryChanged?.Invoke();
    }

    private void DiscardSelectedPotion()
    {
        if (ScreenManager.Instance.HasOverlay) return;
        bool removed = run.TryRemovePotion(selectedPotionSlot, menuPotion);
        ClosePotionMenu();
        if (removed && ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat) onInventoryChanged?.Invoke();
    }

    private void FitCombat()
    {
        Vector2 size = contentArea.rect.size;
        if (size.x <= 0f || size.y <= 0f || size == fittedSize) return;
        fittedSize = size;

        // Единый масштаб сохраняет размеры семи слотов и свободное место для врагов.
        float scale = Mathf.Min(1f, Mathf.Min(size.x / 1760f, size.y / 1000f));
        combatRoot.localScale = new Vector3(scale, scale, 1f);
        combatRoot.sizeDelta = size / scale;
    }
}
