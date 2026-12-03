using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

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

    private void HandleCancel(Vector2? pointer)
    {
        if (mapManager.SavePending) return;
        var screens = ScreenManager.Instance;
        var selection = TargetSelectionManager.Instance;
        if (pointer.HasValue)
        {
            if (screens.HasOverlay || !IsEmptyAt(pointer.Value)) return;
            if (!mapManager.TryCancelPotionMenu(pointer) && selection.HasPendingPotion) selection.CancelSelection();
            return;
        }

        if (!screens.HasOverlay && mapManager.TryCancelPotionMenu()) return;
        if (selection.HasPendingSelection)
            selection.CancelSelection();
        else if (screens.HasOverlay)
            screens.CloseTopOverlay();
        else
            mapManager.TogglePause();
    }

    private static bool IsEmptyAt(Vector2 position)
    {
        var events = EventSystem.current;
        if (events == null) return false;
        var hits = new List<RaycastResult>();
        events.RaycastAll(new PointerEventData(events) { position = position }, hits);
        return hits.Count == 0 || ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == null;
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
