# Враги и энкаунтеры

Классы: `Enemy`, `EnemyPatternData`/`EnemyActionStep`, `EncounterData`/`EncounterManager`, `EnemyActionTarget`.

Файлы: `Combatants/Enemy.cs`, `Combatants/EnemyActionStep.cs`, `Combatants/EnemyPatternData.cs`, `Encounters/EncounterData.cs`, `Managers/EncounterManager.cs`, `Enums/EnemyActionTarget.cs`, `UI/CombatantStatusDisplay.cs` (телеграф — часть общего дисплея, не отдельный класс).

См. также: [combat-core.md](combat-core.md) — `IScheduledEvent`, в реестр которого встаёт сам `Enemy`, а также `CombatManager.OnVictory`/`OnDefeat`/`SetPlayer`/`ResetForNewCombat` и `PlayerRunState`, на которых держится исход боя, описанный в этом файле; [map.md](map.md) — `MapManager`, который запускает `StartEncounter` и принимает исход боя; [cards.md](cards.md)/[effects.md](effects.md) — те же `InstantActionEntry`/`AppliedEffectEntry`, что использует `EnemyActionStep`; [deck-hand.md](deck-hand.md) — `HandManager.BeginNewHand`, которую `EncounterManager` вызывает на каждый новый бой.

## `Enemy` — `Combatant` + `IScheduledEvent`

`Enemy` реализует `IScheduledEvent` напрямую (не через `PeriodicEffectEvent`): `NextTime => nextActionTime`, `Priority => 1` — группа врагов: в один момент он уступает всем событиям группы игрока (карты, таймер добора, тики эффектов на игроке и наложенных игроком), среди врагов порядок слева направо (правило ничьей — [combat-core.md](combat-core.md)). Регистрирует и отписывает его `EncounterManager`, а не сам `Enemy`/`Combatant` (кто заспавнил — тот и владеет подпиской).

- `pattern` (`EnemyPatternData`) — назначается на префабе конкретного врага; зацикленный список `EnemyActionStep`.
- `currentStepIndex` — какой шаг сработает следующим; продвигается по модулю `pattern.steps.Count` — паттерн крутится бесконечно.
- **`Init()`** (на `Combatant`) — выставляет `CurrentHP = maxHP`; `EncounterManager` вызывает при спавне игрока и каждого врага явно, потому что `Awake` не вызывается под неактивным родителем (экран боя может быть выключен в момент спавна). `Combatant.Awake` больше не существует.
- **`ScheduleFirstAction()`** — при пустом/отсутствующем паттерне пишет `Debug.LogError` с именем врага и выходит (враг не действует: `IsPending == false`, времени «+∞» в проекте больше нет; `nextActionTime` остаётся прежним). Иначе — ставит таймер первого действия: `nextActionTime = CurrentTime + Mathf.Max(1, steps[0].delaySeconds)`. `EncounterManager` вызывает её при спавне до `RegisterScheduledEvent`; задержка шага — это время *перед* этим шагом, поэтому первое действие не происходит в 0 с.
- **`Trigger()`** (вызывается `CombatManager.ResolveUpTo`, когда наступает `NextTime`): если исполнитель уже мёртв (`CurrentHP <= 0`) — не делает вообще ничего, даже не продвигает `currentStepIndex` и не планирует следующий удар (мёртвый враг уже должен быть отписан `EncounterManager`-ом, но проверка остаётся на всякий случай). Иначе сначала пишет в журнал откатов запись с прежними `currentStepIndex` и `nextActionTime` (и номером срабатывания — см. [combat-core.md](combat-core.md), раздел «Откат»). Если момент действия `<= CombatManager.ReplayUntil` (повтор после отката), цель `Player` пропускается — на других врагов действие распространяется. Затем выполняет **текущий** шаг прямо внутри `Trigger` (по `GetPlannedStep()`: основной шаг или запасной), продвигает `currentStepIndex` на следующий (с обёрткой по модулю), и сдвигает `nextActionTime` вперёд на `delaySeconds` **нового** текущего шага — то есть задержка читается с шага, который наступит **после** только что сработавшего, а не с только что сработавшего.
- **`GetPlannedStep()`** — единственное место, где решается, что враг сделает на текущем шаге: резолвит цели основного шага; если их нет и `hasFallback` — берёт запасной шаг (один уровень, без рекурсии). Возвращает `PlannedStep` (ключ названия, вид цели, цели, действия, эффекты); если целей нет совсем — список целей пуст, и `Trigger()` ничего не применяет. Тот же `PlannedStep` читает телеграф (`CombatantStatusDisplay`), поэтому он совпадает с реальным действием. Если цели нашлись — на каждой из них по очереди применяются все `instantActions`, затем все `appliedEffects` шага, тем же явным `Apply(combatManager, this, target)` (враг — `source`), что и у карт.
- **`ApplyStun(int seconds)`** — см. подробную формулу в [effects.md](effects.md) (время теперь целое, `float` остался только у стаков в `AppliedEffectEntry`); коротко: мгновенно двигает `nextActionTime` вперёд, `StunDisplay` — чисто отображаемый обратный отсчёт (повторные Оглушения суммируются: остаток прежнего + новое), который идёт от `CombatManager.EffectTime` (момент срабатывания эффекта, а не конец каста). Оглушение игрока обрабатывает `AppliedEffectEntry.Apply`: время боя сдвигается вперёд на число стаков (см. [effects.md](effects.md)).

