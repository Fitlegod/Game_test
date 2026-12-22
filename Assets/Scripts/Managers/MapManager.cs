using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using RoomStage = RunCheckpoint.RoomStage;
using BattleReward = RunCheckpoint.BattleReward;

public partial class MapManager : MonoBehaviour
{
    private static readonly int FogTime = Shader.PropertyToID("_FogTime");
    private static readonly string[] RoomBackgroundNames = { "MistFlats", "BrokenHut", "StoneRuins", "ManorHall" };

    public MapGenerationConfig config;
    public string seed;
    public MapView mapScreen;  // главный экран выбора комнаты (ScreenRoot Map)
    public MapView mapOverlay; // просмотр карты в бою (OverlayRoot), только чтение
    public EncounterManager encounterManager;
    public Button viewMapButton; // HUD-кнопка «Карта» во время боя
    [SerializeField] private RewardScreen rewardScreen;
    [SerializeField] private RunSidebar sidebar;
    [SerializeField] private PotionData[] potionDrops;
    [SerializeField] private DeckPileScreen cardPicker;
    [SerializeField] private CardLibrary rewardLibrary;
    [SerializeField] private CardLibrary curseLibrary;
    [SerializeField] private RunMenu runMenu;
    [SerializeField] private RunCharacterData monk;
    [SerializeField] private RunCharacterData warlock;

    public MapData CurrentMap { get; private set; }
    public MapRunState RunState { get; private set; }

    private bool selecting;
    private MapNode activeCombatNode;
    private RunSaveStore saves;
    private bool ownsCheckpoint;
    private bool checkpointRemovalPending;
    private RunRoomScreen eventScreen;
    private RunRoomScreen resultsScreen;
    private GameObject roomBackground;
    private int roomBackgroundIndex = -1;
    private double nextClockSave;
    private RunCheckpoint.RoomProgress roomProgress = new();
    private Action afterPendingSave;
    private Dictionary<string, CardData> runCards;
    internal bool SavePending => afterPendingSave != null;

    public bool WarlockUnlocked => saves?.IsWarlockUnlocked == true;

    void Start()
    {
        encounterManager.Finished += OnCombatEnded;
        mapScreen.onNodeClicked = OnNodeClicked;
        viewMapButton.onClick.AddListener(OpenView);
        rewardScreen.continueButton.onClick.AddListener(ContinueFromReward);
        rewardScreen.Picker = cardPicker;
        if (TargetSelectionManager.Instance != null) TargetSelectionManager.Instance.ElementPicker = cardPicker;
        rewardScreen.Rest = RestAtCampfire;
        rewardScreen.Upgrade = ChooseCampfireUpgrade;
        rewardScreen.CommitChoice = CommitRewardChoice;
        rewardScreen.SkipForCurse = SkipHistoryOffer;
        var screens = ScreenManager.Instance;
        var roomScreenPrefab = Resources.Load<GameObject>("RunRoomScreen")?.GetComponent<RunRoomScreen>();
        if (roomScreenPrefab != null)
        {
            eventScreen = RegisterRoomScreen(ScreenManager.Event);
            resultsScreen = RegisterRoomScreen(ScreenManager.Results);

            RunRoomScreen RegisterRoomScreen(string id)
            {
                var screen = Instantiate(roomScreenPrefab, rewardScreen.transform.parent);
                screen.name = id + "Screen";
                var rect = (RectTransform)screen.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                screen.gameObject.AddComponent<ScreenRoot>().screenId = id;
                if (id == ScreenManager.Results)
                {
                    rect.offsetMin = new Vector2(-((RectTransform)rect.parent).offsetMin.x, 0);
                    var backdrop = screen.gameObject.AddComponent<Image>();
                    backdrop.color = new Color(.067f, .063f, .094f);
                    backdrop.raycastTarget = false;
                }
                else screen.UseEventLayout();
                screens.Register(id, screen.gameObject);
                screen.gameObject.SetActive(false);
                return screen;
            }
        }
        if (runMenu == null)
        {
            StartRun(seed);
            return;
        }
        saves = new RunSaveStore(Application.persistentDataPath);
        Application.wantsToQuit += CanQuit;
        runMenu.Attach(this);
        ShowMainMenu();
    }

