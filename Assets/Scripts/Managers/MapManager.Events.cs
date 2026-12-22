using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = System.Random;
using RoomStage = RunCheckpoint.RoomStage;
using EventStep = RunCheckpoint.EventStep;
using BattleReward = RunCheckpoint.BattleReward;

public partial class MapManager
{
    internal enum EventKind
    {
        Vein, Cart, Statue, Wealth, Forge, Battle, Shop,
        Talk, Guards, Cliff, MonkFog, WarlockFog, Elite, SecretShop
    }

    private static readonly (EventKind kind, bool risky, string character)[] eventCatalog =
    {
        (EventKind.Vein, false, null), (EventKind.Cart, false, null), (EventKind.Statue, false, "monk"),
        (EventKind.Wealth, false, "warlock"), (EventKind.Forge, false, null), (EventKind.Battle, false, null),
        (EventKind.Shop, false, null), (EventKind.Talk, true, null), (EventKind.Guards, true, null),
        (EventKind.Cliff, true, null), (EventKind.MonkFog, true, "monk"), (EventKind.WarlockFog, true, "warlock"),
        (EventKind.Elite, true, null), (EventKind.SecretShop, true, null)
    };

    private MapNode eventNode;
    private EventKind currentEvent;
    private EncounterData eventEncounter;
    private BattleReward eventBattleReward;

    internal static EventKind ChooseEvent(string seed, MapNode node, string character)
    {
        var choices = eventCatalog.Where(item => item.risky == (node.type == RoomType.RiskyEvent) &&
            (item.character == null || item.character == character)).ToArray();
        return choices[RunRandom.ForRoom(seed, node.id, "event").Next(choices.Length)].kind;
    }

    private CardLibrary RunCardLibrary => RunState.Character == null ? rewardLibrary : RunState.Character.rewardLibrary;

    private IEnumerable<CardData> OtherCharacterCards(RunCharacterData character)
    {
        var other = character == warlock ? monk : warlock;
        if (other == null || other.rewardLibrary == null) return Array.Empty<CardData>();
        return other.startingDeck.Concat(other.rewardLibrary.Cards).Concat(other.legacyCards);
    }

    private Random EventRandom(string purpose) =>
        RunRandom.ForRoom(RunState.Seed, eventNode.id, "event-" + currentEvent + "-" + purpose);

    private void ShowEventStep()
    {
        selecting = false;
        switch (roomProgress.step)
        {
            case EventStep.TalkAgain: OpenTalk(1); return;
            case EventStep.TalkLast: OpenTalk(2); return;
            case EventStep.Elements: ShowElements(); return;
            case EventStep.Remove: ShowRemoveStep(); return;
            case EventStep.Upgrade: ShowUpgradeStep(); return;
            case EventStep.CartBeforeBattle:
                Page(EventText("fightResult"),
                    new RunRoomScreen.Choice(Loc.Get("ui.event.continue"), () => BeginEventBattle(RoomType.Enemy, BattleReward.Cart)));
                return;
            case EventStep.Outcome:
                var text = Loc.Get(roomProgress.outcome);
                if (!string.IsNullOrEmpty(roomProgress.outcomeNote)) text += "\n\n" + Loc.Get(roomProgress.outcomeNote);
                Page(text, new RunRoomScreen.Choice(Loc.Get("ui.event.continue"), CompleteRoom));
                return;
        }
        switch (currentEvent)
        {
            case EventKind.Vein: OpenVein(); break;
            case EventKind.Cart: OpenCart(); break;
            case EventKind.Statue: OpenStatue(); break;
            case EventKind.Wealth: OpenWealth(); break;
            case EventKind.Forge: OpenForge(); break;
            case EventKind.Battle: BeginEventBattle(RoomType.Enemy); break;
            case EventKind.Shop: StartEventShop(false); break;
            case EventKind.Talk: OpenTalk(0); break;
            case EventKind.Guards: OpenGuards(); break;
            case EventKind.Cliff: OpenCliff(); break;
            case EventKind.MonkFog:
            case EventKind.WarlockFog: OpenFog(); break;
            case EventKind.Elite: BeginEventBattle(RoomType.Elite); break;
            case EventKind.SecretShop: StartEventShop(true); break;
        }
    }

    private string EventKey(string key) => "event." + currentEvent + "." + key;
    private string EventText(string key) => Loc.Get(EventKey(key));

    private RunRoomScreen.Choice Option(string key, Action action, string unavailable = "ui.event.unavailable")
    {
        string text = EventText(key);
        if (action == null && unavailable != null) text += "\n" + Loc.Get(unavailable);
        return new RunRoomScreen.Choice(text, action);
    }

    private void Page(string text, params RunRoomScreen.Choice[] options)
    {
        HideRoomBackground();
        ScreenManager.Instance.ShowScreen(ScreenManager.Event);
        eventScreen.Present(EventText("title"), text, options);
    }

