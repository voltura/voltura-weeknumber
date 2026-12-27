using System.Globalization;

namespace VolturaWeekNumber.Features.Calendar;

internal sealed record CalendarQuery(IReadOnlyList<ImportedOccurrence> Events, IReadOnlyList<FailedCalendarImport> Failures);

internal sealed partial class ImportedCalendarStore
{
    private sealed record Period(DateOnly First, DateOnly Last);
    private sealed record CacheEntry(Period Period, CalendarQuery Query);

    // A write swaps the complete generation. A late query can then populate only
    // its original cache, and removed ICS data is released when that query exits.
    private sealed class CalendarSnapshot(IReadOnlyList<ImportedCalendar> sources)
    {
        internal IReadOnlyList<ImportedCalendar> Sources { get; } = sources;
        internal List<CacheEntry> Recent { get; } = [];
        internal TimeZoneInfo? Zone { get; set; }
        internal string? Culture { get; set; }
        internal volatile IReadOnlyList<FailedCalendarImport> Failures = [];
    }

    private volatile WeekRange? _visibleRange;
    internal event Action? ProjectionFailuresChanged;

    private void PublishFailures(CalendarSnapshot snapshot, IReadOnlyList<FailedCalendarImport> failures)
    {
        if (ReferenceEquals(snapshot, _snapshot) && !snapshot.Failures.SequenceEqual(failures))
        {
            snapshot.Failures = failures;
            ProjectionFailuresChanged?.Invoke();
        }
    }

    internal void SetVisibleRange(WeekRange? range) => _visibleRange = range;

    private void ValidateProjection(ImportedCalendar[] proposed, Guid incoming)
    {
        var today = DateTime.Today;
        var first = new DateOnly(today.Year, today.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var current = new Period(first.AddDays(-6), last.AddDays(6));
        var view = _visibleRange;

        Validate(current);

        if (view is not null && (view.Start != current.First || view.End != current.Last))
        {
            Validate(new(view.Start, view.End));
        }

        void Validate(Period period)
        {
            // Validate both the new source and its contribution to the aggregate
            // limit. A broken older source must not prevent a repair or new import.
            var result = Collect(proposed, period, TimeZoneInfo.Local, ShutdownToken);
            var rejected = result.Failures.FirstOrDefault(item => item.SourceId == incoming);

            if (rejected is not null)
            {
                throw new InvalidDataException(rejected.Error);
            }

            if (result.Failures.Count > 0 && result.Events.Any(item => item.SourceId == incoming))
            {
                // In the rare case of future-dated imports, ensure we did not
                // displace any previously working source.
                var before = Collect(Sources, period, TimeZoneInfo.Local, ShutdownToken);

                if (result.Failures.Any(failure => !before.Failures.Any(previous => previous.SourceId == failure.SourceId)))
                {
                    throw new InvalidDataException("CalendarImportLimit");
                }
            }
        }
    }

    internal async Task<CalendarQuery> QueryAsync(DateOnly first, DateOnly last, CancellationToken token)
    {
        using var operation = BeginOperation();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, ShutdownToken);
        var ct = cancellation.Token;

        await _queryGate.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            await LoadAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            var period = new Period(first, last);
            var snapshot = _snapshot;
            var zone = TimeZoneInfo.Local;
            var culture = CultureInfo.CurrentCulture.Name;
            var recent = snapshot.Recent;

            if (!ReferenceEquals(zone, snapshot.Zone) || culture != snapshot.Culture)
            {
                recent.Clear();
                snapshot.Zone = zone;
                snapshot.Culture = culture;
            }

            var index = recent.FindIndex(item => item.Period == period);

            if (index >= 0)
            {
                var cached = recent[index];

                recent.RemoveAt(index);
                recent.Add(cached);
                PublishFailures(snapshot, cached.Query.Failures);

                return cached.Query;
            }

            var result = await Task.Run(() => Collect(snapshot.Sources, period, zone, ct), ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            PublishFailures(snapshot, result.Failures);
            // Bound retained text as well as range count. Retry partial results when reopened.

            if (result.Failures.Count == 0 && result.Events.Count <= 2000 &&
                result.Events.Sum(item => (long)item.Title.Length + item.Location.Length + item.Description.Length) <= 500000)
            {
                if (recent.Count == 3)
                {
                    recent.RemoveAt(0);
                }

                recent.Add(new(period, result));
            }

            return result;
        }
        finally
        {
            _queryGate.Release();
        }
    }

    private static CalendarQuery Collect(IReadOnlyList<ImportedCalendar> sources, Period period,
        TimeZoneInfo zone, CancellationToken token)
    {
        var events = new List<ImportedOccurrence>();
        var failures = new List<FailedCalendarImport>();

        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                var items = CalendarImport.Query(source, period.First, period.Last, zone, token);

                if (events.Count + items.Count > CalendarImport.MaximumOccurrences)
                {
                    throw new InvalidDataException("CalendarImportLimit");
                }

                events.AddRange(items);
            }
            catch (InvalidDataException error)
            {
                failures.Add(new($"{source.Name} ({source.FileName})", error.Message == "CalendarImportLimit"
                    ? "CalendarImportLimit"
                    : "CalendarImportInvalid", source.Id));
            }
        }

        return new(events.OrderByDescending(item => item.AllDay).ThenBy(item => item.Start)
            .ThenBy(item => item.Title, StringComparer.CurrentCulture).ToArray(), failures);
    }
}
