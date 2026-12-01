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

    public void Apply(CombatManager combat, Player player, Combatant target, bool isReplay)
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
    }
}