## `ResolveTargets` — 5 видов `EnemyActionTarget`

- **`Self`** → `[this]` — всегда резолвится, враг всегда может целиться в себя.
- **`Player`** → `[player]` — поле `Enemy.player`, проставляется `EncounterManager`-ом при спавне.
- **`AllOtherEnemies`** → все **другие** живые враги (`CurrentHP > 0`) из `combatManager.Enemies`, сам исполнитель всегда исключён; список может оказаться пустым, если союзников не осталось — тогда в игру вступает `fallback`.
- **`LowestHpOtherEnemy`** → единственный другой живой враг с наименьшим **отношением** `CurrentHP / maxHP` (не абсолютным HP — полный танк и почти убитая глушилка урона сравниваются честно, независимо от разницы в максимальном HP); пустой список, если живых союзников нет.
- **`SpecificEnemyIndex`** → `combatManager.Enemies[targetEnemyIndex]`, если индекс в границах списка **и** цель жива, иначе пустой список; `targetEnemyIndex` осмыслен только для этого вида цели (см. комментарий в `EnemyActionStep`).

## `EnemyActionStep` — данные, не поведение

- `stepNameKey` — ключ названия шага в `ru.txt` (`enemy.<паттерн>.<шаг>`), подпись для UI-телеграфа, показывается `CombatantStatusDisplay.BuildTelegraphText()` до срабатывания шага (см. [combat-core.md](combat-core.md)).
- `delaySeconds` — интервал от **предыдущего** сработавшего шага до этого (читается с нового текущего шага внутри `Enemy.Trigger`, см. выше). Должен быть **≥ 1**: `EnemyPatternData.OnValidate` предупреждает о меньшем значении, а `ScheduleFirstAction`/`Trigger` берут `Mathf.Max(1, delaySeconds)`, иначе `ResolveUpTo` зациклился бы на данных с нулевой задержкой.
- `target`/`targetEnemyIndex` — какой вид `EnemyActionTarget` и (только для `SpecificEnemyIndex`) какой индекс.
- `instantActions`/`appliedEffects` — те же списки `InstantActionEntry`/`AppliedEffectEntry`, что и у карт игрока ([cards.md](cards.md), [effects.md](effects.md)) — шаг паттерна врага и карта используют полностью одинаковую форму данных действия.
- `hasFallback` + `fallback` (`EnemyFallbackStep`: `stepNameKey`, `target`, `targetEnemyIndex`, `instantActions`, `appliedEffects` — без `delaySeconds` и без своего запасного шага, срабатывает в момент основного) — используется, только если `target` основного шага не резолвится ни в одну цель; `hasFallback == false` — «шаг просто пропускается». Отдельный флаг нужен, потому что поле `[Serializable]`-класса Unity никогда не хранит как `null`.
- Текст действий телеграфа — целые фразы по ключам `combat.action.<Damage|Block|Heal>.<EnemyActionTarget>` и `combat.effect.<Give|Apply>.<EnemyActionTarget>` (суффикс цели — внутри фразы); `CombatantStatusDisplay` только подставляет числа. `OnValidate` у `EnemyPatternData` предупреждает, если ключа шага нет в таблице.

