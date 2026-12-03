using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class RunRoomScreen : MonoBehaviour
{
    internal readonly struct Choice
    {
        internal readonly string Text;
        internal readonly Action Apply;

        internal Choice(string text, Action apply)
        {
            Text = text;
            Apply = apply;
        }
    }

    private RectTransform panel;
    private TMP_Text title;
    private TMP_Text body;
    private bool eventLayout;
    private readonly List<Button> buttons = new List<Button>();

    internal void UseEventLayout()
    {
        eventLayout = true;
        var backdrop = gameObject.AddComponent<Image>();
        backdrop.color = new Color(.055f, .048f, .075f);
    }

    internal void Present(string heading, string description, params Choice[] choices)
    {
        if (panel == null) Build();
        title.text = heading;
        body.text = description;
        Button first = null;
        for (int i = 0; i < choices.Length; i++)
        {
            if (i == buttons.Count) buttons.Add(MakeButton());
            Button button = buttons[i];
            Choice choice = choices[i];
            button.gameObject.SetActive(true);
            button.GetComponentInChildren<TMP_Text>().text = choice.Text;
            button.interactable = choice.Apply != null;
            button.onClick.RemoveAllListeners();
            if (choice.Apply == null) continue;
            button.onClick.AddListener(() =>
            {
                if (!ScreenManager.Instance.HasOverlay) choice.Apply();
            });
            if (first == null) first = button;
        }
        for (int i = choices.Length; i < buttons.Count; i++)
        {
            buttons[i].onClick.RemoveAllListeners();
            buttons[i].gameObject.SetActive(false);
        }
        first?.Select();
    }

    private void Build()
    {
        panel = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter)).GetComponent<RectTransform>();
        panel.SetParent(transform, false);
        panel.anchorMin = eventLayout ? new Vector2(.10f, .08f) : new Vector2(.23f, .5f);
        panel.anchorMax = eventLayout ? new Vector2(.84f, .92f) : new Vector2(.83f, .5f);
        panel.offsetMin = Vector2.zero;
        panel.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = eventLayout ? Color.clear : new Color(.105f, .085f, .14f, .98f);
        var layout = panel.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(34, 34, 28, 28);
        layout.spacing = eventLayout ? 22 : 12;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        if (!eventLayout) panel.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        title = Label("Title", panel, eventLayout ? 56 : 38, TextAlignmentOptions.Left);
        body = Label("Body", panel, eventLayout ? 32 : 25, TextAlignmentOptions.TopLeft);
    }

    private Button MakeButton()
    {
        var button = new GameObject("Choice", typeof(RectTransform), typeof(Image), typeof(Button),
            typeof(LayoutElement)).GetComponent<Button>();
        button.transform.SetParent(panel, false);
        var image = button.GetComponent<Image>();
        image.color = new Color(.36f, .21f, .50f);
        button.targetGraphic = image;
        button.GetComponent<LayoutElement>().minHeight = eventLayout ? 76 : 58;
        var rect = Label("Label", button.transform, 23,
            eventLayout ? TextAlignmentOptions.Left : TextAlignmentOptions.Center).rectTransform;
        rect.anchorMax = Vector2.one;
        rect.anchorMin = Vector2.zero;
        rect.offsetMin = new Vector2(eventLayout ? 24 : 12, 4);
        rect.offsetMax = new Vector2(-12, -4);
        return button;
    }

    private static TMP_Text Label(string name, Transform parent, int size, TextAlignmentOptions alignment)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        label.transform.SetParent(parent, false);
        label.fontSize = size;
        label.alignment = alignment;
        label.color = new Color(.95f, .92f, .98f);
        label.raycastTarget = false;
        return label;
    }
}