    private void SaveEventStep(EventStep step)
    {
        if (SavePending) return;
        roomProgress.stage = RoomStage.Event;
        roomProgress.step = step;
        CommitRoom(ShowEventStep);
    }

    private void Outcome(string key)
    {
        roomProgress.outcome = EventKey(key);
        SaveEventStep(EventStep.Outcome);
    }

    private CardInstance PickRandom(IEnumerable<CardInstance> choices, string stream)
    {
        var cards = choices.ToArray();
        return cards.Length == 0 ? null : cards[EventRandom(stream).Next(cards.Length)];
    }

    private void OpenVein()
    {
        bool canBreak = RunState.CharacterDeck.Any(card => card.data.instantActions.Any(action =>
            action.kind == InstantActionKind.Damage && action.targetTag != EffectTargetTag.Player && action.amount >= 12));
        Page(EventText("intro"), Option("pass", () =>
        {
            var upgraded = PickRandom(RunState.CharacterDeck.Where(card => card.CanUpgrade), "upgrade");
            var downgraded = PickRandom(RunState.CharacterDeck.Where(card => card.data.BaseVersion != null), "downgrade");
            upgraded?.TryUpgrade();
            if (downgraded != null) downgraded.data = downgraded.data.BaseVersion;
            Outcome("passResult");
        }), Option("break", canBreak ? () =>
        {
            RunState.GrantPurpurus(165);
            Outcome("breakResult");
        } : null, unavailable: null));
    }

    private void OpenCart() => Page(EventText("intro"),
        Option("fight", () => SaveEventStep(EventStep.CartBeforeBattle)),
        Option("run", () =>
        {
            RunState.Heal(9);
            Outcome("runResult");
        }));

    private bool SkipLegacyCartOutcome()
    {
        if (currentEvent != EventKind.Cart || roomProgress.outcome != EventKey("fightResult")) return false;
        // Ранее предупреждение сохранялось как исход, даже после победы.
        roomProgress.outcome = null;
        if (roomProgress.stage != RoomStage.Event || roomProgress.step != EventStep.Outcome) return false;
        CompleteRoom();
        return true;
    }

    private void OpenStatue() => Page(EventText("intro"), Option("pray", () =>
    {
        if (!LoseEventHealth(8)) return;
        SaveEventStep(EventStep.Elements);
    }), Option("break", () =>
    {
        RunState.GrantPurpurus(23);
        Outcome("breakResult");
    }));

    private void ShowElements() => Page(EventText("prayResult"), Option("fire", () => ChooseElement("fire")),
        Option("air", () => ChooseElement("air")), Option("water", () => ChooseElement("water")),
        Option("earth", () => ChooseElement("earth")));

    private void ChooseElement(string element)
    {
        // D15: заменить временные улучшенные карты выборкой по стихии после C9/F3.
        var random = EventRandom(element);
        var cards = RunCardLibrary.Cards.Where(card => card != null && card.HasValidUpgrade).Distinct()
            .OrderBy(_ => random.Next()).Take(3).Select(card => card.upgradedVersion).ToArray();
        roomProgress.outcomeNote = EventKey("placeholder");
        BeginEventReward(element + "Result", cards: cards);
    }

    private void OpenWealth() => Page(EventText("intro"), Option("search", () =>
    {
        var random = EventRandom("curse");
        var curses = curseLibrary?.Cards;
        bool cursed = random.Next(2) == 0 && curses?.Count > 0;
        if (cursed) RunState.AddCard(curses[random.Next(curses.Count)]);
        BeginEventReward(cursed ? "cursedResult" : "searchResult", relic: RollEventRelic());
    }), Option("run", () =>
    {
        RunState.GrantPurpurus(75);
        Outcome("runResult");
    }));

    private void OpenForge()
    {
        bool isWarlock = RunState.Character == warlock;
        Page(EventText("intro"),
            Option("upgrade", UpgradeableCards().Count >= 2 ? () =>
                BeginCardSteps(EventStep.Upgrade, 2, isWarlock ? "warlockUpgrade" : "monkUpgrade") : null,
                "ui.event.needTwoUpgrades"),
            Option("remove", RunState.CharacterDeck.Count > 0 ? () =>
                BeginCardSteps(EventStep.Remove, 0, isWarlock ? "warlockRemove" : "monkRemove") : null,
                "ui.event.needCard"),
            Option("make", RunCardLibrary?.Cards.Count > 0 ? OfferForgeCards : null,
                "ui.event.needClassCards"));
    }

