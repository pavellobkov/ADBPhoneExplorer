# ADB Phone Explorer

[English](README.md) · **Русский**

> **Независимый проект.** Приложение вдохновлено удобством
> [MyPhoneExplorer](https://www.fjsoft.at/), но не связано с ним и **не использует его код**:
> все интерфейсы, алгоритмы и код написаны с нуля. Лицензия — MIT (см. [LICENSE](LICENSE)).

Десктопный клиент для просмотра и **редактирования контактов Android-телефона через ADB** —
без root и без установки чего-либо на телефон. Работает в Linux (Linux Mint, Manjaro) и Windows.

![Главное окно](docs/screenshots/main-contacts.png)

| | |
|---|---|
| **Контакты** | таблица, поиск, сортировка, редактирование, фото, импорт/экспорт vCard и CSV |
| **Данные телефона** | журнал вызовов, SMS, закладки, события календаря, обозреватель файлов (память телефона и SD-карта) |
| **Трей и уведомления** | значок в трее, уведомления о звонках и SMS, приём/сброс звонка с компьютера |
| **Дополнительно** | multi-sync с файлом vCard, резервные копии, демо-режим с виртуальным телефоном |
| **Оформление** | 7 скинов, светлая/тёмная схема, 9 языков интерфейса |

---

## Требования

| Компонент | Версия | Проверка |
|---|---|---|
| .NET SDK | 8.0 или новее | `dotnet --version` |
| .NET рантайм | 8.0 **или любой новее** — цель `net8.0`, `RollForward=LatestMajor` позволяет запуск на 9/10/11 | `dotnet --list-runtimes` |
| adb (platform-tools) | любая актуальная | `adb version` |
| Телефон | Android 6.0+ с включённой отладкой по USB | |

Нужны только `dotnet` и `adb`. Если в системе несколько установок .NET (`~/.dotnet` и
`/usr/lib/dotnet`), скрипты сами выбирают подходящую (`scripts/pick-dotnet.sh`).

> **Windows: `adb.exe` в установщик не входит.** На Linux adb ставится системным пакетом
> (`adb` / `android-tools`), а на Windows его нужно скачать самостоятельно, если он ещё не
> установлен — см. [Android SDK Platform-Tools](https://developer.android.com/studio/releases/platform-tools)
> (`platform-tools-latest-windows.zip`, около 8 МБ). Приложение тоже умеет скачать его само:
> при первом подключении предлагает загрузить официальный архив и распаковывает в свою папку
> данных, а кнопка **Настройки → Соединение → «Скачать Platform-Tools…»** делает то же по запросу.

**Linux Mint (на базе Ubuntu):**

```bash
sudo apt update && sudo apt install -y dotnet-sdk-8.0 adb
```

**Manjaro / Arch Linux:**

```bash
sudo pacman -S --needed dotnet-sdk dotnet-runtime android-tools
# дальше те же ./build.sh и ./run.sh
```

**Windows:** установите platform-tools (`adb.exe`) — в установщик приложения они не входят.
Скачайте `platform-tools-latest-windows.zip` со страницы
<https://developer.android.com/studio/releases/platform-tools>, распакуйте и нажмите
**Настройки → Соединение → «Обзор…»**, указав путь к `adb.exe` (либо положите папку
`platform-tools` рядом с `ADBPhoneExplorer.exe`). Можно и не скачивать вручную: при первом
подключении приложение само предложит загрузить официальный архив, а кнопка
«Скачать Platform-Tools…» в настройках делает то же по запросу.
Автоматический поиск проверяет `PATH`, `%ANDROID_HOME%`/`%ANDROID_SDK_ROOT%`, папку рядом со
своим исполняемым файлом, `%LOCALAPPDATA%\Android\Sdk\platform-tools` (путь Android Studio по
умолчанию), `%USERPROFILE%\platform-tools` и `C:\platform-tools`.

---

## Сборка и запуск

```bash
./build.sh    # restore + сборка Release + автотесты
./run.sh      # запуск приложения (при необходимости сначала соберёт)
./package.sh  # пакеты для Mint/Debian, Manjaro, Windows и macOS (в каталог dist/)
```

Чтобы приложение появилось в меню, а на панели задач была его иконка, зарегистрируйте ярлык для
текущего пользователя (пакеты делают это сами):

```bash
./scripts/install-desktop.sh     # ярлык в меню + иконки в тему
./scripts/install-desktop.sh --uninstall
```

Приложение — обычное framework-dependent .NET-приложение. Чтобы посмотреть интерфейс без телефона,
включите **демо-режим** в Настройках → Соединение (`Demo`).

### Установка из пакета

Готовые пакеты лежат в каталоге [dist](dist) этого репозитория. Пакет для Debian/Ubuntu/Linux Mint
называется **`adb-phone-explorer`**:

```bash
sudo apt install ./dist/adb-phone-explorer_1.0.2_amd64.deb   # установка (apt ставит локальный файл)
adb-phone-explorer                                           # запуск из терминала
apt policy adb-phone-explorer                                # установленная версия
sudo apt remove adb-phone-explorer                           # удаление
```

Manjaro/Arch: `sudo pacman -U dist/adb-phone-explorer-1.0.2-1-x86_64.pkg.tar.zst`.
Windows: запустите `ADBPhoneExplorer-1.0.2-win-x64-setup.exe` (установщик NSIS: ярлыки в меню
«Пуск» и на рабочем столе, деинсталлятор) либо распакуйте портативный
`ADBPhoneExplorer-1.0.2-win-x64.zip`.
macOS: распакуйте `ADBPhoneExplorer-1.0.2-osx-*.zip` и перетащите бандл `.app` в `/Applications`.
Все сборки самодостаточны (рантайм .NET внутри), но **`adb.exe` не входит ни в одну из них** — на
Windows скачайте Android SDK Platform-Tools (см. [Требования](#требования)), на Linux поставьте
пакет `adb`. Установщик для Windows собирается на Linux через NSIS (`makensis`); для `.msi` нужен
WiX на машине с Windows — на Linux он не работает.
Пакеты собираются командой `./package.sh`; версия берётся из `Directory.Build.props`.

### Подключение реального телефона

1. Включите на телефоне *Для разработчиков → Отладка по USB*.
2. Подключите телефон и разрешите запрос отладки на экране телефона.
3. `adb devices` должен показывать устройство в состоянии `device`.
4. В приложении: **Файл → Подключиться к телефону** (или `Ctrl+K`), либо выберите телефон из
   списка подключённых. Также поддерживается ADB по Wi-Fi (Настройки → Соединение → Wi-Fi).

---

## Скриншоты

| | |
|---|---|
| ![Контакты](docs/screenshots/main-contacts.png) | ![Вызовы](docs/screenshots/main-calls.png) |
| ![Сообщения](docs/screenshots/main-messages.png) | ![Календарь](docs/screenshots/main-events.png) |
| ![Обозреватель файлов](docs/screenshots/file-browser.png) | ![Карточка контакта](docs/screenshots/contact-card.png) |
| ![Редактор контакта](docs/screenshots/edit-contact.png) | ![Настройки](docs/screenshots/settings-connection.png) |

Полная галерея: [docs/screenshots](docs/screenshots).

---

## Языки

English, Русский, Deutsch, Ελληνικά переведены полностью. Español, Français, Italiano, Қазақша и
Српски содержат базовый перевод; отсутствующие строки показываются на английском.
Язык меняется в **Вид → Язык** или в настройках.

**Как добавить перевод.** Строки интерфейса лежат в `docs/i18n/*.json`; ключ — исходная
русская строка (она же резервный вариант). Отредактируйте JSON и перегенерируйте каталог:

```bash
python3 tools/i18n.py sync      # собрать новые ключи из кода, показать пробелы
python3 tools/i18n.py generate  # перегенерировать StringCatalog.g.cs
```

Комментарии в коде пишутся на английском.

## Что приложение делает с телефоном

Каждая операция — это команда `adb shell`, выполняемая через контент-провайдер Android
(`content://com.android.contacts`): без root и без установки приложений на телефон.

```bash
content query --uri content://com.android.contacts/raw_contacts
content query --uri content://com.android.contacts/data --where "mimetype IN (…)"
```

Читаются только нужные приложению mimetype (≈8 500 строк вместо всей таблицы `data` на реальном
телефоне), данные приходят порциями — список контактов наполняется по мере чтения.

## Ограничения

* Фото: некоторые прошивки (например, Samsung) не отдают BLOB через ADB — карточка это объясняет и
  предлагает «задать фото из файла» (отправляется через vCard).
* Запись в read-only аккаунты (Exchange) невозможна.
* MMS и двусторонняя синхронизация SMS/календаря не входят (только чтение этих таблиц).
* **Bluetooth не поддерживается и появится не скоро.** У ADB есть только два транспорта — USB и
  TCP/IP (Wi-Fi). Канала «ADB по Bluetooth» в Android нет: для него сначала нужен мост на телефоне
  (приложение-помощник либо Bluetooth-тетеринг/PAN и дальше обычный TCP/IP). Это идея из дальнего
  списка, а не ближайшая задача — используйте ADB по USB или по Wi-Fi
  (Настройки → Соединение → Wi-Fi).

## Что делать, если не работает

| Симптом | Причина / решение |
|---|---|
| «Устройство не найдено» | Кабель, отладка по USB; `adb devices` должен показывать `device` |
| `Permission Denial` для контактов | Редкие прошивки без доступа у `shell`; см. `docs/ANDROID_CONTENT_PROVIDER.md` |
| Большой список читается долго | Читать всю таблицу `data` медленно; приложение фильтрует по mimetype и читает порциями |
| «А по Bluetooth можно?» | Нет — у ADB нет транспорта Bluetooth; только USB или Wi-Fi ADB |
| Приложение зависло после пробуждения | Проверьте журнал системы: крах Cinnamon/muffin после выхода из S3 — проблема системы, не приложения |

## Лицензия

MIT — см. [LICENSE](LICENSE).

Разработчик: **Pavel Lobkov** — <https://linkedin.com/in/pavellobkov>
