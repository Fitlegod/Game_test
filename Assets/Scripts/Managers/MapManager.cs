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

    void Start()
    {
        if (string.IsNullOrEmpty(seed))
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
            var rng = new System.Random();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 8; i++) sb.Append(chars[rng.Next(chars.Length)]);
            seed = sb.ToString();
            Debug.Log("MapManager: случайный сид " + seed);
        }

        PlayerRunState.PersistedHP = null; // новый забег
        PlayerRunState.PersistedMaxHP = encounterManager.playerPrefab.GetComponent<Player>().maxHP;
        CurrentMap = MapGenerator.Generate(seed, config);
        RunState = new MapRunState(seed);
        mapScreen.onNodeClicked = OnNodeClicked;
        viewMapButton.onClick.AddListener(OpenView);
        rewardScreen.continueButton.onClick.AddListener(ContinueFromReward);
        sidebar.Open(this);
        OpenMap();
    }

    public void OnNodeClicked(int nodeId)
    {
        if (!selecting) return;
        if (!RunState.TrySelect(CurrentMap, nodeId)) return;

        MapNode node = CurrentMap.Node(nodeId);
        if (node.IsCombat)
        {
            selecting = false;
            ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
            encounterManager.StartEncounter(node.encounter,
                RunRandom.ForRoom(RunState.Seed, node.id, "deck"),
                RunRandom.ForRoom(RunState.Seed, node.id, "targets"));
        }
        else
        {
            OpenMap(); // небоевой узел: игрок просто переместился
        }
    }

    public void OnCombatEnded(bool victory)
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat || RunState == null) return;
        if (!RunState.CurrentNodeId.HasValue)
        {
            // Отладочный энкаунтер не принадлежит ни одной комнате забега.
            PlayerRunState.PersistedHP = null;
            OpenMap();
            return;
        }
        if (!victory)
        {
            RunState.MarkDefeated();
            OpenMap();
            return;
        }

        MapNode node = CurrentMap.Node(RunState.CurrentNodeId.Value);
        int amount = node.encounter.RollPurpurusReward(RunRandom.ForRoom(RunState.Seed, node.id, "purpurus"));
        RunState.GrantPurpurus(amount);
        RunState.IsFinished = node.type == RoomType.Boss;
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
