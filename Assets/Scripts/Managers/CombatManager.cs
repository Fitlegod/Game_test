using System.Collections.Generic;
using UnityEngine;

// Запись журнала: как отменить одно изменение боя. Хранит реальную разницу, а не входное число.
public class UndoEntry
{
    public int FireOrder;        // номер срабатывания события (CombatManager.fireCounter)
    public int Time;             // момент события, внутри которого сделано изменение
    public Combatant Target;     // чьё состояние меняется (null — состояние не боевого участника)
    public IScheduledEvent Source; // событие, внутри которого сделано изменение
    public System.Action Undo;
}

public class CombatManager : MonoBehaviour
{
    public Player player;

    [Header("Затухание блока")]
    public int blockDecayBase = 2;
    public int blockDecayStepSeconds = 10;
    public int blockDecayPerStep = 1;

    private List<Enemy> enemies = new List<Enemy>();
    private System.Random targetRandom;
    private System.Random talentRandom;
    public IReadOnlyList<Enemy> Enemies => enemies;
    public int NextRandomTargetIndex(int count) => targetRandom.Next(count);

    internal bool RollTalentChance(int chance) => talentRandom.Next(100) < chance;
    public int CurrentTime { get; private set; }
    // Растёт при любом изменении состояния боя (запись в журнал, время, откат, сброс, Touch): UI пересобирает тексты, только если версия сменилась
    public int StateVersion { get; private set; }
    public void Touch() => StateVersion++;
    public long RewoundSeconds { get; private set; }
    public int ReplayUntil { get; private set; } = -1; // действия врагов в моменты <= этого значения не бьют по игроку; -1 — отката не было

    private List<IScheduledEvent> scheduledEvents = new List<IScheduledEvent>();
    private readonly HashSet<IScheduledEvent> activeEvents = new HashSet<IScheduledEvent>();
    public IReadOnlyList<IScheduledEvent> ScheduledEvents => scheduledEvents;
    internal readonly List<TimelineLine> TimelineHistory = new List<TimelineLine>();
    internal readonly Dictionary<int, TimelineBlock> TimelineBlocks = new Dictionary<int, TimelineBlock>();
    internal TimelineWriter TimelineLog { get; private set; }
    public bool? Victory { get; private set; }
    public bool IsOver => Victory.HasValue;
    internal long DamageToEnemies { get; private set; }

    private List<UndoEntry> journal = new List<UndoEntry>();
    public IReadOnlyList<UndoEntry> Journal => journal;
    public IScheduledEvent CurrentEvent { get; private set; }
    public int CurrentEventTime { get; private set; }
    public int CurrentFireOrder { get; private set; }
    // Момент, в который «происходит» эффект: внутри события — момент события, вне — текущее время (не конец каста)
    public int EffectTime => CurrentEvent != null ? CurrentEventTime : CurrentTime;
    // Номера прежних срабатываний события, которое откат вернул в ожидание: сверху — самое раннее (откат идёт от новых записей к старым)
    private Dictionary<IScheduledEvent, Stack<int>> replayOrders = new Dictionary<IScheduledEvent, Stack<int>>();
    private Dictionary<IScheduledEvent, int> creationOrders = new Dictionary<IScheduledEvent, int>(); // номер создания события; повторная регистрация его не меняет
    private int creationCounter;
    private readonly HashSet<Player> decayRegistered = new HashSet<Player>();
    private int fireCounter; // сквозной номер срабатывания; при откате не уменьшается
    private bool isRewinding;

    internal System.Action<Enemy> BeforeEnemyDeath { get; set; }

    public event System.Action OnVictory;
    public event System.Action OnDefeat;

    // События для триггеров (docs/combat-core.md). Первые три — вне таймлайна: журнал их не пишет, после отката они не повторяются.
    public event System.Action OnCombatStart;
    public event System.Action<CardInstance, Combatant> OnCardPlayed;
    public event System.Action<int> OnCastSeconds;
    public event System.Action<CardInstance, Enemy, bool> OnParry; // один раз на срабатывание карты, до эффектов Парирования
    public event System.Action<Combatant, Combatant, int, bool> OnAttack; // внутри события: подписчик пишет своё состояние через Record(null, undo)

    public void RaiseCombatStart() => OnCombatStart?.Invoke();
    public void RaiseCardPlayed(CardInstance card, Combatant target)
    {
        player?.Run?.RecordCardPlay(card);
        if (card?.data != null) player?.TriggerTalentsFor(card.data.cardType);
        OnCardPlayed?.Invoke(card, target);
    }

