# Контент-провайдер контактов Android: что именно отправляет клиент

Документ описывает структуру таблиц, которую использует ADB Phone Explorer, и точные
shell-команды, которые формируются для каждой операции. Всё основано на
`ContactsContract` (AOSP) и утилите `content` из `/system/bin`.

---

## 1. Две таблицы вместо одной

Провайдер `com.android.providers.contacts` не хранит «контакт» одной строкой. Есть:

### `raw_contacts` — «сырой» контакт

Одна строка = контакт в конкретном аккаунте (Google, локальный аккаунт телефона, WhatsApp, SIM).

| Колонка | Смысл |
|---|---|
| `_id` | первичный ключ; используется как `raw_contact_id` в `data` |
| `contact_id` | id агрегированного контакта (несколько raw_contacts могут склеиваться в один) |
| `display_name` | имя для показа; провайдер **пересчитывает** его сам при изменении строки имени |
| `account_name`, `account_type` | аккаунт; `NULL`/`NULL` — локальные контакты телефона |
| `deleted` | 1 — контакт помечен удалённым |
| `starred` | «избранный» |

### `data` — все поля всех контактов

Одна строка = одно поле (телефон, e-mail, имя, адрес, заметка…). Тип поля задаётся `mimetype`.

| Колонка | Смысл |
|---|---|
| `_id` | первичный ключ строки (именно его используют `content update/delete`) |
| `raw_contact_id` | ссылка на `raw_contacts._id` |
| `contact_id` | ссылка на агрегированный контакт |
| `mimetype` | тип данных, см. таблицу ниже |
| `mimetype_id` | числовой id типа (константы стабильны во всех версиях Android) |
| `data1` … `data15` | значения, смысл зависит от `mimetype` |
| `data_version`, `is_primary`, `is_super_primary` | служебные |

### `groups` — группы контактов

`_id`, `title`, `notes`, `account_name`, `account_type`, `group_visible`.

---

## 2. Карта `mimetype` → поля

| mimetype | id | data1 | data2 | data3 | data4 | data5 | data6 | data7…data10 |
|---|---|---|---|---|---|---|---|---|
| `vnd.android.cursor.item/name` | 5 | имя | фамилия | отчество | отображаемое имя | приставка | суффикс | — |
| `vnd.android.cursor.item/phone_v2` | 7 | номер | тип | метка | нормализованный номер | — | — | — |
| `vnd.android.cursor.item/email_v2` | 1 | адрес | тип | метка | — | — | — | — |
| `vnd.android.cursor.item/postal-address_v2` | 8 | форматированный | тип | метка | улица | а/я | район | город / регион / индекс / страна (data7…data10) |
| `vnd.android.cursor.item/im` | 2 | идентификатор | тип | метка | — | протокол | свой протокол | — |
| `vnd.android.cursor.item/organization` | 6 | организация | — | тип | должность | отдел | — | — |
| `vnd.android.cursor.item/note` | 4 | текст | — | — | — | — | — | — |
| `vnd.android.cursor.item/nickname` | 3 | прозвище | тип | — | — | — | — | — |
| `vnd.android.cursor.item/website` | 11 | адрес | тип | — | — | — | — | — |
| `vnd.android.cursor.item/event` | 12 | дата `yyyy-MM-dd` | тип (3 — день рождения) | — | — | — | — | — |
| `vnd.android.cursor.item/group_membership` | 9 | id группы | — | — | — | — | — | — |

Типы телефонов (`data2`): 1 домашний, 2 мобильный, 3 рабочий, 4 факс, 5 факс (дом), 6 пейджер,
7 другой, 10 компания, 12 основной, 17 мобильный (работа), 20 MMS.
Типы e-mail (`data2`): 1 личный, 2 рабочий, 3 другой, 4 мобильный.
Типы адреса: 1 домашний, 2 рабочий, 3 другой.

---

## 2.1. Аккаунты и «откуда контакт»

`raw_contacts.account_type` показывает источник записи. На практике (проверено на Samsung):

