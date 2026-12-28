using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Services;

[TestClass]
public sealed class FilePreviewTests
{
    [TestMethod]
    public async Task LoadsTextPreviewAndTruncatesLargeFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-PreviewTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var smallText = Path.Combine(root, "notes.md");
            File.WriteAllText(smallText, "# PaneDock\nHello preview");

            var smallResult = await FilePreviewService.LoadPreviewAsync(smallText, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Text, smallResult.Kind);
            Assert.IsFalse(smallResult.IsTruncated);
            StringAssert.Contains(smallResult.TextContent, "Hello preview");

            var readme = Path.Combine(root, "README");
            File.WriteAllText(readme, "extensionless readme");
            var readmeResult = await FilePreviewService.LoadPreviewAsync(readme, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Text, readmeResult.Kind);
            Assert.AreEqual("extensionless readme", readmeResult.TextContent);

            var largeText = Path.Combine(root, "big.log");
            File.WriteAllText(largeText, new string('A', FilePreviewService.MaxTextPreviewBytes + 512));
            var largeResult = await FilePreviewService.LoadPreviewAsync(largeText, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Text, largeResult.Kind);
            Assert.IsTrue(largeResult.IsTruncated);
            Assert.AreEqual(FilePreviewService.MaxTextPreviewBytes, largeResult.TextContent?.Length);

            var binaryDisguised = Path.Combine(root, "fake.txt");
            File.WriteAllBytes(binaryDisguised, [0x41, 0x42, 0x00, 0x43]);
            var binaryResult = await FilePreviewService.LoadPreviewAsync(binaryDisguised, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Unsupported, binaryResult.Kind);

            var imageFile = Path.Combine(root, "sample.png");
            File.WriteAllBytes(imageFile, [0x89, 0x50, 0x4E, 0x47]);
            var imageResult = await FilePreviewService.LoadPreviewAsync(imageFile, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Image, imageResult.Kind);

            var missing = await FilePreviewService.LoadPreviewAsync(Path.Combine(root, "missing.txt"), CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Error, missing.Kind);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
