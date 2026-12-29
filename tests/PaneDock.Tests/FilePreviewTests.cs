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

            // Tail mode reads the end of a large log file.
            var tailLog = Path.Combine(root, "tail.log");
            var headPadding = new string('X', FilePreviewService.MaxTextPreviewBytes + 256) + "\n";
            File.WriteAllText(tailLog, headPadding + "FINAL_TAIL_MARKER\n");
            var tailResult = await FilePreviewService.LoadPreviewAsync(tailLog, CancellationToken.None, tailMode: true);
            Assert.AreEqual(FilePreviewKind.Text, tailResult.Kind);
            Assert.IsTrue(tailResult.IsTruncated);
            Assert.IsTrue(tailResult.IsTailMode);
            StringAssert.Contains(tailResult.TextContent, "FINAL_TAIL_MARKER");

            // Pretty-print JSON & fallback on invalid JSON.
            var jsonFile = Path.Combine(root, "config.json");
            File.WriteAllText(jsonFile, "{\"name\":\"PaneDock\",\"version\":1}");
            var prettyResult = await FilePreviewService.LoadPreviewAsync(jsonFile, CancellationToken.None, prettyPrintJson: true);
            Assert.AreEqual(FilePreviewKind.Text, prettyResult.Kind);
            Assert.IsTrue(prettyResult.CanPrettyPrintJson);
            StringAssert.Contains(prettyResult.TextContent, "\n");

            // SHA-256 checksum without locking.
            var hash = await FilePreviewService.ComputeSha256Async(smallText, CancellationToken.None);
            Assert.AreEqual(64, hash.Length);
            File.Delete(smallText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
