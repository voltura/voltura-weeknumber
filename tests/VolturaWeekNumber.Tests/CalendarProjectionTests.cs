using VolturaWeekNumber.Features.Calendar;
using Xunit;

namespace VolturaWeekNumber.Tests;

public sealed class CalendarProjectionTests
{
    private static readonly DateOnly First = new(2026, 9, 14);
    private static readonly DateOnly Last = new(2026, 9, 20);

    private static string Event(string fields, string start = ":20260914T090000", string uid = "team") =>
        $"BEGIN:VEVENT\nUID:{uid}\nDTSTART{start}\n{fields}\nEND:VEVENT";

    private static ImportedCalendar Parse(string components) =>
        CalendarImport.Parse(CalendarImportTests.Calendar(components), "test.ics");

    private static IReadOnlyList<ImportedOccurrence> Events(string components) =>
        CalendarImport.Query(Parse(components), First, Last, TimeZoneInfo.Utc, TestContext.Current.CancellationToken);

    [Fact]
    public void EmptyLegacyCalendarNameFallsBackToStandardName()
    {
        var calendar = CalendarImportTests.Calendar(CalendarImportTests.Meeting)
            .Replace("X-WR-CALNAME:Team", "X-WR-CALNAME: \r\nNAME:Actual name", StringComparison.Ordinal);

        Assert.Equal("Actual name", CalendarImport.Parse(calendar, "opaque-feed.ics").Name);
    }

    [Fact]
    public void CancellationNoticeCannotReplaceASnapshotAsAnActiveAppointment() =>
        Assert.Throws<InvalidDataException>(() => Parse("METHOD:CANCEL\n" + CalendarImportTests.Meeting));

    [Fact]
    public void CancellationStatusIgnoresCaseIncludingAnExceptionWithoutStart()
    {
        var series = Event("RRULE:FREQ=DAILY;COUNT=3") +
            "\nBEGIN:VEVENT\nUID:team\nRECURRENCE-ID:20260915T090000\nSTATUS:Cancelled\nEND:VEVENT";

        Assert.Empty(Events(Event("STATUS:cancelled")));
        Assert.Equal([14, 16], Events(series).Select(item => item.Start.Day));
    }

    [Fact]
    public void ConflictingDurationAndEndDoNotSilentlyShortenAnEvent() =>
        Assert.Throws<InvalidDataException>(() => Parse(Event("DURATION:PT2H\nDTEND:20260916T090000")));

