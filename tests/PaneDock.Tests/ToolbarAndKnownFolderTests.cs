using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class ToolbarAndKnownFolderTests
{
    [TestMethod]
    public void MainToolbarPolicy_WideAndMediumWindow_ShowsFullActionLabels()
    {
        foreach (var width in new[] { 1300.0, 1050.0, 920.0 })
        {
            var normal = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: false);
            Assert.IsFalse(normal.CompactActionButtons);
        }

        foreach (var width in new[] { 1350.0, 1150.0, 1080.0 })
        {
            var compare = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: true);
            Assert.IsFalse(compare.CompactActionButtons);
        }
    }

    [TestMethod]
    public void MainToolbarPolicy_NarrowWindow_CompactsActionButtons()
    {
        var minWindowInnerWidth = 728; // MinWidth 760 minus outer Grid Margin 16*2
        foreach (var width in new[] { minWindowInnerWidth, 919.0 })
        {
            var normal = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: false);
            Assert.IsTrue(normal.CompactActionButtons);
        }

        foreach (var width in new[] { 980.0, 1079.0 })
        {
            var compare = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: true);
            Assert.IsTrue(compare.CompactActionButtons);
        }
    }

    [TestMethod]
    public void MainToolbarPolicy_InvalidOrUnmeasuredWidth_ReturnsSafeDefault()
    {
        foreach (var width in new[] { 0.0, -10.0, double.NaN, double.PositiveInfinity })
        {
            var state = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: false);
            Assert.IsFalse(state.CompactActionButtons);
        }
    }

    [TestMethod]
    public void PaneNavBarPolicy_CompactsShortcutsBelowThreshold()
    {
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(0));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(350));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(569));
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(570));
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(650));
    }

    [TestMethod]
    public void MainToolbarPolicy_Hysteresis_HoldsStateWithinDeadband()
    {
        var compact = new MainToolbarLayoutState(CompactActionButtons: true);
        var expanded = new MainToolbarLayoutState(CompactActionButtons: false);

        // Normal mode: Compact -> Expanded requires crossing 920 + 24 = 944
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(920, compareActive: false, compact));
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(943, compareActive: false, compact));
        Assert.AreEqual(expanded, ToolbarLayoutPolicy.ComputeMainToolbar(944, compareActive: false, compact));

        // Normal mode: Expanded -> Compact happens below 920
        Assert.AreEqual(expanded, ToolbarLayoutPolicy.ComputeMainToolbar(920, compareActive: false, expanded));
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(919, compareActive: false, expanded));

        // Compare mode: Compact -> Expanded requires crossing 1080 + 24 = 1104
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(1080, compareActive: true, compact));
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(1103, compareActive: true, compact));
        Assert.AreEqual(expanded, ToolbarLayoutPolicy.ComputeMainToolbar(1104, compareActive: true, compact));

        // Compare mode: Expanded -> Compact happens below 1080
        Assert.AreEqual(expanded, ToolbarLayoutPolicy.ComputeMainToolbar(1080, compareActive: true, expanded));
        Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(1079, compareActive: true, expanded));
    }

    [TestMethod]
    public void MainToolbarPolicy_InvalidWidth_PreservesCurrentState()
    {
        var compact = new MainToolbarLayoutState(CompactActionButtons: true);
        foreach (var width in new[] { 0.0, -10.0, double.NaN, double.PositiveInfinity })
        {
            Assert.AreEqual(compact, ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: false, compact));
        }
    }

    [TestMethod]
    public void PaneNavBarPolicy_Hysteresis_HoldsStateWithinDeadband()
    {
        // Expanding from compact requires crossing 570 + 24 = 594
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(570, currentlyCompact: true));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(593, currentlyCompact: true));
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(594, currentlyCompact: true));

        // Collapsing from expanded happens below 570
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(570, currentlyCompact: false));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(569, currentlyCompact: false));

        // Invalid widths preserve current compact state
        foreach (var width in new[] { 0.0, -5.0, double.NaN })
        {
            Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(width, currentlyCompact: true));
        }
    }

    [TestMethod]
    public void KnownFolderResolver_PrefersKnownFolderAndFallsBackToUserProfile()
    {
        var relocated = KnownFolderResolver.ResolveDownloadsPath(
            () => @"D:\CustomDownloads",
            () => @"C:\Users\tester");
        Assert.AreEqual(@"D:\CustomDownloads", relocated);

        var fallback = KnownFolderResolver.ResolveDownloadsPath(
            () => "   ",
            () => @"C:\Users\tester");
        Assert.AreEqual(Path.Combine(@"C:\Users\tester", "Downloads"), fallback);

        var empty = KnownFolderResolver.ResolveDownloadsPath(
            () => null,
            () => null);
        Assert.AreEqual(string.Empty, empty);
    }

    [TestMethod]
    public void KnownFolderResolver_WindowsDownloadsPath_IsRooted()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var downloads = KnownFolderResolver.GetDownloadsPath();
        Assert.IsFalse(string.IsNullOrWhiteSpace(downloads));
        Assert.IsTrue(Path.IsPathRooted(downloads));
    }

    [TestMethod]
    public void IconsResourceDictionary_ContainsEveryRequiredDrawingImage()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var iconsPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Icons.xaml");
                Assert.IsTrue(File.Exists(iconsPath), $"Icons.xaml not found at {iconsPath}");

                using var stream = File.OpenRead(iconsPath);
                var dictionary = (ResourceDictionary)XamlReader.Load(stream);

                foreach (var key in AppIcons.AllRequiredKeys)
                {
                    Assert.IsTrue(dictionary.Contains(key), $"Missing icon key: {key}");
                    Assert.IsInstanceOfType<DrawingImage>(dictionary[key], $"Icon {key} must be a DrawingImage");
                }

                foreach (var layout in Enum.GetValues<PaneLayout>())
                {
                    var key = AppIcons.GetLayoutIconKey(layout);
                    Assert.IsTrue(dictionary.Contains(key), $"Missing layout icon key {key} for {layout}");
                }

                foreach (var action in Enum.GetValues<GitActionKind>())
                {
                    var key = AppIcons.GetGitActionIconKey(action);
                    Assert.IsTrue(dictionary.Contains(key), $"Missing Git action icon key {key} for {action}");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new AssertFailedException("Icon resource validation failed.", failure);
    }

    [TestMethod]
    public void ComboBoxStyle_OpeningDropdownWithUiElementItems_DoesNotGrowWidth()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                var appXamlPath = Path.Combine(AppContext.BaseDirectory, "App.xaml");
                Assert.IsTrue(File.Exists(appXamlPath), $"App.xaml not found at {appXamlPath}");
                var appDoc = XDocument.Load(appXamlPath);
                XNamespace presentationNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
                var dictElement = appDoc.Descendants(presentationNs + "ResourceDictionary").First();
                dictElement.Elements(presentationNs + "ResourceDictionary.MergedDictionaries").Remove();
                var resources = (ResourceDictionary)XamlReader.Parse(dictElement.ToString());

                var combo = new ComboBox { MinWidth = 118, Height = 30 };
                combo.Resources.MergedDictionaries.Add(resources);
                foreach (var label in new[] { "1 단일", "2↔ 좌우", "2↕ 상하", "3L 3분할(좌)", "3T 3분할(상)", "3↕ 3분할(세로)", "4 2×2", "4↕ 4분할(세로)" })
                {
                    var itemPanel = new StackPanel { Orientation = Orientation.Horizontal };
                    itemPanel.Children.Add(new Border { Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) });
                    itemPanel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                    combo.Items.Add(new ComboBoxItem { Content = itemPanel });
                }
                combo.SelectedIndex = 0;

                var host = new StackPanel { Orientation = Orientation.Horizontal };
                host.Children.Add(combo);

                var window = new Window
                {
                    Width = 400,
                    Height = 200,
                    Left = -10000,
                    Top = 0,
                    ShowInTaskbar = false,
                    Content = host
                };

                void PumpDispatcher()
                {
                    var frame = new DispatcherFrame();
                    Dispatcher.CurrentDispatcher.BeginInvoke(
                        DispatcherPriority.ApplicationIdle,
                        new DispatcherOperationCallback(_ => { frame.Continue = false; return null; }),
                        null);
                    Dispatcher.PushFrame(frame);
                }

                window.Show();
                PumpDispatcher();
                var initialWidth = combo.ActualWidth;
                Assert.IsTrue(initialWidth >= 118, $"Expected initialWidth >= 118, got {initialWidth}");
                Assert.IsTrue(initialWidth < 180, $"Expected initialWidth < 180, got {initialWidth}");

                combo.IsDropDownOpen = true;
                PumpDispatcher();
                Assert.AreEqual(initialWidth, combo.ActualWidth, 0.5);

                combo.SelectedIndex = 7; // "4↕ 4분할(세로)"
                PumpDispatcher();
                combo.IsDropDownOpen = false;
                PumpDispatcher();
                var selectedLongestWidth = combo.ActualWidth;
                Assert.IsTrue(selectedLongestWidth < 180, $"Expected selectedLongestWidth < 180, got {selectedLongestWidth}");

                combo.IsDropDownOpen = true;
                PumpDispatcher();
                combo.SelectedIndex = 0;
                combo.IsDropDownOpen = false;
                PumpDispatcher();
                Assert.AreEqual(initialWidth, combo.ActualWidth, 0.5);

                window.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new AssertFailedException("ComboBox width stability test failed.", failure);
    }
}
