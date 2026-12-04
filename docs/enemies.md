# Враги и энкаунтеры

Классы: `Enemy`, `EnemyPatternData`/`EnemyActionStep`, `EncounterData`/`EncounterManager`, `EnemyActionTarget`.

Файлы: `Combatants/Enemy.cs`, `Combatants/EnemyActionStep.cs`, `Combatants/EnemyPatternData.cs`, `Encounters/EncounterData.cs`, `Managers/EncounterManager.cs`, `Enums/EnemyActionTarget.cs`, `UI/CombatantStatusDisplay.cs` (телеграф — часть общего дисплея, не отдельный класс).

Для статистики у каждого экземпляра врага есть `EnemyRank`. При значении `EncounterDefault` спавнер берёт ранг исходного боя. Явный ранг на префабе позволяет учитывать смешанные составы. Стражи замка получают обычный ранг и награду элитного боя.

См. также: [combat-core.md](combat-core.md) — `IScheduledEvent`, в реестр которого встаёт сам `Enemy`, а также `CombatManager.OnVictory`/`OnDefeat`/`SetPlayer`/`ResetForNewCombat` и `MapRunState`, на которых держится исход боя, описанный в этом файле; [map.md](map.md) — `MapManager`, который запускает `StartEncounter` и принимает исход боя; [cards.md](cards.md)/[effects.md](effects.md) — те же `InstantActionEntry`/`AppliedEffectEntry`, что использует `EnemyActionStep`; [deck-hand.md](deck-hand.md) — `HandManager.BeginNewHand`, которую `EncounterManager` вызывает на каждый новый бой.

## `Enemy` — `Combatant` + `IScheduledEvent`

`Enemy` реализует `IScheduledEvent` с группой врагов и временем `nextActionTime`. Базовый порядок идёт после группы игрока, а среди врагов — слева направо. Повторы и Регенерация могут менять базовый ключ (см. [боевое ядро](combat-core.md)). Врага регистрирует и отписывает `EncounterManager`.

- `pattern` (`EnemyPatternData`) — назначается на префабе конкретного врага; зацикленный список `EnemyActionStep`. `nameKey` задаёт имя в телеграфе и тайм-баре.
- `currentStepIndex` — какой шаг сработает следующим; продвигается по модулю `pattern.steps.Count` — паттерн крутится бесконечно.
- **`Init()`** (на `Combatant`) — выставляет `CurrentHP = maxHP`; `EncounterManager` вызывает при спавне игрока и каждого врага явно, потому что `Awake` не вызывается под неактивным родителем (экран боя может быть выключен в момент спавна). `Combatant.Awake` больше не существует.
- **`ScheduleFirstAction()`** — при пустом/отсутствующем паттерне пишет `Debug.LogError` с именем врага и выходит (враг не действует: `IsPending == false`, времени «+∞» в проекте больше нет; `nextActionTime` остаётся прежним). Иначе — ставит таймер первого действия: `nextActionTime = CurrentTime + Mathf.Max(1, steps[0].delaySeconds)`. `EncounterManager` вызывает её при спавне до `RegisterScheduledEvent`; задержка шага — это время *перед* этим шагом, поэтому первое действие не происходит в 0 с.
- **`Trigger()`** (вызывается `CombatManager.ResolveUpTo`, когда наступает `NextTime`): если исполнитель уже мёртв (`CurrentHP <= 0`) — не делает вообще ничего, даже не продвигает `currentStepIndex` и не планирует следующий удар (мёртвый враг уже должен быть отписан `EncounterManager`-ом, но проверка остаётся на всякий случай). Иначе сначала пишет в журнал откатов запись с прежними `currentStepIndex` и `nextActionTime` (и номером срабатывания — см. [combat-core.md](combat-core.md), раздел «Откат»). Если момент действия `<= CombatManager.ReplayUntil` (повтор после отката), цель `Player` пропускается — на других врагов действие распространяется. Затем выполняет **текущий** шаг прямо внутри `Trigger` (по `GetPlannedStep()`: основной шаг или запасной), продвигает `currentStepIndex` на следующий (с обёрткой по модулю), и сдвигает `nextActionTime` вперёд на `delaySeconds` **нового** текущего шага — то есть задержка читается с шага, который наступит **после** только что сработавшего, а не с только что сработавшего.
- `GetPlannedStep` вычисляет цели и fallback по текущему состоянию. Его используют телеграф, тайм-бар и исполнение. Для прогноза блока перегрузка читает HP из прогнозного состояния. Между отображением и действием могут измениться получатели или запасной шаг. При пустом списке целей действия и эффекты пропускаются.
- **`ApplyStun(int seconds)`** — см. подробную формулу в [effects.md](effects.md) (время теперь целое, `float` остался только у стаков в `AppliedEffectEntry`); коротко: мгновенно двигает `nextActionTime` вперёд, `StunDisplay` — чисто отображаемый обратный отсчёт (повторные Оглушения суммируются: остаток прежнего + новое), который идёт от `CombatManager.EffectTime` (момент срабатывания эффекта, а не конец каста). Оглушение игрока обрабатывает `AppliedEffectEntry.Apply`: время боя сдвигается вперёд на число стаков (см. [effects.md](effects.md)).

