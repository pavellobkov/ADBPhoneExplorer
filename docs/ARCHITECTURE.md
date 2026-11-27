# Архитектура ADB Phone Explorer

## 1. Слои

```
┌──────────────────────────────────────────────────────────────┐
│ ADBPhoneExplorer.App (Avalonia UI 11, MVVM)                  │
│  Views/*.axaml      — окна и стили (Skins/Controls.axaml)     │
│  ViewModels/*       — состояние, команды, фильтрация         │
│  Skins/*            — каталог скинов и палитры               │
│  Services/*         — AppServices, диалоги, открытие окон    │
└───────────────────────────┬──────────────────────────────────┘
                            │ использует
┌───────────────────────────▼──────────────────────────────────┐
│ ADBPhoneExplorer.Core (net8.0, без зависимости от UI)        │
│  Abstractions/IDeviceTransport, ShellResult, ShellQuote       │
│  Adb/AdbShellTransport  ── AdvancedSharpAdbClient ──┐        │
│  Simulation/SimulatedShellTransport (демо)           │        │
│  Android/ContactsContract, ContentCommandBuilder,    │        │
│          ContentQueryParser                           │        │
│  Services/ContactsService, CallLogService,            │        │
│           MessagesService, BookmarksService,          │        │
│           OrganizerService, DeviceInfoService,        │        │
│           ContactSyncService, DeviceSession           │        │
│  ImportExport/VCardWriter, VCardReader, CsvContacts   │        │
│  Settings/AppSettings, SettingsStore                  │        │
└───────────────────────────────────────────────────────┼───────┘
                                                        ▼
                                       ADB-сервер (127.0.0.1:5037)
                                                        ▼
                                        телефон: adb shell content …
```

Ключевая идея: **вся работа с телефоном идёт через один интерфейс** `IDeviceTransport`,
у которого ровно один метод — «выполнить shell-команду». Это позволяет:

* подменить реальный ADB на эмулятор (`SimulatedShellTransport`) — демо-режим и 60+ тестов;
* тестировать сборку команд без устройства;
* не тащить `AdvancedSharpAdbClient` в UI-слой.

```csharp
public interface IDeviceTransport : IAsyncDisposable
{
    string DisplayName { get; }
    ConnectionKind Kind { get; }
    bool IsConnected { get; }
    Task<bool> ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<ShellResult> ExecuteAsync(string command, CancellationToken ct = default);
}
```

## 2. Путь одного действия

Пример «пользователь меняет номер телефона»:

1. `ContactEditorWindow` → `ContactEditorViewModel.SaveCommand`.
2. VM собирает `Contact` (с `DataId` каждой строки `data`) и вызывает `ContactsService.UpdateContactAsync`.
3. `ContactsService` формирует команды `ContentCommandBuilder.Update(...)` — по одной на изменённое поле,
   плюс `DELETE` для полей, которые пользователь убрал, и `UPDATE` для `starred`.
4. `AdbShellTransport.ExecuteAsync` → `AdvancedSharpAdbClient` → `adb shell content update …`.
5. Ответ разбирается (`ContentAffectedRows`), ошибки превращаются в `DeviceCommandException`
   с понятным текстом, каждая команда пишется в журнал (`DeviceSession.CommandLog`).
6. VM перечитывает список (`RefreshAsync`) и обновляет таблицу.

## 3. Разбор вывода `content query`

`ContentQueryParser` знает projection и поэтому точно определяет границы значений даже если внутри
есть `, `. Дополнительно поддерживается «авто»-режим (без projection) для произвольных запросов
из журнала/диагностики: ключом считается токен вида `name=` сразу после `, `.

Проверено тестами: `Doe, Jr.`, `NULL`, многострочные заметки, CRLF, значения с `=`.

## 3.1. Календарь: месяц и создание события

* **Чтение**: `content query --uri content://com.android.calendar/events --where deleted=0`.
  Удалённые события Android оставляет в таблице с `deleted=1` (их вычищает синхронизация),
  поэтому без фильтра они возвращались бы в интерфейс. Если прошивка не знает колонку —
  запрос повторяется без `where`, затем с минимальной проекцией.
* **Сетка месяца** собирается в `MainWindowViewModel.RebuildCalendar()`: события группируются
  по локальной дате, недели начинаются с понедельника, всегда выводится 6 строк по 7 дней
  (как в Organizer у MyPhoneExplorer), в ячейку помещается до 3 событий и подпись «ещё N».
* **Создание**: `OrganizerService.CreateEventAsync` сначала получает список календарей
  (`content://com.android.calendar/calendars`, поле `calendar_access_level` ≥ 500 — запись разрешена),
  затем делает `content insert` в `events` с `calendar_id`, `dtstart`/`dtend` в миллисекундах,
  `allDay`, `eventTimezone` и `hasAlarm=0`. Прошивки, не печатающие URI новой записи (Samsung),
  обрабатываются поиском события по `title`+`dtstart` среди последних `_id`.
* **Ввод времени** в окне события принимает «09:30», «9.30», «930» и «9»
  (`TimeInputParser`, покрыт тестами); дата выбирается `CalendarDatePicker` или вводится с клавиатуры.

## 4. Потокобезопасность и UI

* Все обращения к телефону — `async`. Команды VM (`[RelayCommand]`) не блокируют UI-поток.
* Долгие операции показывают прогресс (`IProgress<ProgressReport>`) и блокируют повторный запуск (`IsBusy`).
* События сессии (`StateChanged`, `ConnectionLost`, `CommandLogged`) приходят из фоновых потоков
  и маршалятся в UI через `Dispatcher.UIThread.Post`.
* `ContactsService` кеширует `dataId` «одиночных» полей (`_knownDataIds`), чтобы не делать лишний
  запрос на каждое сохранение и не создавать дубликаты строк.