| account_type | Что это | Записная книжка? |
|---|---|---|
| `vnd.sec.contact.phone` | адресная книга Samsung | да |
| `NULL` / `com.android.contacts.local` | локальные контакты | да |
| `vnd.sec.contact.sim` | контакты SIM | да |
| `com.google`, `com.android.exchange` | облачные книги, синхронизированные в телефон | да |
| `org.telegram.messenger` | Telegram | нет |
| `com.whatsapp` | WhatsApp | нет |
| `com.viber.voip` | Viber | нет |
| `com.google.android.apps.tachyon` | Google Meet | нет |

Приложение по умолчанию загружает только записи «да» (как MyPhoneExplorer: сначала телефонная
книжка, остальное — по желанию). Галочка «Показывать контакты из приложений» снимает фильтр.

## 2.2. Склейка контактов (contact_id)

Android объединяет несколько `raw_contacts` в один контакт с общим `contact_id`
(например: номер из телефонной книги + профиль Telegram для того же человека).
Клиент группирует записи по `contact_id`, объединяет поля, убирает повторы телефонов и
адресов, а в качестве основной записи (`raw_contact_id` для новых полей) берёт локальную.
Удаление агрегированного контакта выполняется по всем его `raw_contacts`.

## 2.3. Особенности прошивок (проверено на Samsung SM-A125F, Android 12)

| Что | AOSP | Samsung (и подобные) | Как обходит клиент |
|---|---|---|---|
| `content insert` | печатает URI новой строки | **ничего не печатает** | после вставки ищет строки с `_id > известного максимума` |
| колонка `mimetype_id` | есть в `data` | **`Invalid column mimetype_id`** | все запросы по строковому `mimetype`, `mimetype_id` в `--bind` не передаётся |
| поля имени | data1 — имя, data2 — фамилия, data3 — отчество, data4 — полное имя | **data1 — полное имя, data2 — имя, data3 — фамилия**, data4 пустой | раскладка определяется автоматически по уже существующим контактам (голосование) и применяется при записи |
| события (день рождения) | `vnd.android.cursor.item/event` | `vnd.android.cursor.item/contact_event` | оба варианта распознаются |
| чтение BLOB (фото) | `content read --uri .../data/<id>` | **`FileNotFoundException: No files supported by provider`** | показываются инициалы + пояснение; фото можно задать из файла (vCard-импорт), скачанные фото кешируются локально |
| имя в журнале вызовов | `cached_name` | **`Invalid column cached_name`** | используется `name` (`CallLog.Calls.CACHED_NAME = "name"`), при отказе — минимальная проекция |
| значения с двоеточием в `--bind` | принимаются | **`[ERROR] Binding not well formed`** (при этом **код возврата 0**!) | ошибка распознаётся по тексту; поле пропускается, остальные поля сохраняются, пользователь видит понятное сообщение |

Примеры команд Samsung, которые **не работают**: `content query --projection _id:mimetype_id`,
`content read --uri content://com.android.contacts/data/<id>`, `content read --uri .../contacts/<id>/photo`,
`content update --bind data1:s:10:30` (двоеточие в значении).

**Важно про коды возврата:** при ошибке разбора аргументов Samsung печатает
`[ERROR] Binding not well formed: …` и `usage: adb shell content …`, но возвращает **0**.
Поэтому клиент проверяет не только код возврата, но и текст вывода
(`ShellResult.LooksLikeFatalToolError`) — иначе ошибка выглядела бы успешным сохранением.

## 3. Команды, которые формирует клиент

Все значения экранируются для `sh`: `'значение'`, внутренние кавычки — `'\''`.
К команде дописывается `; echo __MPE_RC__$?` для получения кода возврата, маркер вырезается из вывода.

### Чтение списка контактов (2 запроса)

```bash
content query --uri content://com.android.contacts/raw_contacts \
  --projection _id:contact_id:display_name:account_name:account_type:starred:deleted \
  --where deleted=0

content query --uri content://com.android.contacts/data \
  --projection _id:raw_contact_id:mimetype:data1:data2:data3:data4:data5:data6:data7:data8:data9:data10
```

Первый запрос даёт список контактов, второй — все их поля; строки склеиваются по `raw_contact_id`.
Строки с `mimetype_id` = 10 (фото) в проекцию не попадают, поэтому в память не тянутся blobs.

