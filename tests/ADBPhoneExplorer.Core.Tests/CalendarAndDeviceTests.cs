using ADBPhoneExplorer.Core.Models;
using ADBPhoneExplorer.Core.Services;
using ADBPhoneExplorer.Core.Simulation;
using Xunit;

namespace ADBPhoneExplorer.Core.Tests;

/// <summary>Calendar: adding an event to the phone and the list of calendars.</summary>
public class CalendarServiceTests : IAsyncLifetime
{
    private readonly SimulatedPhone _phone = new();
    private SimulatedShellTransport _transport = null!;

    public async Task InitializeAsync()
    {
        _transport = new SimulatedShellTransport(_phone, simulateLatency: false);
        await _transport.ConnectAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetCalendars_Returns_Writable_Calendar()
    {
        var service = new OrganizerService(_transport);

        var calendars = await service.GetCalendarsAsync();

        Assert.NotEmpty(calendars);
        Assert.Contains(calendars, item => item.IsWritable);
        Assert.All(calendars, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));
    }

    [Fact]
    public async Task CreateEvent_Adds_Event_To_Phone()
    {
        var service = new OrganizerService(_transport);
        var before = await service.GetEventsAsync();
        var start = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(11));
        var end = start.AddHours(1);

        var id = await service.CreateEventAsync(
            "Встреча (тест)", start, end, allDay: false, location: "Офис", description: "Проверка");

        Assert.True(id > 0);

        var after = await service.GetEventsAsync();
        Assert.Equal(before.Count + 1, after.Count);

        var created = after.Single(item => item.Id == id);
        Assert.Equal("Встреча (тест)", created.Title);
        Assert.Equal("Офис", created.Location);
        Assert.Equal(start.ToUnixTimeMilliseconds(), created.StartMillis);
        Assert.Equal(end.ToUnixTimeMilliseconds(), created.EndMillis);
        Assert.True(created.CalendarId > 0);
    }

    [Fact]
    public async Task CreateEvent_Uses_Given_Calendar()
    {
        var service = new OrganizerService(_transport);
        var calendars = await service.GetCalendarsAsync();
        var writable = calendars.First(item => item.IsWritable);

        var start = new DateTimeOffset(DateTime.Today.AddDays(2).AddHours(9));
        var id = await service.CreateEventAsync(
            "Событие в выбранном календаре", start, start.AddHours(2), calendarId: writable.Id);

        var created = (await service.GetEventsAsync()).Single(item => item.Id == id);
        Assert.Equal(writable.Id, created.CalendarId);
    }

    [Fact]
    public async Task CreateEvent_AllDay_Roundtrips_Flag()
    {
        var service = new OrganizerService(_transport);
        var start = new DateTimeOffset(DateTime.Today.AddDays(3));
        var id = await service.CreateEventAsync("Отпуск (тест)", start, start.AddDays(1), allDay: true);

        var created = (await service.GetEventsAsync()).Single(item => item.Id == id);
        Assert.True(created.AllDay);
    }

    [Fact]
    public async Task CreateEvent_Ends_At_Least_One_Hour_Later_When_Range_Is_Reversed()
    {
        var service = new OrganizerService(_transport);
        var start = new DateTimeOffset(DateTime.Today.AddDays(4).AddHours(15));
        var id = await service.CreateEventAsync("Короткое (тест)", start, start.AddMinutes(-30));

        var created = (await service.GetEventsAsync()).Single(item => item.Id == id);
        Assert.Equal(start.ToUnixTimeMilliseconds() + 3_600_000, created.EndMillis);
    }
}

/// <summary>Entering time from the keyboard in the event dialog.</summary>
public class TimeInputParserTests
{
    [Theory]
    [InlineData("09:30", 9, 30)]
    [InlineData("9:5", 9, 5)]
    [InlineData("9.30", 9, 30)]
    [InlineData("930", 9, 30)]
    [InlineData("0930", 9, 30)]
    [InlineData(" 21:00 ", 21, 0)]
    [InlineData("9", 9, 0)]
    [InlineData("0:00", 0, 0)]
    [InlineData("23:59", 23, 59)]
    public void Valid_Time_Is_Parsed(string text, int hours, int minutes)
    {
        Assert.True(TimeInputParser.TryParse(text, out var time));
        Assert.Equal(new TimeSpan(hours, minutes, 0), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("25:00")]
    [InlineData("12:60")]
    [InlineData("утро")]
    [InlineData("12345")]
    [InlineData("12:aa")]
    public void Invalid_Time_Is_Rejected(string? text)
    {
        Assert.False(TimeInputParser.TryParse(text, out _));
    }
}

/// <summary>Calendar event: local time and captions.</summary>
public class CalendarEventModelTests
{
    [Fact]
    public void Event_Start_Is_Local_And_Formatted()
    {
        var local = new DateTime(2025, 3, 14, 9, 30, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));

        var item = new CalendarEvent
        {
            Id = 1,
            Title = "Проверка",
            StartMillis = start.ToUnixTimeMilliseconds(),
            EndMillis = start.AddHours(1).ToUnixTimeMilliseconds()
        };

        Assert.NotNull(item.Start);
        Assert.Equal(9, item.Start!.Value.Hour);
        Assert.Equal(30, item.Start.Value.Minute);
        Assert.Equal("14.03.2025 09:30", item.WhenText);
    }
}

/// <summary>Call state from dumpsys telephony.registry.</summary>
public class CallStateTests
{
    [Fact]
    public void Idle_State_Is_Parsed()
    {
        var snapshot = CallControlService.ParseState("mCallState=0\nmCallIncomingNumber=\nmCallState=0");

        Assert.Equal(CallState.Idle, snapshot.State);
        Assert.False(snapshot.IsRinging);
        Assert.Null(snapshot.Number);
    }

    [Fact]
    public void Ringing_State_And_Number_Are_Parsed()
    {
        var snapshot = CallControlService.ParseState(
            "  mCallState=1\n  mCallIncomingNumber=+79161234567\n  mCallState=0\n  mCallIncomingNumber=");

        Assert.Equal(CallState.Ringing, snapshot.State);
        Assert.True(snapshot.IsRinging);
        Assert.Equal("+79161234567", snapshot.Number);
    }

    [Fact]
    public void OffHook_Is_Parsed()
    {
        var snapshot = CallControlService.ParseState("mCallState=2\nmCallIncomingNumber=");

        Assert.Equal(CallState.OffHook, snapshot.State);
    }

    [Fact]
    public void Garbage_Output_Is_Unknown()
    {
        var snapshot = CallControlService.ParseState("something else\nwithout values");

        Assert.Equal(CallState.Unknown, snapshot.State);
    }

    [Fact]
    public async Task Demo_Phone_Reports_Idle()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();
        var control = new CallControlService(transport);

        var snapshot = await control.ReadStateAsync();

        Assert.Equal(CallState.Idle, snapshot.State);
    }

    [Fact]
    public async Task Answer_And_HangUp_Commands_Reach_The_Phone()
    {
        var transport = new SimulatedShellTransport(new SimulatedPhone(), simulateLatency: false);
        await transport.ConnectAsync();
        var control = new CallControlService(transport);

        Assert.True(await control.AnswerAsync());
        Assert.True(await control.HangUpAsync());
    }
}
