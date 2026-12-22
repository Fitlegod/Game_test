using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CombatantStatusDisplay : MonoBehaviour
{
    public Combatant target;
    public Slider hpSlider;
    public TMP_Text blockLabel;
    public TMP_Text effectsLabel;
    public Enemy enemyForTelegraph; // заполняется только у EnemyPrefab, пусто у игрока
    public TMP_Text telegraphLabel;
    public CombatManager combatManager; // нужен только для телеграфа (CurrentTime)

    void Start()
    {
        if (hpSlider != null) hpSlider.maxValue = target.maxHP;
        if (effectsLabel != null && effectsLabel.GetComponent<EffectLabelHover>() == null)
            effectsLabel.gameObject.AddComponent<EffectLabelHover>(); // подсказка при наведении; Raycast Target включается там же
        if (effectsLabel != null) effectsLabel.raycastTarget = true;
    }

    private int shownVersion = -1; // StateVersion, для которого собраны тексты
    private CanvasGroup enemyGroup; // только у врага: корень скрывается при смерти, но остаётся активным (Update должен работать — после отката враг снова виден)

    void Update()
    {
        if (enemyForTelegraph != null) UpdateEnemyVisibility();
        if (hpSlider != null)
        {
            if (hpSlider.maxValue != target.maxHP) hpSlider.maxValue = target.maxHP;
            hpSlider.value = target.CurrentHP;
        }
        if (target.combatManager != null)
        {
            int version = target.combatManager.StateVersion;
            if (version == shownVersion) return; // состояние боя не менялось: тексты прежние
            shownVersion = version;
        }
        if (blockLabel != null) blockLabel.text = target.CurrentBlock.ToString();
        if (effectsLabel != null) effectsLabel.text = BuildEffectsText();
        if (enemyForTelegraph != null && telegraphLabel != null)
        {
            bool blind = CombatTimeline.IsBlind(combatManager) || combatManager?.player?.Knowledge < 0;
            string intent = blind ? Loc.Get("combat.telegraph.blind") : BuildTelegraphText();
            string enemyName = enemyForTelegraph.DisplayName;
            telegraphLabel.text = enemyName == null ? intent : enemyName + "\n" + intent;
        }
    }

    private void UpdateEnemyVisibility()
    {
        if (enemyGroup == null)
        {
            var root = enemyForTelegraph.gameObject;
            if (!root.TryGetComponent(out enemyGroup)) enemyGroup = root.AddComponent<CanvasGroup>();
        }
        bool alive = enemyForTelegraph.CurrentHP > 0;
        enemyGroup.alpha = alive ? 1 : 0;
        enemyGroup.blocksRaycasts = alive;
        enemyGroup.interactable = alive;
    }

    private string BuildEffectsText()
    {
        string text = "";
        AppendIfPresent(ref text, StatusEffectType.Strength);
        AppendIfPresent(ref text, StatusEffectType.Weak);
        AppendIfPresent(ref text, StatusEffectType.Regen);
        AppendIfPresent(ref text, StatusEffectType.Toughness);
        AppendIfPresent(ref text, StatusEffectType.Frailty);
        AppendIfPresent(ref text, StatusEffectType.Vulnerable);
        AppendIfPresent(ref text, StatusEffectType.Poison);
        AppendIfPresent(ref text, StatusEffectType.Bleeding);
        AppendIfPresent(ref text, StatusEffectType.Invulnerable);
        AppendIfPresent(ref text, StatusEffectType.Untouchable);
        AppendIfPresent(ref text, StatusEffectType.Slow);
        AppendIfPresent(ref text, StatusEffectType.Knowledge);
        AppendIfPresent(ref text, StatusEffectType.Glow);
        AppendIfPresent(ref text, StatusEffectType.Fire);
        AppendIfPresent(ref text, StatusEffectType.Earth);
        AppendIfPresent(ref text, StatusEffectType.Water);
        AppendIfPresent(ref text, StatusEffectType.Air);

        if (target is Enemy enemy && enemy.StunDisplay > 0)
            Join(ref text, StatusEffectType.Stun, enemy.StunDisplay);

        return text;
    }

    private void AppendIfPresent(ref string text, StatusEffectType type)
    {
        float stacks = target.GetStacks(type);
        if (stacks == 0 || (stacks < 0 && type != StatusEffectType.Strength && type != StatusEffectType.Toughness && type != StatusEffectType.Knowledge)) return;
        Join(ref text, type, stacks);
    }

    private static void Join(ref string text, StatusEffectType type, float stacks)
    {
        string entry = "<link=\"" + type + "\">" + Loc.Format("effect.stacks", Loc.Get("effect.name." + type), stacks.ToString("0.##")) + "</link>";
        text = text.Length > 0 ? Loc.Format("effect.join", text, entry) : entry;
    }

    private string BuildTelegraphText()
    {
        int remaining = enemyForTelegraph.NextTime - combatManager.CurrentTime;
        string text = Loc.Format("combat.telegraph.time", Mathf.Max(0, remaining).ToString());

        if (enemyForTelegraph.pattern != null && enemyForTelegraph.pattern.steps.Count > 0)
        {
            PlannedStep step = enemyForTelegraph.GetPlannedStep();

            if (enemyForTelegraph.Guardian != null)
                text += "\n" + Loc.Get(enemyForTelegraph.Guardian.FormNameKey);
            text += "\n" + Loc.Get(step.stepNameKey);
            Combatant recipient = step.targets.Count == 1 ? step.targets[0] : null;
            string noTarget = step.targets.Count == 0 ? Loc.Get("combat.telegraph.notarget") : null;
            foreach (var action in step.instantActions)
                text += "\n" + (noTarget ?? DescribeInstantAction(action, step.target, recipient));
            foreach (var effect in step.appliedEffects)
                text += "\n" + (noTarget ?? DescribeAppliedEffect(effect, step.target));
            foreach (var effect in step.healthHitEffects)
                text += "\n" + (noTarget ?? Loc.Format("combat.effect.onHealthHit", effect.stacks.ToString("0.##"),
                    CardTextHelpers.GetGenitiveName(effect.statusType)));
            if (step.curse != null && step.targets.Exists(target => target is Player))
                text += "\n" + Loc.Format("enemy.test.curse", step.curse.DisplayName);
            foreach (var action in step.selfActions)
                text += "\n" + DescribeInstantAction(action, EnemyActionTarget.Self, enemyForTelegraph);
            foreach (var effect in step.selfEffects)
                text += "\n" + DescribeAppliedEffect(effect, EnemyActionTarget.Self);
        }

        return text;
    }

    private string DescribeInstantAction(InstantActionEntry action, EnemyActionTarget targetKind, Combatant recipient)
    {
        int value = action.ComputePreviewAmount(enemyForTelegraph, recipient);
        return Loc.Format("combat.action." + action.kind + "." + targetKind, value, CardTextHelpers.HitCountSuffix(action.hitCount));
    }

    private string DescribeAppliedEffect(AppliedEffectEntry effect, EnemyActionTarget targetKind)
    {
        if (targetKind == EnemyActionTarget.Player && effect.statusType == StatusEffectType.Strength && effect.stacks < 0)
            return Loc.Format("combat.effect.lowerStrength.Player", (-effect.stacks).ToString("0.##"));
        if (targetKind == EnemyActionTarget.Player && effect.statusType == StatusEffectType.Stun)
            return Loc.Format("combat.effect.stun.Player", Mathf.RoundToInt(effect.stacks));

        return Loc.Format("combat.effect." + (effect.IsPositive() ? "Give." : "Apply.") + targetKind,
            effect.stacks.ToString("0.##"), CardTextHelpers.GetGenitiveName(effect.statusType));
    }
}