    private void OfferForgeCards()
    {
        var random = EventRandom("foreign-cards");
        var cards = RunCardLibrary.Cards
            .Where(card => card != null && card.BaseVersion == null && card.rarity != CardRarity.Starting && card.cardType != CardType.Curse && card.cardType != CardType.Status)
            .Distinct().ToArray();
        var rarities = cards.Select(card => card.rarity).Distinct().OrderBy(rarity => rarity).ToArray();
        if (rarities.Length == 0)
        {
            Outcome("makeResult");
            return;
        }
        int[] chances = { 0, 25, 50, 100 };
        int chance = chances[MapGenerator.CampfiresPassed(eventNode.row)];
        var picked = new List<CardData>(10);
        var used = new HashSet<CardData>();
        for (int i = 0; i < 10; i++)
        {
            CardRarity rarity = rarities[random.Next(rarities.Length)];
            bool upgraded = random.Next(100) < chance;
            var pool = cards.Where(card => card.rarity == rarity && (!upgraded || card.HasValidUpgrade)).ToArray();
            if (pool.Length == 0) pool = cards.Where(card => card.rarity == rarity).ToArray();
            var unused = pool.Where(card => !used.Contains(card)).ToArray();
            if (unused.Length > 0) pool = unused;
            var card = pool[random.Next(pool.Length)];
            used.Add(card);
            picked.Add(upgraded && card.HasValidUpgrade ? card.upgradedVersion : card);
        }
        BeginEventReward("makeResult", cards: picked.ToArray());
    }

    private void OpenTalk(int step)
    {
        string option = step == 0 ? "talk" : step == 1 ? "more" : "last";
        Page(EventText("step" + step), Option("attack", () => BeginEventBattle(RoomType.Enemy)), Option(option, () =>
        {
            if (step < 2) SaveEventStep(step == 0 ? EventStep.TalkAgain : EventStep.TalkLast);
            else
            {
                RunState.GrantPurpurus(157);
                Outcome("talkResult");
            }
        }));
    }

    private void OpenGuards() => Page(Loc.Format(EventKey("intro"), 3 + MapGenerator.CampfiresPassed(eventNode.row)),
        Option("fight", () => BeginEventBattle(RoomType.Elite, BattleReward.Guards)), Option("run", () =>
        {
            if (LoseEventHealth(18)) Outcome("runResult");
        }));

    private void OpenCliff()
    {
        var options = new[]
        {
            LoseCardChoice(CardType.Attack, "attack"), LoseCardChoice(CardType.Skill, "skill"),
            LoseCardChoice(CardType.Power, "power")
        };
        if (options.All(option => option.Apply == null)) Outcome("empty");
        else Page(EventText("intro"), options);
    }

    private RunRoomScreen.Choice LoseCardChoice(CardType type, string key)
    {
        var card = RunState.CharacterDeck.Where(candidate => candidate.data.cardType == type)
            .OrderBy(candidate => type != CardType.Power && candidate.IsStarting)
            .ThenByDescending(candidate => candidate.PlayCount).FirstOrDefault();
        return new RunRoomScreen.Choice(card == null ? EventText(key) :
            Loc.Format("ui.event.loseCard", EventText(key), card.data.DisplayName), card == null ? null : () =>
        {
            RunState.RemoveCard(card);
            Outcome(key + "Result");
        });
    }

    private void OpenFog()
    {
        bool monkPath = currentEvent == EventKind.MonkFog;
        var relic = RollEventRelic();
        bool canRecover = !monkPath || RemovableCards(needsUpgrade: true).Length > 0;
        var choices = new List<RunRoomScreen.Choice>
        {
            Option("recover", canRecover ? Recover : null, "ui.event.needRemoveAndUpgrade"),
            Option("help", relic.HasValue ? SeekHelp : null, "ui.event.noRelics")
        };
        if (!canRecover && !relic.HasValue) choices.Add(new RunRoomScreen.Choice(Loc.Get("ui.event.continue"), CompleteRoom));
        Page(EventText("intro"), choices.ToArray());

        void Recover()
        {
            if (monkPath)
            {
                RunState.Heal(10);
                BeginCardSteps(EventStep.Remove, 1, "recoverResult");
            }
            else
            {
                RunState.Heal(25);
                PickRandom(RunState.CharacterDeck.Where(card => card.CanUpgrade), "upgrade")?.TryUpgrade();
                Outcome("recoverResult");
            }
        }

        void SeekHelp()
        {
            var cards = RunRewards.RollBattleCards(RunCardLibrary.Cards, EventRoom(RoomType.Elite), EventRandom("elite-cards"));
            BeginEventReward("helpResult", cards, relic, required: true);
        }
    }

    private bool LoseEventHealth(int amount)
    {
        RunState.SetHealth(RunState.CurrentHP - amount, RunState.MaxHP);
        if (RunState.CurrentHP > 0) return true;
        FinishDefeat();
        return false;
    }

    private void BeginCardSteps(EventStep step, int upgrades, string outcome)
    {
        roomProgress.upgradesLeft = upgrades;
        roomProgress.outcome = EventKey(outcome);
        SaveEventStep(step);
    }

