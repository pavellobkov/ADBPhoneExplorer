using ADBPhoneExplorer.Core.Abstractions;
using ADBPhoneExplorer.Core.Android;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

public class ContentQueryParserTests
{
    private static readonly string[] Projection = { "_id", "display_name", "account_type" };

    [Fact]
    public void Parses_Simple_Rows()
    {
        var output = "Row: 0 _id=1, display_name=John Doe, account_type=com.google\n" +
                     "Row: 1 _id=2, display_name=Jane Roe, account_type=NULL";

        var rows = ContentQueryParser.Parse(output, Projection);

        Assert.Equal(2, rows.Count);
        Assert.Equal("1", rows[0]["_id"]);
        Assert.Equal("John Doe", rows[0]["display_name"]);
        Assert.Equal("com.google", rows[0]["account_type"]);
        Assert.Equal("2", rows[1]["_id"]);
        Assert.Null(rows[1]["account_type"]);
    }

    [Fact]
    public void Keeps_Commas_Inside_Values()
    {
        // «Doe, Jr.» — значение с запятой, из-за которого ломается наивный Split(", ").
        var output = "Row: 0 _id=7, display_name=Doe, Jr., account_type=NULL";

        var rows = ContentQueryParser.Parse(output, Projection);

        var row = Assert.Single(rows);
        Assert.Equal("Doe, Jr.", row["display_name"]);
        Assert.Null(row["account_type"]);
    }

    [Fact]
    public void Appends_Multiline_Values_To_Previous_Row()
    {
        var projection = new[] { "_id", "data1" };
        var output = "Row: 0 _id=1, data1=First line\nsecond line\nthird line";

        var rows = ContentQueryParser.Parse(output, projection);

        var row = Assert.Single(rows);
        Assert.Equal("First line\nsecond line\nthird line", row["data1"]);
    }

    [Fact]
    public void Handles_Crlf()
    {
        var output = "Row: 0 _id=1, display_name=Ivan Petrov, account_type=NULL\r\n" +
                     "Row: 1 _id=2, display_name=Maria, account_type=NULL\r\n";

        var rows = ContentQueryParser.Parse(output, Projection);

        Assert.Equal(2, rows.Count);
        Assert.Equal("Ivan Petrov", rows[0]["display_name"]);
        Assert.Equal("Maria", rows[1]["display_name"]);
    }

    [Fact]
    public void Auto_Detects_Columns_When_Projection_Unknown()
    {
        var output = "Row: 0 _id=3, title=Семья, notes=NULL, group_visible=1";

        var rows = ContentQueryParser.Parse(output);

        var row = Assert.Single(rows);
        Assert.Equal("3", row["_id"]);
        Assert.Equal("Семья", row["title"]);
        Assert.Null(row["notes"]);
        Assert.Equal("1", row["group_visible"]);
        Assert.True(row.GetBool("group_visible"));
    }

    [Fact]
    public void Auto_Detects_Columns_With_Comma_In_Value()
    {
        var output = "Row: 0 _id=9, street=ул. Ленина, 12, city=Москва";

        var rows = ContentQueryParser.Parse(output);

        var row = Assert.Single(rows);
        Assert.Equal("ул. Ленина, 12", row["street"]);
        Assert.Equal("Москва", row["city"]);
    }

    [Fact]
    public void Parses_Multi_Line_Value_With_Remaining_Columns_On_Continuation_Lines()
    {
        // Реальный формат Samsung: значение адреса содержит переводы строк,
        // поэтому остаток колонок оказывается на следующих физических строках.
        var projection = new[] { "_id", "raw_contact_id", "mimetype", "data1", "data2", "data3", "data4" };
        var output =
            "Row: 3 _id=690231, raw_contact_id=227273, mimetype=vnd.android.cursor.item/postal-address_v2, " +
            "data1=Nicou Pattichi 3071\n" +
            "Limassol\n" +
            "Σλοβακια, data2=2, data3=NULL, data4=Nicou Pattichi 3071\n" +
            "Row: 4 _id=690232, raw_contact_id=227273, mimetype=vnd.android.cursor.item/note, " +
            "data1=.δ.α.κγ. - μασαζ, data2=NULL, data3=NULL, data4=NULL";

        var rows = ContentQueryParser.Parse(output, projection);

        Assert.Equal(2, rows.Count);
        Assert.Equal("Nicou Pattichi 3071\nLimassol\nΣλοβακια", rows[0]["data1"]);
        Assert.Equal("2", rows[0]["data2"]);
        Assert.Null(rows[0]["data3"]);
        Assert.Equal("Nicou Pattichi 3071", rows[0]["data4"]);
        Assert.Equal(".δ.α.κγ. - μασαζ", rows[1]["data1"]);
    }

    [Fact]
    public void Missing_Columns_Do_Not_Break_Row_Parsing()
    {
        // Провайдер может вернуть меньше колонок, чем запрошено — ключи всё равно должны быть.
        var projection = new[] { "_id", "raw_contact_id", "data1", "data2", "data3" };
        var output = "Row: 0 _id=1, raw_contact_id=5, data1=value";

        var row = Assert.Single(ContentQueryParser.Parse(output, projection));

        Assert.Equal("1", row["_id"]);
        Assert.Equal("value", row["data1"]);
        Assert.Null(row["data2"]);
        Assert.Null(row["data3"]);
    }

    [Fact]
    public void Empty_Output_Yields_No_Rows()
    {
        Assert.Empty(ContentQueryParser.Parse(string.Empty, Projection));
        Assert.Empty(ContentQueryParser.Parse(null, Projection));
    }

