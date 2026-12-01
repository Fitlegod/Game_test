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
        RunState = new MapRunState();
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
            encounterManager.StartEncounter(node.encounter);
        }
        else
        {
            OpenMap(); // небоевой узел: игрок просто переместился
        }
    }

    public void OnCombatEnded(bool victory)
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat) return;
        if (!victory)
        {
            OpenMap();
            return;
        }

        MapNode node = CurrentMap.Node(RunState.CurrentNodeId.Value);
        int amount = node.encounter.RollPurpurusReward();
        RunState.GrantPurpurus(amount);
        RunState.IsFinished = node.type == RoomType.Boss;
        ScreenManager.Instance.ShowScreen(ScreenManager.Reward);
        rewardScreen.Show(amount, RollPotionDrop(node.type), RunState);
    }

    private PotionData RollPotionDrop(RoomType room)
    {
        if (room != RoomType.Start && room != RoomType.Enemy) return null;
        if (potionDrops == null || potionDrops.Length == 0 || Random.Range(0, 2) != 0) return null;
        return potionDrops[Random.Range(0, potionDrops.Length)];
    }

    private void ContinueFromReward()
    {
        if (ScreenManager.Instance.CurrentScreenId == ScreenManager.Reward) OpenMap();
    }

    private void OpenMap()
    {
        selecting = !RunState.IsFinished;
        ScreenManager.Instance.ShowScreen(ScreenManager.Map);
        mapScreen.Show(CurrentMap, RunState, selecting ? MapScreenMode.Select : MapScreenMode.Finished);
    }

    public void ToggleMapView()
    {
        if (ScreenManager.Instance.IsOverlayOpen(mapOverlay.gameObject)) mapOverlay.Close();
        else OpenView();
    }

    private void OpenView()
    {
        if (ScreenManager.Instance.CurrentScreenId != ScreenManager.Combat) return;
        mapOverlay.Show(CurrentMap, RunState, MapScreenMode.View);
        ScreenManager.Instance.OpenOverlay(mapOverlay.gameObject);
    }
}
