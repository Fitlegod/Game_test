# Колода и рука

Классы: `DeckManager`, `HandManager`, `DeckPileScreen`, `DeckPileCountDisplay`, `PileKind`.

Файлы: `Managers/DeckManager.cs`, `Managers/HandManager.cs`, `UI/DeckPileScreen.cs`, `UI/DeckPileCountDisplay.cs`.

См. также: [cards.md](cards.md) — `CardInstance`/`CardPropertyFlags`, которыми оперируют обе колоды, и `CardPreviewDisplay`/`CardPreviewPrefab`, которыми `DeckPileScreen` показывает содержимое стопки; [combat-core.md](combat-core.md) — `PeriodicEffectEvent`, на котором держится автодобор.

## `DeckManager` — четыре колоды

Четыре списка `CardInstance`: постоянная колода из `MapRunState`, которая при старте забега копируется из инспекторного `characterDeck` и три рабочих, которые пересобираются с нуля перед каждым боем — `drawPile`, `discardPile`, `exhaustPile`.

- `StartCombat(random)` получает поток `deck` комнаты, собирает `drawPile` из тех же экземпляров `characterDeck`, перемешивает, затем вызывает `MoveFrontOfDrawToEnd()` и очищает сброс и сжигание. Улучшенная в колоде персонажа копия получает параметры улучшенного ассета во всех следующих боях.
- `TryUpgradeCard` улучшает экземпляр из колоды при подходящем производном ассете. В бою вызов отклоняется. В Play Mode есть отладочная команда для первого доступного улучшения.
- `MoveFrontOfDrawToEnd()` — `DrawCard()` всегда берёт карту **с конца** списка `drawPile` (`drawPile[drawPile.Count - 1]`), поэтому этот метод находит все карты с флагом `FrontOfDraw` и переносит их в конец списка — несмотря на название «в конец», по факту это делает их первыми в очереди на добор.
- `Shuffle(list)` тасует по Фишеру — Йетсу. Идёт с конца и берёт индекс из `shuffleRandom.Next(i + 1)`. Начальная колода и последующие перемешивания сброса используют одну последовательность чисел в пределах боя.
- `DrawCard` берёт карту с конца стопки. При пустом доборе перемешивает сброс. Если обе стопки пусты, текущий вызов возвращает `null`.
- `Discard(instance)` — если `EffectiveProperties` содержит `Exhaust`, карта уходит в `exhaustPile`, иначе — в `discardPile`. Это единственное место, где Сжигаемое реально на что-то влияет; карта проходит здесь и когда она сыграна (`Card.Play` → `Discard`), и когда её принудительно сбрасывают из-за переполненной руки (см. ниже).
- `CharacterDeck`, `DrawPile`, `DiscardPile` и `ExhaustPile` возвращают `IReadOnlyList<CardInstance>`. Списки читают `DeckPileScreen`, `DeckPileCountDisplay` и тесты.
- Кнопки `[ContextMenu("Тест: ...")]` — ручная проверка в Play Mode по принципу «один шаг — одна проверка» из корневого `CLAUDE.md`, к реальному геймплею отношения не имеют.

## `HandManager` — рука на 7 явных слотов

- Константы: `MaxHandSize = 7`, `InitialHandSize = 4`, `DrawIntervalSeconds = 2` (`int`) — пока не настраиваются на персонажа (YAGNI).
- `slots` (`RectTransform[7]`) — заданы в инспекторе. Осознанный выбор вместо `Horizontal Layout Group` (см. корневой `CLAUDE.md`) — сдвиг карт при уходе одной из них делается вручную, а не автолэйаутом.
- `cardsInSlots` (`Card[7]`) — параллельный массив: занятое место `i` соответствует `slots[i]`; `null` — слот пуст.
- Инициализация руки проходит в `BeginNewHand(deckRandom)` при старте каждого боя.
- `BeginNewHand(deckRandom)` очищает старую руку, вызывает `DeckManager.StartCombat(deckRandom)`, добирает начальные карты и регистрирует периодический добор. Старое расписание очищено в `ResetForNewCombat(targetRandom)`. Тик добора относится к стороне игрока, сохраняет фазу при Откате и не отменяет уже добранные карты.
- `ClearHand()` (публичный) — вызывается и в `BeginNewHand`, и `EncounterManager.CleanupCombatants` в конце боя (победа или поражение), вместе с `TargetSelectionManager.CancelSelection()`: карты руки не живут до следующего боя, незавершённый выбор цели сбрасывается. Проходит все `MaxHandSize` слотов, для каждого занятого уничтожает `GameObject` и обнуляет ячейку `cardsInSlots[i]`. Не различает, была ли карта уже сыграна или просто добрана — на старте нового боя обе категории одинаково не нужны.
- `TryDrawToHand()` — если у колоды реально нечего дать, тихо возвращает `false`. Если карта добралась, но рука полна (`FindFirstEmptySlot()` вернул `-1`), карта **сразу** уходит обратно в `DeckManager.Discard`, ни разу не появившись в руке. Зелье добора вызывает тот же метод трижды.
- После `Instantiate` вызываются `card.Initialize(instance, combatManager)` и `HandCardView.Initialize(card, cardTooltip)`. Первый вызов подключает боевую карту, второй заполняет её квадрат и подключает наведение.
- `RemoveFromHand(card)` — уничтожает `GameObject`, обнуляет его слот, затем вручную сдвигает все последующие занятые слоты на одну позицию влево (перепривязывает `transform.SetParent` к более раннему `RectTransform`, сбрасывает `localPosition` в ноль) — тот самый «ручной перебор массива вместо автолэйаута» из корневого `CLAUDE.md`.
- `TryAddToHand` также добавляет временные карты «Кинжал+» и копии Потерянности. Копии Потерянности на переполнении уходят в сброс, даже при свойстве «Сжигаемое».
- `FindFirstEmptySlot()` — простой линейный поиск первого `null`; рука всегда уплотняется к слоту `0`.

