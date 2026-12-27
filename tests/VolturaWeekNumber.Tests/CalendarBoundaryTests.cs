using System.Globalization;
using VolturaWeekNumber.Features.Calendar;
using Xunit;

namespace VolturaWeekNumber.Tests;

public sealed class CalendarBoundaryTests
{
    [Theory]
    [InlineData("+0")]
    [InlineData("-0")]
    [InlineData("+000")]
    [InlineData("-000")]
    public void SignedZeroResumesFollowingToday(string input)
    {
        var today = new DateOnly(2028, 2, 29);
        var parsed = WeekInput.Parse(input, today, new(), CultureInfo.InvariantCulture);

        Assert.Equal(today, parsed?.Date);
        Assert.True(parsed?.FollowToday);
        Assert.False(WeekInput.Parse("+1", today, new(), CultureInfo.InvariantCulture)?.FollowToday);
    }

    [Fact]
    public void CompactWindowsShortDateRoundTrips()
    {
        var region = new CultureInfo("en-GB");
        var date = new DateOnly(2026, 12, 31);

        region.DateTimeFormat.ShortDatePattern = "ddMMyyyy";

        var parsed = WeekInput.Parse(date.ToString("d", region), new(2026, 9, 9), new(), region);

        Assert.Equal(date, parsed?.Date);
    }

    [Fact]
    public void RegionalInputStartsAtTheFirstSupportedDateOfAPartialWeek()
    {
        var region = CultureInfo.GetCultureInfo("ar-SA");
        var first = DateOnly.FromDateTime(region.DateTimeFormat.Calendar.MinSupportedDateTime);
        var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay);
        var result = WeekInput.Parse("W1 1900", new(2026, 9, 9), options, region);

        Assert.Equal(first, result?.Date);
    }

    [Fact]
    public void LocalWeekYearDoesNotRequireTodayToBeRepresentableInTheRegionalCalendar()
    {
        var region = CultureInfo.GetCultureInfo("ar-SA");
        var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay);
        var parsed = WeekInput.Parse("W2", new(1900, 1, 1), options, region);

        Assert.Equal(new DateOnly(1900, 5, 6), parsed?.Date);
    }

    [Fact]
    public void RepeatedMidnightUsesTheFirstOccurrence()
    {
        // Model the Azores, where clocks go back from 01:00 to 00:00 in October.
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new(2026, 1, 1), new(2026, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 3, 29),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddHours(1), 10, 25));
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Repeated midnight", TimeSpan.FromHours(-1), "Repeated midnight", "Standard", "Daylight", [rule]);
        var now = new DateTimeOffset(2026, 10, 24, 23, 45, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromMinutes(15), WeekCalculator.UntilNextMidnight(now, zone));
        Assert.Equal(TimeSpan.FromHours(25), WeekCalculator.UntilNextMidnight(now.AddMinutes(15), zone));
    }

    [Fact]
    public void HijriAdjustmentIsPartOfRegionalConventionIdentity()
    {
        var before = new CultureInfo("ar-SA");
        var after = new CultureInfo("ar-SA");

        before.DateTimeFormat.Calendar = new HijriCalendar { HijriAdjustment = 0 };

        after.DateTimeFormat.Calendar = new HijriCalendar { HijriAdjustment = 2 };

        var options = new CalendarOptions(CalendarMode.Custom, DayOfWeek.Sunday, CalendarWeekRule.FirstDay);

        Assert.Contains(Enumerable.Range(0, 365).Select(index => new DateOnly(2026, 1, 1).AddDays(index)),
            date => WeekCalculator.Calculate(date, options, before).Number != WeekCalculator.Calculate(date, options, after).Number);
        Assert.NotEqual(WeekCalculator.ConventionIdentity(options, before), WeekCalculator.ConventionIdentity(options, after));
        Assert.Equal(WeekCalculator.ConventionIdentity(new(CalendarMode.Iso), before), WeekCalculator.ConventionIdentity(new(CalendarMode.Iso), after));
    }
}