* Значок трея (`TrayIconService`) — объект UI: любые изменения (цвет, подсказка с текстом
  последнего SMS, меню) выполняются только через `Dispatcher.UIThread`, иначе Avalonia бросает
  «Call from invalid thread» — этот сценарий воспроизведён и закрыт в headless-проверке.
* Окно входящего звонка (`NotificationWindow.ForCall`) не закрывается само и возвращает решение
  пользователя колбэками: «Взять трубку» → `CallControlService.AnswerAsync` (`input keyevent
  HEADSETHOOK`), «Повесить трубку» → `HangUpAsync` (`KEYCODE_ENDCALL`), «Закрыть окно» — просто
  закрывает уведомление.

## 5. Локализация

Ключом перевода служит **исходная русская строка** — она же fallback, поэтому забытая строка
остаётся читаемой, а не превращается в `{key}`.

```
docs/i18n/keys.json     — все ключи (накапливаются скриптом tools/i18n.py)
docs/i18n/strings.json  — ru → en
docs/i18n/de.json       — ru → de
docs/i18n/el.json       — ru → el
        │
        ▼  python3 tools/i18n.py generate
src/ADBPhoneExplorer.Core/Localization/StringCatalog.g.cs   (генерируется, 462 записи)
        │
        ├── XAML:  Text="{loc:Tr 'Добавить'}"  → привязка к LocalizedString.Value
        └── код:   Loc.T("Добавить"), Loc.T("{0} из {1} контактов", done, total)
```

* `TrExtension` создаёт на каждый ключ объект `LocalizedString` (свойство `Value` +
  `INotifyPropertyChanged`); `Localizer.SetLanguage` уведомляет все созданные объекты, поэтому
  **открытые окна перерисовываются на лету** — без перезапуска.
* Индексатор `Localizer[ключ]` в привязки не годится: символы «{», «}», запятых в ключах ломают
  разбор пути привязки Avalonia — на это есть отдельный комментарий в коде.
* Полнота каталога проверяется тестом (все ключи × en/de/el непустые, число плейсхолдеров совпадает).

## 6. Скины и темы

```
SkinCatalog (C#): 7 скинов × { Light, Dark } палитры (13 цветов + радиус)
        │
        ▼
SkinManager.Apply(skinId, flavour)
   ├─ строит ResourceDictionary: SkinWindowBackground, SkinAccentBrush, … , SkinCornerRadius
   ├─ подменяет MergedDictionaries приложения (DynamicResource во всех окнах)
   ├─ синхронизирует акцент Fluent: SystemAccentColor + Light1..3/Dark1..3
   └─ выставляет RequestedThemeVariant (Light/Dark)
        │
        ▼
Skins/Controls.axaml — стили всех контролов на DynamicResource-ключах скина
```

Следствия: скин применяется мгновенно без перезапуска, окна подхватывают его через `DynamicResource`,
а системные элементы Fluent (чекбоксы, слайдеры, всплывающие списки) окрашиваются в акцент скина.
Класс кнопки называется `primary` (а не `accent`) — `Button.accent` уже занят темой Fluent.

Настройки хранятся в `~/.config/ADBPhoneExplorer/settings.json` (JSON, camelCase).

## 7. Демо-режим (эмулятор телефона)

`SimulatedPhone` реализует не «заглушки», а маленькую модель провайдера:

* таблицы `raw_contacts`, `data`, `contacts`, `groups`, `calls`, `sms`, `bookmarks`, `events`;
* команды `content query|insert|update|delete` с `--projection`, `--where`, `--sort`, `--bind`;
* разбор условий `--where`: `=`, `!=`, `<`, `>`, `LIKE`, `IS NULL`, `AND`, `OR`, скобки;
* семантика провайдера: автоприсвоение `_id`, `contact_id`, пересчёт `display_name` при изменении
  строки имени, каскадное удаление `data` при удалении `raw_contacts`, ответы `Updated: N` / `Deleted: N`;
* прочие команды: `getprop`, `dumpsys battery`, `wm size`, `df`, `pm list`, `settings get`, `am start`;
* виртуальная файловая система (`/sdcard/...`) и редирект `команда > файл` — на ней проверяются
  выгрузка фото (`content read` + `adb pull`) и vCard-импорт (`adb push`);
* ошибки в том же виде, что у Android (`Exception: java.lang.IllegalArgumentException: Unknown URL …`).

Благодаря этому и демо-режим, и тесты проходят через **тот же код**, что и на реальном телефоне.

## 8. Тестовая стратегия

| Уровень | Где | Что проверяет |
|---|---|---|
| Юнит | `tests/.../ParsingTests.cs` | экранирование, сборка команд, разбор вывода, эвристика ошибок |
| Интеграционный | `tests/.../ContactsServiceTests.cs` | полный CRUD через эмулятор провайдера |
| Импорт/экспорт | `tests/.../ImportExportAndSettingsTests.cs` | vCard/CSV/settings/sync |
| ADB | `tests/.../AdbTransportTests.cs` | настоящий adb: поиск, версия, ошибка «нет устройства» |
| UI (headless) | `tools/ADBPhoneExplorer.Screenshots` | 43 PNG + 41 проверка визуального дерева + 12 сквозных сценариев |
| Ручной | запуск на Linux Mint (DISPLAY=:0) | реальное окно X11, скриншот `real-x11-desktop.png` |

Самопроверки UI читают реальное визуальное дерево: число строк `DataGrid`, заголовки колонок,
счётчики сайдбара, тексты строки состояния, применённые кисти. Сквозные сценарии выполняют
действия через ViewModel и затем читают результат из эмулятора провайдера — то есть проверяют
всю цепочку «кнопка → команда → провайдер → таблица».