    private void OnDestroy()
    {
        if (encounterManager != null) encounterManager.Finished -= OnCombatEnded;
        Application.wantsToQuit -= CanQuit;
        if (roomBackground != null) Destroy(roomBackground);
    }

    public void StartCharacter(bool chooseWarlock)
    {
        var character = chooseWarlock ? warlock : monk;
        if (character == null || (character.requiresUnlock && !WarlockUnlocked)) return;
        StartRun(seed, character);
    }

    private RunCharacterData PlayableCharacter(string id)
    {
        if (id == null) return null;
        var character = id == monk.id ? monk : id == warlock.id ? warlock : null;
        return character != null && (!character.requiresUnlock || WarlockUnlocked) ? character : null;
    }

    public void ShowMainMenu()
    {
#if UNITY_EDITOR
        elitePreview = false;
#endif
        selecting = false;
        activeCombatNode = null;
        HideRoomBackground();
        RunState = null;
        encounterManager.deckManager.UseRunDeck(null);
        sidebar.gameObject.SetActive(false);
        ScreenManager.Instance.ShowScreen(ScreenManager.MainMenu);
        bool available = !checkpointRemovalPending && PlayableCharacter(saves.ReadRun()?.character) != null;
        runMenu.ShowMain(available, saves.HasRunFile && !available, checkpointRemovalPending);
    }