    [Theory]
    [InlineData("DTSTART:20260917T090000")]
    [InlineData("DTEND:20260916T090000\ndtend:20260917T090000")]
    [InlineData("DURATION:PT2H\nDURATION:PT3H")]
    [InlineData("UID:different")]
    public void ConflictingSingleValuePropertiesAreRejected(string fields) =>
        Assert.Throws<InvalidDataException>(() => Parse(Event(fields)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HigherSequenceSupersedesAnOlderRevisionInEitherFileOrder(bool latestFirst)
    {
        var original = Event("SUMMARY:Original\nSEQUENCE:1");
        var update = Event("SUMMARY:Updated\nSEQUENCE:2", ":20260916T120000");
        var item = Assert.Single(Events(latestFirst
            ? update + "\n" + original
            : original + "\n" + update));

        Assert.Equal("Updated", item.Title);
        Assert.Equal(16, item.Start.Day);
    }

    [Fact]
    public void RecurringTasksDoNotUseUpTheEventLimit()
    {
        const string task = "\nBEGIN:VTODO\nUID:todo\nDTSTART:20260914T000000\nRRULE:FREQ=SECONDLY;COUNT=10001\nEND:VTODO";

        Assert.Equal("Planning", Assert.Single(Events(CalendarImportTests.Meeting + task)).Title);
    }

    [Fact]
    public void CancelledSeriesCannotSuppressOtherAppointments()
    {
        var series = Event("STATUS:CANCELLED\nRRULE:FREQ=SECONDLY", ":20100101T090000");

        Assert.Equal("Planning", Assert.Single(Events(series + "\n" + CalendarImportTests.Meeting)).Title);
    }

    [Theory]
    [InlineData(";TZID=Europe/Stockholm:20260914T090000", ":20260916T070000Z")]
    [InlineData(":20260914T070000Z", ";TZID=Europe/Stockholm:20260916T090000")]
    public void OverridesMatchTheOriginalInstantEvenWhenExpressedInAnotherZone(string start, string recurrenceId)
    {
        var series = Event("RRULE:FREQ=DAILY;COUNT=4", start);
        var move = Event("RECURRENCE-ID" + recurrenceId + "\nSUMMARY:Moved", ":20260915T110000Z");
        var cancellation = $"BEGIN:VEVENT\nUID:team\nRECURRENCE-ID{recurrenceId}\nSTATUS:CANCELLED\nEND:VEVENT";
        var changed = Events(series + "\n" + move);

        Assert.Equal(4, changed.Count);
        Assert.Contains(changed, item => item.Title == "Moved");
        Assert.DoesNotContain(changed, item => item.Start.Day == 16);
        Assert.DoesNotContain(Events(series + "\n" + cancellation), item => item.Start.Day == 16);
    }

    [Fact]
    public void RepeatedInstantFromAdditionalDatesAppearsOnceWithItsExplicitDuration()
    {
        var series = Event("RRULE:FREQ=DAILY;COUNT=4\nDURATION:PT1H\nRDATE;VALUE=PERIOD:20260916T070000Z/20260916T083000Z",
            ";TZID=Europe/Stockholm:20260914T090000");
        var items = Events(series);

        Assert.Equal(4, items.Count);

        var longer = Assert.Single(items, item => item.Start.Day == 16);

        Assert.Equal(TimeSpan.FromMinutes(90), longer.End - longer.Start);
    }

    [Fact]
    public void DateLineCrossingCanMoveAnEventBackTwoCalendarDays()
    {
        var source = Parse(Event("SUMMARY:Islands", ";TZID=Pacific/Kiritimati:20260916T003000"));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Pago_Pago");
        var item = Assert.Single(CalendarImport.Query(source, First, First, zone, TestContext.Current.CancellationToken));

        Assert.Equal(new DateTime(2026, 9, 14, 23, 30, 0), item.Start);
    }

    [Fact]
    public void LastAllDayEventRemainsVisibleWithoutBreakingOtherMonths()
    {
        var series = Event("SUMMARY:Last day", ";VALUE=DATE:99991231") + "\n" + CalendarImportTests.Meeting;
        var source = Parse(series);

        Assert.Equal("Planning", Assert.Single(Events(series)).Title);

        var item = Assert.Single(CalendarImport.Query(source, DateOnly.MaxValue, DateOnly.MaxValue,
            TimeZoneInfo.Utc, TestContext.Current.CancellationToken));

        Assert.True(item.AllDay);
        Assert.True(item.Includes(DateOnly.MaxValue));
    }

    [Fact]
    public void LongRunningDailySeriesKeepsItsIntervalAndDuration()
    {
        var source = Event("DTEND:19500102T103000\nRRULE:FREQ=DAILY;INTERVAL=2", ":19500102T090000");
        var items = Events(source);
        var origin = new DateOnly(1950, 1, 2);
        var expected = Enumerable.Range(0, 7).Select(First.AddDays)
            .Where(day => (day.DayNumber - origin.DayNumber) % 2 == 0);

        Assert.Equal(expected, items.Select(item => DateOnly.FromDateTime(item.Start)));
        Assert.All(items, item => Assert.Equal(TimeSpan.FromMinutes(90), item.End - item.Start));
    }

    [Theory]
    [InlineData("WEEKLY")]
    [InlineData("DAILY")]
    public void AdvancingHistoryKeepsTheOriginalElapsedTimeAcrossZones(string frequency)
    {
        var source = Event($"DTEND;TZID=Europe/Stockholm:20260105T110000\nRRULE:FREQ={frequency}",
            ":20260105T090000Z");
        var items = Events(source);

        Assert.NotEmpty(items);
        Assert.All(items, item => Assert.Equal(TimeSpan.FromHours(1), item.End - item.Start));
    }

    [Theory]
    [InlineData("UNTIL=19900930T000000")]
    [InlineData("COUNT=10001")]
    public void ExpiredRuleDoesNotHideAnAdditionalDateOrMovedInstance(string limit)
    {
        var source = Event($"RRULE:FREQ=MINUTELY;{limit}\nRDATE:20260915T090000", ":19800101T090000")
            + "\n" + Event("RECURRENCE-ID:19800101T090000\nSUMMARY:Moved", ":20260916T110000");

        Assert.Equal([15, 16], Events(source).Select(item => item.Start.Day));
    }

    [Theory]
    [InlineData("SECONDLY")]
    [InlineData("MINUTELY")]
    public void FixedStepCountLimitsShortInRangeSchedules(string frequency)
    {
        var items = Events(Event($"RRULE:FREQ={frequency};COUNT=3"));

        Assert.Equal(3, items.Count);
        Assert.Equal("CalendarImportLimit", Assert.Throws<InvalidDataException>(() =>
            Events(Event($"RRULE:FREQ={frequency};COUNT=10001"))).Message);
    }

    [Fact]
    public void LastSecondOfLastDayIsIncluded()
    {
        var source = Parse(Event("SUMMARY:Last second", ":99991231T235959"));

        Assert.Single(CalendarImport.Query(source, DateOnly.MaxValue, DateOnly.MaxValue,
            TimeZoneInfo.Utc, TestContext.Current.CancellationToken));
    }
}
