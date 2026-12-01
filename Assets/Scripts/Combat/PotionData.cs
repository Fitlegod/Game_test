using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewPotion", menuName = "Combat/Potion Data")]
public class PotionData : ScriptableObject
{
    public const int CastSeconds = 1;

    public string nameKey;
    public string descriptionKey;
    public Sprite icon;
    public Color color = Color.white;
    public bool targetsEnemy;
    public List<InstantActionEntry> actions = new List<InstantActionEntry>();
    public List<AppliedEffectEntry> effects = new List<AppliedEffectEntry>();
    [Min(0)] public int cardsToDraw;
    public bool triplicity;
    [Min(0)] public int explosionDamage;
    public bool usableOutsideCombat;
    [Min(0)] public int maxHealthGain;
    [Range(0, 100)] public int healPercent;
    [Min(0)] public int purpurusGain;

    public void Apply(CombatManager combat, Player player, Combatant target, bool isReplay, MapRunState run)
    {
        if (target == null || target.CurrentHP <= 0 || (isReplay && !targetsEnemy)) return;

        foreach (var action in actions) action.Apply(combat, player, target);
        foreach (var effect in effects) effect.Apply(combat, player, target);

        if (explosionDamage > 0)
            target.TakeDamage(target.ApplyIncomingDamageModifiers(explosionDamage));

        var hand = HandManager.Instance;
        if (hand != null)
            for (int i = 0; i < cardsToDraw; i++) hand.TryDrawToHand();

        if (triplicity) player.ArmTriplicity();
        if (!isReplay) ApplyRunEffects(run, player);
    }

    public void ApplyRunEffects(MapRunState run, Player player)
    {
        if (purpurusGain > 0) run.GrantPurpurus(purpurusGain);
        if (maxHealthGain == 0 && healPercent == 0) return;

        int maxHP = player != null ? player.maxHP : PlayerRunState.PersistedMaxHP.Value;
        int newMaxHP = maxHP + maxHealthGain;
        int healing = maxHealthGain + (int)((long)newMaxHP * healPercent / 100);
        if (player != null)
        {
            player.maxHP = newMaxHP;
            player.Heal(healing);
        }
        else
        {
            int hp = PlayerRunState.PersistedHP ?? maxHP;
            PlayerRunState.PersistedHP = Mathf.Min(newMaxHP, hp + healing);
        }
        if (maxHealthGain > 0) PlayerRunState.PersistedMaxHP = newMaxHP;
    }
}