    public void ContinueRun()
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.MainMenu) return;
        if (checkpointRemovalPending)
        {
            RemoveCheckpoint();
            ShowMainMenu();
            return;
        }
        var checkpoint = saves.ReadRun();
        var character = PlayableCharacter(checkpoint?.character);
        if (character == null)
        {
            runMenu.ShowMain(false, saves.HasRunFile);
            return;
        }

        var map = MapGenerator.Generate(checkpoint.seed, config, checkpoint.useCampfireEncounters);
        var restored = MapRunState.RestoreCheckpoint(checkpoint, map, character, curseLibrary.Cards, potionDrops,
            OtherCharacterCards(character).Concat(rewardLibrary?.Cards ?? Array.Empty<CardData>()));
        if (restored == null)
        {
            runMenu.ShowMain(false, true);
            return;
        }

        ownsCheckpoint = true;
        restored.RestorePlayTime(saves.ReadPlayTime(restored.RunId));
        BindRun(map, restored);
        roomProgress = checkpoint.progress ?? new RunCheckpoint.RoomProgress();
        var node = map.Node(checkpoint.room);
        if (CanResumeRoom(node))
            OpenRoom(node);
        else
        {
            ShowMainMenu();
            runMenu.ShowMain(false, true);
        }
    }

    public void TogglePause()
    {
        if (!SavePending && ScreenManager.Instance.CurrentScreenId != ScreenManager.Results) runMenu?.TogglePause();
    }

    public bool TryCancelPotionMenu(Vector2? pointer = null) => sidebar.TryCancelPotionMenu(pointer);

    public void AbandonRun()
    {
        if (RunState == null || SavePending) return;
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat)
        {
            encounterManager.combatManager.Abandon();
            return;
        }
        FinishDefeat();
    }

    public void StartRun(string runSeed, RunCharacterData character = null)
    {
        if (checkpointRemovalPending || ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat) return;
        if (string.IsNullOrEmpty(runSeed))
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
            var rng = new System.Random();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 8; i++) sb.Append(chars[rng.Next(chars.Length)]);
            runSeed = sb.ToString();
            Debug.Log("MapManager: случайный сид " + runSeed);
        }

        character = character ?? monk;
        var prefab = character != null ? character.playerPrefab : encounterManager.playerPrefab;
        var deck = character != null ? character.startingDeck.Select(card => new CardInstance(card)) : encounterManager.deckManager.characterDeck;
        int hp = character != null ? character.startingHP : prefab.GetComponent<Player>().maxHP;
        var run = new MapRunState(runSeed, hp, deck, prefab, character);
        if (character != null) run.GrantPurpurus(character.startingPurpurus);
        ownsCheckpoint = false;
        activeCombatNode = null;
        roomProgress = new RunCheckpoint.RoomProgress();
        BindRun(MapGenerator.Generate(runSeed, config), run);
        OpenMap();
    }

    private void BindRun(MapData map, MapRunState run)
    {
        CurrentMap = map;
        RunState = run;
        runCards = new Dictionary<string, CardData>(StringComparer.Ordinal);
        foreach (var card in (RunCardLibrary?.Cards ?? Array.Empty<CardData>())
            .Concat((IEnumerable<CardData>)run.Character?.startingDeck ?? Array.Empty<CardData>())
            .Concat(run.Character?.legacyCards ?? new List<CardData>())
            .Concat(curseLibrary?.Cards ?? Array.Empty<CardData>())
            .Concat(OtherCharacterCards(run.Character)).Concat(rewardLibrary?.Cards ?? Array.Empty<CardData>())
            .Concat(run.CharacterDeck.Select(copy => copy.data)))
        {
            Register(card);
            Register(card?.BaseVersion);
            Register(card?.upgradedVersion);
        }

        void Register(CardData card)
        {
            if (card != null) runCards[card.nameKey] = card;
        }
        nextClockSave = run.PlaySeconds + 15;
        encounterManager.deckManager.UseRunDeck(run.CharacterDeck);
        if (run.Character != null) encounterManager.handManager.ApplyFrame(run.Character.handFrame);
        sidebar.Open(run, encounterManager.combatManager, TogglePause, () => CommitRoom(() => { }));
    }

    void Update()
    {
        if (roomBackground != null && roomBackground.activeInHierarchy)
            Shader.SetGlobalFloat(FogTime, Time.unscaledTime);

        if (RunState != null && !SavePending && runMenu?.IsPaused != true &&
            (!RunState.IsFinished || ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward))
        {
            RunState.TrackPlayTime(Time.unscaledDeltaTime);
            if (ownsCheckpoint && RunState.PlaySeconds >= nextClockSave) SavePlayTime();
        }
    }

    private void OnApplicationQuit() => SavePlayTime();

    private void OnApplicationPause(bool paused)
    {
        if (paused) SavePlayTime();
    }

    private void SavePlayTime()
    {
        if (!ownsCheckpoint || RunState == null || ScreenManager.Instance?.CurrentScreenId == ScreenManager.Results) return;
        saves.WritePlayTime(RunState.RunId, RunState.PlaySeconds);
        nextClockSave = RunState.PlaySeconds + 15;
    }

    public void OnNodeClicked(int nodeId)
    {
        if (!selecting || SavePending) return;
        if (!RunState.TrySelect(CurrentMap, nodeId)) return;
        roomProgress = new RunCheckpoint.RoomProgress();
        var node = CurrentMap.Node(nodeId);
        if (IsEventRoom(node)) roomProgress.eventId = ChooseEvent(RunState.Seed, node, RunState.Character?.id).ToString();
        CommitRoom(() => OpenRoom(node));
    }

    private void OpenRoom(MapNode node)
    {
        eventNode = IsEventRoom(node) ? node : null;
        if (eventNode != null)
        {
            if (!Enum.TryParse(roomProgress.eventId, out currentEvent))
                currentEvent = ChooseEvent(RunState.Seed, node, RunState.Character?.id);
            roomProgress.eventId = currentEvent.ToString();
            if (SkipLegacyCartOutcome()) return;
        }
        switch (roomProgress.stage)
        {
            case RoomStage.Map: OpenMap(); return;
            case RoomStage.Event: ShowEventStep(); return;
            case RoomStage.EventBattle: ResumeEventBattle(); return;
            case RoomStage.Reward: ShowSavedReward(node); return;
            case RoomStage.Shop: ShowSavedShop(node); return;
            case RoomStage.Victory: RunState.MarkWon(); ShowTerminalResults(); return;
            case RoomStage.Defeat: RunState.MarkDefeated(); ShowTerminalResults(); return;
        }

        if (node.IsCombat) EnterBattle(node);
        else if (node.type == RoomType.Chest) OpenChest(node);
        else if (node.type == RoomType.Campfire) { ShowRoomBackground(node); OpenCampfire(); }
        else if (node.type == RoomType.CardMerchant || node.type == RoomType.EnchantMerchant) BeginShop(node);
        else if (eventScreen != null && eventNode != null) ShowEventStep();
        else OpenMap();
    }

    private static bool IsEventRoom(MapNode node) => node.type == RoomType.Event || node.type == RoomType.RiskyEvent;

    private CardData FindCard(string id) => id != null && runCards.TryGetValue(id, out var card) ? card : null;
    private PotionData FindPotion(string id) => potionDrops?.FirstOrDefault(potion => potion != null && potion.nameKey == id);

    private bool CanResumeRoom(MapNode node)
    {
        switch (roomProgress.stage)
        {
            case RoomStage.Entry:
            case RoomStage.Map:
            case RoomStage.Victory:
            case RoomStage.Defeat:
                return true;
            case RoomStage.Event:
                return HasSavedEvent(node) && Enum.IsDefined(typeof(RunCheckpoint.EventStep), roomProgress.step);
            case RoomStage.EventBattle:
                return HasSavedEvent(node) && (roomProgress.roomType == RoomType.Enemy || roomProgress.roomType == RoomType.Elite) &&
                    Enum.IsDefined(typeof(BattleReward), roomProgress.specialBattle);
            case RoomStage.Reward:
            case RoomStage.Shop:
                var reward = roomProgress.reward;
                if (reward?.cardOffers == null || reward.potions == null || reward.potions.Any(id => FindPotion(id) == null) ||
                    (reward.relic != -1 && !Enum.IsDefined(typeof(RelicId), reward.relic)) ||
                    (reward.extraRelics?.Any(id => !Enum.IsDefined(typeof(RelicId), id)) ?? false) ||
                    reward.cardOffers.Any(offer => offer?.cards == null || offer.cards.Length == 0 ||
                        offer.cards.Any(id => FindCard(id) == null))) return false;
                return roomProgress.stage != RoomStage.Shop || (roomProgress.shop != null && roomProgress.shop.All(offer =>
                    offer != null && Enum.IsDefined(typeof(RunShop.Goods), offer.kind) &&
                    (offer.kind != RunShop.Goods.Card || FindCard(offer.card) != null)));
            default:
                return false;
        }

        bool HasSavedEvent(MapNode room) => IsEventRoom(room) && Enum.TryParse(roomProgress.eventId, out EventKind kind) &&
            Enum.IsDefined(typeof(EventKind), kind);
    }

    private void CommitRoom(Action next)
    {
#if UNITY_EDITOR
        if (elitePreview) { next(); return; }
#endif
        if (SavePending) return;
        afterPendingSave = next;
        RetryRoomSave();
    }

    private void RetryRoomSave()
    {
        if (!SavePending) return;
        if (saves != null && RunState?.Character != null && RunState.CurrentNodeId.HasValue)
        {
            var checkpoint = RunState.CaptureCheckpoint();
            checkpoint.progress = roomProgress;
            if (!saves.WriteRun(checkpoint))
            {
                runMenu.ShowAutosaveError(RetryRoomSave);
                return;
            }
            ownsCheckpoint = true;
        }
        var next = afterPendingSave;
        afterPendingSave = null;
        runMenu?.CloseAutosaveError();
        next();
    }

    private bool CanQuit()
    {
        if (SavePending) RetryRoomSave();
        return !SavePending;
    }

    private void EnterBattle(MapNode node, EnemyRank rank = EnemyRank.EncounterDefault)
    {
        selecting = false;
        activeCombatNode = node;
        ShowRoomBackground(node);
        ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
        if (rank == EnemyRank.EncounterDefault)
            rank = node.type == RoomType.Boss ? EnemyRank.Boss :
                node.type == RoomType.Elite ? EnemyRank.Elite : EnemyRank.Ordinary;
        encounterManager.StartEncounter(node.encounter,
            RunRandom.ForRoom(RunState.Seed, node.id, "deck"),
            RunRandom.ForRoom(RunState.Seed, node.id, "targets"), RunState, rank);
    }

