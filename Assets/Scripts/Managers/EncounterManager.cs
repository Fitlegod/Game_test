using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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
    private IReadOnlyList<Enemy> enemyFormation = System.Array.Empty<Enemy>();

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
        enemyFormation = System.Array.Empty<Enemy>();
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
        var previousFormation = enemyFormation;
        int living = currentEnemies.FindAll(e => e.CurrentHP > 0).Count;
        int amount = Mathf.Clamp(count, 0, Mathf.Max(0, 5 - living));
        if (amount == 0) return 0;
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
        LayoutEnemies(currentEnemies.FindAll(e => e.CurrentHP > 0));
        combatManager.Record(owner, () =>
        {
            foreach (var child in added)
            {
                currentEnemies.Remove(child);
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            combatManager.RegisterEnemies(currentEnemies);
            LayoutEnemies(previousFormation);
        });
        return amount;
    }

    private void LayoutEnemies(IReadOnlyList<Enemy> enemies)
    {
        enemyFormation = enemies;
        if (enemies.Count == 0) return;
        float areaWidth = enemiesArea.rect.width;
        float spacing = areaWidth / (enemies.Count <= 3 ? enemies.Count + 1 : enemies.Count);
        float slotWidth = enemies.Count == 1 ? areaWidth : spacing;
        for (int i = 0; i < enemies.Count; i++)
        {
            var root = (RectTransform)enemies[i].transform;
            root.anchoredPosition = new Vector2((i - (enemies.Count - 1) * .5f) * spacing, 0f);
            var art = root.Find("Art")?.GetComponent<Image>();
            if (art == null || art.sprite == null) continue;

            var rect = art.rectTransform;
            Vector2 size = FittedSize(art);
            bool guardian = enemies[i].Guardian != null;
            // Keep the entire phase box available so the boss HUD stays still during transformations.
            if (guardian) size = rect.rect.size;
            float scale = Mathf.Min(guardian ? 1.08f : 1.30f, (slotWidth - 26f) / Mathf.Max(1f, size.x));
            scale = Mathf.Max(.1f, scale);
            rect.localScale = new Vector3(Mathf.Sign(rect.localScale.x) * scale, scale, 1f);
            float artBottom = rect.anchoredPosition.y - size.y * scale * rect.pivot.y;
            float artTop = artBottom + size.y * scale;

            if (root.Find("TargetHighlight") is RectTransform highlight)
            {
                highlight.anchorMin = highlight.anchorMax = new Vector2(.5f, .5f);
                highlight.anchoredPosition = new Vector2(rect.anchoredPosition.x, (artTop + artBottom) * .5f);
                highlight.sizeDelta = size * scale;
            }

            var status = root.GetComponentInChildren<CombatantStatusDisplay>(true);
            if (status == null || status.hpSlider == null) continue;
            var bar = (RectTransform)status.hpSlider.transform;
            float barY = artTop + 12f + bar.rect.height * bar.pivot.y;
            SetVerticalPosition(bar, barY);
            if (status.blockLabel != null && status.blockLabel.transform.parent is RectTransform badge)
            {
                float badgeX = bar.anchoredPosition.x + bar.rect.width * (1f - bar.pivot.x)
                    + badge.rect.width * badge.pivot.x + 7f;
                badge.anchoredPosition = new Vector2(badgeX, barY);
            }
            float textWidth = Mathf.Min(270f, slotWidth - 14f);
            if (status.telegraphLabel != null)
            {
                var telegraph = status.telegraphLabel.rectTransform;
                telegraph.pivot = new Vector2(.5f, 0f);
                telegraph.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, textWidth);
                SetVerticalPosition(telegraph, barY + bar.rect.height * (1f - bar.pivot.y) + 6f);
                status.telegraphLabel.alignment = TextAlignmentOptions.Bottom;
            }
            if (status.effectsLabel != null)
                status.effectsLabel.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, textWidth);
        }
    }

    private static Vector2 FittedSize(Image image)
    {
        Vector2 size = image.rectTransform.rect.size;
        if (!image.preserveAspect) return size;
        float aspect = image.sprite.rect.width / image.sprite.rect.height;
        return new Vector2(Mathf.Min(size.x, size.y * aspect), Mathf.Min(size.y, size.x / aspect));
    }

    private static void SetVerticalPosition(RectTransform rect, float y)
    {
        rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
    }

    private void SpawnEnemies(EncounterData encounter, EnemyRank defaultRank, System.Random healthRandom)
    {
        List<Enemy> spawned = new List<Enemy>();

        for (int i = 0; i < encounter.enemyPrefabs.Count; i++)
        {
            GameObject obj = Instantiate(encounter.enemyPrefabs[i], enemiesArea);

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

        LayoutEnemies(spawned);
        currentEnemies = spawned;
        combatManager.RegisterEnemies(spawned);
    }
}