## Шаблон общего обрамления

[HandFrame.png](../Assets/Art/Placeholder/HandFrame.png) — прозрачный PNG-шаблон размером **776 × 128 px**. В `HandUI.prefab` один спрайт лежит под всеми семью слотами. Рамка вписывается в доступную ширину с сохранением пропорций.

Для нового обрамления используйте весь холст с прозрачностью. По координатам от левого верхнего угла первый квадрат **96 × 96 px** начинается в **(16, 16)**, начало каждого следующего сдвинуто на **108 px** вправо. Подложка, семь обводок и декоративные детали рисуются в одном изображении. Импортируйте его как одиночный спрайт и назначьте объекту `Hand` в `HandUI.prefab`.

Сцена использует один вариант рамки. Выбор спрайта по персонажу появится при подключении данных персонажей в C7.

## Просмотр четырёх стопок — `DeckPileScreen` + `DeckPileCountDisplay`

Один общий оверлей с вкладками на все четыре стопки — не четыре отдельных экрана.

- **`DeckPileScreen`** (`UI/DeckPileScreen.cs`) — `cardContainer` (Content внутри Scroll View с `GridLayoutGroup`, размер ячейки под прямоугольное превью), `cardPreviewPrefab` (`CardPreviewPrefab`, см. [cards.md](cards.md)), ссылка на `DeckManager` и пять кнопок (четыре вкладки + «Закрыть»). Корневой объект — `OverlayRoot` (`DeckPileOverlay`): видимостью управляет `ScreenManager`, собственного `panelRoot` нет ([ui.md](ui.md)).
  - `Awake()` навешивает слушатели: на каждую вкладку — `ShowPile` с соответствующим геттером `DeckManager` (`CharacterDeck`/`DrawPile`/`DiscardPile`/`ExhaustPile`), на «Закрыть» — `Close`.
  - `Open()` — тонкий проброс к `OpenToPile(PileKind.CharacterDeck)`: показывает «Колоду персонажа» (вкладка по умолчанию, например при открытии клавишей D).
  - `OpenToPile(pile)` показывает выбранную стопку и открывает оверлей через `ScreenManager.OpenOverlay`. Кнопка на левой панели передаёт свой `PileKind`. `Close()` вызывает `ScreenManager.CloseOverlay`.
  - `OpenPicker` показывает переданные экземпляры с редкостью и возвращает одну выбранную копию. Им пользуются награда и костёр. `OpenUpgradePicker` показывает копию с улучшением рядом с оригиналом. Изменение в колоде применяется после подтверждения.
  - `ShowPile(pile)` — уничтожает всех текущих детей `cardContainer` и по одному инстанцирует `cardPreviewPrefab` на каждую `CardInstance` стопки, сразу вызывая `Show(instance)`. Работает с `IReadOnlyList<CardInstance>` — ей всё равно, какая из четырёх стопок передана. И `Open()`/`OpenToPile`, и вкладки внутри уже открытой панели (`characterDeckTab`/`drawPileTab`/...) в итоге вызывают её же — единая точка показа стопки.
  - Оверлей не продвигает время. `GameInput` блокирует клавиши слотов и «Подождать», пока открыт оверлей. В бою время продвигают карты, зелья, ожидание и Оглушение игрока.
- **`DeckPileCountDisplay`** (`UI/DeckPileCountDisplay.cs`) показывает счётчик на кнопке левой панели. Четыре экземпляра используют один `DeckPileScreen` и один `DeckManager`. Каждый в `Update()` проверяет размер своей стопки и обновляет число в правом верхнем углу иконки при изменении. Колода персонажа видна весь забег. Добор, сброс и сжигание показываются над ней только в бою.

**Сверено с кодом:** константы руки `MaxHandSize = 7`, `InitialHandSize = 4`, `DrawIntervalSeconds = 2` — `Managers/HandManager.cs`; рука создаёт массив слотов по `MaxHandSize` (`Managers/HandManager.cs:16`); `DeckManager.Shuffle` — `Managers/DeckManager.cs:37`.
