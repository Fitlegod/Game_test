using System.Collections.Generic;
using UnityEngine;

public class HandManager : MonoBehaviour
{
    public const int MaxHandSize = 7;
    public const int InitialHandSize = 4;
    public const int DrawIntervalSeconds = 2;

    public static HandManager Instance { get; private set; }

    public RectTransform[] slots;
    public GameObject cardPrefab;
    public CombatManager combatManager;
    public DeckManager deckManager;
    [SerializeField] private HandCardTooltip cardTooltip;

    private Card[] cardsInSlots = new Card[MaxHandSize];
    private System.Random timingRandom;
    private readonly Dictionary<Card, PeriodicEffectEvent> curseTicks = new Dictionary<Card, PeriodicEffectEvent>();

    void Awake()
    {
        Instance = this;
    }

    public void BeginNewHand(System.Random random, System.Random enchantmentRandom = null)
    {
        ClearHand();
        if (cardTooltip != null) cardTooltip.Initialize(combatManager, TargetSelectionManager.Instance);
        deckManager.StartCombat(random);
        timingRandom = enchantmentRandom ?? random;

        for (int i = 0; i < InitialHandSize; i++)
            TryDrawToHand();

        var drawEvent = new PeriodicEffectEvent(combatManager.CurrentTime, DrawIntervalSeconds, () => TryDrawToHand());
        combatManager.RegisterScheduledEvent(drawEvent);
    }

    public void ClearHand()
    {
        foreach (var tick in curseTicks.Values) combatManager.UnregisterScheduledEvent(tick);
        curseTicks.Clear();
        for (int i = 0; i < MaxHandSize; i++)
        {
            if (cardsInSlots[i] != null)
            {
                cardsInSlots[i].gameObject.SetActive(false);
                Destroy(cardsInSlots[i].gameObject);
                cardsInSlots[i] = null;
            }
        }
    }

    public Card GetCardInSlot(int slot) => cardsInSlots[slot];

    public void ApplyFrame(Sprite frame)
    {
        if (frame != null && slots[0].parent.TryGetComponent<UnityEngine.UI.Image>(out var image))
            image.sprite = frame;
    }

    public int CountCurse(CardData.CurseBehavior behavior)
    {
        int count = 0;
        foreach (var card in cardsInSlots)
            if (card != null && card.data.curseBehavior == behavior) count++;
        return count;
    }

    public bool BeforePlay(Card played, Combatant player)
    {
        int exhaustion = CountCurse(CardData.CurseBehavior.Exhaustion);
        int pain = CountCurse(CardData.CurseBehavior.Pain);
        if (played.data.curseBehavior == CardData.CurseBehavior.Pain)
            foreach (var card in cardsInSlots)
                if (card != null) pain++;

        for (int i = 0; i < exhaustion; i++) player.TakeDamage(3);
        if (pain > 0) player.LoseHP(pain);
        return player.CurrentHP > 0;
    }

    public bool TryDrawToHand()
    {
        CardInstance instance = deckManager.DrawCard();
        if (instance == null)
        {
            combatManager?.TimelineLog?.Add(TimelineKind.Draw, combatManager.player, 0);
            return false;
        }

        bool drawn = TryAddToHand(instance);

        //Аудио добора карт
        if (drawn)
            AudioManager.Instance?.PlayCardTake();
        combatManager?.TimelineLog?.Add(TimelineKind.Draw, combatManager.player, drawn ? 1 : 0,
            detail: drawn ? instance.data.DisplayName : null);
        return drawn;
    }

    public bool TryAddToHand(CardInstance instance, bool keepInDiscardIfFull = false)
    {
        int emptySlot = FindFirstEmptySlot();
        if (emptySlot == -1)
        {
            Debug.Log("Рука полна — " + instance.data.DisplayName + " сразу уходит в сброс");
            deckManager.Discard(instance, keepInDiscardIfFull);
            return false;
        }

        GameObject cardObject = Instantiate(cardPrefab, slots[emptySlot]);
        cardObject.transform.localPosition = Vector3.zero;

        Card card = cardObject.GetComponent<Card>();
        card.Initialize(instance, combatManager, timingRandom);
        var view = cardObject.GetComponent<HandCardView>();
        if (view != null) view.Initialize(card, cardTooltip);

        cardsInSlots[emptySlot] = card;
        RegisterCurse(card);
        if (card.data.curseBehavior != CardData.CurseBehavior.None) combatManager.Touch();
        return true;
    }

    private void RegisterCurse(Card card)
    {
        bool repeats = card.data.curseBehavior == CardData.CurseBehavior.Lost;
        bool greed = card.data.curseBehavior == CardData.CurseBehavior.Greed;
        if (!repeats && !greed && card.data.curseBehavior != CardData.CurseBehavior.Fear) return;

        int interval = repeats || greed ? 1 : 3;
        var player = combatManager.player;
        var tick = new PeriodicEffectEvent(combatManager.EffectTime + 1 - interval, interval, () =>
        {
            if (repeats)
            {
                combatManager.TimelineLog?.Add(TimelineKind.Curse, player, detail: card.data.DisplayName);
                TryAddToHand(new CardInstance(card.data), keepInDiscardIfFull: true);
            }
            else if (greed)
            {
                var run = player.Run;
                if (run == null) return;
                int spend = (int)System.Math.Min(5, run.Purpurus);
                if (spend != 0 && run.TrySpendPurpurus(spend))
                    combatManager.TimelineLog?.Add(TimelineKind.Purpurus, player, -spend);
            }
            else player.AddEffectStacks(StatusEffectType.Weak, 1);
        }, player)
        {
            TimelineName = card.data.DisplayName,
            DescribeTimeline = writer =>
            {
                if (repeats) writer.Add(TimelineKind.Curse, player, detail: card.data.DisplayName);
                else if (greed) writer.Add(TimelineKind.Purpurus, player, -5);
                else writer.Add(TimelineKind.Status, player, 1, status: StatusEffectType.Weak);
            }
        };
        curseTicks.Add(card, tick);
        combatManager.RegisterScheduledEvent(tick);
    }

    public void RemoveFromHand(Card card)
    {
        int index = System.Array.IndexOf(cardsInSlots, card);
        if (index == -1) return;

        if (curseTicks.Remove(card, out var tick)) combatManager.UnregisterScheduledEvent(tick);
        if (card.data.curseBehavior != CardData.CurseBehavior.None) combatManager.Touch();
        card.gameObject.SetActive(false);
        Destroy(card.gameObject);
        cardsInSlots[index] = null;

        for (int i = index; i < MaxHandSize - 1; i++)
        {
            if (cardsInSlots[i + 1] == null) continue;

            Card moving = cardsInSlots[i + 1];
            moving.transform.SetParent(slots[i], false);
            moving.transform.localPosition = Vector3.zero;

            cardsInSlots[i] = moving;
            cardsInSlots[i + 1] = null;
        }
    }

    private int FindFirstEmptySlot()
    {
        for (int i = 0; i < MaxHandSize; i++)
            if (cardsInSlots[i] == null)
                return i;
        return -1;
    }

    [ContextMenu("Тест: добрать в руку")]
    private void TestDraw() => TryDrawToHand();
}