#if UNITY_EDITOR
    private bool elitePreview;

    [ContextMenu("Test Elite/Golem")]
    private void PreviewGolem() => PreviewElite("EliteGolem");

    [ContextMenu("Test Elite/Distorted Rabbit")]
    private void PreviewRabbit() => PreviewElite("EliteRabbit");

    private void PreviewElite(string encounterName)
    {
        if (!Application.isPlaying || ScreenManager.Instance == null ||
            ScreenManager.Instance.CurrentScreenId != ScreenManager.MainMenu ||
            ScreenManager.Instance.HasOverlay || RunState != null || checkpointRemovalPending || SavePending)
        {
            Debug.LogWarning("Откройте главное меню в Play Mode.");
            return;
        }
        var fight = config.eliteEncounters.Find(e => e != null && e.name == encounterName);
        if (fight == null) { Debug.LogError("Нет боя " + encounterName); return; }
        StartRun("elite-test", monk);
        if (RunState == null) return;
        var start = CurrentMap.nodes.Find(n => n.type == RoomType.Start);
        if (start == null || !RunState.TrySelect(CurrentMap, start.id)) { ShowMainMenu(); return; }
        // Обходим CommitRoom. Временная карта существует только в Play Mode.
        elitePreview = true;
        start.encounter = fight;
        start.type = RoomType.Elite;
        EnterBattle(start);
    }
