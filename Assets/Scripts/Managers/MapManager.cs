using System;
using System.Collections.Generic;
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

    public MapData CurrentMap { get; private set; }
    public MapRunState RunState { get; private set; }

    private bool selecting;
    private MapNode activeCombatNode;

    void Start()
    {
        mapScreen.onNodeClicked = OnNodeClicked;
        viewMapButton.onClick.AddListener(OpenView);
        rewardScreen.continueButton.onClick.AddListener(ContinueFromReward);
        rewardScreen.Picker = cardPicker;
        rewardScreen.Rest = RestAtCampfire;
        rewardScreen.Upgrade = ChooseCampfireUpgrade;
        StartRun(seed);
    }

    public void StartRun(string runSeed)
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

        var prefab = encounterManager.playerPrefab;
        var deck = encounterManager.deckManager;
        CurrentMap = MapGenerator.Generate(runSeed, config);
        RunState = new MapRunState(runSeed, prefab.GetComponent<Player>().maxHP, deck.characterDeck, prefab);
        activeCombatNode = null;
        deck.UseRunDeck(RunState.CharacterDeck);
        sidebar.Open(this);
        OpenMap();
    }

    void Update()
    {
        if (RunState != null && (!RunState.IsFinished || ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward))
            RunState.TrackPlayTime(Time.unscaledDeltaTime);
    }

    public void OnNodeClicked(int nodeId)
    {
        if (!selecting) return;
        if (!RunState.TrySelect(CurrentMap, nodeId)) return;

        MapNode node = CurrentMap.Node(nodeId);
        if (node.IsCombat)
        {
            selecting = false;
            activeCombatNode = node;
            ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
            encounterManager.StartEncounter(node.encounter,
                RunRandom.ForRoom(RunState.Seed, node.id, "deck"),
                RunRandom.ForRoom(RunState.Seed, node.id, "targets"), RunState);
        }
        else if (node.type == RoomType.Chest) OpenChest(node);
        else if (node.type == RoomType.Campfire) OpenCampfire();
        else OpenMap();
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
            RunState.MarkDefeated();
            OpenMap();
            return;
        }

        int amount = node.encounter.RollPurpurusReward(RunRandom.ForRoom(RunState.Seed, node.id, "purpurus"));
        RunState.GrantPurpurus(amount);
        if (node.type == RoomType.Boss) RunState.MarkWon();
        ShowReward(node, amount, chest: false);
    }

    private void OpenChest(MapNode node)
    {
        int amount = RunRandom.ForRoom(RunState.Seed, node.id, "purpurus").Next(90, 111);
        RunState.GrantPurpurus(amount);
        ShowReward(node, amount, chest: true);
    }

    private void ShowReward(MapNode node, int amount, bool chest)
    {
        selecting = false;
        var sets = new List<(CardData[] cards, Action onSkip)>();
        if (!chest && rewardLibrary != null)
            sets.Add((RunRewards.RollBattleCards(rewardLibrary.Cards, node, RunRandom.ForRoom(RunState.Seed, node.id, "cards")), null));

        RelicId? relic = null;
        if (chest || node.type == RoomType.Elite || node.type == RoomType.Boss)
        {
            relic = RunRewards.RollRelic(RunState, RunRandom.ForRoom(RunState.Seed, node.id, "relic"), node.type == RoomType.Boss);
            if (relic.HasValue)
                RunState.AcquireRelic(relic.Value, RunRandom.ForRoom(RunState.Seed, node.id, "relic-effect"));
        }

        if (relic == RelicId.HistoryBook && rewardLibrary != null)
        {
            Action onSkip = null;
            if (curseLibrary != null && curseLibrary.Cards.Count > 0)
            {
                var random = RunRandom.ForRoom(RunState.Seed, node.id, "history-curse");
                onSkip = () => RunState.AddCard(curseLibrary.Cards[random.Next(curseLibrary.Cards.Count)]);
            }
            foreach (CardRarity rarity in Enum.GetValues(typeof(CardRarity)))
                sets.Add((RunRewards.RollCards(rewardLibrary.Cards, RunRandom.ForRoom(RunState.Seed, node.id, "history-" + rarity), rarity), onSkip));
        }
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.Show(amount, RollPotionDrop(node), RunState, chest, relic, sets);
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
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward && rewardScreen.CanLeave) OpenMap();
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
