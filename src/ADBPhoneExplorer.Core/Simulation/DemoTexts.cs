using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.Core.Simulation;

/// <summary>
/// Translations for the demo phone data: the simulator seeds Russian text, and this table
/// lets the demo look native in the interface language. English/German/Greek have real
/// translations; other languages fall back to English. Missing keys keep the Russian text.
/// </summary>
internal static class DemoTexts
{
    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.Ordinal)
    {
        ["en"] = BuildEnglish(),
        ["de"] = BuildGerman(),
        ["el"] = BuildGreek(),
    };

    /// <summary>Translations for the given language code (empty table when unknown).</summary>
    public static IReadOnlyDictionary<string, string> For(Language language)
    {
        var code = language.Code();
        if (Tables.TryGetValue(code, out var table))
        {
            return table;
        }

        return Tables.TryGetValue("en", out var english) && language != Language.Russian
            ? english
            : new Dictionary<string, string>();
    }

    /// <summary>Words that form full names ("Иван Петров") — translated word by word.</summary>
    public static IReadOnlyDictionary<string, string> ForWords(Language language) => For(language);

    private static Dictionary<string, string> From(params (string Ru, string Translation)[] pairs) =>
        pairs.ToDictionary(pair => pair.Ru, pair => pair.Translation, StringComparer.Ordinal);

    private static Dictionary<string, string> BuildEnglish() => From(
        ("Алексей", "Alexei"), ("Анастасия", "Anastasia"), ("Анна", "Anna"), ("Артём", "Artyom"),
        ("Вера", "Vera"), ("Виктор", "Victor"), ("Григорий", "Grigory"), ("Денис", "Denis"),
        ("Дмитрий", "Dmitry"), ("Елена", "Elena"), ("Иван", "Ivan"), ("Ирина", "Irina"),
        ("Ксения", "Xenia"), ("Людмила", "Lyudmila"), ("Максим", "Maxim"), ("Мария", "Maria"),
        ("Наталья", "Natalia"), ("Николай", "Nikolai"), ("Ольга", "Olga"), ("Павел", "Pavel"),
        ("Пётр", "Pyotr"), ("Роман", "Roman"), ("Светлана", "Svetlana"), ("Сергей", "Sergey"),
        ("Татьяна", "Tatiana"), ("Фёдор", "Fyodor"), ("Юлия", "Yulia"),
        ("Белова", "Belova"), ("Беляев", "Belyaev"), ("Волков", "Volkov"), ("Григорьев", "Grigoriev"),
        ("Дмитриев", "Dmitriev"), ("Егоров", "Egorov"), ("Ершова", "Ershova"), ("Зайцева", "Zaitseva"),
        ("Козлова", "Kozlova"), ("Комарова", "Komarova"), ("Кузнецов", "Kuznetsov"), ("Лебедев", "Lebedev"),
        ("Максимов", "Maximov"), ("Морозова", "Morozova"), ("Никитина", "Nikitina"), ("Новиков", "Novikov"),
        ("Орлов", "Orlov"), ("Павлова", "Pavlova"), ("Петров", "Petrov"), ("Родионова", "Rodionova"),
        ("Сидорова", "Sidorova"), ("Смирнова", "Smirnova"), ("Соколова", "Sokolova"), ("Соловьёв", "Solovyov"),
        ("Титов", "Titov"), ("Фёдорова", "Fedorova"),
        ("Друзья", "Friends"), ("Работа", "Work"), ("Семья", "Family"),
        ("Коллеги и партнёры", "Colleagues and partners"), ("Родственники", "Relatives"),
        ("ООО «Ромашка»", "Romashka LLC"), ("Институт физики", "Institute of Physics"),
        ("Кузнецов и Партнёры", "Kuznetsov and Partners"), ("Школа №1234", "School No. 1234"),
        ("Яндекс", "Yandex"), ("Клиника «Здоровье»", "Health Clinic"),
        ("Клиника «Улыбка»", "Smile Clinic"), ("Автосервис «Мотор»", "Motor Car Service"),
        ("Дизайн-студия «Пиксель»", "Pixel Design Studio"), ("СтройИнвест", "StroyInvest"),
        ("Библиотека им. Пушкина", "Pushkin Library"), ("Банк «Прогресс»", "Progress Bank"),
        ("Автошкола «Драйв»", "Drive Driving School"), ("Детский сад «Солнышко»", "Sunshine Kindergarten"),
        ("Дом культуры", "House of Culture"), ("Издательство «Слово»", "Slovo Publishing"),
        ("Маркетинг-агентство", "Marketing agency"), ("Ресторан «Ветер»", "Veter Restaurant"),
        ("Стоматология «Улыбка»", "Smile Dental Clinic"), ("Спортклуб «Атлет»", "Athlete Sports Club"),
        ("Северный порт", "Northern Port"), ("Турагентство «Полёт»", "Polyot Travel Agency"),
        ("Фермерское хозяйство", "Farm"),
        ("IT-поддержка", "IT support"), ("Агроном", "Agronomist"), ("Администратор", "Administrator"),
        ("Арт-директор", "Art director"), ("Библиотекарь", "Librarian"), ("Воспитатель", "Kindergarten teacher"),
        ("Врач-кардиолог", "Cardiologist"), ("Директор", "Director"), ("Инструктор", "Instructor"),
        ("Копирайтер", "Copywriter"), ("Логист", "Logistician"), ("Менеджер", "Manager"),
        ("Менеджер по туризму", "Travel manager"), ("Механик", "Mechanic"),
        ("Научный сотрудник", "Researcher"), ("Прораб", "Site manager"), ("Разработчик", "Developer"),
        ("Редактор", "Editor"), ("Системный администратор", "System administrator"), ("Стоматолог", "Dentist"),
        ("Тимлид проекта", "Project team lead"), ("Тренер", "Coach"), ("Учитель", "Teacher"),
        ("Фотограф", "Photographer"), ("Художественный руководитель", "Art director"), ("Юрист", "Lawyer"),
        ("Фриланс", "Freelance"),
        ("День рождения — 14 февраля", "Birthday — February 14"), ("Друг детства", "Childhood friend"),
        ("Договор аренды", "Lease agreement"), ("Запчасти на заказ", "Spare parts on order"),
        ("Коллега, встреча в среду", "Colleague, meeting on Wednesday"), ("Настройка VPN", "VPN setup"),
        ("Поставки овощей", "Vegetable deliveries"), ("Профиль Telegram", "Telegram profile"),
        ("Съёмка свадьбы 12 июня", "Wedding shoot on June 12"),
        ("Москва", "Moscow"), ("Санкт-Петербург", "Saint Petersburg"), ("Казань", "Kazan"),
        ("Екатеринбург", "Yekaterinburg"), ("Сочи", "Sochi"), ("Россия", "Russia"),
        ("Ленинградская обл.", "Leningrad Oblast"), ("Свердловская обл.", "Sverdlovsk Oblast"),
        ("Татарстан", "Tatarstan"),
        ("Невский пр., 88", "Nevsky Ave. 88"), ("пр. Мира, 101", "Mira Ave. 101"),
        ("ул. Гагарина, 4, кв. 15", "Gagarin St. 4, apt. 15"), ("ул. Ленина, 12", "Lenin St. 12"),
        ("Телеграм", "Telegram"), ("Вайбер", "Viber"),
        ("Привет! Встречаемся в 18:00 у метро.", "Hi! Let's meet at 18:00 by the metro."),
        ("Мама, я приеду в воскресенье.", "Mom, I'll come on Sunday."),
        ("Баланс: 540 руб. Пополните счёт до 1 числа.", "Balance: 540 RUB. Top up your account by the 1st."),
        ("Напоминание: созвон в 10:00.", "Reminder: call at 10:00."),
        ("Завтра в 9:00 практический экзамен.", "Tomorrow at 9:00 there is a driving exam."),
        ("Кино в субботу? 🍿", "Movie on Saturday? 🍿"),
        ("Спасибо, всё получилось!", "Thanks, it all worked out!"),
        ("Хорошо, договорились.", "Okay, deal."),
        ("Я на месте, жду тебя у входа.", "I'm here, waiting for you at the entrance."),
        ("Макеты готовы, посмотри пожалуйста.", "The mockups are ready, please take a look."),
        ("Документы отправил на почту.", "I sent the documents by e-mail."),
        ("Ключи оставил у консьержа.", "I left the keys with the concierge."),
        ("Пароль от Wi-Fi: router12345", "Wi-Fi password: router12345"),
        ("Столик на 20:00 подтверждён.", "Table at 20:00 confirmed."),
        ("Текст опубликован, проверь ленту.", "The post is published, check the feed."),
        ("День рождения Ивана", "Ivan's birthday"),
        ("Планирование спринта", "Sprint planning"),
        ("Созвон с командой", "Team call"),
        ("Локальный календарь", "Local calendar"),
        ("Заметки из демо-режима ADB Phone Explorer", "Notes from ADB Phone Explorer demo mode"),
        ("Документация Android", "Android documentation"),
        ("Хабр", "Habr"), ("Погода", "Weather"), ("Отпуск", "Vacation"),
        ("Офис, 3 этаж", "Office, 3rd floor"), ("Кафе «Лето»", "Summer Cafe"), ("Онлайн", "Online")
    );

    private static Dictionary<string, string> BuildGerman() => From(
        ("Алексей", "Alexej"), ("Анастасия", "Anastasia"), ("Анна", "Anna"), ("Артём", "Artjom"),
        ("Вера", "Vera"), ("Виктор", "Viktor"), ("Григорий", "Grigori"), ("Денис", "Dennis"),
        ("Дмитрий", "Dmitri"), ("Елена", "Jelena"), ("Иван", "Iwan"), ("Ирина", "Irina"),
        ("Ксения", "Xenia"), ("Людмила", "Ljudmila"), ("Максим", "Maxim"), ("Мария", "Maria"),
        ("Наталья", "Natalja"), ("Николай", "Nikolai"), ("Ольга", "Olga"), ("Павел", "Pawel"),
        ("Пётр", "Pjotr"), ("Роман", "Roman"), ("Светлана", "Swetlana"), ("Сергей", "Sergei"),
        ("Татьяна", "Tatjana"), ("Фёдор", "Fjodor"), ("Юлия", "Julia"),
        ("Белова", "Belowа"), ("Беляев", "Beljajew"), ("Волков", "Wolkow"), ("Григорьев", "Grigorjew"),
        ("Дмитриев", "Dmitrijew"), ("Егоров", "Jegorow"), ("Ершова", "Jerschowa"), ("Зайцева", "Saizewa"),
        ("Козлова", "Koslowa"), ("Комарова", "Komarowa"), ("Кузнецов", "Kusnezow"), ("Лебедев", "Lebedew"),
        ("Максимов", "Maximow"), ("Морозова", "Morosowa"), ("Никитина", "Nikitina"), ("Новиков", "Nowikow"),
        ("Орлов", "Orlow"), ("Павлова", "Pawlowa"), ("Петров", "Petrow"), ("Родионова", "Rodionowa"),
        ("Сидорова", "Sidorowa"), ("Смирнова", "Smirnowa"), ("Соколова", "Sokolowa"), ("Соловьёв", "Solowjow"),
        ("Титов", "Titow"), ("Фёдорова", "Fjodorowa"),
        ("Друзья", "Freunde"), ("Работа", "Arbeit"), ("Семья", "Familie"),
        ("Коллеги и партнёры", "Kollegen und Partner"), ("Родственники", "Verwandte"),
        ("ООО «Ромашка»", "GmbH „Romashka"), ("Институт физики", "Institut für Physik"),
        ("Кузнецов и Партнёры", "Kusnezow und Partner"), ("Школа №1234", "Schule Nr. 1234"),
        ("Яндекс", "Yandex"), ("Клиника «Здоровье»", "Klinik „Gesundheit"),
        ("Клиника «Улыбка»", "Klinik „Lächeln"), ("Автосервис «Мотор»", "Autoservice „Motor"),
        ("Дизайн-студия «Пиксель»", "Designstudio „Pixel"), ("СтройИнвест", "StroyInvest"),
        ("Библиотека им. Пушкина", "Puschkin-Bibliothek"), ("Банк «Прогресс»", "Bank „Progress"),
        ("Автошкола «Драйв»", "Fahrschule „Drive"), ("Детский сад «Солнышко»", "Kindergarten „Sonnenschein"),
        ("Дом культуры", "Kulturhaus"), ("Издательство «Слово»", "Verlag „Slovo"),
        ("Маркетинг-агентство", "Marketingagentur"), ("Ресторан «Ветер»", "Restaurant „Veter"),
        ("Стоматология «Улыбка»", "Zahnklinik „Lächeln"), ("Спортклуб «Атлет»", "Sportclub „Athlet"),
        ("Северный порт", "Nordhafen"), ("Турагентство «Полёт»", "Reisebüro „Poljot"),
        ("Фермерское хозяйство", "Bauernhof"),
        ("Москва", "Moskau"), ("Санкт-Петербург", "Sankt Petersburg"), ("Казань", "Kasan"),
        ("Екатеринбург", "Jekaterinburg"), ("Сочи", "Sotschi"), ("Россия", "Russland"),
        ("Ленинградская обл.", "Oblast Leningrad"), ("Свердловская обл.", "Oblast Swerdlowsk"),
        ("Татарстан", "Tatarstan"),
        ("Невский пр., 88", "Newski-Prospekt 88"), ("пр. Мира, 101", "Prospekt Mira 101"),
        ("ул. Гагарина, 4, кв. 15", "Gagarin-Straße 4, Whg. 15"), ("ул. Ленина, 12", "Lenin-Straße 12"),
        ("Телеграм", "Telegram"), ("Вайбер", "Viber"),
        ("Привет! Встречаемся в 18:00 у метро.", "Hallo! Treffen wir uns um 18:00 an der Metro."),
        ("Мама, я приеду в воскресенье.", "Mama, ich komme am Sonntag."),
        ("Баланс: 540 руб. Пополните счёт до 1 числа.", "Guthaben: 540 RUB. Bitte bis zum 1. aufladen."),
        ("Напоминание: созвон в 10:00.", "Erinnerung: Anruf um 10:00."),
        ("Завтра в 9:00 практический экзамен.", "Morgen um 9:00 ist die praktische Prüfung."),
        ("Кино в субботу? 🍿", "Kino am Samstag? 🍿"),
        ("Спасибо, всё получилось!", "Danke, es hat geklappt!"),
        ("Хорошо, договорились.", "Gut, abgemacht."),
        ("Я на месте, жду тебя у входа.", "Ich bin da und warte am Eingang."),
        ("Макеты готовы, посмотри пожалуйста.", "Die Entwürfe sind fertig, schau bitte."),
        ("Документы отправил на почту.", "Die Unterlagen habe ich per E-Mail geschickt."),
        ("Ключи оставил у консьержа.", "Die Schlüssel habe ich beim Concierge gelassen."),
        ("Пароль от Wi-Fi: router12345", "WLAN-Passwort: router12345"),
        ("Столик на 20:00 подтверждён.", "Tisch um 20:00 bestätigt."),
        ("Текст опубликован, проверь ленту.", "Der Beitrag ist online, schau in den Feed."),
        ("День рождения Ивана", "Iwans Geburtstag"),
        ("Планирование спринта", "Sprint-Planung"),
        ("Созвон с командой", "Team-Call"),
        ("Локальный календарь", "Lokaler Kalender"),
        ("Заметки из демо-режима ADB Phone Explorer", "Notizen aus dem ADB Phone Explorer Demo-Modus"),
        ("Документация Android", "Android-Dokumentation"),
        ("Хабр", "Habr"), ("Погода", "Wetter"), ("Отпуск", "Urlaub"),
        ("Офис, 3 этаж", "Büro, 3. Stock"), ("Кафе «Лето»", "Café „Sommer"), ("Онлайн", "Online")
    );

    private static Dictionary<string, string> BuildGreek() => From(
        ("Алексей", "Αλεξέι"), ("Анастасия", "Αναστασία"), ("Анна", "Άννα"), ("Артём", "Αρτιόμ"),
        ("Вера", "Βέρα"), ("Виктор", "Βίκτορας"), ("Григорий", "Γκριγκόρι"), ("Денис", "Ντένις"),
        ("Дмитрий", "Ντμίτρι"), ("Елена", "Ελένα"), ("Иван", "Ιβάν"), ("Ирина", "Ιρίνα"),
        ("Ксения", "Ξένια"), ("Людмила", "Λουντμίλα"), ("Максим", "Μαξίμ"), ("Мария", "Μαρία"),
        ("Наталья", "Νατάλια"), ("Николай", "Νικολάι"), ("Ольга", "Όλγα"), ("Павел", "Πάβελ"),
        ("Пётр", "Πιότρ"), ("Роман", "Ρόμαν"), ("Светлана", "Σβετλάνα"), ("Сергей", "Σεργκέι"),
        ("Татьяна", "Τατιάνα"), ("Фёдор", "Φιόντορ"), ("Юлия", "Γιούλια"),
        ("Белова", "Μπέλοβα"), ("Беляев", "Μπελιάεφ"), ("Волков", "Βόλκοφ"), ("Григорьев", "Γκριγκόριεφ"),
        ("Дмитриев", "Ντμίτριεφ"), ("Егоров", "Γιεγκόροφ"), ("Ершова", "Γιερσόβα"), ("Зайцева", "Ζάιτσεβα"),
        ("Козлова", "Κοζλόβα"), ("Комарова", "Κομαρόβα"), ("Кузнецов", "Κουζνετσόφ"), ("Лебедев", "Λεμπέντεφ"),
        ("Максимов", "Μαξίμοφ"), ("Морозова", "Μοροζόβα"), ("Никитина", "Νικίτινα"), ("Новиков", "Νόβικοφ"),
        ("Орлов", "Ορλόφ"), ("Павлова", "Πάβλοβα"), ("Петров", "Πετρόφ"), ("Родионова", "Ροντιόνοβα"),
        ("Сидорова", "Σιδόροβα"), ("Смирнова", "Σμίρνοβα"), ("Соколова", "Σοκόλοβα"), ("Соловьёв", "Σολοβιόφ"),
        ("Титов", "Τίτοφ"), ("Фёдорова", "Φιοντόροβα"),
        ("Друзья", "Φίλοι"), ("Работа", "Δουλειά"), ("Семья", "Οικογένεια"),
        ("Коллеги и партнёры", "Συνάδελφοι και συνεργάτες"), ("Родственники", "Συγγενείς"),
        ("ООО «Ромашка»", "Romashka LLC"), ("Институт физики", "Ινστιτούτο Φυσικής"),
        ("Кузнецов и Партнёры", "Kuznetsov and Partners"), ("Школа №1234", "Σχολείο αρ. 1234"),
        ("Яндекс", "Yandex"), ("Клиника «Здоровье»", "Κλινική „Υγεία"),
        ("Клиника «Улыбка»", "Κλινική „Χαμόγελο"), ("Автосервис «Мотор»", "Συνεργείο „Μοτέρ"),
        ("Дизайн-студия «Пиксель»", "Στούντιο σχεδίασης „Πίξελ"), ("СтройИнвест", "StroyInvest"),
        ("Библиотека им. Пушкина", "Βιβλιοθήκη Πούσκιν"), ("Банк «Прогресс»", "Τράπεζα „Πρόοδος"),
        ("Автошкола «Драйв»", "Σχολή οδήγησης „Drive"), ("Детский сад «Солнышко»", "Νηπιαγωγείο „Ήλιος"),
        ("Дом культуры", "Πολιτιστικό κέντρο"), ("Издательство «Слово»", "Εκδόσεις „Σλόβο"),
        ("Маркетинг-агентство", "Γραφείο μάρκετινγκ"), ("Ресторан «Ветер»", "Εστιατόριο „Βέτερ"),
        ("Стоматология «Улыбка»", "Οδοντιατρείο „Χαμόγελο"), ("Спортклуб «Αтлет»", "Αθλητικός σύλλογος „Αθλητής"),
        ("Северный порт", "Βόρειο λιμάνι"), ("Турагентство «Полёт»", "Ταξιδιωτικό γραφείο „Πολιότ"),
        ("Фермерское хозяйство", "Αγρόκτημα"),
        ("Москва", "Μόσχα"), ("Санкт-Петербург", "Αγία Πετρούπολη"), ("Казань", "Καζάν"),
        ("Екатеринбург", "Γεκατερίνμπουργκ"), ("Сочи", "Σότσι"), ("Россия", "Ρωσία"),
        ("Ленинградская обл.", "Περιφέρεια Λένινγκραντ"), ("Свердловская обл.", "Περιφέρεια Σβερντλόφσκ"),
        ("Татарстан", "Ταταρστάν"),
        ("Невский пр., 88", "Λεωφ. Νιέφσκι 88"), ("пр. Мира, 101", "Λεωφ. Μίρα 101"),
        ("ул. Гагарина, 4, кв. 15", "Οδός Γκαγκάριν 4, διαμ. 15"), ("ул. Ленина, 12", "Οδός Λένιν 12"),
        ("Телеграм", "Telegram"), ("Вайбер", "Viber"),
        ("Привет! Встречаемся в 18:00 у метро.", "Γεια! Συναντιόμαστε στις 18:00 στο μετρό."),
        ("Мама, я приеду в воскресенье.", "Μαμά, θα έρθω την Κυριακή."),
        ("Баланс: 540 руб. Пополните счёт до 1 числа.", "Υπόλοιπο: 540 RUB. Ανεφοδιάστε έως την 1η."),
        ("Напоминание: созвон в 10:00.", "Υπενθύμιση: κλήση στις 10:00."),
        ("Завтра в 9:00 практический экзамен.", "Αύριο στις 9:00 η πρακτική εξέταση."),
        ("Кино в субботу? 🍿", "Σινεμά το Σάββατο; 🍿"),
        ("Спасибо, всё получилось!", "Ευχαριστώ, όλα πήγαν καλά!"),
        ("Хорошо, договорились.", "Εντάξει, συμφωνήσαμε."),
        ("Я на месте, жду тебя у входа.", "Είμαι εδώ, σε περιμένω στην είσοδο."),
        ("Макеты готовы, посмотри пожалуйста.", "Τα σχέδια είναι έτοιμα, ρίξε μια ματιά."),
        ("Документы отправил на почту.", "Έστειλα τα έγγραφα με email."),
        ("Ключи оставил у консьержа.", "Άφησα τα κλειδιά στον θυρωρό."),
        ("Пароль от Wi-Fi: router12345", "Κωδικός Wi-Fi: router12345"),
        ("Столик на 20:00 подтверждён.", "Τραπέζι στις 20:00 επιβεβαιώθηκε."),
        ("Текст опубликован, проверь ленту.", "Η δημοσίευση βγήκε, δες το feed."),
        ("День рождения Ивана", "Τα γενέθλια του Ιβάν"),
        ("Планирование спринта", "Σχεδιασμός sprint"),
        ("Созвон с командой", "Κλήση με την ομάδα"),
        ("Локальный календарь", "Τοπικό ημερολόγιο"),
        ("Заметки из демо-режима ADB Phone Explorer", "Σημειώσεις από τη λειτουργία επίδειξης"),
        ("Документация Android", "Τεκμηρίωση Android"),
        ("Хабр", "Habr"), ("Погода", "Καιρός"), ("Отпуск", "Διακοπές"),
        ("Офис, 3 этаж", "Γραφείο, 3ος όροφος"), ("Кафе «Лето»", "Καφέ „Καλοκαίρι"), ("Онлайн", "Online")
    );
}
