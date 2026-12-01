# Экраны, ввод, строки

Классы: `ScreenManager`, `ScreenRoot`, `DeckPileScreen`, `MapView` (экземпляры `MapScreen` и `MapOverlay`), `RewardScreen`, `RunSidebar`, `PotionSlotView`, `EffectTooltip`, `EffectLabelHover`. Цикл «карта → бой → награда → карта» описан в [map.md](map.md).

## ScreenManager (`Managers/ScreenManager.cs`)

- **Экран** — корневой объект с компонентом `ScreenRoot` (`screenId`). Одновременно активен один. `Map` (`MapScreen`) показывает карту, `Combat` (`CombatRoot`) показывает бой, `Reward` (`RewardScreen`) показывает награду за победу.
- Регистрация: `ScreenManager.Awake` находит все `ScreenRoot` в сцене (включая выключенные) и регистрирует по `screenId`, все выключает. Новый экран = новый корень с `ScreenRoot`, менеджер править не нужно. Дубль id — ошибка в Console.
- `ShowScreen(id)` — закрывает все оверлеи, выключает остальные экраны, включает нужный. Первый `ShowScreen(Map)` делает `MapManager.Start`.
- **Оверлей** открывается поверх текущего экрана через `OpenOverlay(root)` и закрывается через `CloseOverlay(root)`, `CloseTopOverlay()` или `ToggleOverlay(root)`. `DeckPileOverlay` показывает стопки, `MapOverlay` показывает карту в бою. Оба сохранены выключенными и регистрируются через `FindObjectsByType(..., FindObjectsInactive.Include)`.
- **Оверлеи на старте скрыты, видимостью управляет только `ScreenManager`.** Компонент `OverlayRoot` помечает оверлей: `ScreenManager.Awake` выключает все такие объекты, а каждый `ShowScreen` закрывает открытые и принудительно выключает помеченные. Открывать и закрывать оверлей можно только через `OpenOverlay/CloseOverlay/ToggleOverlay`; `SetActive` в обход менеджера запрещён. Состояние «открыт» не может разойтись с видимостью: `HasOverlay/TopOverlay/IsOverlayOpen` сначала выбрасывают из списка объекты с `activeSelf == false`. (Баг, ради которого это сделано: панель была включена в сцене по умолчанию, но менеджер о ней не знал — «Закрыть» и хоткеи смотрели в пустой реестр.)
- `OpenOverlay` вызывает `SetAsLastSibling()`. Экраны забега и их оверлеи делят родителя `Canvas/RunContent`, поэтому оверлей рисуется поверх игрового экрана справа от боковой панели.
- **Запрет: `ScreenRoot` и `OverlayRoot` на одном объекте.** Это противоречивые роли (экран — взаимоисключающий, оверлей — поверх экрана). `ScreenManager.Awake` пишет `Debug.LogError`, если нашёл такой объект; `SceneStateTests` проверяют сцену.
- **`MapScreen` и `MapOverlay` — два разных объекта с одним компонентом `MapView`** (общая отрисовка узлов, без дублирования логики). `MapScreen` — `ScreenRoot(Map)`, режимы `Select`/`Finished`, кнопки «Закрыть» нет, клики по узлам уходят в `MapManager.OnNodeClicked` (`MapManager.mapScreen`). `MapOverlay` — `OverlayRoot`, режим `View`, только чтение (`onNodeClicked` не задан, узлы не интерактивны), с кнопкой «Закрыть» (`MapManager.mapOverlay`).
- **Что хранится в сцене для Edit Mode:** выключены все экраны и оверлеи (`CombatRoot`, `MapScreen`, `MapOverlay`, `DeckPileOverlay`, `RewardScreen` — `m_IsActive: 0`), в Game view виден только фон камеры. В Play Mode `ScreenManager` сам показывает нужный экран (`MapManager.Start` → `ShowScreen(Map)`). Чтобы поправить UI экрана, включите его корень в Hierarchy и перед коммитом выключите обратно. Синий фон — это фон камеры (`Camera.backgroundColor`), а не панель; тексты вида «Прошло времени: 0,0 с» в сцене — примеры, в игре их перезаписывает код.
- Секундомер боя оверлеи не трогают — `CombatManager` на `Managers`, а не на экране.

## Кто что переключает

`MapManager` открывает `Combat` по клику на боевой узел, `Reward` после победы и `Map` после нажатия «Вернуться на карту» или поражения. Кнопка «Карта» и `M` открывают `MapOverlay` в бою. `DeckPileScreen.OpenToPile` открывает оверлей стопок. `DeckPileScreen.Close` и `MapView.Close` передают закрытие в `ScreenManager.CloseOverlay`.

`RewardScreen` (`UI/RewardScreen.cs`, `Assets/Prefabs/UI/RewardScreen.prefab`) показывает начисленную сумму, баланс забега и выпавшее зелье. «Взять» помещает его в свободный слот и убирает предложение. При двух занятых слотах кнопка недоступна до освобождения одного из них. «Вернуться на карту» закрывает награду и пропускает оставшееся предложение. Строки экрана берутся из `ui.reward.*`, тексты зелий — из `potion.*`.