    internal void RecordEnemyDamage(Enemy enemy, int amount)
    {
        DamageToEnemies += amount;
        Record(enemy, () => DamageToEnemies -= amount);
    }
    public void RaiseCastSeconds(int seconds) => OnCastSeconds?.Invoke(seconds);
    public void RaiseParry(CardInstance card, Enemy enemy) =>
        OnParry?.Invoke(card, enemy, CurrentEvent != null && CurrentEventTime <= ReplayUntil);
    public void RaiseAttack(Combatant source, Combatant target, int damage) =>
        OnAttack?.Invoke(source, target, damage, CurrentEvent != null && CurrentEventTime <= ReplayUntil);

    // «Подождать»: секунда без розыгрыша карты; секундами каста не считается
    public void Wait()
    {
        if (IsOver) return;
        AdvanceTime(1);
        ResolveUpTo();
    }

    // Вызывать после ResetForNewCombat: сброс очищает расписание и список бойцов с тиком затухания
    public void SetPlayer(Player newPlayer)
    {
        if (player != null) player.OnDeath -= HandlePlayerDeath; // повторный SetPlayer не должен подписывать обработчик второй раз
        player = newPlayer;
        player.OnDeath += HandlePlayerDeath;
        RegisterBlockDecay(player);
    }

    // Затухание блока в момент t: база + прибавка за каждые полные step секунд (step <= 0 — без прибавки)
    public int BlockDecayAt(int t) => blockDecayBase + (blockDecayStepSeconds > 0 ? blockDecayPerStep * (t / blockDecayStepSeconds) : 0);

    internal int PlayerBlockDecayAt(int time, Player owner) => BlockDecayAt(time) -
        (owner.HasRelic(RelicId.OldLantern) ? 1 : 0) - owner.WarlockBlockDecayReduction;

    // Игрок теряет блок раз в секунду. Враги теряют блок при поглощении урона.
    private void RegisterBlockDecay(Player owner)
    {
        if (!decayRegistered.Add(owner)) return;
        RegisterScheduledEvent(new PeriodicEffectEvent(CurrentTime, 1, () =>
        {
            owner.DecayBlock(PlayerBlockDecayAt(CurrentEventTime, owner));
        }, owner, null, true));
    }

    public void ResetForNewCombat(System.Random random, System.Random talents = null)
    {
        targetRandom = random ?? throw new System.ArgumentNullException(nameof(random));
        talentRandom = talents ?? random;
        if (player != null) player.ResetTalents();
        scheduledEvents.Clear();
        activeEvents.Clear();
        CurrentTime = 0;
        DamageToEnemies = 0;
        ReplayUntil = -1;
        RewoundSeconds = 0;
        journal.Clear();
        TimelineHistory.Clear();
        TimelineBlocks.Clear();
        TimelineLog = null;
        fireCounter = 0;
        replayOrders.Clear();
        creationOrders.Clear();
        decayRegistered.Clear();
        creationCounter = 0;
        CurrentEvent = null;
        isRewinding = false;
        Victory = null;
        StateVersion++;
        enemies.Clear();
    }

    public void RegisterEnemies(List<Enemy> spawnedEnemies)
    {
        foreach (var enemy in enemies)
            enemy.OnDeath -= HandleEnemyDeath;
        enemies = new List<Enemy>(spawnedEnemies); // копия: очистка списка вызывающего не должна опустошать бой
        foreach (var enemy in enemies)
        {
            enemy.OnDeath -= HandleEnemyDeath; // повторный RegisterEnemies не подписывает второй раз
            enemy.OnDeath += HandleEnemyDeath;
        }
    }

    // «Мировое» — враги и их тики; всё остальное (таймер добора, тики на игроке, карты) — сторона игрока
    private static bool IsWorld(IScheduledEvent ev) => ev is Enemy || (ev is PeriodicEffectEvent p && p.Owner is Enemy);
    private static bool IsPlayerPeriodic(IScheduledEvent ev) => ev is PeriodicEffectEvent p && !(p.Owner is Enemy);
    private static Combatant OwnerOf(IScheduledEvent ev) => ev as Enemy ?? (ev as PeriodicEffectEvent)?.Owner;

    public void RegisterScheduledEvent(IScheduledEvent scheduledEvent)
    {
        StateVersion++;
        scheduledEvents.Add(scheduledEvent);
        activeEvents.Add(scheduledEvent);
        if (!creationOrders.ContainsKey(scheduledEvent)) creationOrders[scheduledEvent] = ++creationCounter;
        if (IsWorld(scheduledEvent))
            Record(OwnerOf(scheduledEvent), () =>
            {
                scheduledEvents.Remove(scheduledEvent);
                activeEvents.Remove(scheduledEvent);
            });
    }