## `EnemyPatternData` / `EncounterData` (ScriptableObject)

- **`EnemyPatternData`** — просто `List<EnemyActionStep> steps`; один ассет на отдельный узнаваемый паттерн поведения, назначается на `Enemy.pattern` конкретного префаба врага.
- **`EncounterData`** хранит префабы врагов и границы награды `minPurpurus` и `maxPurpurus` для боя. `RollPurpurusReward()` выбирает целое значение между границами включительно. Начальные значения для ассетов — 10 и 20. `MapManager` читает ассет с боевого узла (`MapNode.encounter`), передаёт его в `EncounterManager.StartEncounter` и берёт из него награду после победы.

## `EncounterManager` — спавн игрока и врагов на один бой

`EncounterManager` больше не крутит энкаунтеры по кругу и не стартует бой сам: списка `encounters` и `currentEncounterIndex` в нём нет. Бой начинается только по вызову `StartEncounter(encounter)` — его делает `MapManager`, когда игрок кликнул боевой узел карты ([map.md](map.md)).

- `playerPrefab`/`playerSpawnPoint` — префаб игрока (см. ниже про `PlayerPrefab`) и `RectTransform`-точка на Canvas, где он появляется.
- `deckManager` — поле есть в инспекторе, но код `EncounterManager` его сейчас не использует.
- `mapManager` — обратная ссылка, по которой менеджер сообщает исход боя (`OnCombatEnded`).
- `currentPlayer`/`currentEnemies` — ссылки на объекты **текущего** боя, нужны, чтобы было что уничтожить в `CleanupCombatants()`.
- `Start()` — только подписки: `combatManager.OnVictory += HandleVictory`, `combatManager.OnDefeat += HandleDefeat` (см. [combat-core.md](combat-core.md)).
- **`StartEncounter(EncounterData)`** — то, что раньше делал `StartNextEncounter`, но для переданного энкаунтера: `combatManager.ResetForNewCombat()`, спавн игрока, спавн врагов, и в самом конце `handManager.BeginNewHand()` ([deck-hand.md](deck-hand.md)) — рука собирается, когда оба участника боя уже существуют.
- **`HandleVictory()`** сохраняет `currentPlayer.CurrentHP` в `PlayerRunState.PersistedHP` перед уничтожением игрока, удаляет участников (`CleanupCombatants`) и передаёт победу в `MapManager.OnCombatEnded(true)`, чтобы открыть награду.
- **`HandleDefeat()`** — `PlayerRunState.PersistedHP = null` (следующий бой — с полным HP), `CleanupCombatants`, `mapManager.OnCombatEnded(false)`. Узел поражения считается пройденным.
- **`SpawnPlayer()`** создаёт игрока из префаба, задаёт `player.combatManager` и восстанавливает сохранённый максимум HP перед инициализацией. Затем применяет `PersistedHP`, если оно задано, и регистрирует игрока через `combatManager.SetPlayer(player)`, который подписывает `HandlePlayerDeath` на `OnDeath`.
- **`SpawnEnemies(encounter)`** — равномерное распределение по ширине `enemiesArea` (`spacing = width / (count + 1)`, позиции `-width/2 + spacing * (i + 1)`), `enemy.player = currentPlayer`. Для каждого врага настраивает `combatManager`/`player`, регистрирует его на `CombatManager` как `IScheduledEvent`, подписывает отписку на `OnDeath`, отдельно проставляет `combatManager` на его `CombatantStatusDisplay` (`GetComponentInChildren`; поле нужно телеграфу для `CurrentTime` и не часть префаба). В конце — `combatManager.RegisterEnemies(spawned)`.
- «Кто регистрирует, тот и отписывает» из корневого `CLAUDE.md` по-прежнему в силе: регистрация/отписка `Enemy` как `IScheduledEvent` целиком в руках `EncounterManager`.

