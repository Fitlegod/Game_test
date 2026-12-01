using TMPro;
using UnityEngine;

public class RunSidebar : MonoBehaviour
{
    [SerializeField] private TMP_Text healthLabel;
    [SerializeField] private TMP_Text purpurusLabel;
    [SerializeField] private RectTransform combatRoot;
    [SerializeField] private GameObject combatPiles;

    private MapManager mapManager;
    private RectTransform contentArea;
    private int startingMaxHP;
    private int shownHP = -1;
    private int shownMaxHP = -1;
    private long shownPurpurus = -1;
    private Vector2 fittedSize;

    public void Open(MapManager manager)
    {
        mapManager = manager;
        startingMaxHP = manager.encounterManager.playerPrefab.GetComponent<Player>().maxHP;
        contentArea = (RectTransform)combatRoot.parent;
        gameObject.SetActive(true);
        LateUpdate();
    }

    private void LateUpdate()
    {
        FitCombat();

        bool inCombat = ScreenManager.Instance.CurrentScreenId == ScreenManager.Combat;
        if (combatPiles.activeSelf != inCombat) combatPiles.SetActive(inCombat);

        Player player = inCombat ? mapManager.encounterManager.combatManager.player : null;
        int maxHP = player != null ? player.maxHP : startingMaxHP;
        int hp = player != null ? player.CurrentHP : PlayerRunState.PersistedHP ?? maxHP;
        if (hp != shownHP || maxHP != shownMaxHP)
        {
            shownHP = hp;
            shownMaxHP = maxHP;
            healthLabel.text = Loc.Format("ui.run.healthValue", hp, maxHP);
        }

        long purpurus = mapManager.RunState.Purpurus;
        if (purpurus != shownPurpurus)
        {
            shownPurpurus = purpurus;
            purpurusLabel.text = purpurus.ToString();
        }
    }

    private void FitCombat()
    {
        Vector2 size = contentArea.rect.size;
        if (size.x <= 0f || size.y <= 0f || size == fittedSize) return;
        fittedSize = size;

        // Единый масштаб сохраняет размеры семи слотов и свободное место для врагов.
        float scale = Mathf.Min(1f, Mathf.Min(size.x / 1760f, size.y / 1000f));
        combatRoot.localScale = new Vector3(scale, scale, 1f);
        combatRoot.sizeDelta = size / scale;
    }
}
