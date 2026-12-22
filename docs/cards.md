# Карты

Для тайм-бара разыгранная карта передаёт `OneShotEvent` своё имя и описание запланированных эффектов. Описание учитывает порядок попаданий, зачарование, добор и условие Парирования. При нескольких возможных случайных целях до исполнения показывается «случайный враг». После исполнения тайм-бар показывает записанные действия с фактическими целями.

Классы: `Card`, `CardData`, `CardInstance`, `InstantActionEntry`/`AppliedEffectEntry`/`InstantActionKind`/`CardPropertyFlags` (`Cards/CardActions.cs`), `CardTextHelpers`, `CardPreviewDisplay`, `EffectTargetTag`, `CardType`, `CardLibrary`.

Файлы: `Cards/Card.cs`, `Cards/CardData.cs`, `Cards/CardInstance.cs`, `Cards/CardLibrary.cs`, `Cards/CardActions.cs`, `Cards/CardTextHelpers.cs`, `UI/CardPreviewDisplay.cs`, `Enums/EffectTargetTag.cs`, `Enums/CardType.cs`, `Enums/CardRarity.cs`.

См. также: [effects.md](effects.md) — точные формулы, которые считает `ComputePreviewAmount`/`Apply`; [combat-core.md](combat-core.md) — что делает `AdvanceTime`/`ResolveUpTo`, вызываемые из `Play()`; [deck-hand.md](deck-hand.md) — куда уходит `CardInstance` после розыгрыша; [enemies.md](enemies.md) — та же пара действий (`InstantActionEntry`/`AppliedEffectEntry`) на стороне `EnemyActionStep`.



## Три уровня данных одной карты

