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

    public MapData CurrentMap { get; private set; }
    public MapRunState RunState { get; private set; }

    private bool selecting;
    private MapNode activeCombatNode;

    void Start()
    {
        mapScreen.onNodeClicked = OnNodeClicked;
        viewMapButton.onClick.AddListener(OpenView);
        rewardScreen.continueButton.onClick.AddListener(ContinueFromReward);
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
        else
        {
            OpenMap(); // небоевой узел: игрок просто переместился
        }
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
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.Show(amount, RollPotionDrop(node), RunState);
    }

    private PotionData RollPotionDrop(MapNode node)
    {
        if (node.type != RoomType.Start && node.type != RoomType.Enemy) return null;
        if (potionDrops == null || potionDrops.Length == 0) return null;

        var random = RunRandom.ForRoom(RunState.Seed, node.id, "potions");
        return random.Next(2) == 0 ? potionDrops[random.Next(potionDrops.Length)] : null;
    }

    private void ContinueFromReward()
    {
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward) OpenMap();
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