## `ResolveTargets` — 6 видов `EnemyActionTarget`

- **`Self`** → `[this]` — всегда резолвится, враг всегда может целиться в себя.
- **`Player`** → живой `Enemy.player`, назначаемый при спавне. Если ссылки нет или игрок мёртв, возвращается пустой список.
- **`AllOtherEnemies`** → все другие живые враги из `combatManager.Enemies`.
- **`AllEnemies`** → все живые враги из `combatManager.Enemies`, включая исполнителя, в порядке слева направо.
- **`LowestHpOtherEnemy`** → другой живой враг с наименьшим отношением `CurrentHP / maxHP`. При равенстве остаётся первый в порядке `CombatManager.Enemies`.
- **`SpecificEnemyIndex`** → `combatManager.Enemies[targetEnemyIndex]`, если индекс в границах списка **и** цель жива, иначе пустой список; `targetEnemyIndex` осмыслен только для этого вида цели (см. комментарий в `EnemyActionStep`).

Если у действия, направленного на союзников, нет подходящей цели, `GetPlannedStep` проверяет настроенный запасной шаг. Без него лечение, блок и положительные статусы направляются на исполнителя, если шаг состоит только из поддержки. Телеграф и исполнение используют эту же цель.

## `EnemyActionStep` — данные, не поведение

- `stepNameKey` — ключ названия шага в `ru.txt` (`enemy.<паттерн>.<шаг>`), подпись для UI-телеграфа, показывается `CombatantStatusDisplay.BuildTelegraphText()` до срабатывания шага (см. [combat-core.md](combat-core.md)).
- `delaySeconds` — интервал от **предыдущего** сработавшего шага до этого (читается с нового текущего шага внутри `Enemy.Trigger`, см. выше). Должен быть **≥ 1**: `EnemyPatternData.OnValidate` предупреждает о меньшем значении, а `ScheduleFirstAction`/`Trigger` берут `Mathf.Max(1, delaySeconds)`, иначе `ResolveUpTo` зациклился бы на данных с нулевой задержкой.
- `target`/`targetEnemyIndex` — какой вид `EnemyActionTarget` и (только для `SpecificEnemyIndex`) какой индекс.
- `instantActions`/`appliedEffects` — те же списки `InstantActionEntry`/`AppliedEffectEntry`, что и у карт игрока ([cards.md](cards.md), [effects.md](effects.md)) — шаг паттерна врага и карта используют полностью одинаковую форму данных действия.
- `selfActions` — дополнительные мгновенные действия на исполнителя после действий и эффектов на основных целях. Запасной шаг заменяет основной целиком. При повторе после Отката основной эффект на игроке пропускается, а действия врага на себе выполняются.
- `hasFallback` + `fallback` (`EnemyFallbackStep`: `stepNameKey`, `target`, `targetEnemyIndex`, `instantActions`, `appliedEffects` — без `delaySeconds` и без своего запасного шага, срабатывает в момент основного) используется, если основной шаг не нашёл цель. Отдельный флаг задаёт наличие запасного шага.
- Текст действий телеграфа — целые фразы по ключам `combat.action.<Damage|Block|Heal>.<EnemyActionTarget>` и `combat.effect.<Give|Apply>.<EnemyActionTarget>` (суффикс цели — внутри фразы); `CombatantStatusDisplay` только подставляет числа. `OnValidate` у `EnemyPatternData` предупреждает, если ключа шага нет в таблице.

## `EnemyPatternData` / `EncounterData` (ScriptableObject)

