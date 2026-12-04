using TMPro;
using UnityEngine;

public sealed class CombatHud : MonoBehaviour
{
    public CombatManager combat;
    public TMP_Text timeLabel;
    public TMP_Text resultLabel;

    private CombatTimelineBar timeline;
    private bool? shownVictory;

    private void Awake() => resultLabel.text = "";

    private void LateUpdate()
    {
        bool showTimeline = timeLabel.gameObject.activeInHierarchy;
        if (showTimeline && timeline == null)
        {
            var root = new GameObject("Combat timeline", typeof(RectTransform), typeof(CombatTimelineBar));
            root.transform.SetParent(timeLabel.transform.parent.parent, false);
            timeline = root.GetComponent<CombatTimelineBar>();
            timeline.Initialize(combat, timeLabel.font);
            timeLabel.enabled = false;
        }
        if (timeline != null && timeline.gameObject.activeSelf != showTimeline)
            timeline.gameObject.SetActive(showTimeline);
        if (shownVictory != combat.Victory)
        {
            shownVictory = combat.Victory;
            resultLabel.text = shownVictory.HasValue ? Loc.Get(shownVictory.Value ? "combat.victory" : "combat.defeat") : "";
        }
    }
}
