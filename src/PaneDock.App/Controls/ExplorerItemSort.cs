using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

internal static class ExplorerItemSort
{
    public static void Apply(ICollectionView view, string column, bool descending) =>
        Apply(view, column, descending, groupByDate: false, referenceDate: null);

    // In standard mode, keep directories first regardless of the selected column
    // or direction. When groupByDate is enabled, combine folders and files into
    // chronological date groups matching Windows Explorer's date-grouped view.
    public static void Apply(
        ICollectionView view,
        string column,
        bool descending,
        bool groupByDate,
        DateTime? referenceDate = null)
    {
        if (!groupByDate)
        {
            var listView = view as ListCollectionView;
            var foldersFirst = new SortDescription(nameof(ExplorerEntry.IsDirectory),
                ListSortDirection.Descending);
            var secondary = new SortDescription(column,
                descending ? ListSortDirection.Descending : ListSortDirection.Ascending);
            var sorts = view.SortDescriptions;
            if ((listView is null || listView.CustomSort is null)
                && view.GroupDescriptions.Count == 0
                && sorts.Count == 2
                && sorts[0].Equals(foldersFirst)
                && sorts[1].Equals(secondary))
                return;

            if (listView is not null && listView.CustomSort is not null)
                listView.CustomSort = null;

            using (view.DeferRefresh())
            {
                view.GroupDescriptions.Clear();
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(foldersFirst);
                view.SortDescriptions.Add(secondary);
            }
            return;
        }

        var today = (referenceDate ?? DateTime.Today).Date;
        var dateProperty = DateGroupingService.ResolveDateProperty(column);
        var groupAscending = string.Equals(column, dateProperty, StringComparison.Ordinal) && !descending;
        var comparer = new DateGroupedEntryComparer(column, descending, dateProperty, groupAscending, today);

        if (view is ListCollectionView lcv
            && lcv.CustomSort is DateGroupedEntryComparer existingComparer
            && existingComparer.Equals(comparer)
            && view.GroupDescriptions.Count == 1
            && view.GroupDescriptions[0] is PropertyGroupDescription pgd
            && string.Equals(pgd.PropertyName, dateProperty, StringComparison.Ordinal)
            && view.SortDescriptions.Count == 0)
            return;

        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.GroupDescriptions.Clear();
            view.GroupDescriptions.Add(new PropertyGroupDescription(dateProperty, new DateGroupBucketConverter(today)));

            if (view is ListCollectionView listCollectionView)
            {
                listCollectionView.CustomSort = comparer;
            }
            else
            {
                view.SortDescriptions.Add(new SortDescription(dateProperty,
                    groupAscending ? ListSortDirection.Ascending : ListSortDirection.Descending));
                view.SortDescriptions.Add(new SortDescription(column,
                    descending ? ListSortDirection.Descending : ListSortDirection.Ascending));
            }
        }
    }

    private sealed class DateGroupBucketConverter(DateTime referenceDate) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var bucket = value is DateTime dt
                ? DateGroupingService.Classify(dt, referenceDate)
                : DateGroupBucket.Unspecified;
            return DateGroupingService.GetLabel(bucket);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }

    private sealed class DateGroupedEntryComparer(
        string column,
        bool descending,
        string dateProperty,
        bool groupAscending,
        DateTime referenceDate) : IComparer, IEquatable<DateGroupedEntryComparer>
    {
        private readonly string _column = column;
        private readonly bool _descending = descending;
        private readonly string _dateProperty = dateProperty;
        private readonly bool _groupAscending = groupAscending;
        private readonly DateTime _referenceDate = referenceDate;

        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y))
                return 0;
            if (x is not ExplorerEntry left)
                return y is ExplorerEntry ? -1 : 0;
            if (y is not ExplorerEntry right)
                return 1;

            var bucketLeft = DateGroupingService.Classify(
                DateGroupingService.GetEntryDate(left, _dateProperty), _referenceDate);
            var bucketRight = DateGroupingService.Classify(
                DateGroupingService.GetEntryDate(right, _dateProperty), _referenceDate);

            if (bucketLeft != bucketRight)
            {
                // Keep entries without a valid date at the end regardless of direction.
                if (bucketLeft == DateGroupBucket.Unspecified)
                    return 1;
                if (bucketRight == DateGroupBucket.Unspecified)
                    return -1;

                var bucketOrder = bucketLeft.CompareTo(bucketRight);
                return _groupAscending ? -bucketOrder : bucketOrder;
            }

            // Combine folders and files together within each date group.
            var cmp = CompareByColumn(left, right, _column);
            if (_descending)
                cmp = -cmp;

            return cmp != 0
                ? cmp
                : StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
        }

        private static int CompareByColumn(ExplorerEntry left, ExplorerEntry right, string column) =>
            column switch
            {
                nameof(ExplorerEntry.ModifiedAt) => left.ModifiedAt.CompareTo(right.ModifiedAt),
                nameof(ExplorerEntry.CreatedAt) => left.CreatedAt.CompareTo(right.CreatedAt),
                nameof(ExplorerEntry.Extension) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Extension, right.Extension),
                nameof(ExplorerEntry.Kind) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Kind, right.Kind),
                nameof(ExplorerEntry.Size) => Nullable.Compare(left.Size, right.Size),
                _ => StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name)
            };

        public bool Equals(DateGroupedEntryComparer? other) =>
            other is not null
            && string.Equals(_column, other._column, StringComparison.Ordinal)
            && _descending == other._descending
            && string.Equals(_dateProperty, other._dateProperty, StringComparison.Ordinal)
            && _groupAscending == other._groupAscending
            && _referenceDate == other._referenceDate;

        public override bool Equals(object? obj) => Equals(obj as DateGroupedEntryComparer);

        public override int GetHashCode() =>
            HashCode.Combine(_column, _descending, _dateProperty, _groupAscending, _referenceDate);
    }
}