- **`EnemyPatternData`** хранит циклический список `steps` и `startingBlock`. Стартовый блок выдаётся при спавне в 0 с как начальное состояние боя. Первый ход берёт задержку из первого шага, а Откат до 0 с сохраняет стартовое состояние. Паттерн назначается на `Enemy.pattern` конкретного префаба.
- **`EncounterData`** хранит префабы врагов и границы награды `minPurpurus` и `maxPurpurus` для боя. `RollPurpurusReward(random)` выбирает целое значение между границами включительно из потока награды комнаты. Начальные значения для ассетов — 10 и 20. `MapManager` берёт ассет с боевого узла (`MapNode.encounter`) и использует его для начала боя и награды после победы.

## `EncounterManager` — спавн игрока и врагов на один бой

После очистки бойцов `EncounterManager.Finished` передаёт исход, здоровье и длительность боя подписчику. `MapManager` использует этот результат для перехода на награду или в меню.

Для руки `EncounterManager` передаёт поток `card-timing` из сида и ID комнаты. Он используется для «Странности» отдельно от тасовки и выбора случайных целей.

У врага с заданным `minSpawnHP` стартовый максимум выбирается между `minSpawnHP` и `maxHP` включительно. `EncounterManager` передаёт отдельный поток `enemy-health` из сида и ID комнаты. Поэтому при повторном старте той же комнаты с тем же составом HP совпадают. Вне забега используется `UnityEngine.Random`. Старые префабы с нулевым `minSpawnHP` начинают бой с фиксированным запасом HP.

`MapManager` вызывает `EncounterManager.StartEncounter` при выборе боевого узла карты и передаёт ему энкаунтер и два потока случайности комнаты ([map.md](map.md)).

- `playerPrefab`/`playerSpawnPoint` — префаб игрока (см. ниже про `PlayerPrefab`) и `RectTransform`-точка на Canvas, где он появляется.
- `deckManager` — поле есть в инспекторе, но код `EncounterManager` его сейчас не использует.
- `mapManager` — обратная ссылка, по которой менеджер сообщает исход боя (`OnCombatEnded`).
- `currentPlayer`/`currentEnemies` — ссылки на объекты **текущего** боя, нужны, чтобы было что уничтожить в `CleanupCombatants()`.
- `Start()` — только подписки: `combatManager.OnVictory += HandleVictory`, `combatManager.OnDefeat += HandleDefeat` (см. [combat-core.md](combat-core.md)).
- **`StartEncounter(encounter, deckRandom, targetRandom, run)`** сбрасывает бой с потоком случайных целей, создаёт игрока и врагов, затем передаёт поток тасования в `handManager.BeginNewHand` после появления всех участников ([deck-hand.md](deck-hand.md)).
- **`FinishEncounter(victory)`** считывает HP и максимум, убирает участников и передаёт оба числа, исход и время боя в `MapManager.OnCombatEnded`. Менеджер забега обновляет состояние и открывает награду или завершает забег.
- **`SpawnPlayer(run)`** создаёт игрока из префаба, восстанавливает текущий и максимальный HP из забега и регистрирует бойца через `combatManager.SetPlayer(player)`. Для боя вне забега используются параметры префаба.
- **`SpawnEnemies(encounter)`** — равномерное распределение по ширине `enemiesArea` (`spacing = width / (count + 1)`, позиции `-width/2 + spacing * (i + 1)`), `enemy.player = currentPlayer`. Для каждого врага настраивает `combatManager`/`player`, регистрирует его на `CombatManager` как `IScheduledEvent`, подписывает отписку на `OnDeath`, отдельно проставляет `combatManager` на его `CombatantStatusDisplay` (`GetComponentInChildren`; поле нужно телеграфу для `CurrentTime` и не часть префаба). В конце — `combatManager.RegisterEnemies(spawned)`.
- «Кто регистрирует, тот и отписывает» из корневого `CLAUDE.md` по-прежнему в силе: регистрация/отписка `Enemy` как `IScheduledEvent` целиком в руках `EncounterManager`.

В текущем тестовом энкаунтере элиты и босса один враг один раз за бой добавляет «Запутанность» в колоду забега и в сброс текущего боя. Телеграф предупреждает о проклятии. Повтор действия после Отката сохраняет полученную карту. Основные источники проклятий проектируются в событиях D15.

## Три слабые химеры

Паттерны и префабы можно использовать по одному. `Assets/Data/Encounters/WeakChimeraTrio.asset` собирает всех троих слева направо в тестовый бой. Задержка в таблице отсчитывается от предыдущего действия. Урон и блок указаны до применения боевых модификаторов.