Вывод утилиты `content` выглядит так (его разбирает `ContentQueryParser`):

```
Row: 0 _id=1, display_name=Иван Петров, account_type=NULL
Row: 1 _id=2, display_name=Мария Сидорова, account_type=com.google
```

Особенности разбора: значения могут содержать `, `; `NULL` печатается словом; многострочные
заметки дают строки, не начинающиеся с `Row:`; в конце строк — CR из pty.

### Создание контакта

```bash
# 1. строкa в raw_contacts; account_* не передаём для локального контакта (будут NULL)
content insert --uri content://com.android.contacts/raw_contacts --bind starred:i:0
#    Ответ: content://com.android.contacts/raw_contacts/137

# 2. имя
content insert --uri content://com.android.contacts/data \
  --bind raw_contact_id:i:137 --bind mimetype:s:vnd.android.cursor.item/name --bind mimetype_id:i:5 \
  --bind 'data1:s:Иван' --bind 'data2:s:Петров' --bind 'data4:s:Иван Петров'

# 3. телефоны (столько команд, сколько номеров)
content insert --uri content://com.android.contacts/data \
  --bind raw_contact_id:i:137 --bind mimetype:s:vnd.android.cursor.item/phone_v2 --bind mimetype_id:i:7 \
  --bind 'data1:s:+7 916 123-45-67' --bind data2:i:2 --bind 'data3:s:' --bind 'data4:s:+79161234567'

# 4. e-mail, адрес, заметка, день рождения — аналогично своим mimetype
```

`_id` нового контакта берётся из ответа `content insert` (URI с номером), поэтому второй запрос
«найти последний id» не нужен. Если прошивка ответ не печатает — клиент сообщает об ошибке
и показывает ответ утилиты.

### Изменение поля

```bash
# имя
content update --uri content://com.android.contacts/data \
  --bind 'data1:s:Иван' --bind 'data4:s:Иван Петров' --where _id=4211

# номер
content update --uri content://com.android.contacts/data \
  --bind 'data1:s:+7 906 000-00-00' --bind 'data4:s:+79060000000' --where _id=4212

# «избранное» — в raw_contacts
content update --uri content://com.android.contacts/raw_contacts --bind starred:i:1 --where _id=137
```

Каждое поле — отдельная строка `data`, у клиента в модели есть `DataId`. Клиент делает
`UPDATE` существующей строки (не создаёт новую), поэтому история и синхронизация
аккаунта не ломаются.

### Добавление нового телефона к существующему контакту

```bash
content insert --uri content://com.android.contacts/data \
  --bind raw_contact_id:i:137 --bind mimetype:s:vnd.android.cursor.item/phone_v2 \
  --bind mimetype_id:i:7 --bind 'data1:s:+7 495 111-22-33' --bind data2:i:3
```

### Удаление поля и удаление контакта

```bash
content delete --uri content://com.android.contacts/data --where _id=4212
content delete --uri content://com.android.contacts/raw_contacts --where _id=137
```

Удаление `raw_contacts` каскадно удаляет все строки `data` этого контакта (это делает провайдер).

### Учётная запись для новых контактов

`account_name/account_type` зависят от прошивки. Клиент не угадывает: он читает существующие
`raw_contacts` (`--projection account_name:account_type`), группирует и выбирает локальный аккаунт
(`NULL/NULL`, `vnd.sec.contact.phone`, `com.android.contacts.local`, `*.local`), а если такого нет —
самый массовый (обычно Google). Приоритет можно переопределить в окне редактирования.

---

## 4. Фото контактов (data15)

`data15` — BLOB, и передать его аргументом `--bind` невозможно (строка команды не для двоичных
данных). Поэтому работа с фото построена на файлах:

```bash
# чтение: content read пишет BLOB в файл на телефоне, затем файл забирается по ADB
content read --uri content://com.android.contacts/data/12345 > /sdcard/Download/mpe_photo.bin
adb pull /sdcard/Download/mpe_photo.bin photo.png
adb shell rm -f /sdcard/Download/mpe_photo.bin

# запись: vCard с встроенным PHOTO и импорт системным приложением контактов
adb push photo.vcf /sdcard/Download/mpe_photo.vcf
am start -a android.intent.action.VIEW -d file:///sdcard/Download/mpe_photo.vcf -t text/x-vcard
```

