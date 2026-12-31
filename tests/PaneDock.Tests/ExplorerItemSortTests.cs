using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class ExplorerItemSortTests
{
    [TestMethod]
    public void FoldersStayFirstForBothDirectionsAndOtherColumns()
    {
        RunOnSta(() =>
        {
            var entries = new BatchObservableCollection<ExplorerEntry>();
            entries.AddRange([
                Entry("a.txt", false, 20, 1),
                Entry("Z folder", true, null, 3),
                Entry("z.txt", false, 10, 4),
                Entry("A folder", true, null, 2)
            ]);
            var view = CollectionViewSource.GetDefaultView(entries);

            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), false);
            AssertNames(view, "A folder", "Z folder", "a.txt", "z.txt");
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), true);
            AssertNames(view, "Z folder", "A folder", "z.txt", "a.txt");
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.ModifiedAt), true);
            AssertNames(view, "Z folder", "A folder", "z.txt", "a.txt");
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.ModifiedAt), false);
            AssertNames(view, "A folder", "Z folder", "a.txt", "z.txt");
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Size), false);
            CollectionAssert.AreEqual(new[] { true, true, false, false },
                view.Cast<ExplorerEntry>().Select(e => e.IsDirectory).ToArray());
            CollectionAssert.AreEqual(new[] { "z.txt", "a.txt" },
                view.Cast<ExplorerEntry>().Where(e => !e.IsDirectory).Select(e => e.Name).ToArray());
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Size), true);
            CollectionAssert.AreEqual(new[] { true, true, false, false },
                view.Cast<ExplorerEntry>().Select(e => e.IsDirectory).ToArray());
            CollectionAssert.AreEqual(new[] { "a.txt", "z.txt" },
                view.Cast<ExplorerEntry>().Where(e => !e.IsDirectory).Select(e => e.Name).ToArray());
        });
    }

    [TestMethod]
    public void SortingSurvivesDataGridSourceSwitchAndNewFolderInsertion()
    {
        RunOnSta(() =>
        {
            var items = new BatchObservableCollection<ExplorerEntry>();
            items.AddRange([Entry("a.txt", false, 1, 1), Entry("Z folder", true, null, 2)]);
            var view = CollectionViewSource.GetDefaultView(items);
            var other = CollectionViewSource.GetDefaultView(
                new[] { Entry("other.txt", false, 1, 1) });
            var grid = new DataGrid { ItemsSource = view };

            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), true);
            grid.ItemsSource = other;
            grid.ItemsSource = view;
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), true);
            AssertNames(view, "Z folder", "a.txt");

            items.Add(Entry("A folder", true, null, 3));
            items.AddRange([Entry("z.txt", false, 1, 4)]);
            AssertNames(view, "Z folder", "A folder", "z.txt", "a.txt");
            view.Filter = item => ((ExplorerEntry)item).Name != "Z folder";
            AssertNames(view, "A folder", "z.txt", "a.txt");
            grid.ItemsSource = null;
        });
    }

    [TestMethod]
    public void DateGrouping_RendersVisibleDataGridRowsInsideGroupExpanders()
    {
        RunOnSta(() =>
        {
            var xamlPath = Path.Combine(AppContext.BaseDirectory, "Controls", "ExplorerPane.xaml");
            Assert.IsTrue(File.Exists(xamlPath), $"ExplorerPane.xaml not found at {xamlPath}");

            var doc = XDocument.Load(xamlPath);
            XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var groupStyleElement = doc.Descendants(wpf + "DataGrid.GroupStyle")
                .Elements(wpf + "GroupStyle")
                .FirstOrDefault();
            Assert.IsNotNull(groupStyleElement, "DataGrid.GroupStyle not found in ExplorerPane.xaml");

            var groupStyle = (GroupStyle)XamlReader.Parse(groupStyleElement.ToString());

            var reference = new DateTime(2026, 6, 17);
            var entries = new BatchObservableCollection<ExplorerEntry>();
            entries.AddRange([
                EntryAt("Today Folder", true, new DateTime(2026, 6, 17, 10, 0, 0)),
                EntryAt("today.txt", false, new DateTime(2026, 6, 17, 11, 0, 0)),
                EntryAt("yesterday.txt", false, new DateTime(2026, 6, 16, 9, 0, 0)),
                EntryAt("old.txt", false, new DateTime(2025, 4, 1, 9, 0, 0))
            ]);
            var view = CollectionViewSource.GetDefaultView(entries);
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), false,
                groupByDate: false, referenceDate: reference);

            var grid = new DataGrid
            {
                Width = 600,
                Height = 400,
                AutoGenerateColumns = false,
                IsReadOnly = true,
                RowHeight = 29,
                EnableRowVirtualization = true
            };
            grid.Resources["AccentBrush"] = Brushes.DodgerBlue;
            grid.Resources["TextPrimary"] = Brushes.Black;
            grid.Resources["TextSecondary"] = Brushes.Gray;
            grid.Resources["BorderBrush"] = Brushes.LightGray;
            grid.Resources["CardBackground"] = Brushes.White;
            grid.Resources["PanelBackground"] = Brushes.WhiteSmoke;
            VirtualizingPanel.SetIsVirtualizing(grid, true);
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid, true);
            VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
            ScrollViewer.SetCanContentScroll(grid, true);

            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "이름",
                Binding = new Binding(nameof(ExplorerEntry.Name))
            });
            grid.GroupStyle.Add(groupStyle);
            grid.ItemsSource = view;

            var window = new Window
            {
                Width = 600,
                Height = 400,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                ShowActivated = false,
                Left = -10000,
                Top = -10000,
                Content = grid
            };
            try
            {
                window.Show();
                grid.UpdateLayout();

                // Initially ungrouped: 0 GroupItems, 4 visible DataGridRows.
                Assert.AreEqual(0, FindVisualChildren<GroupItem>(grid).Count());
                var ungroupedRows = FindVisualChildren<DataGridRow>(grid).ToList();
                Assert.AreEqual(4, ungroupedRows.Count);
                Assert.IsTrue(ungroupedRows.All(r => r.Visibility == Visibility.Visible && r.ActualHeight > 0));

                // Live toggle ON while already rendered: 3 GroupItems, 3 Expanders, 4 visible DataGridRows.
                ExplorerItemSort.Apply(view, nameof(ExplorerEntry.ModifiedAt), true,
                    groupByDate: true, referenceDate: reference);
                grid.UpdateLayout();

                var groupItems = FindVisualChildren<GroupItem>(grid).ToList();
                var expanders = FindVisualChildren<Expander>(grid).ToList();
                var rows = FindVisualChildren<DataGridRow>(grid).ToList();

                Assert.AreEqual(3, groupItems.Count, "Expected 3 realized GroupItems.");
                Assert.AreEqual(3, expanders.Count, "Expected 3 realized Expanders.");
                Assert.AreEqual(4, rows.Count, "Expected all 4 DataGridRows to be realized inside group expanders.");
                Assert.IsTrue(rows.All(r => r.Visibility == Visibility.Visible && r.ActualHeight > 0),
                    "All realized DataGridRows must be visible with non-zero height.");

                // Collapsing the first expander should hide its ExpandSite, and expanding should restore it.
                var firstExpander = expanders[0];
                var expandSite = firstExpander.Template.FindName("ExpandSite", firstExpander) as UIElement;
                Assert.IsNotNull(expandSite, "ExpandSite presenter must exist in Expander.Template.");
                Assert.AreEqual(Visibility.Visible, expandSite.Visibility);

                firstExpander.IsExpanded = false;
                grid.UpdateLayout();
                Assert.AreEqual(Visibility.Collapsed, expandSite.Visibility);

                firstExpander.IsExpanded = true;
                grid.UpdateLayout();
                Assert.AreEqual(Visibility.Visible, expandSite.Visibility);

                // Live toggle OFF -> back to ungrouped 4 visible rows.
                ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), false,
                    groupByDate: false, referenceDate: reference);
                grid.UpdateLayout();
                Assert.AreEqual(0, FindVisualChildren<GroupItem>(grid).Count());
                var restoredRows = FindVisualChildren<DataGridRow>(grid).ToList();
                Assert.AreEqual(4, restoredRows.Count);
                Assert.IsTrue(restoredRows.All(r => r.Visibility == Visibility.Visible && r.ActualHeight > 0));

                // Live toggle ON again -> 3 GroupItems and 4 visible rows.
                ExplorerItemSort.Apply(view, nameof(ExplorerEntry.ModifiedAt), true,
                    groupByDate: true, referenceDate: reference);
                grid.UpdateLayout();
                Assert.AreEqual(3, FindVisualChildren<GroupItem>(grid).Count());
                var regroupedRows = FindVisualChildren<DataGridRow>(grid).ToList();
                Assert.AreEqual(4, regroupedRows.Count);
                Assert.IsTrue(regroupedRows.All(r => r.Visibility == Visibility.Visible && r.ActualHeight > 0));
            }
            finally
            {
                grid.ItemsSource = null;
                window.Close();
            }
        });
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var descendant in FindVisualChildren<T>(child))
                yield return descendant;
        }
    }

    [TestMethod]
    public void DateGrouping_CombinesFoldersAndFilesInChronologicalGroups()
    {
        RunOnSta(() =>
        {
            var reference = new DateTime(2026, 6, 17);
            var entries = new BatchObservableCollection<ExplorerEntry>();
            entries.AddRange([
                EntryAt("old.txt", false, new DateTime(2025, 4, 1, 9, 0, 0)),
                EntryAt("Today Folder", true, new DateTime(2026, 6, 17, 10, 0, 0)),
                EntryAt("today.txt", false, new DateTime(2026, 6, 17, 11, 0, 0)),
                EntryAt("Yesterday Folder", true, new DateTime(2026, 6, 16, 15, 0, 0)),
                EntryAt("yesterday.txt", false, new DateTime(2026, 6, 16, 9, 0, 0)),
                EntryAt("Last Month Folder", true, new DateTime(2026, 5, 10, 12, 0, 0))
            ]);
            var view = CollectionViewSource.GetDefaultView(entries);

            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.ModifiedAt), true,
                groupByDate: true, referenceDate: reference);

            Assert.IsNotNull(view.Groups);
            var groupNames = view.Groups.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToArray();
            CollectionAssert.AreEqual(new[] { "오늘", "어제", "지난달", "오래 전" }, groupNames);
            AssertNames(view,
                "today.txt", "Today Folder",
                "Yesterday Folder", "yesterday.txt",
                "Last Month Folder",
                "old.txt");

            // Sorting by Name ascending keeps chronological group order while sorting
            // combined folders and files alphabetically within each group.
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), false,
                groupByDate: true, referenceDate: reference);
            AssertNames(view,
                "Today Folder", "today.txt",
                "Yesterday Folder", "yesterday.txt",
                "Last Month Folder",
                "old.txt");

            // Toggling off restores folder-first sorting and removes grouping.
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.Name), false,
                groupByDate: false, referenceDate: reference);
            Assert.AreEqual(0, view.GroupDescriptions.Count);
            AssertNames(view,
                "Last Month Folder", "Today Folder", "Yesterday Folder",
                "old.txt", "today.txt", "yesterday.txt");
        });
    }

    [TestMethod]
    public void DateGrouping_GroupsByCreatedAtAndSurvivesGridSwitchAndLiveInsertions()
    {
        RunOnSta(() =>
        {
            var reference = new DateTime(2026, 6, 17);
            var items = new BatchObservableCollection<ExplorerEntry>();
            items.AddRange([
                new ExplorerEntry("created-today.txt", "created-today.txt", ".txt", 1,
                    new DateTime(2025, 1, 1), false, CreatedAt: new DateTime(2026, 6, 17, 9, 0, 0)),
                new ExplorerEntry("Created Yesterday Dir", "Created Yesterday Dir", "", null,
                    new DateTime(2026, 6, 17), true, CreatedAt: new DateTime(2026, 6, 16, 9, 0, 0))
            ]);
            var view = CollectionViewSource.GetDefaultView(items);
            var other = CollectionViewSource.GetDefaultView(
                new[] { Entry("other.txt", false, 1, 1) });
            var grid = new DataGrid { ItemsSource = view };

            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.CreatedAt), true,
                groupByDate: true, referenceDate: reference);
            grid.ItemsSource = other;
            grid.ItemsSource = view;
            ExplorerItemSort.Apply(view, nameof(ExplorerEntry.CreatedAt), true,
                groupByDate: true, referenceDate: reference);

            var groupNames = view.Groups!.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToArray();
            CollectionAssert.AreEqual(new[] { "오늘", "어제" }, groupNames);

            items.Add(new ExplorerEntry("Created Today Dir", "Created Today Dir", "", null,
                new DateTime(2025, 1, 1), true, CreatedAt: new DateTime(2026, 6, 17, 12, 0, 0)));
            AssertNames(view, "Created Today Dir", "created-today.txt", "Created Yesterday Dir");
            grid.ItemsSource = null;
        });
    }

    [TestMethod]
    public void DateGrouping_GroupExpanderIsNotFocusableInBothViews()
    {
        var xamlPath = Path.Combine(AppContext.BaseDirectory, "Controls", "ExplorerPane.xaml");
        var doc = XDocument.Load(xamlPath);
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var expanders = doc.Descendants(wpf + "GroupStyle").Descendants(wpf + "Expander").ToList();
        Assert.AreEqual(2, expanders.Count, "Both DataGrid and ListBox GroupStyles must define an Expander.");
        foreach (var expander in expanders)
        {
            Assert.AreEqual("False", expander.Attribute("Focusable")?.Value,
                "Group Expander must set Focusable=\"False\" so group headers never steal selection anchors.");
        }
    }

    private static ExplorerEntry EntryAt(string name, bool directory, DateTime modifiedAt) =>
        new(name, name, directory ? "" : ".txt", directory ? null : 10, modifiedAt, directory);

    private static ExplorerEntry Entry(string name, bool directory, long? size, int day) =>
        new(name, name, directory ? "" : ".txt", size, new DateTime(2026, 11, day), directory);

    private static void AssertNames(System.ComponentModel.ICollectionView view, params string[] expected)
    {
        var actual = view.Cast<ExplorerEntry>().Select(e => e.Name).ToArray();
        CollectionAssert.AreEqual(expected, actual,
            $"Expected: [{string.Join(", ", expected)}], Actual: [{string.Join(", ", actual)}]");
    }

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "STA sort test timed out.");
        if (error is not null)
            throw new AssertFailedException($"WPF sorting check failed: {error}", error);
    }
}
