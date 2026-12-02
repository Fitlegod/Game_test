using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public class MapManager : MonoBehaviour
{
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

    public bool WarlockUnlocked => saves?.IsWarlockUnlocked == true;

    void Start()
    {
        mapScreen.onNodeClicked = OnNodeClicked;
        viewMapButton.onClick.AddListener(OpenView);
        rewardScreen.continueButton.onClick.AddListener(ContinueFromReward);
        rewardScreen.Picker = cardPicker;
        rewardScreen.Rest = RestAtCampfire;
        rewardScreen.Upgrade = ChooseCampfireUpgrade;
        if (runMenu == null)
        {
            StartRun(seed);
            return;
        }
        saves = new RunSaveStore(Application.persistentDataPath);
        runMenu.Attach(this);
        ShowMainMenu();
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
        selecting = false;
        activeCombatNode = null;
        RunState = null;
        encounterManager.deckManager.UseRunDeck(null);
        sidebar.gameObject.SetActive(false);
        ScreenManager.Instance.ShowScreen(ScreenManager.MainMenu);
        bool available = PlayableCharacter(saves.ReadRun()?.character) != null;
        runMenu.ShowMain(available, saves.HasRunFile && !available);
    }

    public void ContinueRun()
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.MainMenu) return;
        var checkpoint = saves.ReadRun();
        var character = PlayableCharacter(checkpoint?.character);
        if (character == null)
        {
            runMenu.ShowMain(false, saves.HasRunFile);
            return;
        }

        var map = MapGenerator.Generate(checkpoint.seed, config);
        var restored = MapRunState.RestoreCheckpoint(checkpoint, map, character, curseLibrary.Cards, potionDrops);
        if (restored == null)
        {
            runMenu.ShowMain(false, true);
            return;
        }

        ownsCheckpoint = true;
        BindRun(map, restored);
        EnterBattle(map.Node(checkpoint.room), autosave: false);
    }

    public void TogglePause() => runMenu?.TogglePause();

    public void AbandonRun()
    {
        if (RunState == null) return;
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat)
        {
            encounterManager.combatManager.Abandon();
            return;
        }
        FinishDefeat();
    }

    public void StartRun(string runSeed, RunCharacterData character = null)
    {
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat) return;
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
        BindRun(MapGenerator.Generate(runSeed, config), run);
        OpenMap();
    }

    private void BindRun(MapData map, MapRunState run)
    {
        CurrentMap = map;
        RunState = run;
        encounterManager.deckManager.UseRunDeck(run.CharacterDeck);
        if (run.Character != null) encounterManager.handManager.ApplyFrame(run.Character.handFrame);
        sidebar.Open(this);
    }

    void Update()
    {
        if (RunState != null && runMenu?.IsPaused != true &&
            (!RunState.IsFinished || ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward))
            RunState.TrackPlayTime(Time.unscaledDeltaTime);
    }

    public void OnNodeClicked(int nodeId)
    {
        if (!selecting) return;
        if (!RunState.TrySelect(CurrentMap, nodeId)) return;

        MapNode node = CurrentMap.Node(nodeId);
        if (node.IsCombat) EnterBattle(node, autosave: true);
        else if (node.type == RoomType.Chest) OpenChest(node);
        else if (node.type == RoomType.Campfire) OpenCampfire();
        else OpenMap();
    }

    private void EnterBattle(MapNode node, bool autosave)
    {
        selecting = false;
        activeCombatNode = node;
        ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
        if (autosave && saves != null && RunState.Character != null && saves.WriteRun(RunState.CaptureCheckpoint()))
            ownsCheckpoint = true;
        encounterManager.StartEncounter(node.encounter,
            RunRandom.ForRoom(RunState.Seed, node.id, "deck"),
            RunRandom.ForRoom(RunState.Seed, node.id, "targets"), RunState);
    }

    public void OnCombatEnded(bool victory, int hp, int maxHP, int seconds)
    {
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
            FinishDefeat();
            return;
        }

        int amount = node.encounter.RollPurpurusReward(RunRandom.ForRoom(RunState.Seed, node.id, "purpurus"));
        RunState.GrantPurpurus(amount);
        if (node.type == RoomType.Boss) RunState.MarkWon();
        ShowReward(node, amount, chest: false);
    }

    private void FinishDefeat()
    {
        RunState.SetHealth(0, RunState.MaxHP);
        RunState.MarkDefeated();
        RemoveCheckpoint();
        if (runMenu != null) ShowMainMenu();
        else OpenMap();
    }

    private void RemoveCheckpoint()
    {
        if (ownsCheckpoint) saves.DeleteRun();
        ownsCheckpoint = false;
    }

    private void OpenChest(MapNode node)
    {
        if (node.row == MapGenerator.ChestRow) saves?.UnlockWarlock();
        int amount = RunRandom.ForRoom(RunState.Seed, node.id, "purpurus").Next(90, 111);
        RunState.GrantPurpurus(amount);
        ShowReward(node, amount, chest: true);
    }

    private void ShowReward(MapNode node, int amount, bool chest)
    {
        selecting = false;
        var library = RunState.Character?.rewardLibrary ?? rewardLibrary;
        var cards = !chest && library != null
            ? RunRewards.RollBattleCards(library.Cards, node, RunRandom.ForRoom(RunState.Seed, node.id, "cards"))
            : null;

        RelicId? relic = null;
        if (chest || node.type == RoomType.Elite || node.type == RoomType.Boss)
            relic = RunRewards.RollRelic(RunState, RunRandom.ForRoom(RunState.Seed, node.id, "relic"), node.type == RoomType.Boss);

        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.Show(amount, RollPotionDrop(node), RunState, chest, relic,
            relic.HasValue ? sidebar.GetRelicIcon(relic.Value) : null, TakeRelic, cards);

        void TakeRelic(RelicId id)
        {
            if (!RunState.AcquireRelic(id, RunRandom.ForRoom(RunState.Seed, node.id, "relic-effect")) ||
                id != RelicId.HistoryBook || library == null) return;

            Action onSkip = null;
            if (curseLibrary != null && curseLibrary.Cards.Count > 0)
            {
                var random = RunRandom.ForRoom(RunState.Seed, node.id, "history-curse");
                onSkip = () => RunState.AddCard(curseLibrary.Cards[random.Next(curseLibrary.Cards.Count)]);
            }
            foreach (CardRarity rarity in Enum.GetValues(typeof(CardRarity)))
                rewardScreen.AddCardOffer(RunRewards.RollCards(library.Cards,
                    RunRandom.ForRoom(RunState.Seed, node.id, "history-" + rarity), rarity), onSkip);
        }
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
        OpenMap();
    }

    private void ChooseCampfireUpgrade()
    {
        if (!AtCampfire) return;
        cardPicker.OpenUpgradePicker(UpgradeableCards(), card =>
        {
            if (AtCampfire && encounterManager.deckManager.TryUpgradeCard(card)) OpenMap();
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
        return potionDrops[random.Next(potionDrops.Length)];
    }

    private void ContinueFromReward()
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Reward || !rewardScreen.CanLeave) return;
        if (RunState.IsFinished && runMenu != null)
        {
            RemoveCheckpoint();
            ShowMainMenu();
        }
        else OpenMap();
    }

    private void OpenMap()
    {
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
}
