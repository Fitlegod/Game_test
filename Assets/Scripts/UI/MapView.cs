using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public enum MapScreenMode { Select, View, Finished, Defeated }

// Общая отрисовка карты забега. Два экземпляра в сцене:
// MapScreen (ScreenRoot, режимы Select/Finished, без кнопки «Закрыть») и MapOverlay (OverlayRoot, режим View, только чтение, с кнопкой «Закрыть»).
public class MapView : MonoBehaviour, IScrollHandler
{
    const float ColSpacing = 130f, RowSpacing = 100f, Pad = 80f, ContentHeight = Pad * 2 + RowSpacing * 19;

    public GameObject panelRoot;
    public ScrollRect scrollRect;
    public RectTransform content;
    public GameObject nodePrefab; // корень: Image + Button + Outline; дети: Icon (Image), Label (TMP_Text)
    public TMP_Text seedText;
    public TMP_Text statusText;
    public Button closeButton; // только у оверлея; у экрана MapScreen пусто
    public Sprite skullSprite;

    public Action<int> onNodeClicked;

    private MapData drawnMap;
    private NodeView[] nodeViews;

    private struct NodeView
    {
        public RectTransform rect;
        public Vector3 normalScale;
        public Image background;
        public Image icon;
        public TMP_Text label;
        public Outline outline;
        public Button button;
    }

    static readonly Color EnemyColor = new Color(0.75f, 0.3f, 0.3f);
    static readonly Color EliteColor = new Color(0.95f, 0.6f, 0.1f);
    static readonly Color BossColor = new Color(0.6f, 0.2f, 0.85f);
    static readonly Color NonCombatColor = new Color(0.5f, 0.5f, 0.5f);
    static readonly Color UnknownColor = new Color(0.25f, 0.26f, 0.30f);
    static readonly Color EdgeColor = new Color(0.8f, 0.8f, 0.8f, 0.5f);

    void Awake()
    {
        if (closeButton != null) closeButton.onClick.AddListener(Close);
    }

    public void Close() => ScreenManager.Instance.CloseOverlay(gameObject);

    // Фон и шапка карты находятся вне ScrollRect.
    void IScrollHandler.OnScroll(PointerEventData eventData) => scrollRect.OnScroll(eventData);

    public void Show(MapData map, MapRunState run, MapScreenMode mode)
    {
        panelRoot.SetActive(true);
        if (closeButton != null) closeButton.gameObject.SetActive(mode == MapScreenMode.View);
        seedText.text = Loc.Format("map.seed", map.seed);
        statusText.text = mode switch
        {
            MapScreenMode.Select => Loc.Get("map.status.select"),
            MapScreenMode.View => Loc.Get("map.status.view"),
            MapScreenMode.Defeated => Loc.Get("map.status.defeated"),
            _ => Loc.Get("map.status.finished")
        };

        if (!ReferenceEquals(drawnMap, map)) BuildMap(map);

        var selectable = mode == MapScreenMode.Select ? run.GetSelectableNodes(map) : null;
        var revealed = run.GetRevealedNodeIds(map);
        foreach (var node in map.nodes)
            UpdateNode(nodeViews[node.id], node, run, revealed.Contains(node.id), selectable?.Contains(node) == true);

        FocusOnCurrent(map, run, ContentHeight);
    }

    private void BuildMap(MapData map)
    {
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            Transform child = content.GetChild(i);
            child.gameObject.SetActive(false);
            child.SetParent(null);
            Destroy(child.gameObject);
        }

        content.sizeDelta = new Vector2(0, ContentHeight);

        // Рёбра первыми — значит, рисуются под узлами.
        foreach (var e in map.edges) DrawEdge(map.Node(e.fromId), map.Node(e.toId));

        nodeViews = new NodeView[map.nodes.Count];
        foreach (var node in map.nodes)
            nodeViews[node.id] = CreateNode(node);
        drawnMap = map;
    }

    static Vector2 NodePosition(MapNode n) => new Vector2((n.col - 4) * ColSpacing, Pad + (n.row - 1) * RowSpacing);

    void DrawEdge(MapNode from, MapNode to)
    {
        Vector2 a = NodePosition(from), b = NodePosition(to);
        var go = new GameObject("Edge", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(content, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0);
        rt.sizeDelta = new Vector2((b - a).magnitude, 3f);
        rt.anchoredPosition = (a + b) / 2;
        rt.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
        var img = go.GetComponent<Image>();
        img.color = EdgeColor;
        img.raycastTarget = false;
    }

    private NodeView CreateNode(MapNode node)
    {
        var go = Instantiate(nodePrefab, content);
        go.name = "Node_" + node.id;
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0);
        rt.anchoredPosition = NodePosition(node);

        var view = new NodeView
        {
            rect = rt,
            normalScale = rt.localScale,
            background = go.GetComponent<Image>(),
            icon = go.transform.Find("Icon").GetComponent<Image>(),
            label = go.transform.Find("Label").GetComponent<TMP_Text>(),
            outline = go.GetComponent<Outline>(),
            button = go.GetComponent<Button>()
        };
        view.icon.sprite = skullSprite;
        var button = view.button;
        button.onClick.AddListener(() => { if (button.interactable) onNodeClicked?.Invoke(node.id); });
        return view;
    }

    private static void UpdateNode(NodeView view, MapNode node, MapRunState run, bool revealed, bool clickable)
    {
        var color = revealed ? node.type switch
        {
            RoomType.Boss => BossColor,
            RoomType.Elite => EliteColor,
            RoomType.Start or RoomType.Enemy => EnemyColor,
            _ => NonCombatColor
        } : UnknownColor;
        bool showIcon = revealed && node.IsCombat;
        view.icon.gameObject.SetActive(showIcon);
        view.label.gameObject.SetActive(!showIcon);
        view.label.text = !revealed ? Loc.Get("map.room.unknown") : showIcon ? "" : Loc.Get("map.room." + node.type);

        bool current = run.CurrentNodeId == node.id;
        bool visited = run.HasVisited(node.id);
        var outline = view.outline;
        outline.enabled = current || visited || clickable;
        if (current) { outline.effectColor = Color.yellow; outline.effectDistance = new Vector2(6, 6); }
        else if (visited) { outline.effectColor = Color.green; outline.effectDistance = new Vector2(3, 3); }
        else if (clickable) { outline.effectColor = Color.white; outline.effectDistance = new Vector2(4, 4); }

        view.rect.localScale = clickable ? Vector3.one * 1.15f : view.normalScale;
        view.background.color = !clickable && revealed && !current && !visited
            ? color * new Color(0.6f, 0.6f, 0.6f, 1f) : color;
        view.button.interactable = clickable;
    }

    void FocusOnCurrent(MapData map, MapRunState run, float contentHeight)
    {
        Canvas.ForceUpdateCanvases();
        float view = scrollRect.viewport != null ? scrollRect.viewport.rect.height : ((RectTransform)scrollRect.transform).rect.height;
        float y = run.CurrentNodeId == null ? 0 : NodePosition(map.Node(run.CurrentNodeId.Value)).y + RowSpacing;
        float range = contentHeight - view;
        scrollRect.verticalNormalizedPosition = range <= 0 ? 0 : Mathf.Clamp01((y - view / 2) / range);
    }
}
