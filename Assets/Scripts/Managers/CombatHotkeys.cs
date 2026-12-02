using UnityEngine;

// Правила контекста для горячих клавиш (подписчик GameInput).
public class CombatHotkeys : MonoBehaviour
{
    public GameInput input;
    public HandManager handManager;
    public MapManager mapManager;
    public DeckPileScreen deckPileScreen;

    void OnEnable()
    {
        input.OnSlot += HandleSlot;
        input.OnWait += HandleWait;
        input.OnCancel += HandleCancel;
        input.OnToggleMap += HandleToggleMap;
        input.OnToggleDeck += HandleToggleDeck;
    }

    void OnDisable()
    {
        input.OnSlot -= HandleSlot;
        input.OnWait -= HandleWait;
        input.OnCancel -= HandleCancel;
        input.OnToggleMap -= HandleToggleMap;
        input.OnToggleDeck -= HandleToggleDeck;
    }

    private static bool InCombat => ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat;

    private void HandleSlot(int slot)
    {
        if (!InCombat) return;
        Card card = handManager.GetCardInSlot(slot);
        if (card != null) TargetSelectionManager.Instance.SelectCard(card);
    }

    private void HandleWait()
    {
        if (InCombat) TargetSelectionManager.Instance.Wait();
    }

    private void HandleCancel()
    {
        if (TargetSelectionManager.Instance.HasPendingSelection)
            TargetSelectionManager.Instance.CancelSelection();
        else if (ScreenManager.Instance.HasOverlay)
            ScreenManager.Instance.CloseTopOverlay();
        else
            mapManager.TogglePause();
    }

    private void HandleToggleMap()
    {
        if (InCombat && (!ScreenManager.Instance.HasOverlay ||
            ScreenManager.Instance.IsOverlayOpen(mapManager.mapOverlay.gameObject)))
            mapManager.ToggleMapView();
    }

    private void HandleToggleDeck()
    {
        if (!InCombat) return;
        if (ScreenManager.Instance.IsOverlayOpen(deckPileScreen.gameObject)) deckPileScreen.Close();
        else if (!ScreenManager.Instance.HasOverlay) deckPileScreen.Open();
    }
}