    public void UnregisterScheduledEvent(IScheduledEvent scheduledEvent)
    {
        int index = scheduledEvents.IndexOf(scheduledEvent);
        if (index < 0) return;
        StateVersion++;
        scheduledEvents.RemoveAt(index);
        activeEvents.Remove(scheduledEvent);
        if (IsWorld(scheduledEvent)) // обратно — на прежнее место
            Record(OwnerOf(scheduledEvent), () =>
            {
                scheduledEvents.Insert(Mathf.Min(index, scheduledEvents.Count), scheduledEvent);
                activeEvents.Add(scheduledEvent);
            });
    }

    // Пишет обратную процедуру только внутри события и не во время самого отката
    public void Record(Combatant target, System.Action undo)
    {
        StateVersion++; // до раннего выхода: изменения вне событий тоже должны обновить UI
        if (CurrentEvent == null || isRewinding) return;
        journal.Add(new UndoEntry { FireOrder = CurrentFireOrder, Time = CurrentEventTime, Target = target, Source = CurrentEvent, Undo = undo });
    }

    public void AdvanceTime(int amount)
    {
        CurrentTime += amount;
        StateVersion++;

        //Аудио
        if (amount > 0)
            AudioManager.Instance?.PlayClockTick();
    }

    public void ResolveUpTo()
    {
        while (true)
        {
            if (IsOver) break;
            IScheduledEvent next = null;
            OrderKey nextKey = default;
            foreach (var ev in activeEvents)
            {
                if (!ev.IsPending || ev.NextTime > CurrentTime) continue;
                var key = EffectiveKey(ev);
                if (next == null || key.CompareTo(nextKey) < 0)
                {
                    next = ev;
                    nextKey = key;
                }
            }
            if (next == null) break;
            if (next is OneShotEvent) activeEvents.Remove(next);
            if (next.NextTime > ReplayUntil) replayOrders.Clear(); // вышли за интервал повтора: номера несработавших повторов больше не действуют
            CurrentEvent = next;
            CurrentEventTime = next.NextTime;
            CurrentFireOrder = ++fireCounter;
            if (replayOrders.TryGetValue(next, out var pending) && pending.Count > 0) pending.Pop(); // это срабатывание — повтор самого раннего прежнего
            var log = new TimelineWriter(this, CurrentEventTime, next, TimelineHistory);
            TimelineLog = log;
            try
            {
                next.Trigger();
                if (!log.HasLines) log.Add(TimelineKind.NoEffect, OwnerOf(next));
                if (player != null && CurrentEventTime <= CurrentTime)
                {
                    int lost = TimelineBlocks.TryGetValue(CurrentEventTime, out var previous) ? previous.Lost : 0;
                    TimelineBlocks[CurrentEventTime] = new TimelineBlock(player.CurrentBlock, lost + log.PlayerDecay);
                }
                StateVersion++;
            }
            finally { CurrentEvent = null; TimelineLog = null; }
        }
        if (player != null && !TimelineBlocks.ContainsKey(CurrentTime))
            TimelineBlocks[CurrentTime] = new TimelineBlock(player.CurrentBlock, 0);
    }

    internal List<IScheduledEvent> TimelineQueue(int through)
    {
        var queue = new List<IScheduledEvent>();
        foreach (var ev in activeEvents)
            if (ev.IsPending && ev.NextTime <= through) queue.Add(ev);
        queue.Sort((a, b) => EffectiveKey(a).CompareTo(EffectiveKey(b)));
        return queue;
    }

    // Порядок событий задаёт один ключ — кортеж, сравниваемый по полям по очереди (дизайн-документ §4.1):
    // момент; окружение (группа 2) в конце момента; повторяемые — раньше новых; номер прежнего срабатывания; группа (EventGroup);
    // носитель (индекс врага слева направо; только в группе врагов); номер создания; признак «Регенерация».
    internal readonly struct OrderKey : System.IComparable<OrderKey>
    {
        public readonly (int, int, int, int, int, int, int, int) Fields;
        public OrderKey((int, int, int, int, int, int, int, int) fields) { Fields = fields; }
        public int CompareTo(OrderKey other) => Fields.CompareTo(other.Fields);
    }

    private OrderKey BaseKey(IScheduledEvent ev) => BaseKey(ev, ev.NextTime, ReplayOrderOf(ev));

    private OrderKey BaseKey(IScheduledEvent ev, int time, int replay)
    {
        int owner = ev.Priority == EventGroup.Enemies ? enemies.IndexOf(OwnerOf(ev) as Enemy) : 0;
        int created = creationOrders.TryGetValue(ev, out var c) ? c : 0;
        return new OrderKey((time, ev.Priority == EventGroup.Environment ? 1 : 0, replay > 0 ? 0 : 1, replay, ev.Priority, owner, created, 1));
    }