- **`CardData`** (`ScriptableObject`) — общий шаблон-ассет одной уникальной карты: `nameKey`, `cardType`, `rarity`, `illustration`, `timeCostSeconds`, `effectDelaySeconds`, `upgradedVersion`, `instantActions`, `appliedEffects`, `drawCardsOnPlay`, `parryActions`, `parryEffects`, `properties`. Один ассет используется всеми копиями карты.
- **`CardLibrary`** (`ScriptableObject`) — библиотека доступных шаблонов карт. Содержит список `CardData`, редактируемый в Inspector. Не хранит экземпляры карт и не связана с текущей колодой персонажа. Используется как пул карт, из которого будущие системы наград, магазинов и выбора карт смогут получать шаблоны.
- **`CardType`** — `Attack`, `Skill`, `Power`, `Curse`, `Status`. `Power` соответствует таланту из дизайн-документа. Разыгранный талант уходит в сжигание.
- **`CardRarity`** — `Common`, `Uncommon`, `Rare`, `Legendary`. Хранит редкость карты; логика генерации наград и фильтрации по редкости реализуется отдельно.
- `upgradedVersion` связывает базовый `CardData` с улучшением. У производного ассета `baseVersion` указывает на базу. Поля с выбранным флагом `overrides` берутся из производного ассета, остальные наследуются. Помеченный список или набор свойств заменяется целиком.
- **`illustration`** — ссылка на спрайт иллюстрации. Отображение иллюстрации будет подключено на этапе UI.
- **`CardInstance`** (`[Serializable]`, обычный C#-класс, не `ScriptableObject` и не `MonoBehaviour`) — конкретная копия карты в колоде персонажа (`DeckManager.characterDeck`): ссылка на `CardData` и `instanceProperties` — индивидуальные добавки поверх шаблона. `EffectiveProperties => data.properties | instanceProperties` — побитовое ИЛИ: свойства шаблона всегда действуют, а свойства экземпляра могут только добавляться, но не сниматься. Поэтому одна копия карты может быть Сжигаемой, а остальные копии той же карты — нет.
- `CreateCopy()` создаёт независимый экземпляр с теми же данными и индивидуальными свойствами. `TryUpgrade()` меняет `data` одной копии и сохраняет `instanceProperties`. Проверка `CanUpgrade` отклоняет самоссылки, цепочки и производные ассеты с другой базовой картой.
- Забег сохраняет признак стартовой карты и число её розыгрышей у каждой постоянной копии. «Обрыв» использует эти данные для выбора конкретной карты. Повторные срабатывания эффекта и временные копии из боя не увеличивают счётчик. «Жила пурпуруса» меняет ссылку улучшенной карты на её базовый ассет, сохраняя состояние копии.
- **`Card`** (`MonoBehaviour` на объекте карты в руке) — хранит `CardInstance instance`, а не сырой `CardData`; `data` — read-only проброс (`instance.data`). Это объект, который создаёт `HandManager` в слоте руки и через который проходят клики `TargetSelectionManager`.

## Создание улучшенной версии

1. Создай `Cards → Card Data` в `Assets/Data/Cards`. В новом ассете назначь `Base Version` и выбери в `Overrides` поля, которые нужно изменить.
2. Заполни соответствующие поля `Local`. Отмеченное поле применяется даже при значении `0` или пустом списке. Для собственного названия выбери `Name` и добавь ключ в `ru.txt`.
3. На базовой карте назначь новый ассет в `Upgraded Version`. У производной карты это поле остаётся пустым.

`Jab_Upgraded_data` переопределяет название и список разовых действий «Тычка». Каст, задержка, тип и остальные параметры наследуются от `Jab_data`. Старые имена сериализованных полей поддерживаются через `FormerlySerializedAs`, поэтому исходные карты можно загружать из существующих ассетов.

## Зачарования экземпляра карты

`CardInstance` хранит одно `CardEnchantment`. Улучшение карты меняет её шаблон и сохраняет зачарование. Набор для шитья занимает тот же слот «Равенством» в направлении от блока к урону. Сохранённые до этого копии с отдельным признаком «Равенства» сохраняют эффект.

«Скорость» сокращает каст на секунду, «Странность» задаёт каст и задержку при попадании в руку, «Восстановление» снимает сжигание, а «Двойственность» добавляет сжигание и второе срабатывание. «Первенство» влияет на оба перемешивания добора. «Сила», «Защита» и «Многогранность» меняют числа прямых действий. «Равенство» использует фактическую потерю HP или фактически полученный блок. «Возрастание» повышает численные эффекты текущих талантов. Интервалы и пороги появятся вместе с периодическими и событийными талантами B12.

## Жизненный цикл `Card`

- После создания карты `HandManager` вызывает `Initialize(instance, combatManager)`, чтобы передать экземпляр и бой. Затем `HandCardView` заполняет квадрат иллюстрацией текущей версии или локализованным названием.
- `OnPointerClick` — просто `TargetSelectionManager.Instance.SelectCard(this)`; карта сама никогда не решает, нужна ли ей цель.
- `RequiresTarget` — `true`, если хоть одно действие/эффект карты помечено `EffectTargetTag.Enemy` в любом из четырёх списков (обычные `instantActions`/`appliedEffects` и Парирования `parryActions`/`parryEffects`); эффекты с тегами Player/AllEnemies клика не требуют.
- `IsValidTarget(Combatant target)` — `target is Enemy && target.CurrentHP > 0`: разыграть карту на игрока или на мёртвого врага через этот путь нельзя.
- `Play(target)` ставит события группы игрока на `CurrentTime + effectDelaySeconds` и удаляет карту из руки. После `OnCardPlayed` продвигает время, поднимает `OnCastSeconds` и разбирает очередь. В конце экземпляр отправляется в сброс или сжигание. В очередь сохраняются данные и кэши события. Эффект может сработать в том же вызове, если его момент доступен после продвижения времени и бой продолжается. Более поздний эффект ждёт дальнейшего продвижения часов. `CardData.OnValidate` предупреждает о касте меньше 0 и задержке меньше 0.
- Тройственность ставит три события на один момент и расходуется один раз. Двойственность удваивает каждое из них. Каст и перенос физической карты в стопку выполняются один раз. Окончание боя останавливает оставшиеся повторения.
- `ApplyAllEffects(data, combatManager, chosenTarget, ...)` сначала снимает снимок действующих врагов. Затем идут обычные действия, статусы и добор, после них — проверка и эффекты Парирования. Откат выполняется последним. При повторе Откат, добор и действия по игроку пропускаются.
- `ResolveTargets(tag, chosenTarget)`:
    - `Player` → `[combatManager.player]`;
    - `Enemy` → `[chosenTarget]`, либо пустой список, если цель не выбрана (`chosenTarget == null`);
    - `AllEnemies` → все живые (`CurrentHP > 0`) враги из `combatManager.Enemies`;
    - `RandomEnemy` обрабатывается отдельно в `ApplyAction`/`ApplyEffect`. Перед применением выбирается один живой враг из потока `targets` комнаты, созданного из сида забега. Тег не требует ручного выбора цели и не включается в обычный `ResolveTargets`.

«Одноразовое» удаляет конкретную копию карты из постоянной колоды после розыгрыша. Она не попадает в сброс или сжигание, а запланированный эффект срабатывает в обычное время. Победа или поражение в момент эффекта сохраняются уже с обновлённой колодой.

## Колода Монаха (F3)

Стартовая колода содержит четыре «Удара», четыре «Защиты», один «Шквал ударов» и один «Сбор стихии». У стартовых карт нет обычной редкости. Пул наград и магазинов содержит 12 обычных, 10 необычных, 8 редких и 3 легендарных карты. Библиотека сохранений распознаёт также карты Монаха из прежней колоды.

«Смертельное» применяется перед фиксацией победы. «Вобрать силу» снимает HP в обход Блока. «Рука-лезвие» казнит основную цель с 40/50% HP или меньше, в обход Неуязвимости. Зелье попадает в свободный слот. «Воспламенить» и «Наложение рук» берут полный урон удара до поглощения Блоком.

«Сбор стихии» бросает отдельный выбор для каждого заряда. «Вооружиться» использует меню выбора эффекта и действует на прямые удары и тики «Сдуть». «Сдуть» ставит пять ударов в боевую очередь. «Поиск уязвимостей» считает каждый вид отрицательного эффекта после наложения Уязвимости. «Воспоминания о тренировках» выбирают карты для скидки из реально добранных этой картой.

«Отразить» направляет удары парированных врагов обратно нападающим. Защита игрока для условных эффектов попадания рассчитывается по каждому удару серии. «Уворот» отменяет направленную на игрока часть парированного действия. «Скопировать» превращает лечение и блок врагов в лечение и Блок игрока, перенаправляет атаки на парированных врагов и считает каждый удар и применённый эффект отдельно. Бонус Силы и Крепости начисляется после копирования.

| Карта | Базовая версия | Улучшение |
|---|---|---|
| Удар | [MonkStrike_data.asset](../Assets/Data/Cards/MonkStrike_data.asset) · [.meta](../Assets/Data/Cards/MonkStrike_data.asset.meta) | [MonkStrike_Upgraded_data.asset](../Assets/Data/Cards/MonkStrike_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkStrike_Upgraded_data.asset.meta) |
| Защита | [MonkGuard_data.asset](../Assets/Data/Cards/MonkGuard_data.asset) · [.meta](../Assets/Data/Cards/MonkGuard_data.asset.meta) | [MonkGuard_Upgraded_data.asset](../Assets/Data/Cards/MonkGuard_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkGuard_Upgraded_data.asset.meta) |
| Шквал ударов | [MonkFlurry_data.asset](../Assets/Data/Cards/MonkFlurry_data.asset) · [.meta](../Assets/Data/Cards/MonkFlurry_data.asset.meta) | [MonkFlurry_Upgraded_data.asset](../Assets/Data/Cards/MonkFlurry_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkFlurry_Upgraded_data.asset.meta) |
| Сбор стихии | [MonkGather_data.asset](../Assets/Data/Cards/MonkGather_data.asset) · [.meta](../Assets/Data/Cards/MonkGather_data.asset.meta) | [MonkGather_Upgraded_data.asset](../Assets/Data/Cards/MonkGather_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkGather_Upgraded_data.asset.meta) |
| Язык пламени | [MonkFlameTongue_data.asset](../Assets/Data/Cards/MonkFlameTongue_data.asset) · [.meta](../Assets/Data/Cards/MonkFlameTongue_data.asset.meta) | [MonkFlameTongue_Upgraded_data.asset](../Assets/Data/Cards/MonkFlameTongue_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkFlameTongue_Upgraded_data.asset.meta) |
| Каменная стена | [MonkStoneWall_data.asset](../Assets/Data/Cards/MonkStoneWall_data.asset) · [.meta](../Assets/Data/Cards/MonkStoneWall_data.asset.meta) | [MonkStoneWall_Upgraded_data.asset](../Assets/Data/Cards/MonkStoneWall_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkStoneWall_Upgraded_data.asset.meta) |
| Лечащий поток | [MonkHealingStream_data.asset](../Assets/Data/Cards/MonkHealingStream_data.asset) · [.meta](../Assets/Data/Cards/MonkHealingStream_data.asset.meta) | [MonkHealingStream_Upgraded_data.asset](../Assets/Data/Cards/MonkHealingStream_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkHealingStream_Upgraded_data.asset.meta) |
| Дуновение ветра | [MonkWindBreath_data.asset](../Assets/Data/Cards/MonkWindBreath_data.asset) · [.meta](../Assets/Data/Cards/MonkWindBreath_data.asset.meta) | [MonkWindBreath_Upgraded_data.asset](../Assets/Data/Cards/MonkWindBreath_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkWindBreath_Upgraded_data.asset.meta) |
| Воспламенить | [MonkIgnite_data.asset](../Assets/Data/Cards/MonkIgnite_data.asset) · [.meta](../Assets/Data/Cards/MonkIgnite_data.asset.meta) | [MonkIgnite_Upgraded_data.asset](../Assets/Data/Cards/MonkIgnite_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkIgnite_Upgraded_data.asset.meta) |
| Возложить | [MonkLayOn_data.asset](../Assets/Data/Cards/MonkLayOn_data.asset) · [.meta](../Assets/Data/Cards/MonkLayOn_data.asset.meta) | [MonkLayOn_Upgraded_data.asset](../Assets/Data/Cards/MonkLayOn_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkLayOn_Upgraded_data.asset.meta) |
| Вылить | [MonkPour_data.asset](../Assets/Data/Cards/MonkPour_data.asset) · [.meta](../Assets/Data/Cards/MonkPour_data.asset.meta) | [MonkPour_Upgraded_data.asset](../Assets/Data/Cards/MonkPour_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkPour_Upgraded_data.asset.meta) |
| Сдуть | [MonkBlowAway_data.asset](../Assets/Data/Cards/MonkBlowAway_data.asset) · [.meta](../Assets/Data/Cards/MonkBlowAway_data.asset.meta) | [MonkBlowAway_Upgraded_data.asset](../Assets/Data/Cards/MonkBlowAway_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkBlowAway_Upgraded_data.asset.meta) |
| Отразить | [MonkReflect_data.asset](../Assets/Data/Cards/MonkReflect_data.asset) · [.meta](../Assets/Data/Cards/MonkReflect_data.asset.meta) | [MonkReflect_Upgraded_data.asset](../Assets/Data/Cards/MonkReflect_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkReflect_Upgraded_data.asset.meta) |
| Атакующая стойка | [MonkAttackStance_data.asset](../Assets/Data/Cards/MonkAttackStance_data.asset) · [.meta](../Assets/Data/Cards/MonkAttackStance_data.asset.meta) | [MonkAttackStance_Upgraded_data.asset](../Assets/Data/Cards/MonkAttackStance_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkAttackStance_Upgraded_data.asset.meta) |
| Защитная стойка | [MonkDefenseStance_data.asset](../Assets/Data/Cards/MonkDefenseStance_data.asset) · [.meta](../Assets/Data/Cards/MonkDefenseStance_data.asset.meta) | [MonkDefenseStance_Upgraded_data.asset](../Assets/Data/Cards/MonkDefenseStance_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkDefenseStance_Upgraded_data.asset.meta) |
| Осмотреться | [MonkLookAround_data.asset](../Assets/Data/Cards/MonkLookAround_data.asset) · [.meta](../Assets/Data/Cards/MonkLookAround_data.asset.meta) | [MonkLookAround_Upgraded_data.asset](../Assets/Data/Cards/MonkLookAround_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkLookAround_Upgraded_data.asset.meta) |
| Головой и плечом | [MonkHeadAndShoulder_data.asset](../Assets/Data/Cards/MonkHeadAndShoulder_data.asset) · [.meta](../Assets/Data/Cards/MonkHeadAndShoulder_data.asset.meta) | [MonkHeadAndShoulder_Upgraded_data.asset](../Assets/Data/Cards/MonkHeadAndShoulder_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkHeadAndShoulder_Upgraded_data.asset.meta) |
| Вобрать силу | [MonkDrawStrength_data.asset](../Assets/Data/Cards/MonkDrawStrength_data.asset) · [.meta](../Assets/Data/Cards/MonkDrawStrength_data.asset.meta) | [MonkDrawStrength_Upgraded_data.asset](../Assets/Data/Cards/MonkDrawStrength_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkDrawStrength_Upgraded_data.asset.meta) |
| Укрепиться | [MonkFortify_data.asset](../Assets/Data/Cards/MonkFortify_data.asset) · [.meta](../Assets/Data/Cards/MonkFortify_data.asset.meta) | [MonkFortify_Upgraded_data.asset](../Assets/Data/Cards/MonkFortify_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkFortify_Upgraded_data.asset.meta) |
| Усилиться | [MonkEmpower_data.asset](../Assets/Data/Cards/MonkEmpower_data.asset) · [.meta](../Assets/Data/Cards/MonkEmpower_data.asset.meta) | [MonkEmpower_Upgraded_data.asset](../Assets/Data/Cards/MonkEmpower_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkEmpower_Upgraded_data.asset.meta) |
| Лоу-кик | [MonkLowKick_data.asset](../Assets/Data/Cards/MonkLowKick_data.asset) · [.meta](../Assets/Data/Cards/MonkLowKick_data.asset.meta) | [MonkLowKick_Upgraded_data.asset](../Assets/Data/Cards/MonkLowKick_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkLowKick_Upgraded_data.asset.meta) |
| Унизить | [MonkHumiliate_data.asset](../Assets/Data/Cards/MonkHumiliate_data.asset) · [.meta](../Assets/Data/Cards/MonkHumiliate_data.asset.meta) | [MonkHumiliate_Upgraded_data.asset](../Assets/Data/Cards/MonkHumiliate_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkHumiliate_Upgraded_data.asset.meta) |
| Наложение рук | [MonkHealingHands_data.asset](../Assets/Data/Cards/MonkHealingHands_data.asset) · [.meta](../Assets/Data/Cards/MonkHealingHands_data.asset.meta) | [MonkHealingHands_Upgraded_data.asset](../Assets/Data/Cards/MonkHealingHands_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkHealingHands_Upgraded_data.asset.meta) |
| Уворот | [MonkDodge_data.asset](../Assets/Data/Cards/MonkDodge_data.asset) · [.meta](../Assets/Data/Cards/MonkDodge_data.asset.meta) | [MonkDodge_Upgraded_data.asset](../Assets/Data/Cards/MonkDodge_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkDodge_Upgraded_data.asset.meta) |
| Источник | [MonkSource_data.asset](../Assets/Data/Cards/MonkSource_data.asset) · [.meta](../Assets/Data/Cards/MonkSource_data.asset.meta) | [MonkSource_Upgraded_data.asset](../Assets/Data/Cards/MonkSource_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkSource_Upgraded_data.asset.meta) |
| Поиск уязвимостей | [MonkFindWeaknesses_data.asset](../Assets/Data/Cards/MonkFindWeaknesses_data.asset) · [.meta](../Assets/Data/Cards/MonkFindWeaknesses_data.asset.meta) | [MonkFindWeaknesses_Upgraded_data.asset](../Assets/Data/Cards/MonkFindWeaknesses_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkFindWeaknesses_Upgraded_data.asset.meta) |
| Техника пьяницы | [MonkDrunkenTechnique_data.asset](../Assets/Data/Cards/MonkDrunkenTechnique_data.asset) · [.meta](../Assets/Data/Cards/MonkDrunkenTechnique_data.asset.meta) | [MonkDrunkenTechnique_Upgraded_data.asset](../Assets/Data/Cards/MonkDrunkenTechnique_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkDrunkenTechnique_Upgraded_data.asset.meta) |
| Техника тени | [MonkShadowTechnique_data.asset](../Assets/Data/Cards/MonkShadowTechnique_data.asset) · [.meta](../Assets/Data/Cards/MonkShadowTechnique_data.asset.meta) | [MonkShadowTechnique_Upgraded_data.asset](../Assets/Data/Cards/MonkShadowTechnique_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkShadowTechnique_Upgraded_data.asset.meta) |
| Техника стихий | [MonkElementTechnique_data.asset](../Assets/Data/Cards/MonkElementTechnique_data.asset) · [.meta](../Assets/Data/Cards/MonkElementTechnique_data.asset.meta) | [MonkElementTechnique_Upgraded_data.asset](../Assets/Data/Cards/MonkElementTechnique_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkElementTechnique_Upgraded_data.asset.meta) |
| Вооружиться | [MonkArm_data.asset](../Assets/Data/Cards/MonkArm_data.asset) · [.meta](../Assets/Data/Cards/MonkArm_data.asset.meta) | [MonkArm_Upgraded_data.asset](../Assets/Data/Cards/MonkArm_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkArm_Upgraded_data.asset.meta) |
| Схватить | [MonkGrab_data.asset](../Assets/Data/Cards/MonkGrab_data.asset) · [.meta](../Assets/Data/Cards/MonkGrab_data.asset.meta) | [MonkGrab_Upgraded_data.asset](../Assets/Data/Cards/MonkGrab_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkGrab_Upgraded_data.asset.meta) |
| Отдаться течению | [MonkGoWithFlow_data.asset](../Assets/Data/Cards/MonkGoWithFlow_data.asset) · [.meta](../Assets/Data/Cards/MonkGoWithFlow_data.asset.meta) | [MonkGoWithFlow_Upgraded_data.asset](../Assets/Data/Cards/MonkGoWithFlow_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkGoWithFlow_Upgraded_data.asset.meta) |
| Скопировать | [MonkCopy_data.asset](../Assets/Data/Cards/MonkCopy_data.asset) · [.meta](../Assets/Data/Cards/MonkCopy_data.asset.meta) | [MonkCopy_Upgraded_data.asset](../Assets/Data/Cards/MonkCopy_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkCopy_Upgraded_data.asset.meta) |
| Воспоминания о тренировках | [MonkTraining_data.asset](../Assets/Data/Cards/MonkTraining_data.asset) · [.meta](../Assets/Data/Cards/MonkTraining_data.asset.meta) | [MonkTraining_Upgraded_data.asset](../Assets/Data/Cards/MonkTraining_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkTraining_Upgraded_data.asset.meta) |
| Рука-лезвие | [MonkBladeHand_data.asset](../Assets/Data/Cards/MonkBladeHand_data.asset) · [.meta](../Assets/Data/Cards/MonkBladeHand_data.asset.meta) | [MonkBladeHand_Upgraded_data.asset](../Assets/Data/Cards/MonkBladeHand_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkBladeHand_Upgraded_data.asset.meta) |
| Ладонь-стена | [MonkPalmWall_data.asset](../Assets/Data/Cards/MonkPalmWall_data.asset) · [.meta](../Assets/Data/Cards/MonkPalmWall_data.asset.meta) | [MonkPalmWall_Upgraded_data.asset](../Assets/Data/Cards/MonkPalmWall_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkPalmWall_Upgraded_data.asset.meta) |
| Увидеть потаённое | [MonkSeeHidden_data.asset](../Assets/Data/Cards/MonkSeeHidden_data.asset) · [.meta](../Assets/Data/Cards/MonkSeeHidden_data.asset.meta) | [MonkSeeHidden_Upgraded_data.asset](../Assets/Data/Cards/MonkSeeHidden_Upgraded_data.asset) · [.meta](../Assets/Data/Cards/MonkSeeHidden_Upgraded_data.asset.meta) |

## Таланты

Любой талант уходит в сжигание после розыгрыша, включая «Отметить» и «Отметить+». При полной руке недобранный талант можно добрать после перемешивания сброса. Талант активируется в момент эффекта карты. Повторы карты применяют обычные действия, а пассивку конкретной копии подключают один раз.

Пассивный эффект настраивается в `CardData.talentEffect`. Он может давать стаки за розыгрыш атаки или навыка, по таймеру или добавлять реликвии за победу. «Источник» открывает существующий оверлей выбора награды при попытке розыгрыша. В оверлее четыре стихии. Закрытие меню оставляет карту в руке и не продвигает время. После выбора отсчёт первого тика начинается со срабатывания эффекта карты. «Возрастание» повышает число стаков, величину штрафа, шанс техники и число реликвий.

Каждая сыгранная копия техники добавляет свой бросок. Броски идут до первого успеха. Для `n` активных копий с шансом 30% общий шанс равен `1 − 0,7^n`. «Техника пьяницы» проверяется на каждом входящем прямом ударе. Промах не тратит Блок и не накладывает эффекты, которые требуют попадания по здоровью. «Техника тени» удваивает каждый успешный прямой удар игрока один раз. Воздушный удар использует результат исходного удара, а отдельной проверки на удвоение для него нет. «Техника стихий» возвращает фактически потраченные стаки выбранной стихии один раз за трату. Откат использует уже сохранённое число урона и не повторяет шанс возврата.

Временные прибавки Силы и Крепости истекают по отдельности. Вычитание временной прибавки сохраняет отрицательную часть основного значения. Откат сохраняет активные таланты игрока и оставшееся время их тиков. Новый бой получает нового игрока и расписание.

## Проклятья

Семь карточных ассетов хранят время, свойства и поведение в руке. Запутанность занимает слот. Потерянность создаёт временную копию каждую секунду. Скованность увеличивает каст, включая собственный. Истощение наносит урон при розыгрыше, Слепота закрывает телеграф, Страх запускает Слабость через 1 с и затем каждые 3 с. Боль отнимает HP при любом розыгрыше и дополнительно по числу карт в руке при своём. Проклятья нельзя улучшить. Учебник может добавить их в постоянную колоду. Шаг врага может явно указывать карту-проклятие.

## Парирование (дизайн-документ §5.5)

`CardData.parryActions` (`List<InstantActionEntry>`) и `parryEffects` (`List<AppliedEffectEntry>`) — тот же формат, что у обычных списков; применяются **в дополнение** к обычным эффектам, если эффект карты совпал по времени с действием врага.

- В начале события сохраняются живые враги, у которых `IsPending` и `NextTime == CurrentEventTime`. `FindParriedEnemy` проверяет этот снимок после обычных эффектов и добора. Так оглушение самим эффектом карты не отменяет совпадение времени, а проверка может учесть уже выбранные случайные цели.
- **Какие враги учитываются:** если в любом из четырёх списков есть цель `Enemy` — учитывается только выбранный враг, даже если есть и цели `AllEnemies`. Иначе, если присутствует `AllEnemies`, учитывается любой живой действующий враг. Если обычные `instantActions` или `appliedEffects` содержат `RandomEnemy`, учитываются только враги, фактически выбранные случайными действиями и эффектами этой карты. Если ни одного из этих специальных тегов нет, достаточно любого живого действующего врага.
- **Случайная цель и Парирование:** цель `RandomEnemy` выбирается среди живых врагов (`CurrentHP > 0`). Для действия с `hitCount > 1` цель выбирается отдельно перед каждым ударом. Парирование срабатывает один раз, если хотя бы один враг, выбранный обычными `instantActions` или `appliedEffects` этой карты, присутствует в снимке действующих врагов на момент эффекта. Случайные цели из самих `parryActions` и `parryEffects` не определяют условие срабатывания Парирования.
- **Порядок:** обычные `instantActions` (кроме Отката), `appliedEffects`, добор, затем проверка Парирования и `parryActions`/`parryEffects`, последним — Откат. При повторе после отката проверка Парирования выполняется заново; действие врага возвращено откатом, поэтому Парирование может сработать повторно. Откат в `parryActions` игнорируется.
- **Откат Парирование в журнал не пишет:** при повторе карта снова проверяет условие; действие врага возвращено откатом, поэтому Парирование срабатывает снова (`OnParry` с `isReplay = true`).
- Карта в руке и превью стопок выводят Парирование через `card.parry`. Превью использует базовые значения.
- Тестовые карты (`Assets/Data/Cards`): `ParryGuard_data` («Стойка»: Блок 10; Парирование: Слабость 3 на выбранного врага), `ParryWave_data` («Ответная волна»: урон 1 по всем; Парирование: Уязвимость 1 всем), `ParryStrike_data` («Ядовитый выпад»: урон 13 по выбранному; Парирование: Отравление 4 всем) — каст 1 с, эффект через 1 с.

## Действия — `InstantActionEntry` / `AppliedEffectEntry` (`Cards/CardActions.cs`)

- **`InstantActionEntry`** — одна и та же форма `kind` (`InstantActionKind`: Damage/Block/Heal/Rewind) + `amount` + `hitCount` + `targetTag`. `hitCount` — сколько раз ударить/дать блок/вылечить за один розыгрыш; каждое повторение пересчитывает модификаторы заново (см. [effects.md](effects.md) — почему это важно), не применяет их один раз к сумме.
- **`Rewind`** — `amount` = на сколько секунд откатить бой (`hitCount` игнорируется); `Apply` просто вызывает `combatManager.Rewind(amount)` (правила и журнал — [combat-core.md](combat-core.md)). Ассет `Rewind_data` — «Откат» с кастом 1 с, задержкой 0 с и откатом на 3 с. Улучшение откатывает на 4 с. При розыгрыше в секунду 0 откат составляет 0 с, а каст по-прежнему занимает 1 с. `targetTag` — Player, строка `card.action.Rewind.<Enemy|AllEnemies|Player>` = «Откат {0}». Для стадий телеграфа врага заведены ключи `combat.action.Rewind.*` (требует `LocTests`), хотя врагу откат не нужен.
- **`AppliedEffectEntry`** — форма `statusType` (`StatusEffectType`) + `stacks` (`float`) + `targetTag`.
- `InstantActionEntry.Apply` возвращает `float` — исходящее значение для повторного применения после отката. `ApplySingleHit` применяет ровно одно попадание и используется для `RandomEnemy`, чтобы перед каждым ударом можно было выбрать отдельную цель. Обычный `Apply` сохраняет прежнее поведение для действий с другими тегами.
- Для действий врагов можно передать `onHealthHit`. Он вызывается отдельно для каждого удара, который снял HP при применении урона, включая удар, поглощённый блоком лишь частично.
- В `Card.ApplyAllEffects` используются два независимых кэша. `memo` хранит исходящие значения по ключу `(section, entry, hit, target)`, где `section` различает обычные действия, обычные эффекты, действия Парирования и эффекты Парирования. `randomTargets` хранит выбранную цель по `(section, entry, hit)`. Наличие ключа означает, что выбор уже состоялся: даже если значение `null`, при повторе после отката случайная цель не выбирается заново. Это сохраняет как конкретные попадания, так и отсутствие доступной цели.
- Обе сигнатуры `Apply(CombatManager, Combatant source, Combatant target)` **явно** различают, кто действует и кто получает — историческая причина: раньше `Block` всегда начислялся `source`, игнорируя `target`, пока не обобщили действие с жёстко зашитого `combatManager.player` на явный параметр (см. «Известные грабли» в корневом `CLAUDE.md`). Для `Block`/`Heal` получатель — `target ?? source` (по умолчанию себе, если цель не задана — так у карт игрока с Блоком без выбора цели; либо реальная цель, если передана — так у шагов паттерна врага, дающих блок союзнику). `Damage` такого запасного варианта не имеет — бить «в никуда» нельзя.
- `ComputePreviewAmount(source, recipient)` используется в тексте карты и телеграфе. Для урона считает модификаторы до поглощения блоком и до Неуязвимости. Для блока учитывает получателя, если он указан. Для лечения и остальных действий возвращает базовое значение.
- `Describe` строит локализованную фразу через `card.action.<Kind>.<Enemy|AllEnemies|Player|RandomEnemy>` и `card.effect.<positive|negative>.<цель>`. Карта в руке передаёт числа из предпросмотра, а `CardPreviewDisplay` — базовые значения.
- `CardTextHelpers` (`Cards/CardTextHelpers.cs`) — то, что не привязано ни к `InstantActionEntry`, ни к `AppliedEffectEntry`, а нужно обоим (и телеграфу врага, [enemies.md](enemies.md)): `HitCountSuffix(hitCount)` (ключи `card.hits.twice/few/many`: `1` → "", `2` → " дважды", `3–4` → " N раза", `5+` → " N раз"; ведущий пробел добавляет код) и `GetGenitiveName(StatusEffectType)` (ключ `effect.genitive.<тип>`, родительный падеж названия эффекта — «Силы», «Слабости» и т. д.). Раньше оба метода висели статикой на `InstantActionEntry`/`AppliedEffectEntry` соответственно; вынесены в общий класс, когда стало ясно, что это чистое форматирование без привязки к конкретному действию/эффекту.
- `CardPropertyFlags` — флаги `None`, `Exhaust` и `FrontOfDraw`. `DeckManager` учитывает их в стопках, компоненты карт выводят их подписи.
- **`EffectTargetTag`** (`Player`/`Enemy`/`AllEnemies`/`RandomEnemy`) — словарь целей на стороне **карты**: тег висит на каждом отдельном `InstantActionEntry`/`AppliedEffectEntry`, а не на карте целиком. Одна карта может, например, дать блок себе (`Player`), наложить Слабость на выбранного врага (`Enemy`) и нанести урон случайному врагу (`RandomEnemy`). `Player` разрешается в игрока; `Enemy` — в выбранную кликом цель; `AllEnemies` — во всех живых врагов на момент применения; `RandomEnemy` — в одного случайно выбранного живого врага. Случайная цель выбирается отдельно для каждого удара `InstantActionEntry`, а для `AppliedEffectEntry` — один раз на элемент списка. `RandomEnemy` не требует клика и не включает `Card.RequiresTarget`. Наличие хотя бы одного действия/эффекта с тегом `Enemy` в любом из четырёх списков включает `Card.RequiresTarget`. Это отдельный enum от `EnemyActionTarget` (`enemies.md`): у карты игрока и у шага паттерна врага разные словари целей.

## Стихийное условие

Стихийное условие на `CardData` хранит тип, стоимость, дополнительные действия и эффекты. Оно может перенаправлять основной урон на всех живых врагов. Карта проверяет цену и запоминает бонусы по стакам в момент срабатывания. Затем применяет обычные, парирующие и стихийные эффекты, наносит воздушные удары и снимает цену. Стаки, полученные в этот же момент, учитывают следующие срабатывания. Улучшенная версия наследует условие от базовой, если оно не помечено в `UpgradeFields.ElementalCondition`.

Для проверки стихий в забеге Тычок даёт Огонь и Воздух, Подножка даёт Воздух и Воду, Стойка даёт Землю. Подножка тратит 6 Воздуха, чтобы основной урон нанести всем врагам. Стойка тратит 4 Воды на дополнительное лечение.

## Описание карты в бою и при просмотре стопок

- `HandCardView` передаёт наведение в общее окно `HandCardTooltip`. При выборе цели окно закрепляется над слотом. Над живым допустимым врагом числа учитывают его Уязвимость и другие входящие модификаторы. Показанный урон рассчитывается до поглощения блоком и проверки Неуязвимости.
- Окно выводит название, тип, редкость, каст, задержку, свойства, эффекты и условные строки Парирования. Текст меняется вместе с картой, целью или `CombatManager.StateVersion`. При открытии карты мира или просмотра стопок прицеливание сбрасывается. Наведение не запускает эффекты карты и не расходует сид.
- `CardTextHelpers.DescribeEffects` и `DescribeProperties` собирают текст из данных экземпляра. В боевом режиме числа берутся из `ComputePreviewAmount`. `CardPreviewDisplay.Show` использует те же методы с базовыми значениями из `CardData` и заполняет `CardPreviewPrefab` при открытии стопки.
- `AppliedEffectEntry.IsPositive()` выбирает формулировку «Даёт» или «Накладывает». Сила, Регенерация и Неуязвимость всегда положительные, Крепость положительна при неотрицательном количестве стаков. Тот же метод используется в телеграфе врага.

**Сверено с кодом:** `Card.Play` регистрирует `OneShotEvent` с `priority: 0` и затем двигает время `AdvanceTime(timeCostSeconds)` (`Cards/Card.cs`, `Play`); `RequiresTarget` объявлен в `Cards/Card.cs`.

## Розыгрыш при Замедлении

Карта фиксирует дополнительную задержку эффекта и половинный урон до снятия одного стака. Тройственность, Двойственность и повтор в Откате используют параметры того же розыгрыша. Урон от чар «Равенство блока» и специальный прямой урон карты тоже учитывают множитель.

## Первые карты Колдуна

Колдун начинает с четырьмя копиями «Удара» и четырьмя копиями «Защиты». Эти карты используют те же шаблоны и улучшения, что у Монаха. В стартовой колоде также одна копия «Отката», всего девять карт до подключения «Опознания».

В наградах Колдуна есть две обычные карты с кастом 1 с и задержкой эффекта 3 с. «Магический удар» наносит выбранному врагу 12 базового урона, после улучшения 18. «Магическая защита» даёт игроку 10 базового блока, после улучшения 15. Предыдущие карты остаются доступны из библиотеки, включая карты других редкостей и ссылки из сохранений.

«Время вспять» — обычный навык с кастом 1 с и задержкой 0 с. Он откатывает на 2/3 с, затем восстанавливает 5 HP отдельным событием в точке Отката. При нулевом фактическом сдвиге лечение всё равно срабатывает. Позднейший Откат повторяет лечение, если вернул это событие в очередь.