| Враг | Стартовые HP | Цикл |
| --- | --- | --- |
| Человек-бур | 24–28 | 2 с → 6 урона игроку. 3 с → 2 Силы себе. 4 с → два удара по 4 урона игроку. |
| Человек-щит | 35–40 | 2 с → 5 блока всем живым врагам, включая себя. 4 с → 6 блока всем другим живым врагам или 6 урона игроку, если щит один. 1 с → 4 урона игроку. 2 с → 2 Крепости себе. |
| Человек-дрон | 30–34 | 3 с → игроку 2 Уязвимости и 2 Хрупкости. 3 с → игроку 2 Слабости и −1 Силы, вплоть до отрицательных значений. 3 с → 5 Силы всем другим живым врагам или 7 урона игроку, если дрон один. 1 с → лечит всех живых врагов, включая себя, на 9 HP. |

У трио общие плоские фиолетовые формы и контрастные акценты. В каждом префабе спрайт находится на дочернем объекте `Art` с опорной точкой снизу. На нём можно анимировать ожидание, замах, действие, получение урона и смерть без смещения телеграфа и полоски HP. Характерные движения для будущих кадров — вращение и выпад бура, подъём и удар щитом, зависание и вращение роторов дрона.

## Порождение поля

Порождение поля начинает с 65–74 HP и 12 блока в 0 с. В первом цикле действия срабатывают на 2, 5, 7 и 11 с. Далее повторяются четыре шага с теми же задержками.

| Задержка | Действие |
| --- | --- |
| 2 с | 15 урона игроку и 10 блока себе |
| 3 с | 10 урона и 3 Уязвимости игроку |
| 2 с | 8 Силы и 8 блока себе |
| 4 с | Два удара по 3 урона и Оглушение игрока на 1 с |

Тестовый одиночный бой находится в `Assets/Data/Encounters/FieldSpawnSolo.asset`. У спрайта на узле `Art` выделяются три формы для будущих кадров: листья, рука-корень и клешня.

## `PlayerPrefab` — игрок собран по образцу `EnemyPrefab`

Раньше единственный `Player` стоял статично на сцене (`Canvas/Combatants/Player`) с отдельным `PlayerHPBar` в другой ветке иерархии (`Canvas/HPBars`). Оба убраны со сцены целиком: игрок теперь заспавненный объект, как и враги. `PlayerPrefab` (`Assets/Prefabs/Combat/PlayerPrefab.prefab`, рядом с `Enemy.prefab` в той же папке) — `Image` + `Player` + `CombatantStatusDisplay` на корне, с дочерними `Slider` (HP), `BlockIndicator`/`BlockText` и `EffectsText` — та же форма, что у `EnemyPrefab`, но без `AttackTimer`: `enemyForTelegraph`/`telegraphLabel` на его `CombatantStatusDisplay` оставлены пустыми, телеграф — только для врагов.

## Мёртвый враг на поле боя

Объект врага не уничтожается и из `CombatManager.enemies` не убирается: при откате враг оживает в том же объекте (обратные процедуры), а его номер в списке входит в ключ порядка событий. Вместо этого:

- **Видимость.** `CombatantStatusDisplay.Update` (только у врага, `enemyForTelegraph != null`) держит `CanvasGroup` на корне врага (если его нет — добавляет кодом при первом `Update`, префаб не правится): при `CurrentHP <= 0` — `alpha = 0`, `blocksRaycasts = false`, `interactable = false`, иначе `1/true/true`. Корень не выключается: `Update` продолжает работать, и после отката враг снова появляется.
- **Цель.** `Card.IsValidTarget` — `target is Enemy && target.CurrentHP > 0`; `TargetSelectionManager.HoveredTarget` для мёртвого возвращает `null` (превью числа не считается на мёртвого).
- **Место.** Раскладка в `enemiesArea` — абсолютные `anchoredPosition` без `LayoutGroup`, `CanvasGroup` с `alpha = 0` место сохраняет: соседи не сдвигаются.

## Телеграф атаки — часть `CombatantStatusDisplay`

`BuildTelegraphText` показывает оставшееся время с нижней границей 0, локализованное название шага и строки действий. Для одной цели он учитывает её модификаторы до поглощения, для нескольких показывает общую оценку. Тайм-бар показывает значения по получателям. Пустой список целей показывает «(нет цели)».

Ключевые точки входа — `StartEncounter` и обработчики исхода в [EncounterManager.cs](../Assets/Scripts/Managers/EncounterManager.cs), цели — в [Enemy.cs](../Assets/Scripts/Combatants/Enemy.cs).
