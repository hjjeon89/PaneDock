using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class ToolbarAndKnownFolderTests
{
    [TestMethod]
    public void MainToolbarPolicy_WideWindow_ShowsFullLayoutButtonsAndLabels()
    {
        var normal = ToolbarLayoutPolicy.ComputeMainToolbar(1300, compareActive: false);
        Assert.IsFalse(normal.UseLayoutComboBox);
        Assert.IsTrue(normal.ShowLayoutCaption);
        Assert.IsFalse(normal.CompactActionButtons);

        var compare = ToolbarLayoutPolicy.ComputeMainToolbar(1300, compareActive: true);
        Assert.IsFalse(compare.UseLayoutComboBox);
        Assert.IsTrue(compare.ShowLayoutCaption);
        Assert.IsFalse(compare.CompactActionButtons);
    }

    [TestMethod]
    public void MainToolbarPolicy_MediumWindow_SwitchesToLayoutComboBox()
    {
        var normal = ToolbarLayoutPolicy.ComputeMainToolbar(1000, compareActive: false);
        Assert.IsTrue(normal.UseLayoutComboBox);
        Assert.IsFalse(normal.ShowLayoutCaption);
        Assert.IsFalse(normal.CompactActionButtons);

        var compare = ToolbarLayoutPolicy.ComputeMainToolbar(1100, compareActive: true);
        Assert.IsTrue(compare.UseLayoutComboBox);
        Assert.IsFalse(compare.ShowLayoutCaption);
        Assert.IsFalse(compare.CompactActionButtons);
    }

    [TestMethod]
    public void MainToolbarPolicy_NarrowWindow_CompactsActionButtons()
    {
        var minWindowInnerWidth = 728; // MinWidth 760 minus outer Grid Margin 16*2
        var normal = ToolbarLayoutPolicy.ComputeMainToolbar(minWindowInnerWidth, compareActive: false);
        Assert.IsTrue(normal.UseLayoutComboBox);
        Assert.IsFalse(normal.ShowLayoutCaption);
        Assert.IsTrue(normal.CompactActionButtons);

        var compare = ToolbarLayoutPolicy.ComputeMainToolbar(900, compareActive: true);
        Assert.IsTrue(compare.UseLayoutComboBox);
        Assert.IsFalse(compare.ShowLayoutCaption);
        Assert.IsTrue(compare.CompactActionButtons);
    }

    [TestMethod]
    public void MainToolbarPolicy_InvalidOrUnmeasuredWidth_ReturnsSafeDefault()
    {
        foreach (var width in new[] { 0.0, -10.0, double.NaN, double.PositiveInfinity })
        {
            var state = ToolbarLayoutPolicy.ComputeMainToolbar(width, compareActive: false);
            Assert.IsFalse(state.UseLayoutComboBox);
            Assert.IsTrue(state.ShowLayoutCaption);
            Assert.IsFalse(state.CompactActionButtons);
        }
    }

    [TestMethod]
    public void PaneNavBarPolicy_CompactsShortcutsBelowThreshold()
    {
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(0));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(350));
        Assert.IsTrue(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(459));
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(460));
        Assert.IsFalse(ToolbarLayoutPolicy.ShouldCompactPaneShortcuts(650));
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
}
