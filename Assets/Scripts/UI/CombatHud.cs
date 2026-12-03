using TMPro;
using UnityEngine;

public sealed class CombatHud : MonoBehaviour
{
    public CombatManager combat;
    public TMP_Text timeLabel;
    public TMP_Text resultLabel;

    private int shownTime = -1;
    private bool? shownVictory;

    private void Awake() => resultLabel.text = "";

    private void LateUpdate()
    {
        if (shownTime != combat.CurrentTime)
        {
            shownTime = combat.CurrentTime;
            timeLabel.text = Loc.Format("ui.combat.time", shownTime);
        }
        if (shownVictory != combat.Victory)
        {
            shownVictory = combat.Victory;
            resultLabel.text = shownVictory.HasValue ? Loc.Get(shownVictory.Value ? "combat.victory" : "combat.defeat") : "";
        }
    }
}