## `PlayerPrefab` — игрок собран по образцу `EnemyPrefab`

Раньше единственный `Player` стоял статично на сцене (`Canvas/Combatants/Player`) с отдельным `PlayerHPBar` в другой ветке иерархии (`Canvas/HPBars`). Оба убраны со сцены целиком: игрок теперь заспавненный объект, как и враги. `PlayerPrefab` (`Assets/Prefabs/Combat/PlayerPrefab.prefab`, рядом с `Enemy.prefab` в той же папке) — `Image` + `Player` + `CombatantStatusDisplay` на корне, с дочерними `Slider` (HP), `BlockIndicator`/`BlockText` и `EffectsText` — та же форма, что у `EnemyPrefab`, но без `AttackTimer`: `enemyForTelegraph`/`telegraphLabel` на его `CombatantStatusDisplay` оставлены пустыми, телеграф — только для врагов.

## Мёртвый враг на поле боя

Объект врага не уничтожается и из `CombatManager.enemies` не убирается: при откате враг оживает в том же объекте (обратные процедуры), а его номер в списке входит в ключ порядка событий. Вместо этого:

- **Видимость.** `CombatantStatusDisplay.Update` (только у врага, `enemyForTelegraph != null`) держит `CanvasGroup` на корне врага (если его нет — добавляет кодом при первом `Update`, префаб не правится): при `CurrentHP <= 0` — `alpha = 0`, `blocksRaycasts = false`, `interactable = false`, иначе `1/true/true`. Корень не выключается: `Update` продолжает работать, и после отката враг снова появляется.
- **Цель.** `Card.IsValidTarget` — `target is Enemy && target.CurrentHP > 0`; `TargetSelectionManager.HoveredTarget` для мёртвого возвращает `null` (превью числа не считается на мёртвого).
- **Место.** Раскладка в `enemiesArea` — абсолютные `anchoredPosition` без `LayoutGroup`, `CanvasGroup` с `alpha = 0` место сохраняет: соседи не сдвигаются.

## Телеграф атаки — часть `CombatantStatusDisplay`

Раньше отдельный `EnemyAttackTimerDisplay`, теперь — `BuildTelegraphText()` внутри `UI/CombatantStatusDisplay.cs` (код перенесён буквально, без переписывания; подробности и сигнатура полей — в [combat-core.md](combat-core.md)). Коротко: обратный отсчёт до атаки (`enemyForTelegraph.NextTime - combatManager.CurrentTime`), название текущего шага и построчное описание каждого его действия/эффекта через тот же `ComputePreviewAmount` из `CardActions.cs`, `CardTextHelpers.HitCountSuffix` (суффикс цели — внутри самой фразы `combat.action.<Kind>.<EnemyActionTarget>`), что и текст карты игрока ([cards.md](cards.md)). Если у шага сейчас нет резолвящейся цели, для каждого действия печатает «(нет цели)» вместо числа.

**Сверено с кодом:** `EncounterManager.StartEncounter(EncounterData)` — `Managers/EncounterManager.cs:47`; `HandleVictory` пишет `PersistedHP` (`:25`), `HandleDefeat` обнуляет его (`:32`); `Enemy.Priority => 1` — `Combatants/Enemy.cs:13`.
