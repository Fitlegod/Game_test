using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewEnemyPattern", menuName = "Enemies/Enemy Pattern Data")]
public class EnemyPatternData : ScriptableObject
{
    [Min(0)] public int startingBlock;
    [Min(0)] public int loopStartIndex;
    public bool staggerStartingSteps;
    public List<EnemyActionStep> steps = new List<EnemyActionStep>();

    private int LoopStart => Mathf.Clamp(loopStartIndex, 0, steps.Count - 1);

    internal int GetStartingStepIndex(int alliesBefore)
    {
        if (!staggerStartingSteps || alliesBefore == 0) return 0;
        int count = steps.Count - LoopStart;
        return LoopStart + (count - alliesBefore % count) % count;
    }

    internal int GetNextStepIndex(int currentIndex) => currentIndex + 1 < steps.Count
        ? currentIndex + 1 : LoopStart;

    void OnValidate()
    {
        foreach (var step in steps)
        {
            if (!Loc.Has(step.stepNameKey))
                Debug.LogWarning(name + ": нет строки для ключа шага [" + step.stepNameKey + "]", this);
            if (step.delaySeconds < 1)
                Debug.LogWarning(name + ": delaySeconds шага [" + step.stepNameKey + "] должен быть >= 1 (сейчас " + step.delaySeconds + "), будет использовано 1", this);
            if (step.maxUses > 0 && !step.hasFallback)
                Debug.LogWarning(name + ": ограничению применений шага [" + step.stepNameKey + "] нужен запасной шаг", this);
            if (step.hasFallback && !Loc.Has(step.fallback.stepNameKey))
                Debug.LogWarning(name + ": нет строки для ключа запасного шага [" + step.fallback.stepNameKey + "]", this);
        }
    }
}
