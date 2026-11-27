using System.Text;
using ADBPhoneExplorer.Core.Android;
using ADBPhoneExplorer.Core.Localization;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.Core.ImportExport;

/// <summary>
/// Представление контакта текстом для буфера обмена: каждое поле на отдельной строке,
/// между записями — два переноса строки (как просил пользователь).
/// </summary>
public static class ContactTextFormatter
{
    /// <summary>Только ФИО.</summary>
    public static string Name(Contact contact) => contact.EffectiveDisplayName;

    /// <summary>
    /// Все данные контакта: имя, телефоны, e-mail, адреса, мессенджеры, организация,
    /// сайт, день рождения, заметки. Блоки разделены двумя переносами строки.
    /// </summary>
    public static string AllData(Contact contact)
    {
        var blocks = new List<string>();

        var name = contact.EffectiveDisplayName;
        if (name.Length > 0)
        {
            blocks.Add(Loc.T("Имя: {0}", name));
        }

        foreach (var phone in contact.Phones.Where(entry => !entry.IsEmpty))
        {
            var type = ContactsContract.PhoneType.DisplayName(phone.Type);
            blocks.Add(Loc.T("Телефон ({0}): {1}", type, phone.Number));
        }

        foreach (var email in contact.Emails.Where(entry => !entry.IsEmpty))
        {
            var type = ContactsContract.EmailType.DisplayName(email.Type);
            blocks.Add(Loc.T("E-mail ({0}): {1}", type, email.Address));
        }

        foreach (var address in contact.Addresses.Where(entry => !entry.IsEmpty))
        {
            var type = ContactsContract.AddressType.DisplayName(address.Type);
            var text = string.Join(", ", new[]
            {
                address.Street, address.City, address.Region, address.PostCode, address.Country
            }.Where(part => !string.IsNullOrWhiteSpace(part)));

            if (text.Length > 0)
            {
                blocks.Add(Loc.T("Адрес ({0}): {1}", type, text));
            }
        }

        foreach (var im in contact.Ims.Where(entry => !entry.IsEmpty))
        {
            var protocol = ContactsContract.ImProtocol.DisplayName(im.Protocol);
            blocks.Add(Loc.T("Мессенджер ({0}): {1}", protocol, im.Handle));
        }

        if (!string.IsNullOrWhiteSpace(contact.Organization))
        {
            blocks.Add(Loc.T("Организация: {0}", contact.Organization!));
        }

        if (!string.IsNullOrWhiteSpace(contact.JobTitle))
        {
            blocks.Add(Loc.T("Должность: {0}", contact.JobTitle!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Department))
        {
            blocks.Add(Loc.T("Отдел: {0}", contact.Department!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Website))
        {
            blocks.Add(Loc.T("Веб-сайт: {0}", contact.Website!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Birthday))
        {
            blocks.Add(Loc.T("День рождения: {0}", contact.Birthday!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Nickname))
        {
            blocks.Add(Loc.T("Прозвище: {0}", contact.Nickname!));
        }

        if (!string.IsNullOrWhiteSpace(contact.Note))
        {
            blocks.Add(Loc.T("Заметки: {0}", contact.Note!));
        }

        blocks.Add(Loc.T("Источник: {0}", contact.SourceDisplay));

        var builder = new StringBuilder();
        for (var index = 0; index < blocks.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(Environment.NewLine).Append(Environment.NewLine);
            }

            builder.Append(blocks[index]);
        }

        return builder.ToString();
    }
}
