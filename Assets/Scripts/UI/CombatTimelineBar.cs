using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class CombatTimelineBar : MonoBehaviour, IScrollHandler
{
    private const int Past = 4;
    private const int Future = 10;
    private const int CellCount = Past + 1 + Future;
    private const float BarHeight = 142f;
    private const int StatusGlyphOffset = (int)TimelineKind.HealthCost + 1;
    private static readonly Color Ink = new Color(.93f, .88f, .97f);
    private static readonly Color Accent = new Color(.84f, .66f, .98f);
    private static readonly Color History = new Color(.17f, .135f, .22f);
    private static readonly Color Upcoming = new Color(.24f, .182f, .31f);
    private static readonly Color Current = new Color(.39f, .24f, .51f);

    private sealed class Cell
    {
        internal Image background;
        internal TMP_Text number;
        internal RectTransform icons;
        internal readonly List<Image> images = new List<Image>();
        internal readonly List<TimelineLine> lines = new List<TimelineLine>();
        internal int time;
    }

    private readonly Cell[] cells = new Cell[CellCount];
    private readonly List<TimelineLine> lines = new List<TimelineLine>();
    private readonly StringBuilder description = new StringBuilder();
    private CombatManager combat;
    private RectTransform root;
    private RectTransform popup;
    private RectTransform content;
    private ScrollRect scroll;
    private TMP_Text title;
    private TMP_Text block;
    private TMP_Text details;
    private bool insidePopup;
    private int hovered = -1;
    private int shownHover = -1;
    private int shownVersion = -1;
    private int futurePage;
    private float shownWidth = -1f;
    private Texture2D atlas;
    private Sprite[] glyphs;
    private TMP_FontAsset font;

    internal void Initialize(CombatManager manager, TMP_FontAsset typeface)
    {
        combat = manager;
        font = typeface;
        root = (RectTransform)transform;
        root.anchorMin = new Vector2(0, 1);
        root.anchorMax = Vector2.one;
        root.pivot = new Vector2(.5f, 1f);
        root.offsetMin = new Vector2(194f, -BarHeight - 14f);
        root.offsetMax = new Vector2(-14f, -14f);
        var backing = root.gameObject.AddComponent<Image>();
        backing.color = new Color(.095f, .075f, .13f, .97f);
        backing.raycastTarget = false;
        CreateGlyphs();

        for (int i = 0; i < CellCount; i++)
        {
            int index = i;
            var panel = ImageChild("Second " + i, root, true);
            var rect = panel.rectTransform;
            rect.anchorMin = new Vector2((float)i / CellCount, 0);
            rect.anchorMax = new Vector2((float)(i + 1) / CellCount, 1);
            rect.offsetMin = new Vector2(i == 0 ? 6 : 3, 6);
            rect.offsetMax = new Vector2(i == CellCount - 1 ? -6 : -3, -6);
            var number = Label("Time", rect, 31, TextAlignmentOptions.Center);
            number.extraPadding = true;
            number.fontStyle = FontStyles.Bold;
            Place(number.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(3, -40), new Vector2(-3, -2));
            var iconArea = Child("Effects", rect);
            Place(iconArea, Vector2.zero, Vector2.one, new Vector2(5, 5), new Vector2(-5, -42));
            cells[i] = new Cell { background = panel, number = number, icons = iconArea };
            var trigger = panel.gameObject.AddComponent<EventTrigger>();
            Listen(trigger, EventTriggerType.PointerEnter, () => hovered = index);
            Listen(trigger, EventTriggerType.PointerExit, () => { if (hovered == index) hovered = -1; });
        }

        BuildPopup();
    }

    private void OnDisable()
    {
        hovered = shownHover = -1;
        insidePopup = false;
        if (popup != null) popup.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (glyphs != null)
            foreach (var sprite in glyphs) Destroy(sprite);
        if (atlas != null) Destroy(atlas);
    }

    private void LateUpdate()
    {
        if (combat == null) return;
        float width = root.rect.width;
        bool changed = combat.StateVersion != shownVersion || !Mathf.Approximately(width, shownWidth);
        if (changed)
        {
            shownVersion = combat.StateVersion;
            shownWidth = width;
            RefreshCells();
        }

        if (ScreenManager.Instance?.HasOverlay == true)
        {
            hovered = -1;
            insidePopup = false;
        }
        int index = hovered >= 0 ? hovered : insidePopup ? shownHover : -1;
        if (index < 0 || cells[index].time < 0)
        {
            if (popup.gameObject.activeSelf) popup.gameObject.SetActive(false);
            shownHover = -1;
            return;
        }

        if (changed || index != shownHover)
        {
            shownHover = index;
            RefreshPopup(cells[index]);
        }
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (combat == null || ScreenManager.Instance?.HasOverlay == true) return;
        int beyond = CombatTimeline.KnowledgeHorizon(combat) - combat.CurrentTime - Future;
        int maxPage = Mathf.Max(0, Mathf.CeilToInt(beyond / (float)Future));
        int next = Mathf.Clamp(futurePage + (eventData.scrollDelta.y < 0 ? 1 : -1), 0, maxPage);
        if (next == futurePage) return;
        futurePage = next;
        shownVersion = -1;
        eventData.Use();
    }

    private void RefreshCells()
    {
        int now = combat.CurrentTime;
        if (futurePage > 0)
        {
            int beyond = CombatTimeline.KnowledgeHorizon(combat) - now - Future;
            futurePage = Mathf.Min(futurePage, Mathf.Max(0, Mathf.CeilToInt(beyond / (float)Future)));
        }
        int first = now - Past + futurePage * Future;
        CombatTimeline.Read(combat, first, first + CellCount - 1, lines);
        for (int i = 0; i < CellCount; i++)
        {
            Cell cell = cells[i];
            cell.time = first + i;
            cell.lines.Clear();
            cell.number.text = cell.time < 0 ? Loc.Get("combat.timeline.dash") : Loc.Format("combat.timeline.second", cell.time);
            cell.number.color = cell.time == now ? Accent : cell.time < now ? new Color(.72f, .66f, .78f) : Ink;
            cell.background.color = cell.time < 0 ? new Color(.115f, .09f, .15f) : cell.time == now ? Current : cell.time < now ? History : Upcoming;
        }
        foreach (var line in lines)
            cells[line.Time - first].lines.Add(line);
        foreach (var cell in cells) ArrangeIcons(cell);
    }

    private void ArrangeIcons(Cell cell)
    {
        int count = cell.lines.Count;
        int columns = 1;
        float size = 0;
        Rect bounds = cell.icons.rect;
        for (int candidate = 1; candidate <= count; candidate++)
        {
            int rows = (count + candidate - 1) / candidate;
            float test = Mathf.Min(32f, bounds.width / candidate, bounds.height / rows);
            if (test > size) { columns = candidate; size = test; }
        }
        for (int i = 0; i < count; i++)
        {
            if (i == cell.images.Count) cell.images.Add(ImageChild("Action icon", cell.icons, false));
            var image = cell.images[i];
            TimelineLine entry = cell.lines[i];
            image.sprite = Glyph(entry);
            image.color = Tint(entry);
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.sizeDelta = Vector2.one * Mathf.Max(0, size - 2f);
            rect.anchoredPosition = new Vector2((i % columns + .5f) * size, -(i / columns + .5f) * size);
            rect.localScale = entry.PlayerSide && (entry.Kind is TimelineKind.Damage or TimelineKind.Block)
                ? new Vector3(-1, 1, 1) : Vector3.one;
            image.gameObject.SetActive(true);
        }
        for (int i = count; i < cell.images.Count; i++) cell.images[i].gameObject.SetActive(false);
    }

    private void BuildPopup()
    {
        var frame = ImageChild("Second details", root, true);
        popup = frame.rectTransform;
        popup.anchorMin = popup.anchorMax = new Vector2(.5f, 0);
        popup.pivot = new Vector2(.5f, 1);
        frame.color = new Color(.104f, .077f, .15f, .99f);
        var trigger = popup.gameObject.AddComponent<EventTrigger>();
        Listen(trigger, EventTriggerType.PointerEnter, () => insidePopup = true);
        Listen(trigger, EventTriggerType.PointerExit, () => insidePopup = false);

        var header = ImageChild("Header", popup, false);
        header.color = new Color(.23f, .15f, .32f);
        Place(header.rectTransform, new Vector2(0, 1), Vector2.one, new Vector2(0, -44), Vector2.zero);
        title = Label("Selected second", header.transform, 25, TextAlignmentOptions.MidlineLeft);
        Place(title.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 0), new Vector2(-124, 0));
        block = Label("Remaining block", header.transform, 25, TextAlignmentOptions.MidlineRight);
        Place(block.rectTransform, Vector2.right, Vector2.one, new Vector2(-87, 0), new Vector2(-16, 0));
        var blockIcon = ImageChild("Shield", header.transform, false);
        blockIcon.sprite = glyphs[(int)TimelineKind.Block];
        blockIcon.color = new Color(.65f, .84f, 1f);
        Place(blockIcon.rectTransform, Vector2.right, Vector2.one, new Vector2(-119, 8), new Vector2(-91, -8));

        var viewport = Child("Viewport", popup);
        Place(viewport, Vector2.zero, Vector2.one, new Vector2(12, 9), new Vector2(-12, -48));
        viewport.gameObject.AddComponent<RectMask2D>();
        content = Child("Lines", viewport);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        details = Label("Effects", content, 21, TextAlignmentOptions.TopLeft);
        details.textWrappingMode = TextWrappingModes.Normal;
        Place(details.rectTransform, Vector2.zero, Vector2.one, new Vector2(2, 0), new Vector2(-2, 0));
        scroll = popup.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 28;
        popup.gameObject.SetActive(false);
    }

    private void RefreshPopup(Cell cell)
    {
        TimelineBlock estimate = TimelineForecast.At(combat, cell.time);
        title.text = Loc.Format("combat.timeline.heading", cell.time);
        block.text = estimate.Exact ? estimate.Remaining.ToString() : Loc.Get("combat.timeline.dash");
        description.Clear();
        foreach (var line in cell.lines) description.AppendLine(line.Text);
        if (cell.lines.Count == 0) description.AppendLine(Loc.Get("combat.timeline.empty"));
        description.AppendLine();
        description.Append(estimate.Exact
            ? Loc.Format("combat.timeline.playerDecay", estimate.Lost)
            : Loc.Get("combat.timeline.playerDecayUnknown"));
        if (!estimate.Exact && cell.time > combat.CurrentTime) description.AppendLine().Append(Loc.Get("combat.timeline.unknownBlock"));
        details.text = description.ToString();

        var area = (RectTransform)root.parent;
        float width = Mathf.Min(590f, Mathf.Max(180f, area.rect.width - 30f));
        float bodyHeight = details.GetPreferredValues(details.text, width - 28, 0f).y + 6f;
        float height = Mathf.Min(Mathf.Max(80f, area.rect.height - BarHeight - 32f), Mathf.Min(440f, bodyHeight + 57f));
        float x = area.InverseTransformPoint(cell.background.rectTransform.TransformPoint(cell.background.rectTransform.rect.center)).x;
        x = Mathf.Clamp(x, area.rect.xMin + width / 2 + 8, area.rect.xMax - width / 2 - 8);
        Vector3 bottom = area.InverseTransformPoint(root.TransformPoint(new Vector3(root.rect.center.x, root.rect.yMin)));
        popup.sizeDelta = new Vector2(width, height);
        popup.anchoredPosition = new Vector2(x - bottom.x, 0);
        content.sizeDelta = new Vector2(0, bodyHeight);
        popup.gameObject.SetActive(true);
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 1f;
    }

    private static void Listen(EventTrigger trigger, EventTriggerType id, System.Action action)
    {
        var entry = new EventTrigger.Entry { eventID = id };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    private TMP_Text Label(string name, Transform parent, int size, TextAlignmentOptions align)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        label.transform.SetParent(parent, false);
        if (font != null) label.font = font;
        label.fontSize = size;
        label.alignment = align;
        label.color = Ink;
        label.raycastTarget = false;
        label.richText = false;
        return label;
    }

    private static Image ImageChild(string name, Transform parent, bool raycast)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.raycastTarget = raycast;
        return image;
    }

    private static RectTransform Child(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Place(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    private Sprite Glyph(TimelineLine line) => glyphs[line.Status.HasValue && line.Kind != TimelineKind.Decay
        ? StatusGlyphOffset + (int)line.Status.Value : (int)line.Kind];

    private static Color Tint(TimelineLine line)
    {
        if (line.Status.HasValue)
        {
            if (line.Kind == TimelineKind.RemoveStatus) return new Color(.67f, .59f, .76f);
            return line.Status.Value switch
            {
                StatusEffectType.Weak or StatusEffectType.Frailty => new Color(.96f, .74f, .46f),
                StatusEffectType.Poison or StatusEffectType.Regen => new Color(.60f, .88f, .55f),
                StatusEffectType.Bleeding => new Color(1f, .53f, .57f),
                StatusEffectType.Fire => new Color(1f, .60f, .35f),
                StatusEffectType.Earth => new Color(.82f, .65f, .40f),
                StatusEffectType.Water => new Color(.46f, .83f, 1f),
                StatusEffectType.Air => new Color(.84f, .84f, 1f),
                StatusEffectType.Untouchable => new Color(.96f, .66f, 1f),
                StatusEffectType.Slow => new Color(.66f, .76f, 1f),
                _ => new Color(.86f, .70f, 1f)
            };
        }
        return line.Kind switch
        {
            TimelineKind.Damage => line.PlayerSide ? new Color(1f, .51f, .59f) : new Color(1f, .77f, .5f),
            TimelineKind.Block or TimelineKind.Decay => new Color(.63f, .83f, .99f),
            TimelineKind.Heal or TimelineKind.MaxHealth => new Color(.64f, .92f, .69f),
            TimelineKind.Hidden or TimelineKind.NoEffect => new Color(.68f, .60f, .76f),
            _ => Ink
        };
    }

    private void CreateGlyphs()
    {
        // Monochrome nine-pixel symbols. The same artwork is mirrored for the two combat sides.
        string[] patterns =
        {
            "........./...###.../..#####../.#######./.#######./.#######./..#####../...###.../.........",
            "..#....../..#....../..#...#../..######./#######.#/..######./..#...#../..#....../..#......",
            ".#####.../.#...#.../.#...#.#./.#...#.##/.#...####/..#.#..##/...#...#./........./.........",
            "........./...###.../...###.../.#######./.#######./.#######./...###.../...###.../.........",
            "........./....#..../...###.../..#####../.#######./...###.../...###.../...###.../.........",
            "........./...###.../...###.../...###.../.#######./..#####../...###.../....#..../.........",
            "..#####../..#...##./..#.#.##./..###.##./..#...##./..######./...#####./........./.........",
            ".#######./.#.....#./.#.....#./..#####../...###.../...###.../..#####../.#######./.........",
            "........./...####../..#....#./.#....#../##...#.../###...#../.##....#./...####../.........",
            "....#..../...###.../..#.#.#../.#.....#./#.#.#.#.#/.#.....#./..#.#.#../...###.../....#....",
            "........./.##...##./####.####/#########/#########/..#####../...###.../....#..../.........",
            "....#..../...###.../..#####../.#######./#########/.#######./..#####../...###.../....#....",
            ".##....../###.###../.##.###../....###../......##./.....###./......##./........./.........",
            "........./...###.../..#...#./.....#.../....#..../....#..../........./....#..../.........",
            "........./........./........./........./..#####../........./........./........./.........",
            "........./........./.....#.../....#..../.#####.../....#..../.....#.../........./.........",
            "........./.#.....#./..#...#../...#.#.../....#..../...#.#.../..#...#../.#.....#./.........",
            "........./.##...##./####.####/#########/#########/..#####../...###.../....#..../.........",
            // StatusEffectType, в порядке значений enum.
            "........./...#.#.../..#####../.#######./.#######./..##.##../..#####../...###.../.........",
            "........./.......#./..#...#../...#.#.../....#..../...#.#.../..#...#../.#.....#./.........",
            "....#..../....#..../...###.../####.####/##.....##/.###.###./...###.../....#..../.........",
            "#########/#.#.#.#.#/.######../..####.../..####.../...##..../...##..../........./.........",
            "........./.#######./.#..#..#./.#..##.#./..##.##../..###.#../...###.../....#..../.........",
            "....#..../...#.#.../..#...#../.#.###.#./##.#.#.##/.#.###.#./..#...#../...#.#.../....#....",
            "....#..../#...#...#/..#.#.#../...###.../####.####/...###.../..#.#.#../#...#...#/....#....",
            "........./...###.../..#...#../..#.#.#../...###.../...###.../..#####../.#######./.........",
            "....#..../...###.../...###.../..#####../..#####../.#######./.#######./..#####../...###...",
            "....#..../...###.../..#####../.##...##./###.#.###/.##...##./..#####../...###.../....#....",
            "....#..../....##.../..#.###../..#####../.######../.###.###./.###.###./..#####../...###...",
            "........./...###.../..#####../.###.###./.##.####./.#######./..#####../...###.../.........",
            "....#..../...###.../...###.../..#####../..#####../.###.###./.#..####./..#####../...###...",
            "........./...####../..#....#./######.#./......#../.######../.......#./..#####../.........",
            "...###.../..#...#../.#.###.#./.#.#.#.#./.#.#.#.#./.#.###.#./..#...#../...###.../.........",
            "........./.#######./..#...#../...#.#.../....#..../...#.#.../..#...#../.#######./.........",
            "........./.###.###./.#.###.#./.#..#..#./.#..#..#./.#..#..#./.#######./....#..../.........",
            "....#..../....#..../.#..#..#./..#####../#########/..#####../.#..#..#./....#..../....#...."
        };
        const int pitch = 11;
        atlas = new Texture2D(pitch * patterns.Length, pitch, TextureFormat.RGBA32, false)
        { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Combat timeline glyphs" };
        atlas.SetPixels32(new Color32[atlas.width * atlas.height]);
        glyphs = new Sprite[patterns.Length];
        for (int cell = 0; cell < patterns.Length; cell++)
        {
            string[] rows = patterns[cell].Split('/');
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == '#') atlas.SetPixel(cell * pitch + x + 1, pitch - 2 - y, Color.white);
            glyphs[cell] = Sprite.Create(atlas, new Rect(cell * pitch, 0, pitch, pitch), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        }
        atlas.Apply(false, true);
    }
}