    [Fact]
    public void Parses_Insert_Result_Uri()
    {
        Assert.Equal(17, ContentInsertResult.TryParseId("content://com.android.contacts/raw_contacts/17"));
        Assert.Equal(5, ContentInsertResult.TryParseId("content://com.android.contacts/data/5\n"));
        Assert.Null(ContentInsertResult.TryParseId("что-то пошло не так"));
    }

    [Fact]
    public void Parses_Affected_Row_Counters()
    {
        Assert.Equal(1, ContentAffectedRows.TryParse("Updated: 1"));
        Assert.Equal(0, ContentAffectedRows.TryParse("Deleted: 0"));
        Assert.Null(ContentAffectedRows.TryParse("Row: 0 _id=1"));
    }
}

public class ShellQuoteTests
{
    [Fact]
    public void Simple_Values_Are_Not_Quoted()
    {
        Assert.Equal("_id=5", ShellQuote.QuoteIfNeeded("_id=5"));
    }

    [Fact]
    public void Values_With_Spaces_Are_Quoted()
    {
        Assert.Equal("'Ivan Petrov'", ShellQuote.QuoteIfNeeded("Ivan Petrov"));
    }

    [Fact]
    public void Apostrophes_Are_Escaped()
    {
        Assert.Equal(@"'O'\''Brien'", ShellQuote.Quote("O'Brien"));
    }

    [Fact]
    public void Command_Is_Built_Readable()
    {
        var command = ShellQuote.Build("content", "query", "--uri", "content://com.android.contacts/raw_contacts");
        Assert.Equal("content query --uri content://com.android.contacts/raw_contacts", command);
    }

    [Fact]
    public void Sql_Literals_Double_Quotes()
    {
        Assert.Equal("'O''Brien'", ShellQuote.SqlString("O'Brien"));
        Assert.Equal("NULL", ShellQuote.SqlString(null));
    }
}

public class ContentCommandBuilderTests
{
    [Fact]
    public void Query_With_Projection_And_Where()
    {
        var command = ContentCommandBuilder.Query(
            ContactsContract.RawContactsUri,
            new[] { "_id", "display_name" },
            "deleted=0",
            "_id ASC");

        Assert.Equal(
            "content query --uri content://com.android.contacts/raw_contacts " +
            "--projection _id:display_name --where deleted=0 --sort '_id ASC'",
            command);
    }

    [Fact]
    public void Insert_Builds_Bind_Arguments()
    {
        var values = new Dictionary<string, ContentValue>
        {
            ["account_name"] = ContentValue.Str("ivan@example.com"),
            ["account_type"] = ContentValue.Str("com.google"),
            ["starred"] = ContentValue.Int(0)
        };

        var command = ContentCommandBuilder.Insert(ContactsContract.RawContactsUri, values);

        Assert.Equal(
            "content insert --uri content://com.android.contacts/raw_contacts " +
            "--bind account_name:s:ivan@example.com --bind account_type:s:com.google --bind starred:i:0",
            command);
    }

    [Fact]
    public void Update_Requires_Where()
    {
        Assert.Throws<ArgumentException>(() => ContentCommandBuilder.Update(
            ContactsContract.DataUri,
            new Dictionary<string, ContentValue> { ["data1"] = ContentValue.Str("x") },
            string.Empty));
    }

    [Fact]
    public void Update_With_Value_Containing_Spaces_Is_Quoted()
    {
        var command = ContentCommandBuilder.Update(
            ContactsContract.DataUri,
            new Dictionary<string, ContentValue> { ["data1"] = ContentValue.Str("Ivan Petrov") },
            ContentCommandBuilder.WhereId(12));

        Assert.Equal(
            "content update --uri content://com.android.contacts/data --bind 'data1:s:Ivan Petrov' --where _id=12",
            command);
    }

    [Fact]
    public void Delete_Uses_Where_Clause()
    {
        var command = ContentCommandBuilder.Delete(
            ContactsContract.RawContactsUri,
            ContentCommandBuilder.WhereId(3));

        Assert.Equal("content delete --uri content://com.android.contacts/raw_contacts --where _id=3", command);
    }

    [Fact]
    public void Where_By_Raw_Contact_And_Mimetype()
    {
        Assert.Equal("raw_contact_id=4 AND mimetype_id=7",
            ContentCommandBuilder.WhereRawContactAndMimetype(4, ContactsContract.MimetypeId.Phone));
    }
}

public class ShellResultTests
{
    [Fact]
    public void Success_When_ExitCode_Zero()
    {
        var result = new ShellResult("content query", "Row: 0 _id=1", 0);
        Assert.True(result.Success);
    }

    [Fact]
    public void Failure_When_Exception_In_Output()
    {
        var result = new ShellResult(
            "content insert",
            "Exception: java.lang.IllegalArgumentException: Unknown URL content://bad",
            1);
        Assert.False(result.Success);
    }

    [Fact]
    public void Failure_Detected_By_Text_When_ExitCode_Unknown()
    {
        var result = new ShellResult(
            "content query",
            "Error while accessing provider:com.android.contacts\njava.lang.SecurityException: Permission Denial");
        Assert.False(result.Success);
    }

    [Fact]
    public void Normal_Data_Is_Not_Mistaken_For_Error()
    {
        var result = new ShellResult(
            "content query",
            "Row: 0 _id=1, display_name=Ошибка Сергей, note=Error 404 not found in cache");
        Assert.True(result.Success);
    }
}
