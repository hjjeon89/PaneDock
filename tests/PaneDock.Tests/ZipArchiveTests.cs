using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Services;

namespace PaneDock.Tests;

[TestClass]
public sealed class ZipArchiveTests
{
    [TestMethod]
    public async Task CompressInspectAndExtract_RoundTripsFilesAndEmptySubfolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ZipTests-" + Guid.NewGuid().ToString("N"));
        var sourceDir = Path.Combine(root, "source");
        var nestedDir = Path.Combine(sourceDir, "docs");
        var emptyDir = Path.Combine(sourceDir, "empty-sub");
        var extractRoot = Path.Combine(root, "out");
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(emptyDir);
        Directory.CreateDirectory(extractRoot);

        try
        {
            var topFile = Path.Combine(root, "hello.txt");
            var nestedFile = Path.Combine(nestedDir, "readme.md");
            File.WriteAllText(topFile, "hello world");
            File.WriteAllText(nestedFile, "# nested");

            var zipPath = ZipArchiveService.SuggestArchivePath([sourceDir, topFile], root);
            var compressResult = await ZipArchiveService.CompressAsync([sourceDir, topFile], zipPath);
            Assert.IsTrue(compressResult.Succeeded, compressResult.Error);
            Assert.AreEqual(2, compressResult.ProcessedCount);
            Assert.IsTrue(File.Exists(zipPath));

            // Inspect without locking.
            var summary = ZipArchiveService.Inspect(zipPath);
            Assert.AreEqual(2, summary.FileCount);
            Assert.AreEqual(1, summary.DirectoryCount);
            Assert.IsFalse(summary.IsTruncated);
            Assert.IsTrue(summary.Entries.Any(e => e.FullName == "hello.txt"));
            Assert.IsTrue(summary.Entries.Any(e => e.FullName == "source/docs/readme.md"));
            Assert.IsTrue(summary.Entries.Any(e => e.IsDirectory && e.FullName == "source/empty-sub/"));

            // Extract into subfolder.
            var extractSub = await ZipArchiveService.ExtractAsync(zipPath, extractRoot, createSubfolder: true);
            Assert.IsTrue(extractSub.Succeeded, extractSub.Error);
            Assert.AreEqual(2, extractSub.ProcessedCount);
            Assert.AreEqual("hello world", File.ReadAllText(Path.Combine(extractSub.OutputPath, "hello.txt")));
            Assert.AreEqual("# nested", File.ReadAllText(Path.Combine(extractSub.OutputPath, "source", "docs", "readme.md")));
            Assert.IsTrue(Directory.Exists(Path.Combine(extractSub.OutputPath, "source", "empty-sub")));

            // Extract in-place preserves existing files without overwriting.
            var existingHello = Path.Combine(extractRoot, "hello.txt");
            File.WriteAllText(existingHello, "keep-existing");
            var extractHere = await ZipArchiveService.ExtractAsync(zipPath, extractRoot, createSubfolder: false);
            Assert.IsTrue(extractHere.Succeeded, extractHere.Error);
            Assert.AreEqual("keep-existing", File.ReadAllText(existingHello));
            Assert.AreEqual("hello world", File.ReadAllText(Path.Combine(extractRoot, "hello (2).txt")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void SuggestPaths_AvoidOverwritingExistingArchivesAndFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ZipSuggest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var sampleFile = Path.Combine(root, "report.txt");
            File.WriteAllText(sampleFile, "data");

            var firstZip = ZipArchiveService.SuggestArchivePath([sampleFile], root);
            Assert.AreEqual(Path.Combine(root, "report.zip"), firstZip);
            File.WriteAllBytes(firstZip, [0x50, 0x4B]);

            var secondZip = ZipArchiveService.SuggestArchivePath([sampleFile], root);
            Assert.AreEqual(Path.Combine(root, "report (2).zip"), secondZip);

            var firstFolder = ZipArchiveService.SuggestExtractFolderPath(firstZip, root);
            Assert.AreEqual(Path.Combine(root, "report"), firstFolder);
            Directory.CreateDirectory(firstFolder);

            var secondFolder = ZipArchiveService.SuggestExtractFolderPath(firstZip, root);
            Assert.AreEqual(Path.Combine(root, "report (2)"), secondFolder);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_BlocksZipSlipPathTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ZipSlip-" + Guid.NewGuid().ToString("N"));
        var targetDir = Path.Combine(root, "safe");
        Directory.CreateDirectory(targetDir);

        try
        {
            Assert.ThrowsException<InvalidDataException>(() =>
                ZipArchiveService.ResolveSafeExtractPath(targetDir, "../evil.txt"));
            Assert.ThrowsException<InvalidDataException>(() =>
                ZipArchiveService.ResolveSafeExtractPath(targetDir, @"..\..\evil.txt"));
            Assert.ThrowsException<InvalidDataException>(() =>
                ZipArchiveService.ResolveSafeExtractPath(targetDir, @"C:\evil.txt"));
            Assert.ThrowsException<InvalidDataException>(() =>
                ZipArchiveService.ResolveSafeExtractPath(targetDir, "/etc/passwd"));

            var maliciousZip = Path.Combine(root, "malicious.zip");
            using (var stream = File.Create(maliciousZip))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../escaped.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("should not escape");
            }

            var result = await ZipArchiveService.ExtractAsync(maliciousZip, targetDir, createSubfolder: false);
            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(File.Exists(Path.Combine(root, "escaped.txt")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task FilePreviewService_PreviewsValidZipAndReportsCorruptZip()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaneDock-ZipPreview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var validZip = Path.Combine(root, "bundle.zip");
            using (var stream = File.Create(validZip))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("notes.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("zip preview content");
            }

            var preview = await FilePreviewService.LoadPreviewAsync(validZip, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Archive, preview.Kind);
            Assert.IsNotNull(preview.ArchiveSummary);
            Assert.AreEqual(1, preview.ArchiveSummary.FileCount);
            Assert.AreEqual("notes.txt", preview.ArchiveSummary.Entries[0].FullName);

            var corruptZip = Path.Combine(root, "broken.zip");
            File.WriteAllText(corruptZip, "not-a-zip");
            var corruptPreview = await FilePreviewService.LoadPreviewAsync(corruptZip, CancellationToken.None);
            Assert.AreEqual(FilePreviewKind.Error, corruptPreview.Kind);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
