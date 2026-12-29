using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Chronological date buckets matching Windows Explorer's Korean date-group headers,
/// ordered from newest (<see cref="Future"/>) to oldest (<see cref="Unspecified"/>).
/// </summary>
public enum DateGroupBucket
{
    Future = 0,
    Today = 1,
    Yesterday = 2,
    EarlierThisWeek = 3,
    LastWeek = 4,
    EarlierThisMonth = 5,
    LastMonth = 6,
    EarlierThisYear = 7,
    LongTimeAgo = 8,
    Unspecified = 9
}

/// <summary>
/// Classifies entry timestamps into Windows Explorer-style date buckets and
/// resolves which date property (<see cref="ExplorerEntry.ModifiedAt"/> or
/// <see cref="ExplorerEntry.CreatedAt"/>) drives grouping.
/// </summary>
public static class DateGroupingService
{
    public static DateGroupBucket Classify(DateTime itemDate, DateTime referenceLocalDate)
    {
        if (itemDate == default || itemDate == DateTime.MinValue)
            return DateGroupBucket.Unspecified;

        var today = referenceLocalDate.Date;
        var day = itemDate.Date;

        if (day > today)
            return DateGroupBucket.Future;
        if (day == today)
            return DateGroupBucket.Today;
        if (day == today.AddDays(-1))
            return DateGroupBucket.Yesterday;

        var thisWeekStart = today.AddDays(-(int)today.DayOfWeek);
        if (day >= thisWeekStart)
            return DateGroupBucket.EarlierThisWeek;

        var lastWeekStart = thisWeekStart.AddDays(-7);
        if (day >= lastWeekStart)
            return DateGroupBucket.LastWeek;

        var thisMonthStart = new DateTime(today.Year, today.Month, 1);
        if (day >= thisMonthStart)
            return DateGroupBucket.EarlierThisMonth;

        var lastMonthStart = thisMonthStart.AddMonths(-1);
        if (day >= lastMonthStart)
            return DateGroupBucket.LastMonth;

        var thisYearStart = new DateTime(today.Year, 1, 1);
        if (day >= thisYearStart)
            return DateGroupBucket.EarlierThisYear;

        return DateGroupBucket.LongTimeAgo;
    }

    public static string GetLabel(DateGroupBucket bucket) => bucket switch
    {
        DateGroupBucket.Future => "이후",
        DateGroupBucket.Today => "오늘",
        DateGroupBucket.Yesterday => "어제",
        DateGroupBucket.EarlierThisWeek => "이번 주 초",
        DateGroupBucket.LastWeek => "지난주",
        DateGroupBucket.EarlierThisMonth => "이번 달 초",
        DateGroupBucket.LastMonth => "지난달",
        DateGroupBucket.EarlierThisYear => "올해 초",
        DateGroupBucket.LongTimeAgo => "오래 전",
        DateGroupBucket.Unspecified => "날짜 없음",
        _ => "날짜 없음"
    };

    public static string ResolveDateProperty(string? sortColumn) =>
        string.Equals(sortColumn, nameof(ExplorerEntry.CreatedAt), StringComparison.Ordinal)
            ? nameof(ExplorerEntry.CreatedAt)
            : nameof(ExplorerEntry.ModifiedAt);

    public static DateTime GetEntryDate(ExplorerEntry entry, string dateProperty)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return string.Equals(dateProperty, nameof(ExplorerEntry.CreatedAt), StringComparison.Ordinal)
            ? entry.CreatedAt
            : entry.ModifiedAt;
    }
}
