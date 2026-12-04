using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewEnemyPattern", menuName = "Enemies/Enemy Pattern Data")]
public class EnemyPatternData : ScriptableObject
{
    [Min(0)] public int startingBlock;
    [Min(0)] public int loopStartIndex;
    public List<EnemyActionStep> steps = new List<EnemyActionStep>();

    internal int GetNextStepIndex(int currentIndex) => currentIndex + 1 < steps.Count
        ? currentIndex + 1 : Mathf.Clamp(loopStartIndex, 0, steps.Count - 1);

    void OnValidate()
    {
        foreach (var step in steps)
        {
            if (!Loc.Has(step.stepNameKey))
                Debug.LogWarning(name + ": нет строки для ключа шага [" + step.stepNameKey + "]", this);
            if (step.delaySeconds < 1)
                Debug.LogWarning(name + ": delaySeconds шага [" + step.stepNameKey + "] должен быть >= 1 (сейчас " + step.delaySeconds + "), будет использовано 1", this);
            if (step.hasFallback && !Loc.Has(step.fallback.stepNameKey))
                Debug.LogWarning(name + ": нет строки для ключа запасного шага [" + step.fallback.stepNameKey + "]", this);
        }
    }
}