    internal OrderKey TimelineOrder(IScheduledEvent ev, int time, bool original)
    {
        var key = BaseKey(ev, time, original ? ReplayOrderOf(ev) : 0);
        if (creationOrders.ContainsKey(ev)) return key;
        var fields = key.Fields;
        fields.Item7 = int.MaxValue;
        return new OrderKey(fields);
    }

    // Тик «лечит по времени» (Регенерация) берёт минимум из своего ключа и ключей ожидающих тиков «бьёт по времени» того же бойца в тот же момент
    // и ставится прямо перед ними (последнее поле 0). Остальные события — базовый ключ.
    private OrderKey EffectiveKey(IScheduledEvent ev)
    {
        var key = BaseKey(ev);
        if (!(ev is PeriodicEffectEvent p) || p.Owner == null || !(p.EffectType is StatusEffectType type) || !StatusEffectRules.IsHealOverTime(type))
            return key;
        foreach (var other in activeEvents)
        {
            if (other == ev || !other.IsPending || other.NextTime != ev.NextTime) continue;
            if (other is PeriodicEffectEvent q && q.Owner == p.Owner && q.EffectType is StatusEffectType otherType && StatusEffectRules.IsDamageOverTime(otherType))
            {
                var otherKey = BaseKey(other);
                if (otherKey.CompareTo(key) < 0) key = otherKey;
            }
        }
        var f = key.Fields;
        f.Item8 = 0;
        return new OrderKey(f);
    }

    // 0 — обычное событие; >0 — номер прежнего срабатывания, которое оно сейчас повторяет
    private int ReplayOrderOf(IScheduledEvent ev) =>
        ev.NextTime <= ReplayUntil && replayOrders.TryGetValue(ev, out var s) && s.Count > 0 ? s.Peek() : 0;

    public void PushReplayOrder(IScheduledEvent ev, int order)
    {
        if (!replayOrders.TryGetValue(ev, out var s)) replayOrders[ev] = s = new Stack<int>();
        s.Push(order);
    }

    internal void RestoreOneShot(OneShotEvent ev, int order)
    {
        activeEvents.Add(ev);
        PushReplayOrder(ev, order);
    }

    // Откат: вызывается из эффекта карты (внутри события). Игрок не меняется, враги и мир возвращаются обратными процедурами.
    public int Rewind(int n)
    {
        if (CurrentEvent == null || IsOver) return 0;
        if (!(CurrentEvent is OneShotEvent))
        {
            Debug.LogError("Откат можно вызвать только из события карты игрока, а не из " + (CurrentEvent is Enemy enemy ? "действия врага " + enemy.name : CurrentEvent.GetType().Name));
            return 0;
        }
        int t = CurrentEventTime;
        long requested = (long)n * (player?.RewindMultiplier() ?? 1);
        int r = (int)System.Math.Max(0, t - requested);
        int shift = t - r;
        if (shift == 0) return 0;

        var self = CurrentEvent;
        isRewinding = true;
        for (int i = journal.Count - 1; i >= 0; i--)
        {
            var e = journal[i];
            if (e.Time < r || e.Target is Player || e.Source == self) continue;
            if (e.Source != null && IsPlayerPeriodic(e.Source)) continue;
            e.Undo();
        }
        journal.RemoveAll(e => e.Time >= r);
        TimelineHistory.RemoveAll(e => e.Time >= r);
        for (int time = r; time <= CurrentTime; time++) TimelineBlocks.Remove(time);

        foreach (var ev in activeEvents)
            if (ev is PeriodicEffectEvent p && IsPlayerPeriodic(p))
                p.Shift(-shift);

        CurrentTime -= shift;
        RewoundSeconds += shift;
        TimelineLog?.RecordRewind(CurrentTime, shift);
        ReplayUntil = Mathf.Max(ReplayUntil, t);
        isRewinding = false;
        StateVersion++; // обратные процедуры меняют состояние в обход Record
        return shift;
    }

    private void HandlePlayerDeath()
    {
        if (IsOver) return;
        Victory = false;
        OnDefeat?.Invoke();
    }

    public void Abandon()
    {
        if (IsOver || player == null) return;
        player.SetCurrentHP(0);
        HandlePlayerDeath();
    }

    private void HandleEnemyDeath()
    {
        if (IsOver) return;
        if (enemies.TrueForAll(e => e.CurrentHP <= 0))
        {
            Victory = true;
            OnVictory?.Invoke();
        }
    }

}
