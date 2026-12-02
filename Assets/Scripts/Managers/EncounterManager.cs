using System.Collections.Generic;
using UnityEngine;

public class EncounterManager : MonoBehaviour
{
    public GameObject playerPrefab;
    public RectTransform playerSpawnPoint;
    public RectTransform enemiesArea;
    public CombatManager combatManager;
    public DeckManager deckManager;
    public HandManager handManager;
    public MapManager mapManager;
    [SerializeField] private CardData upgradedDagger;

    private Player currentPlayer;
    private List<Enemy> currentEnemies = new List<Enemy>();

    void Start()
    {
        combatManager.OnVictory += HandleVictory;
        combatManager.OnDefeat += HandleDefeat;
    }

    private void HandleVictory() => FinishEncounter(true);
    private void HandleDefeat() => FinishEncounter(false);

    private void FinishEncounter(bool victory)
    {
        int hp = currentPlayer.CurrentHP;
        int maxHP = currentPlayer.maxHP;
        CleanupCombatants();
        mapManager.OnCombatEnded(victory, hp, maxHP, combatManager.CurrentTime);
    }

    private void CleanupCombatants()
    {
        handManager.ClearHand(); // карты руки не должны жить до следующего боя
        TargetSelectionManager.Instance.CancelSelection(); // карта, ждавшая цель, не «висит»
        if (currentPlayer != null) Destroy(currentPlayer.gameObject);
        foreach (var e in currentEnemies)
            if (e != null) Destroy(e.gameObject);
        currentEnemies.Clear();
    }

    public void StartEncounter(EncounterData encounter, System.Random deckRandom, System.Random targetRandom, MapRunState run = null)
    {
        combatManager.ResetForNewCombat(targetRandom);

        SpawnPlayer(run);
        SpawnEnemies(encounter);

        handManager.BeginNewHand(deckRandom);
        if (currentPlayer.HasRelic(RelicId.PaddedGlove)) currentPlayer.AddEffectStacks(StatusEffectType.Strength, 1);
        if (currentPlayer.HasRelic(RelicId.PaddedBracers)) currentPlayer.AddEffectStacks(StatusEffectType.Toughness, 1);
        if (currentPlayer.HasRelic(RelicId.DaggerKit) && upgradedDagger != null)
            for (int i = 0; i < 3; i++) handManager.TryAddToHand(new CardInstance(upgradedDagger));
        combatManager.RaiseCombatStart();
    }

    private void SpawnPlayer(MapRunState run)
    {
        GameObject prefab = run?.PlayerPrefab ?? playerPrefab;
        GameObject obj = Instantiate(prefab, playerSpawnPoint);
        Player player = obj.GetComponent<Player>();
        player.combatManager = combatManager;
        player.Run = run;
        if (run != null) player.maxHP = run.MaxHP;
        player.Init();
        if (run != null) player.SetCurrentHP(run.CurrentHP);
        combatManager.SetPlayer(player);
        currentPlayer = player;
    }

    private void SpawnEnemies(EncounterData encounter)
    {
        List<Enemy> spawned = new List<Enemy>();
        float spacing = enemiesArea.rect.width / (encounter.enemyPrefabs.Count + 1);

        for (int i = 0; i < encounter.enemyPrefabs.Count; i++)
        {
            GameObject obj = Instantiate(encounter.enemyPrefabs[i], enemiesArea);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(-enemiesArea.rect.width / 2 + spacing * (i + 1), 0);

            Enemy enemy = obj.GetComponent<Enemy>();
            enemy.combatManager = combatManager;
            enemy.Init();
            enemy.player = currentPlayer;
            enemy.ScheduleFirstAction();
            combatManager.RegisterScheduledEvent(enemy);
            enemy.OnDeath += () => combatManager.UnregisterScheduledEvent(enemy);

            var statusDisplay = obj.GetComponentInChildren<CombatantStatusDisplay>();
            if (statusDisplay != null)
                statusDisplay.combatManager = combatManager;

            spawned.Add(enemy);
        }

        currentEnemies = spawned;
        combatManager.RegisterEnemies(spawned);
    }
}
