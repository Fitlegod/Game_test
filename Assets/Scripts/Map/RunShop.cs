using System;
using System.Collections.Generic;
using System.Linq;

public sealed class RunShop
{
    public enum Goods { Card, Removal, Upgrade, Enchantment, Relic }

    [Serializable]
    public sealed class SavedOffer
    {
        public Goods kind;
        public string card;
        public CardEnchantment enchantment;
        public RelicId relic;
        public long basePrice;
        public int discount;
        public bool halfPrice;
        public bool purchased;
    }

    public sealed class Offer
    {
        public Goods Kind { get; }
        public CardData Card { get; }
        public CardEnchantment Enchantment { get; }
        public RelicId Relic { get; }
        public long OriginalPrice => halfPrice ? basePrice / 2 : basePrice;
        public int Discount { get; }
        public long Price => basePrice * (100 - Discount) / (halfPrice ? 200 : 100);
        internal readonly long basePrice;
        internal readonly bool halfPrice;
        public bool RequiresCard => Kind == Goods.Removal || Kind == Goods.Upgrade || Kind == Goods.Enchantment;

        internal Offer(Goods kind, long price, CardData card = null,
            CardEnchantment enchantment = CardEnchantment.None, RelicId relic = default, int discount = 0, bool halfPrice = false)
        {
            Kind = kind;
            basePrice = price;
            Card = card;
            Enchantment = enchantment;
            Relic = relic;
            Discount = discount;
            this.halfPrice = halfPrice;
        }
    }

    private static readonly (int min, int max)[] cardPrices = { (30, 50), (40, 70), (60, 100), (90, 120) };
    private readonly MapRunState run;
    private readonly int room;
    private readonly List<Offer> offers = new List<Offer>();
    private readonly HashSet<Offer> purchased = new HashSet<Offer>();

    public IReadOnlyList<Offer> Offers => offers;
    public bool IsEnchantmentShop { get; }

    public RunShop(MapRunState state, int room, bool enchantmentShop, IEnumerable<CardData> library, bool halfPrice = false)
    {
        run = state;
        this.room = room;
        IsEnchantmentShop = enchantmentShop;
        if (enchantmentShop)
        {
            var random = RunRandom.ForRoom(run.Seed, room, "shop-enchantments");
            var enchantments = ((CardEnchantment[])Enum.GetValues(typeof(CardEnchantment))).Skip(1).ToList();
            int discounted = random.Next(4);
            for (int i = 0; i < 4; i++)
                offers.Add(new Offer(Goods.Enchantment, random.Next(150, 201),
                    enchantment: Draw(enchantments, random), discount: i == discounted ? 50 : 0, halfPrice: halfPrice));

            random = RunRandom.ForRoom(run.Seed, room, "shop-relics");
            var relics = ((RelicId[])Enum.GetValues(typeof(RelicId))).Where(id => !run.HasRelic(id)).ToList();
            for (int i = 0; i < 3 && relics.Count > 0; i++)
                offers.Add(new Offer(Goods.Relic, random.Next(190, 251), relic: Draw(relics, random), halfPrice: halfPrice));
        }
        else
        {
            var random = RunRandom.ForRoom(run.Seed, room, "shop-cards");
            var cards = library.Where(card => card != null && card.cardType != CardType.Curse &&
                card.cardType != CardType.Status).Distinct().ToArray();
            var rarities = (CardRarity[])Enum.GetValues(typeof(CardRarity));
            foreach (var rarity in rarities) AddCardOffer(rarity, 0);
            AddCardOffer(rarities[random.Next(rarities.Length)], 30);
            offers.Add(new Offer(Goods.Removal, 100 + 50L * run.CardRemovals, halfPrice: halfPrice));
            offers.Add(new Offer(Goods.Upgrade, 100 + 50L * run.CardUpgrades, halfPrice: halfPrice));

            void AddCardOffer(CardRarity rarity, int discount)
            {
                var pool = cards.Where(card => card.rarity == rarity).ToArray();
                if (pool.Length == 0) return;
                if (discount > 0 && pool.Length > 1)
                {
                    var regular = offers.First(offer => offer.Card != null && offer.Card.rarity == rarity).Card;
                    pool = pool.Where(card => card != regular).ToArray();
                }
                var (min, max) = cardPrices[(int)rarity];
                offers.Add(new Offer(Goods.Card, random.Next(min, max + 1), pool[random.Next(pool.Length)],
                    discount: discount, halfPrice: halfPrice));
            }
        }
    }

    public bool IsPurchased(Offer offer) => purchased.Contains(offer);

    internal SavedOffer[] Capture() => offers.Select(offer => new SavedOffer
    {
        kind = offer.Kind,
        card = offer.Card?.nameKey,
        enchantment = offer.Enchantment,
        relic = offer.Relic,
        basePrice = offer.basePrice,
        discount = offer.Discount,
        halfPrice = offer.halfPrice,
        purchased = purchased.Contains(offer)
    }).ToArray();

    internal RunShop(MapRunState state, int room, bool enchantmentShop, SavedOffer[] saved, Func<string, CardData> findCard)
    {
        run = state;
        this.room = room;
        IsEnchantmentShop = enchantmentShop;
        foreach (var item in saved)
        {
            var offer = new Offer(item.kind, item.basePrice, findCard(item.card), item.enchantment,
                item.relic, item.discount, item.halfPrice);
            offers.Add(offer);
            if (item.purchased) purchased.Add(offer);
        }
    }

    public bool CanStartPurchase(Offer offer) => IsAvailable(offer) &&
        (!offer.RequiresCard || run.CharacterDeck.Any(card => IsEligible(offer, card)));

    public CardInstance[] EligibleCards(Offer offer) => run.CharacterDeck.Where(card => IsEligible(offer, card)).ToArray();

    public bool TryBuy(Offer offer, CardInstance target = null)
    {
        if (!IsAvailable(offer) || (offer.RequiresCard &&
            (target == null || !run.CharacterDeck.Contains(target) || !IsEligible(offer, target)))) return false;
        if (!run.TrySpendPurpurus(offer.Price)) return false;

        purchased.Add(offer);
        switch (offer.Kind)
        {
            case Goods.Card: run.AddCard(offer.Card); break;
            case Goods.Removal: run.ApplyPaidRemoval(target); break;
            case Goods.Upgrade: run.ApplyPaidUpgrade(target); break;
            case Goods.Enchantment: target.TryEnchant(offer.Enchantment); break;
            case Goods.Relic:
                run.AcquireRelic(offer.Relic, RunRandom.ForRoom(run.Seed, room, "shop-relic-effect-" + offer.Relic));
                break;
        }
        return true;
    }

    private bool IsAvailable(Offer offer) => offer != null && offers.Contains(offer) && !IsPurchased(offer) &&
        run.Purpurus >= offer.Price && (offer.Kind != Goods.Relic || !run.HasRelic(offer.Relic));

    private static bool IsEligible(Offer offer, CardInstance card) => offer.Kind switch
    {
        Goods.Removal => true,
        Goods.Upgrade => card.CanUpgrade,
        Goods.Enchantment => card.CanEnchant(offer.Enchantment),
        _ => false
    };

    private static T Draw<T>(List<T> pool, Random random)
    {
        int index = random.Next(pool.Count);
        T item = pool[index];
        pool.RemoveAt(index);
        return item;
    }
}
