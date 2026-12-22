using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class DeckManager : MonoBehaviour
{
    public List<CardInstance> characterDeck = new List<CardInstance>();

    private List<CardInstance> drawPile = new List<CardInstance>();
    private List<CardInstance> discardPile = new List<CardInstance>();
    private List<CardInstance> exhaustPile = new List<CardInstance>();
    private System.Random shuffleRandom;
    private IReadOnlyList<CardInstance> runDeck;

    public IReadOnlyList<CardInstance> CharacterDeck => runDeck ?? characterDeck;
    public IReadOnlyList<CardInstance> DrawPile => drawPile;
    public IReadOnlyList<CardInstance> DiscardPile => discardPile;
    public IReadOnlyList<CardInstance> ExhaustPile => exhaustPile;

    public void UseRunDeck(IReadOnlyList<CardInstance> deck) => runDeck = deck;

    public bool TryUpgradeCard(CardInstance card) =>
        (ScreenManager.Instance == null || ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat) &&
        card != null && CharacterDeck.Contains(card) && card.TryUpgrade();

    public void StartCombat(System.Random random)
    {
        shuffleRandom = random ?? throw new System.ArgumentNullException(nameof(random));
        drawPile = new List<CardInstance>(CharacterDeck);
        foreach (var card in drawPile)
        {
            card.CastDiscount = 0;
            card.CombatUses = 0;
        }
        Shuffle(drawPile);
        MovePriorityToEnd(atBattleStart: true);
        discardPile.Clear();
        exhaustPile.Clear();
        Debug.Log("Колода добора собрана: " + drawPile.Count + " карт");
    }

    private void MovePriorityToEnd(bool atBattleStart)
    {
        var priority = drawPile.FindAll(HasPriority);
        if (priority.Count == 0) return;
        drawPile.RemoveAll(HasPriority);
        // DrawCard берёт с конца. Порядок внутри каждой группы уже случайный после Shuffle.
        foreach (var card in priority)
            if (card.Enchantment != CardEnchantment.Firstness) drawPile.Add(card);
        foreach (var card in priority)
            if (card.Enchantment == CardEnchantment.Firstness) drawPile.Add(card);

        bool HasPriority(CardInstance card)
        {
            return card.Enchantment == CardEnchantment.Firstness ||
                (atBattleStart && (card.EffectiveProperties & CardPropertyFlags.FrontOfDraw) != 0);
        }
    }

    private void Shuffle(List<CardInstance> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = shuffleRandom.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    public CardInstance DrawCard()
    {
        if (drawPile.Count == 0)
        {
            if (discardPile.Count == 0)
            {
                Debug.Log("Нечего добирать — и добор, и сброс пусты");
                return null;
            }
            drawPile.AddRange(discardPile);
            discardPile.Clear();
            Shuffle(drawPile);
            MovePriorityToEnd(atBattleStart: false);
            Debug.Log("Колода добора пуста — сброс перемешан в добор (" + drawPile.Count + " карт)");
        }

        CardInstance drawn = drawPile[drawPile.Count - 1];
        drawPile.RemoveAt(drawPile.Count - 1);
        Debug.Log("Добрана карта: " + drawn.data.DisplayName);
        return drawn;
    }

    public void Discard(CardInstance instance, bool ignoreExhaust = false, bool forceExhaust = false)
    {
        if (forceExhaust || (!ignoreExhaust && (instance.EffectiveProperties & CardPropertyFlags.Exhaust) != 0))
        {
            exhaustPile.Add(instance);
            Debug.Log(instance.data.DisplayName + " уходит в сжигание");
        }
        else
        {
            discardPile.Add(instance);
            Debug.Log(instance.data.DisplayName + " уходит в сброс");
        }
    }

    [ContextMenu("Тест: собрать колоду добора")]
    private void TestStartCombat()
    {
        if (shuffleRandom != null) StartCombat(shuffleRandom);
    }

    [ContextMenu("Тест: добрать карту")]
    private void TestDrawCard() => DrawCard();

    [ContextMenu("Тест: улучшить первую доступную карту")]
    private void TestUpgradeCard()
    {
        if (!Application.isPlaying) return;

        CardInstance card = CharacterDeck.FirstOrDefault(candidate => candidate != null && candidate.CanUpgrade);
        if (TryUpgradeCard(card)) Debug.Log("Улучшена карта: " + card.data.DisplayName);
    }
}