## Левая панель забега

`RunSidebar` (`UI/RunSidebar.cs`, `Assets/Prefabs/UI/RunSidebar.prefab`) открывается из `MapManager.Start` и остаётся видимой на карте, в бою и при показе награды. В бою HP читаются у игрока, между боями берутся сохранённые HP и максимум из префаба персонажа. Пурпурус читается из `MapRunState`. Числа рядом с сердцем и слитком обновляются при изменении значений.

Сверху расположены HP, Пурпурус и два слота-бутылочки. Снизу всегда доступна колода персонажа. Группа `CombatPiles` показывает добор, сброс и сжигание над ней только на экране `Combat`. Числа в правых верхних углах иконок обновляет `DeckPileCountDisplay`.

`PotionSlotView` показывает цвет зелья или значок Пурпуруса и при наведении вызывает общий `EffectTooltip` с именем и описанием. Клик по слоту открывает меню `RunSidebar`. «Выпить» применяет зелье к игроку, «Кинуть» включает выбор врага, «Открыть» начисляет Пурпурус из мешочка. Зелья жизни и восстановления и мешочек можно применить на карте или экране награды. «Выкинуть» освобождает слот на любом экране забега. Подписи меню берутся из `ui.potion.*`.

`RunContent` резервирует слева 120 единиц Canvas на всю высоту экрана. `RelicSlots` заполняет свободное пространство между зельями и стопками. Вне боя область расширяется. Пока инвентарь D6 отсутствует, сетка реликвий остаётся пустой. Семь спрайтов панели хранятся в `Assets/Art/Placeholder/RunHudIcons.png`. При изменении размера игровой области `RunSidebar` пропорционально вписывает боевой экран, сохраняя размещение семи явных слотов и бойцов. В Edit Mode панель сохранена выключенной.

## Ввод и горячие клавиши

- `Assets/Settings/GameInput.inputactions` — карта `Game`: `Slot1`–`Slot7` (клавиши 1–7), `Wait` (Пробел), `Cancel` (Esc), `ToggleMap` (M), `ToggleDeck` (D).
- `GameInput` (`Managers/GameInput.cs`) — единственный компонент, который читает действия (работает с копией ассета действий — `Instantiate`, иначе состояние ассета переживает выход из Play Mode). Боевые действия (`OnSlot`, `OnWait`) не доходят до подписчиков, пока открыт любой оверлей; `OnCancel`, `OnToggleMap`, `OnToggleDeck` работают всегда. Раздаёт C#-события `OnSlot(int 0..6)`, `OnWait`, `OnCancel`, `OnToggleMap`, `OnToggleDeck`. Остальной код клавиатуру не читает, а подписывается на события.
- `CombatHotkeys` (`Managers/CombatHotkeys.cs`) — подписчик с правилами контекста:
  - 1–7: только на экране `Combat` (открытые оверлеи отсекает `GameInput`); `HandManager.GetCardInSlot(i)` → `TargetSelectionManager.SelectCard` (как клик). Пустой слот — ничего.
  - Esc отменяет выбор цели карты или зелья. Карта или зелье остаётся в своём слоте. Если цель не выбирается, Esc закрывает верхний оверлей.
  - M: только в бою — `MapManager.ToggleMapView()` (оверлей просмотра карты).
  - D: только в бою — открыть/закрыть оверлей стопок (`DeckPileScreen.Open/Close`).
  - Пробел (`OnWait`) вызывает `TargetSelectionManager.Wait()` в бою. Ожидание доступно при свободном вводе, когда ни карта, ни зелье не ждёт выбора цели. `CombatManager.Wait()` продвигает время на 1 с и разбирает события.
- Кнопка «Подождать» (`WaitButton` в `CombatRoot`, подпись — `LocalizedText` `combat.wait`) вызывает тот же `TargetSelectionManager.Wait()`.
- На каждом слоте руки — подпись `KeyLabel` с номером клавиши (под картой).

## Мёртвые враги

Мёртвый враг скрывается `CanvasGroup` (alpha 0, без raycast) и не может быть целью карты; объект и запись в `CombatManager.Enemies` остаются ради отката — подробности в [enemies.md](enemies.md).

## Кэш текстов (не пересобирать строки каждый кадр)