#endif

    public void OnCombatEnded(bool victory, int hp, int maxHP, int seconds)
    {
#if UNITY_EDITOR
        if (elitePreview)
        {
            elitePreview = false;
            Debug.Log("Elite preview: " + (victory ? "victory" : "defeat") + ", " + seconds + " s");
            ShowMainMenu();
            return;
        }
#endif
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat || RunState == null) return;
        MapNode node = activeCombatNode;
        activeCombatNode = null;
        if (node == null)
        {
            OpenMap();
            return;
        }
        RunState.RecordCombatEnd(victory ? hp : 0, maxHP, seconds);
        if (!victory)
        {
            ClearEventBattle();
            FinishDefeat();
            return;
        }

        int amount = node.encounter.RollPurpurusReward(RunRandom.ForRoom(RunState.Seed, node.id, "purpurus"));
        RunState.GrantPurpurus(amount);
        roomProgress.roomType = node.type;
        if (node.type == RoomType.Boss)
        {
            ClearEventBattle();
            FinishVictory();
            return;
        }
        roomProgress.reward = CreateReward(node, amount, chest: false, rewardOverride: eventBattleReward,
            bonusRelicCount: encounterManager.BonusRewardRelics);
        roomProgress.stage = RoomStage.Reward;
        ClearEventBattle();
        CommitRoom(() => ShowSavedReward(CurrentMap.Node(node.id)));
    }

    private void FinishDefeat()
    {
        RunState.SetHealth(0, RunState.MaxHP);
        RunState.MarkDefeated();
        roomProgress.stage = RoomStage.Defeat;
        CommitRoom(ShowTerminalResults);
    }

    private void ShowTerminalResults()
    {
        RemoveCheckpoint();
        if (runMenu != null) ShowResults();
        else OpenMap();
    }

    private void RemoveCheckpoint()
    {
        checkpointRemovalPending = ownsCheckpoint && !saves.DeleteRun();
        ownsCheckpoint = checkpointRemovalPending;
    }

    private void OpenChest(MapNode node)
    {
        if (node.row == MapGenerator.ChestRow) saves?.UnlockWarlock();
        int amount = RunRandom.ForRoom(RunState.Seed, node.id, "purpurus").Next(90, 111);
        RunState.GrantPurpurus(amount);
        roomProgress.roomType = RoomType.Chest;
        roomProgress.reward = CreateReward(node, amount, chest: true);
        roomProgress.stage = RoomStage.Reward;
        CommitRoom(() => ShowSavedReward(node));
    }

    private RunCheckpoint.PendingReward CreateReward(MapNode node, int amount, bool chest,
        BattleReward rewardOverride = BattleReward.Standard, int bonusRelicCount = 0)
    {
        var library = RunCardLibrary;
        var cards = !chest && library != null
            ? RunRewards.RollBattleCards(library.Cards, node, RunRandom.ForRoom(RunState.Seed, node.id, "cards"),
                guaranteedUpgrade: rewardOverride == BattleReward.Guards)
            : null;

        RelicId? relic = null;
        if (chest || node.type == RoomType.Elite || node.type == RoomType.Boss)
            relic = RunRewards.RollRelic(RunState, RunRandom.ForRoom(RunState.Seed, node.id, "relic"), node.type == RoomType.Boss);

        var bonusRelics = RunRewards.RollBonusRelics(RunState, RunRandom.ForRoom(RunState.Seed, node.id, "talent-relics"),
            bonusRelicCount, relic);

        var potion = rewardOverride == BattleReward.Cart
            ? potionDrops?.FirstOrDefault(candidate => candidate != null && candidate.maxHealthGain == 3)
            : RollPotionDrop(node);
        return new RunCheckpoint.PendingReward
        {
            amount = amount,
            title = chest ? "ui.reward.chest" : "ui.reward.title",
            relic = relic.HasValue ? (int)relic.Value : -1,
            extraRelics = Array.ConvertAll(bonusRelics, bonus => (int)bonus),
            potions = potion == null ? Array.Empty<string>() :
                rewardOverride == BattleReward.Cart ? new[] { potion.nameKey, potion.nameKey } : new[] { potion.nameKey },
            cardOffers = CardOffers(cards)
        };
    }

    private static RunCheckpoint.CardOffer[] CardOffers(CardData[] cards, bool required = false) =>
        cards?.Length > 0
            ? new[] { new RunCheckpoint.CardOffer { cards = Array.ConvertAll(cards, card => card.nameKey), required = required } }
            : Array.Empty<RunCheckpoint.CardOffer>();

    private void ShowSavedReward(MapNode node)
    {
        selecting = false;
        bool eventReward = IsEventRoom(node) && roomProgress.reward.amount < 0;
        if (eventReward) HideRoomBackground();
        else ShowRoomBackground(new MapNode { id = node.id, row = node.row, type = roomProgress.roomType });
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.Show(RunState, roomProgress.reward, FindCard, FindPotion, sidebar.GetRelicIcon, id =>
        {
            if (RunState.AcquireRelic(id, RunRandom.ForRoom(RunState.Seed, node.id, "relic-effect")))
                AddRelicCardOffers(id);
        });
        if (roomProgress.roomType == RoomType.Boss) rewardScreen.SetContinueLabel("ui.results.open");
        else if (!string.IsNullOrEmpty(roomProgress.outcome)) rewardScreen.SetContinueLabel("ui.event.finishRewards");
    }

    private void BeginShop(MapNode node, bool halfPrice = false)
    {
        selecting = false;
        var library = RunState.Character?.rewardLibrary ?? rewardLibrary;
        var shop = new RunShop(RunState, node.id, node.type == RoomType.EnchantMerchant,
            library != null ? library.Cards : Array.Empty<CardData>(), halfPrice);
        roomProgress.stage = RoomStage.Shop;
        roomProgress.roomType = node.type;
        roomProgress.shop = shop.Capture();
        roomProgress.reward = new RunCheckpoint.PendingReward();
        CommitRoom(() => ShowSavedShop(node));
    }

    private void ShowSavedShop(MapNode node)
    {
        selecting = false;
        var type = roomProgress.roomType;
        ShowRoomBackground(new MapNode { id = node.id, row = node.row, type = type });
        var shop = new RunShop(RunState, node.id, type == RoomType.EnchantMerchant, roomProgress.shop, FindCard);
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.ShowShop(RunState, shop, AddRelicCardOffers, roomProgress.reward.cardOffers, FindCard);
    }

    private void AddRelicCardOffers(RelicId id)
    {
        var library = RunCardLibrary;
        if (id != RelicId.HistoryBook || library == null) return;
        int room = RunState.CurrentNodeId.Value;
        foreach (CardRarity rarity in RunRewards.RewardRarities)
            rewardScreen.AddCardOffer(RunRewards.RollCards(library.Cards,
                RunRandom.ForRoom(RunState.Seed, room, "history-" + rarity), rarity),
                curseOnSkip: curseLibrary?.Cards.Count > 0);
    }

    private void SkipHistoryOffer(CardRarity rarity)
    {
        var curses = curseLibrary?.Cards;
        if (curses == null || curses.Count == 0) return;
        var random = RunRandom.ForRoom(RunState.Seed, RunState.CurrentNodeId.Value, "history-curse-" + rarity);
        RunState.AddCard(curses[random.Next(curses.Count)]);
    }

    private void CommitRewardChoice(Action refresh)
    {
        roomProgress.reward = rewardScreen.Capture();
        if (roomProgress.stage == RoomStage.Shop) roomProgress.shop = rewardScreen.CurrentShop.Capture();
        if (roomProgress.stage == RoomStage.Reward && !rewardScreen.HasPendingRewards &&
            !string.IsNullOrEmpty(roomProgress.outcome))
        {
            FinishEventRewards();
            return;
        }
        CommitRoom(refresh);
    }

    private void OpenCampfire()
    {
        selecting = false;
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.ShowCampfire(UpgradeableCards().Count > 0);
    }

    private bool AtCampfire => ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward &&
        RunState.CurrentNodeId.HasValue && CurrentMap.Node(RunState.CurrentNodeId.Value).type == RoomType.Campfire;

    private void RestAtCampfire()
    {
        if (!AtCampfire) return;
        RunState.Heal((int)((long)RunState.MaxHP * 40 / 100));
        CompleteRoom();
    }

    private void ChooseCampfireUpgrade()
    {
        if (!AtCampfire) return;
        cardPicker.OpenUpgradePicker(UpgradeableCards(), card =>
        {
            if (AtCampfire && encounterManager.deckManager.TryUpgradeCard(card)) CompleteRoom();
        });
    }

    private List<CardInstance> UpgradeableCards()
    {
        var cards = new List<CardInstance>();
        foreach (var card in RunState.CharacterDeck)
            if (card.CanUpgrade) cards.Add(card);
        return cards;
    }

    private PotionData RollPotionDrop(MapNode node)
    {
        if (potionDrops == null || potionDrops.Length == 0) return null;

        var random = RunRandom.ForRoom(RunState.Seed, node.id, "potions");
        if ((node.type == RoomType.Start || node.type == RoomType.Enemy) && random.Next(2) != 0) return null;
        var drops = Array.FindAll(potionDrops, potion => potion != null && !potion.rewardOnly);
        return drops.Length == 0 ? null : drops[random.Next(drops.Length)];
    }

    private void ContinueFromReward()
    {
        if (SavePending || ScreenManager.Instance.CurrentScreenId != ScreenManager.Reward || !rewardScreen.CanLeave) return;
        if (roomProgress.stage == RoomStage.Reward && roomProgress.roomType == RoomType.Boss)
            FinishVictory();
        else if (roomProgress.stage == RoomStage.Reward && !string.IsNullOrEmpty(roomProgress.outcome)) FinishEventRewards();
        else CompleteRoom();
    }

    private void FinishVictory()
    {
        roomProgress.stage = RoomStage.Victory;
        RunState.MarkWon();
        CommitRoom(ShowTerminalResults);
    }

    private void CompleteRoom()
    {
        roomProgress = new RunCheckpoint.RoomProgress { stage = RoomStage.Map };
        CommitRoom(OpenMap);
    }

    private void OpenMap()
    {
        HideRoomBackground();
        selecting = !RunState.IsFinished;
        ScreenManager.Instance.ShowScreen(ScreenManager.Map);
        var mode = selecting ? MapScreenMode.Select : RunState.IsDefeated ? MapScreenMode.Defeated : MapScreenMode.Finished;
        mapScreen.Show(CurrentMap, RunState, mode);
    }

    public void ToggleMapView()
    {
        if (ScreenManager.Instance.IsOverlayOpen(mapOverlay.gameObject)) mapOverlay.Close();
        else OpenView();
    }

    private void OpenView()
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat) return;
        TargetSelectionManager.Instance?.CancelSelection();
        mapOverlay.Show(CurrentMap, RunState, MapScreenMode.View);
        ScreenManager.Instance.OpenOverlay(mapOverlay.gameObject);
    }

    private void ShowResults()
    {
        if (resultsScreen == null)
        {
            ShowMainMenu();
            return;
        }
        selecting = false;
        HideRoomBackground();
        sidebar.gameObject.SetActive(false);
        ScreenManager.Instance.ShowScreen(ScreenManager.Results);
        var run = RunState;
        string time = TimeSpan.FromSeconds(Math.Floor(run.PlaySeconds)).ToString(@"d\.hh\:mm\:ss");
        if (run.PlaySeconds < 86400) time = time.Substring(2);
        var statistics = Loc.Format("ui.results.stats", time, run.CombatSeconds,
            run.TotalPurpurusEarned - (run.Character?.startingPurpurus ?? 0),
            run.DamageDealt, run.OrdinaryKills, run.EliteKills);
        resultsScreen.Present(Loc.Get(run.IsDefeated ? "ui.results.defeat" : "ui.results.victory"),
            statistics, new RunRoomScreen.Choice(Loc.Get("ui.results.deck"), cardPicker.Open),
            new RunRoomScreen.Choice(Loc.Get("ui.results.menu"), ShowMainMenu));
    }

    private void ShowRoomBackground(MapNode node)
    {
        int index;
        if (node.type == RoomType.Chest) index = 2;
        else if (node.type == RoomType.Boss) index = 3;
        else if (node.type == RoomType.CardMerchant || node.type == RoomType.EnchantMerchant)
            index = node.row < MapGenerator.ChestRow ? 1 : 3;
        else if (node.type == RoomType.Campfire) index = node.row < MapGenerator.ChestRow ? 0 : 2;
        else
        {
            bool afterChest = node.row > MapGenerator.ChestRow;
            int position = node.row - (afterChest ? 11 : 1);
            bool indoors = RunRandom.ForRoom(RunState.Seed, node.id, "background").Next(100) < 10 * position;
            index = (afterChest ? 2 : 0) + (indoors ? 1 : 0);
        }
        if (roomBackground == null || roomBackgroundIndex != index)
        {
            var prefab = Resources.Load<GameObject>("RoomBackdrops/" + RoomBackgroundNames[index]);
            if (prefab == null)
            {
                HideRoomBackground();
                return;
            }

            HideRoomBackground();
            if (roomBackground != null) Destroy(roomBackground);
            roomBackground = Instantiate(prefab, rewardScreen.transform.parent, false);
            roomBackground.transform.SetAsFirstSibling();
            roomBackgroundIndex = index;
            var rewardBackdrop = rewardScreen.GetComponent<Image>();
            if (rewardBackdrop != null) rewardBackdrop.color = Color.clear;
        }
        roomBackground.SetActive(true);
    }

    private void HideRoomBackground()
    {
        if (roomBackground != null) roomBackground.SetActive(false);
    }
}
