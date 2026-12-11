using UnityEngine;

public class TargetSelectionManager : MonoBehaviour
{
    public static TargetSelectionManager Instance { get; private set; }

    public CombatManager combatManager;
    internal DeckPileScreen ElementPicker { get; set; }
    public Card PendingCard { get; private set; }
    private MapRunState potionInventory;
    private int potionSlot;
    private PotionData pendingPotion;
    public bool HasPendingPotion => pendingPotion != null;
    public bool HasPendingSelection => PendingCard != null || pendingPotion != null;
    private Combatant hoveredTarget;
    // Превью числа — только для живой цели, на которую выбранная карта вообще может быть сыграна (наведение на игрока превью не меняет)
    public Combatant HoveredTarget =>
        hoveredTarget != null && hoveredTarget.CurrentHP > 0 && (PendingCard == null || PendingCard.IsValidTarget(hoveredTarget)) ? hoveredTarget : null;
    private bool CombatIsOver => combatManager != null && combatManager.IsOver;

    void Awake()
    {
        Instance = this;
    }

    public void SetHoveredTarget(Combatant target) => hoveredTarget = target;
    public void ClearHoveredTarget(Combatant target)
    {
        if (hoveredTarget == target) hoveredTarget = null;
    }

    private void UpdateTargetHighlights()
    {
        if (combatManager == null || combatManager.Enemies == null)
            return;

        foreach (var enemy in combatManager.Enemies)
        {
            if (enemy == null) continue;
            var highlight = enemy.GetComponent<TargetHighlight>();

            if (highlight == null)
                continue;

            bool shouldHighlight =
                enemy.CurrentHP > 0 &&
                (pendingPotion != null || (PendingCard != null && PendingCard.IsValidTarget(enemy)));

            if (shouldHighlight)
                highlight.Show();
            else
                highlight.Hide();
        }
    }

    public void SelectCard(Card card)
    {
        if (CombatIsOver || ScreenManager.Instance?.HasOverlay == true) return;
        ClearPendingPotion();

        if (card.RequiresTarget)
        {
            PendingCard = card;
            UpdateTargetHighlights();
            Debug.Log(card.data.DisplayName + ": выбери цель");
        }
        else
        {
            PendingCard = null;
            UpdateTargetHighlights();
            PlaySelectedCard(card, null);
        }
    }

    private void PlaySelectedCard(Card card, Combatant target)
    {
        if (card.EffectChoices == null)
        {
            card.Play(target);
            return;
        }
        ElementPicker?.OpenEffectPicker(card.EffectChoices, element =>
        {
            if (!CombatIsOver && card != null) card.Play(target, element);
        });
    }

    // «Подождать» — единая точка входа для клавиши и кнопки
    public void Wait()
    {
        if (CombatIsOver || HasPendingSelection) return;
        combatManager.Wait();
    }

    public void CancelSelection()
    {
        PendingCard = null;
        ClearPendingPotion();
        UpdateTargetHighlights();
    }

    private void ClearPendingPotion()
    {
        potionInventory = null;
        pendingPotion = null;
    }

    public bool CanSelectPotion(PotionData potion)
    {
        var screens = ScreenManager.Instance;
        if (potion == null || screens == null || screens.HasOverlay) return false;
        if (screens.CurrentScreenId != ScreenManager.Combat)
            return potion.usableOutsideCombat &&
                (screens.CurrentScreenId == ScreenManager.Map || screens.CurrentScreenId == ScreenManager.Reward ||
                 screens.CurrentScreenId == ScreenManager.Event);

        var player = combatManager.player;
        return !CombatIsOver &&
            player != null && player.CurrentHP > 0 && (!potion.triplicity || !player.HasTriplicity);
    }

    public void SelectPotion(MapRunState run, int slot)
    {
        if (run.IsDefeated) return;
        PotionData potion = run.GetPotion(slot);
        if (!CanSelectPotion(potion)) return;

        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat)
        {
            if (run.TryRemovePotion(slot, potion)) potion.ApplyRunEffects(run, null);
            return;
        }

        CancelSelection();
        if (!potion.targetsEnemy)
        {
            UsePotion(run, slot, potion, combatManager.player);
            return;
        }

        potionInventory = run;
        potionSlot = slot;
        pendingPotion = potion;
        UpdateTargetHighlights();
    }

    private void UsePotion(MapRunState run, int slot, PotionData potion, Combatant target)
    {
        if (!CanSelectPotion(potion) || !run.TryRemovePotion(slot, potion)) return;

        Player player = combatManager.player;
        combatManager.RegisterScheduledEvent(new OneShotEvent(combatManager, combatManager.CurrentTime,
            EventGroup.Player, isReplay => potion.Apply(combatManager, player, target, isReplay, run))
        {
            TimelineName = Loc.Get(potion.nameKey),
            DescribeTimeline = (writer, isReplay) => potion.DescribeTimeline(writer, player, target, isReplay)
        });
        combatManager.AdvanceTime(PotionData.CastSeconds);
        combatManager.RaiseCastSeconds(PotionData.CastSeconds);
        combatManager.ResolveUpTo();
    }

    public void SelectTarget(Combatant target)
    {
        if (CombatIsOver || ScreenManager.Instance?.HasOverlay == true) return;

        if (pendingPotion != null)
        {
            if (!(target is Enemy enemy) || enemy.CurrentHP <= 0 || !System.Linq.Enumerable.Contains(combatManager.Enemies, enemy)) return;

            var run = potionInventory;
            var slot = potionSlot;
            var potion = pendingPotion;
            CancelSelection();
            UsePotion(run, slot, potion, enemy);
            return;
        }
        if (PendingCard != null && PendingCard.IsValidTarget(target))
        {
            var card = PendingCard;
            PendingCard = null;
            UpdateTargetHighlights();
            PlaySelectedCard(card, target);
        }
    }
}