`CombatantStatusDisplay` (блок, эффекты, телеграф) и `Card.UpdateEffectText` (текст карты) пересобирают строки, только если изменился `CombatManager.StateVersion` (у карты — ещё и цель наведения); полоса HP и скрытие мёртвого врага обновляются каждый кадр без аллокаций. `DeckPileCountDisplay` обновляет подпись, только если изменилось число карт. Правило для нового состояния — в [combat-core.md](combat-core.md#stateversion--версия-состояния-для-ui-кэша).

## Подсказки эффектов (`UI/EffectTooltip.cs`, `UI/EffectLabelHover.cs`)

`CombatantStatusDisplay` оборачивает каждый эффект строки эффектов (и Оглушение врага) в `<link="Тип">…</link>`. `EffectLabelHover` (`UI/EffectLabelHover.cs`; `CombatantStatusDisplay.Start` добавляет его на `effectsLabel` и включает Raycast Target — правка префабов врагов не нужна) на `IPointerMoveHandler` берёт позицию из `PointerEventData` (`Mouse.current` не используется), ищет ссылку (текст кэшируется в поле) через `TMP_TextUtilities.FindIntersectingLink` и показывает общую плашку `EffectTooltip` (префаб `Prefabs/UI/EffectTooltip`, один экземпляр на `Canvas`; корень всегда активен, прячется дочерняя `Panel`) рядом с курсором; при уходе с текста плашка скрывается. **Высота строки эффектов:** `effectsLabel` в `Enemy.prefab` (ширина 200, шрифт 36) и `PlayerPrefab.prefab` (ширина 165) — с `ContentSizeFitter` (Vertical Fit = Preferred Size) и pivot Y = 1 (верхний край на прежнем месте, ширина не менялась). Раньше рамка была рассчитана на одну строку, перенесённые строки рисовались за ней, а raycast попадает только внутрь `RectTransform` — подсказка появлялась лишь над первым эффектом. Клик по строке эффектов доходит до `Combatant` корня (у `EffectLabelHover` нет обработчика клика, событие поднимается к родителю). **Отступ от края:** `EffectTooltip.Show` после установки текста принудительно обновляет раскладку (`LayoutRebuilder.ForceRebuildLayoutImmediate`), берёт размер плашки в пикселях экрана (`rect.size × lossyScale`) и ставит её справа сверху от курсора; не помещается справа — слева от курсора, не помещается сверху — под курсором; в конце позиция зажимается в `Screen.width × Screen.height`, так что плашка всегда видна целиком. Текст: заголовок `effect.name.<Тип>`, описание `effect.desc.<Тип>` (все 10 типов, одной строкой — `
` в `ru.txt` не работает).

## Таблица строк (`Loc`)

- Весь текст, который видит игрок, берётся по ключу из `Assets/Resources/Strings/ru.txt` (UTF-8, `ключ = текст`, `#` — комментарий, `\n` в тексте задуман как перенос, но сейчас не работает: `Loc.Parse` делает `Replace("\n", "\n")`, то есть ничего не меняет (ошибка, см. [roadmap.md](roadmap.md))). Группы ключей по префиксу: `ui.`, `combat.`, `card.`, `enemy.`, `effect.`, `map.`. `Debug.Log` не локализуется.
- Группа `effect.`: `effect.name.<Тип>`, `effect.genitive.<Тип>` (Regen называется «Регенерация», не «Лечение»), `effect.desc.<Тип>`.
- `Loc` (`Localization/Loc.cs`): `Get(key)`, `Format(key, args...)`, `Has(key)`. Файл грузится один раз (сбрасывается при старте Play Mode). Нет ключа → `[ключ]` в тексте и одно предупреждение на ключ. Повтор ключа или неверная строка → `Debug.LogError` при загрузке (строка пропускается).
- Фразы хранятся целиком с подстановками (`Наносит {0} урона{1} всем врагам`), а не склейкой кусков. Ведущий пробел перед `{1}` (число ударов) добавляет код — у значений в файле пробелы по краям обрезаются.
- `LocalizedText` (`Localization/LocalizedText.cs`, поле `locKey`) — компонент на статичных `TMP_Text` сцены/префабов, ставит текст при включении. Подписи кнопок стопок («Колода 0» и т. д.) им не охвачены: `DeckPileCountDisplay` всё равно перезаписывает их числом.
- Контент: `CardData.nameKey` (`card.<id>.name`), `EnemyActionStep.stepNameKey` и `EnemyFallbackStep.stepNameKey` (`enemy.<паттерн>.<шаг>`). `OnValidate` у `CardData` и `EnemyPatternData` предупреждает об отсутствующем ключе. Новая карта или шаг врага = ассет + строка в `ru.txt`.
- Динамические ключи (по значению enum): `effect.genitive.<StatusEffectType>`, `effect.name.<StatusEffectType>`, `card.action.<Kind>.<Enemy|AllEnemies|Player>`, `card.effect.<positive|negative>.<...>`, `combat.action.<Kind>.<EnemyActionTarget>`, `combat.effect.<Give|Apply>.<EnemyActionTarget>`, `map.room.<RoomType>` (небоевые). Новое значение enum требует новых ключей — это проверяют тесты.
- Тесты (`Tests/EditMode/LocTests.cs`): нет повторов и неверных строк; все литеральные ключи в коде и `locKey` в сцене/префабах есть в файле; динамические ключи перечислены по значениям enum; ключи названий всех `CardData` и шагов всех `EnemyPatternData` есть в файле.
