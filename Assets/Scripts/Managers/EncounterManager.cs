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
    public event System.Action<bool, int, int, int> Finished;
    internal int BonusRewardRelics { get; private set; }
    [SerializeField] private CardData upgradedDagger;

    private Player currentPlayer;
    private List<Enemy> currentEnemies = new List<Enemy>();

    void Start()
    {
        combatManager.OnVictory += HandleVictory;
        combatManager.OnDefeat += HandleDefeat;
    }

    private void OnDestroy()
    {
        if (combatManager == null) return;
        combatManager.OnVictory -= HandleVictory;
        combatManager.OnDefeat -= HandleDefeat;
    }

    private void HandleVictory() => FinishEncounter(true);
    private void HandleDefeat() => FinishEncounter(false);

    private void FinishEncounter(bool victory)
    {
        int hp = currentPlayer.CurrentHP;
        int maxHP = currentPlayer.maxHP;
        int ordinary = 0, elite = 0;
        foreach (var enemy in currentEnemies)
        {
            if (enemy.CurrentHP > 0) continue;
            if (enemy.rank == EnemyRank.Ordinary) ordinary++;
            if (enemy.rank == EnemyRank.Elite) elite++;
        }
        currentPlayer.Run?.RecordCombatStats(combatManager.DamageToEnemies, ordinary, elite);
        BonusRewardRelics = victory ? currentPlayer.BonusRelicCount : 0;
        CleanupCombatants();
        Finished?.Invoke(victory, hp, maxHP, combatManager.CurrentTime);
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

    public void StartEncounter(EncounterData encounter, System.Random deckRandom, System.Random targetRandom,
        MapRunState run = null, EnemyRank defaultRank = EnemyRank.Ordinary)
    {
        int? room = run?.CurrentNodeId;
        var talentRandom = room.HasValue ? RunRandom.ForRoom(run.Seed, room.Value, "talents") : null;
        combatManager.ResetForNewCombat(targetRandom, talentRandom);
        BonusRewardRelics = 0;

        var healthRandom = room.HasValue ? RunRandom.ForRoom(run.Seed, room.Value, "enemy-health") : null;
        SpawnPlayer(run);
        SpawnEnemies(encounter, defaultRank, healthRandom);

        var timingRandom = room.HasValue ? RunRandom.ForRoom(run.Seed, room.Value, "card-timing") : null;
        handManager.BeginNewHand(deckRandom, timingRandom);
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

    internal int Summon(Enemy owner, GameObject prefab, int count)
    {
        if (owner.CurrentHP <= 0 || !currentEnemies.Contains(owner)) return 0;
        int living = currentEnemies.FindAll(e => e.CurrentHP > 0).Count;
        int amount = Mathf.Clamp(count, 0, Mathf.Max(0, 5 - living));
        if (amount == 0) return 0;
        var layout = new List<(RectTransform rect, Vector2 position, Vector3 scale)>();
        foreach (var unit in currentEnemies)
        {
            var rect = (RectTransform)unit.transform;
            layout.Add((rect, rect.anchoredPosition, rect.localScale));
        }
        var added = new List<Enemy>();
        for (int i = 0; i < amount; i++)
        {
            var child = Instantiate(prefab, enemiesArea).GetComponent<Enemy>();
            child.combatManager = combatManager;
            child.player = currentPlayer;
            child.rank = EnemyRank.Ordinary;
            child.InitForEncounter(null, 0);
            child.ScheduleFirstAction();
            child.OnDeath += () => combatManager.UnregisterScheduledEvent(child);
            var view = child.GetComponentInChildren<CombatantStatusDisplay>(true);
            if (view != null) view.combatManager = combatManager;
            added.Add(child);
            currentEnemies.Add(child);
            combatManager.RegisterScheduledEvent(child);
        }
        combatManager.RegisterEnemies(currentEnemies);
        ArrangeSummons();
        combatManager.Record(owner, () =>
        {
            foreach (var child in added)
            {
                currentEnemies.Remove(child);
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            combatManager.RegisterEnemies(currentEnemies);
            foreach (var item in layout)
            {
                item.rect.anchoredPosition = item.position;
                item.rect.localScale = item.scale;
            }
        });
        return amount;
    }

    private void ArrangeSummons()
    {
        var alive = currentEnemies.FindAll(e => e.CurrentHP > 0);
        float spacing = enemiesArea.rect.width / Mathf.Max(2, alive.Count);
        for (int i = 0; i < alive.Count; i++)
        {
            var rt = (RectTransform)alive[i].transform;
            rt.anchoredPosition = new Vector2((i - (alive.Count - 1) * .5f) * spacing, 0);
            rt.localScale = Vector3.one * Mathf.Min(1f, spacing / 228f);
        }
    }

    private void SpawnEnemies(EncounterData encounter, EnemyRank defaultRank, System.Random healthRandom)
    {
        List<Enemy> spawned = new List<Enemy>();
        float spacing = enemiesArea.rect.width / (encounter.enemyPrefabs.Count + 1);

        for (int i = 0; i < encounter.enemyPrefabs.Count; i++)
        {
            GameObject obj = Instantiate(encounter.enemyPrefabs[i], enemiesArea);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(-enemiesArea.rect.width / 2 + spacing * (i + 1), 0);

            Enemy enemy = obj.GetComponent<Enemy>();
            if (enemy.rank == EnemyRank.EncounterDefault) enemy.rank = defaultRank;
            enemy.combatManager = combatManager;
            enemy.InitForEncounter(healthRandom, encounter.GetStartingBlockOverride(i));
            enemy.player = currentPlayer;
            enemy.encounterOwner = this;
            int alliesBefore = 0;
            if (enemy.pattern != null && enemy.pattern.staggerStartingSteps)
                foreach (var ally in spawned)
                    if (ally.pattern == enemy.pattern) alliesBefore++;
            enemy.ScheduleFirstAction(alliesBefore);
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