После `am start` пользователь подтверждает импорт в приложении контактов — Android сам сохраняет
снимок в `data15`. Прямая запись BLOB через `content update` невозможна без root или отдельного
приложения на телефоне.

## 5. SMS и календарь

* SMS: чтение и запись через `content://sms` (`address`, `body`, `type`, `date`, `read`).
  Экспорт — JSON, импорт — последовательность `content insert` в `content://sms`.
* Календарь: чтение `content://com.android.calendar/events`, запись — `content insert` с
  `calendar_id`, `dtstart`, `dtend`, `allDay`, `eventTimezone`. Список календарей берётся из
  `content://com.android.calendar/calendars`, выбирается доступный для записи
  (`calendar_access_level`).
* Экспорт календаря — формат iCalendar (`.ics`), импорт разбирает `VEVENT`.

## 6. Почему не `content://com.android.contacts/contacts`

Агрегированный вид `contacts` объединяет несколько `raw_contacts` (например, телефон из SIM и
профиль Google) и не предназначен для прямой записи: insert/update в него либо запрещены, либо
приводят к дубликатам. Поэтому клиент работает с `raw_contacts` + `data` — это то же, что делает
штатное приложение «Контакты» под капотом.

## 6.1. Отправка SMS «сразу»

`am start -a android.intent.action.SENDTO` открывает окно сообщения (это черновик), а `content insert`
в `content://sms` только сохраняет запись и ничего не отправляет. Без root и без приложения
с разрешением `SEND_SMS` отправить сообщение из shell нельзя, поэтому используется автоматизация
интерфейса:

```bash
# 1. открыть композер с готовым текстом
am start -a android.intent.action.SENDTO -d sms:+79001234567 --es sms_body 'Текст' --ez exit_on_sent true

# 2. найти кнопку отправки (resource-id содержит send + button, либо подпись ровно «Отправить»)
uiautomator dump /sdcard/mpe_ui.xml
#    <node resource-id="com.samsung.android.messaging:id/send_button" content-desc="Отправить" bounds="[626,1420][697,1465]">

# 3. нажать её и проверить результат
input tap 661 1442
content query --uri content://sms --where type=2   # появилось ли исходящее сообщение
```

Режим проверки (`ProbeAsync`) находит кнопку и возвращает координаты, ничего не отправляя —
на Samsung SM-A125F найдено `(661, 873)`/`(661, 1442)` в зависимости от состояния окна.

## 6.2. Обозреватель файлов

Каталоги читаются синхронизационным протоколом ADB (`SyncService.GetDirectoryListingAsync`),
файлы копируются им же (`adb push`/`adb pull`), удаление и создание папок — командами
`rm -rf` и `mkdir -p` в shell.

## 7. Права и версии Android

* Все операции выполняет пользователь `shell` (uid 2000). На подавляющем большинстве прошивок
  ему выданы `READ_CONTACTS`/`WRITE_CONTACTS`, поэтому root не нужен.
* Android 6+ не мешает: разрешения касаются приложений, а `shell` — системный пользователь.
* На Android 11+ ужесточён доступ к «пакету контактов» для сторонних приложений, но `shell`
  идёт через `content`-утилиту, которая работает в его контексте.
* Если провайдер отвечает `Permission Denial`, приложение показывает текст ошибки в диалоге
  и в журнале shell-команд.

## 8. Ограничения протокола, которые учтены в коде

1. **Legacy shell не возвращает код выхода** → используется маркер `__MPE_RC__` + эвристика по
   тексту (`Exception`, `Error while accessing provider`, `Permission Denial`…).
2. **Команда уходит в `sh -c`** → все аргументы экранируются.
3. **Ограничение длины команды** (1024 байта в старом протоколе) → константа
   `ShellQuote.MaxSafeCommandLength` и разбиение длинных значений.
4. **`content query` не поддерживает LIMIT** → клиент читает данные и ограничивает выборку сам.
5. **Значения с запятыми ломают «наивный» разбор** → парсер учитывает имена колонок из projection.
