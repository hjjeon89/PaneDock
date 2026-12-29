using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.App.Controls;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class ThumbnailViewTests
{
    [TestMethod]
    public void ThumbnailImageLoader_DecodesScaledImageWithoutLockingFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ThumbTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var imagePath = Path.Combine(root, "photo.png");
            using (var bmp = new Bitmap(400, 300))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.CornflowerBlue);
                bmp.Save(imagePath, ImageFormat.Png);
            }

            var loaded = ThumbnailImageLoader.LoadThumbnailSync(imagePath, 160) as BitmapSource;
            Assert.IsNotNull(loaded);
            Assert.IsTrue(loaded.IsFrozen);
            Assert.AreEqual(160, loaded.PixelWidth);

            // Must not hold any file lock on the source image.
            File.Delete(imagePath);
            Assert.IsFalse(File.Exists(imagePath));

            var textPath = Path.Combine(root, "notes.txt");
            File.WriteAllText(textPath, "not an image");
            Assert.IsNull(ThumbnailImageLoader.LoadThumbnailSync(textPath, 160));
            Assert.IsNull(ThumbnailImageLoader.LoadThumbnailSync(Path.Combine(root, "missing.png"), 160));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void ShellIconConverter_SupportsDefaultSmallAndLargeModes()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var converter = new ShellIconConverter();
        var folderEntry = new ExplorerEntry(@"C:\DummyFolder", "DummyFolder", "", null, DateTime.Now, true);

        var small = converter.Convert(folderEntry, typeof(System.Windows.Media.ImageSource), null!, CultureInfo.InvariantCulture) as BitmapSource;
        var large = converter.Convert(folderEntry, typeof(System.Windows.Media.ImageSource), "Large", CultureInfo.InvariantCulture) as BitmapSource;

        Assert.IsNotNull(small);
        Assert.IsNotNull(large);
        Assert.AreEqual(16, small.PixelWidth);
        Assert.AreEqual(32, large.PixelWidth);
    }

    [TestMethod]
    public void WorkspaceSessionStore_RoundTripsThumbnailViewAndDefaultsLegacyToFalse()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ThumbSession-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "workspace.json");
        try
        {
            var store = new WorkspaceSessionStore(file);
            var session = new WorkspaceSession
            {
                Panes =
                [
                    new PaneSession
                    {
                        TabPaths = [ExplorerLocations.ThisPc],
                        TabStates = [new TabViewState { ThumbnailView = true }]
                    }
                ]
            };

            store.Save(session);
            var loaded = store.Load();
            Assert.IsNotNull(loaded);
            Assert.IsTrue(loaded.Panes[0].TabStates[0].ThumbnailView);

            File.WriteAllText(file, "{\"Version\":1,\"Layout\":\"TwoColumns\",\"ActivePaneNumber\":1}");
            var legacy = store.Load();
            Assert.IsNotNull(legacy);
            Assert.IsFalse(legacy.Panes[0].TabStates[0].ThumbnailView);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void ExplorerNameNavigation_SelectsMatchingItemInListBox()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var listBox = new ListBox();
                listBox.Items.Add(new ExplorerEntry(@"C:\alpha.png", "alpha.png", ".png", 10, DateTime.Now, false));
                listBox.Items.Add(new ExplorerEntry(@"C:\beta.png", "beta.png", ".png", 10, DateTime.Now, false));
                listBox.Items.Add(new ExplorerEntry(@"C:\bravo.png", "bravo.png", ".png", 10, DateTime.Now, false));

                var nav = new ExplorerNameNavigation();
                nav.SelectNext(listBox, 'B', 1000);
                Assert.AreEqual("beta.png", (listBox.SelectedItem as ExplorerEntry)?.Name);

                nav.SelectNext(listBox, 'B', 1100);
                Assert.AreEqual("bravo.png", (listBox.SelectedItem as ExplorerEntry)?.Name);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure is not null)
            throw new AssertFailedException("ListBox name navigation failed.", failure);
    }
}