    private CardInstance[] RemovableCards(bool needsUpgrade)
    {
        var cards = RunState.CharacterDeck;
        if (!needsUpgrade) return cards.ToArray();
        var upgrades = UpgradeableCards();
        return upgrades.Count == 0 ? Array.Empty<CardInstance>() :
            upgrades.Count > 1 ? cards.ToArray() : cards.Where(card => card != upgrades[0]).ToArray();
    }

    private void ShowRemoveStep()
    {
        var eligible = RemovableCards(roomProgress.upgradesLeft > 0);
        Action pick = () => cardPicker.OpenChangePicker(eligible, null, card =>
        {
            if (!RunState.RemoveCard(card)) return;
            SaveEventStep(roomProgress.upgradesLeft > 0 ? EventStep.Upgrade : EventStep.Outcome);
        }, "ui.event.confirmRemove");
        Page(Loc.Get("ui.event.remove"), new RunRoomScreen.Choice(Loc.Get("ui.event.selectCard"), pick));
        pick();
    }

    private void ShowUpgradeStep()
    {
        Action pick = () => cardPicker.OpenUpgradePicker(UpgradeableCards(), card =>
        {
            if (!encounterManager.deckManager.TryUpgradeCard(card)) return;
            roomProgress.upgradesLeft--;
            SaveEventStep(roomProgress.upgradesLeft > 0 ? EventStep.Upgrade : EventStep.Outcome);
        });
        Page(Loc.Format("ui.event.upgrade", roomProgress.upgradesLeft),
            new RunRoomScreen.Choice(Loc.Get("ui.event.selectCard"), pick));
        pick();
    }

    private RelicId? RollEventRelic() => RunRewards.RollRelic(RunState, EventRandom("relic"));

    private void BeginEventReward(string outcome, CardData[] cards = null, RelicId? relic = null, bool required = false)
    {
        roomProgress.outcome = EventKey(outcome);
        if (!relic.HasValue && (cards == null || cards.Length == 0))
        {
            FinishEventRewards();
            return;
        }
        roomProgress.stage = RoomStage.Reward;
        roomProgress.roomType = eventNode.type;
        roomProgress.reward = new RunCheckpoint.PendingReward
        {
            title = EventKey("title"),
            relic = relic.HasValue ? (int)relic.Value : -1,
            requiredRelic = required,
            cardOffers = CardOffers(cards, required)
        };
        CommitRoom(() => ShowSavedReward(eventNode));
    }

    private void FinishEventRewards()
    {
        roomProgress.reward = null;
        SaveEventStep(EventStep.Outcome);
    }

    private MapNode EventRoom(RoomType type) => new MapNode { id = eventNode.id, row = eventNode.row, col = eventNode.col, type = type };

    private void StartEventShop(bool secret)
    {
        var node = EventRoom(EventRandom("shop").Next(2) == 0 ? RoomType.CardMerchant : RoomType.EnchantMerchant);
        BeginShop(node, secret);
    }

    private void BeginEventBattle(RoomType type, BattleReward special = BattleReward.Standard)
    {
        roomProgress.stage = RoomStage.EventBattle;
        roomProgress.roomType = type;
        roomProgress.specialBattle = special;
        CommitRoom(ResumeEventBattle);
    }

    private void ResumeEventBattle()
    {
        RoomType type = roomProgress.roomType;
        var special = roomProgress.specialBattle;
        var node = EventRoom(type);
        var pool = type == RoomType.Elite ? config.eliteEncounters : config.normalEncounters;
        var random = EventRandom("encounter");
        node.encounter = pool[random.Next(pool.Count)];
        eventBattleReward = special;
        if (special != BattleReward.Standard)
        {
            // D15: заменить тестовых противников составами из C5/F2.
            var weak = config.normalEncounters.SelectMany(encounter => encounter.enemyPrefabs).Distinct()
                .OrderBy(prefab => prefab.GetComponent<Enemy>().maxHP).Take(3).ToArray();
            eventEncounter = Instantiate(node.encounter);
            eventEncounter.enemyPrefabs = new List<GameObject>();
            int count = special == BattleReward.Cart ? 2 : 3 + MapGenerator.CampfiresPassed(node.row);
            for (int i = 0; i < count; i++)
                eventEncounter.enemyPrefabs.Add(weak[random.Next(weak.Length)]);
            node.encounter = eventEncounter;
        }
        EnterBattle(node, special == BattleReward.Guards ? EnemyRank.Ordinary : EnemyRank.EncounterDefault);
    }

    private void ClearEventBattle()
    {
        eventBattleReward = BattleReward.Standard;
        if (eventEncounter != null) Destroy(eventEncounter);
        eventEncounter = null;
    }
}
