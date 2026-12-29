using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

/// <summary>
/// Asynchronously decodes thumbnail previews for image entries without holding
/// file locks, backed by a bounded in-memory cache keyed by path, timestamp, and size.
/// </summary>
public static class ThumbnailImageLoader
{
    public const int DefaultDecodeWidth = 160;
    private const int MaxCachedThumbnails = 256;

    private static readonly object CacheGate = new();
    private static readonly Dictionary<ThumbnailKey, ImageSource?> Cache = [];
    private static readonly SemaphoreSlim DecodeLimiter = new(4);

    private readonly record struct ThumbnailKey(string Path, long ModifiedTicks, long? Size);

    public static readonly DependencyProperty EntryProperty =
        DependencyProperty.RegisterAttached(
            "Entry",
            typeof(ExplorerEntry),
            typeof(ThumbnailImageLoader),
            new PropertyMetadata(null, OnEntryChanged));

    public static ExplorerEntry? GetEntry(DependencyObject obj) =>
        (ExplorerEntry?)obj.GetValue(EntryProperty);

    public static void SetEntry(DependencyObject obj, ExplorerEntry? value) =>
        obj.SetValue(EntryProperty, value);

    private static void OnEntryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;

        if (e.NewValue is not ExplorerEntry entry
            || entry.IsDirectory
            || entry.IsDrive
            || !FilePreviewService.IsImageExtension(entry.Extension))
        {
            image.Source = null;
            return;
        }

        var key = new ThumbnailKey(entry.FullPath, entry.ModifiedAt.Ticks, entry.Size);
        lock (CacheGate)
        {
            if (Cache.TryGetValue(key, out var cached))
            {
                image.Source = cached;
                return;
            }
        }

        image.Source = null;
        _ = LoadAndAssignAsync(image, entry, key);
    }

    private static async Task LoadAndAssignAsync(Image image, ExplorerEntry entry, ThumbnailKey key)
    {
        await DecodeLimiter.WaitAsync().ConfigureAwait(false);
        ImageSource? loaded = null;
        try
        {
            loaded = await Task.Run(() => LoadThumbnailSync(entry.FullPath, DefaultDecodeWidth)).ConfigureAwait(false);
            lock (CacheGate)
            {
                if (Cache.Count >= MaxCachedThumbnails)
                    Cache.Clear();
                Cache[key] = loaded;
            }
        }
        finally
        {
            DecodeLimiter.Release();
        }

        if (loaded is null)
            return;

        await image.Dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(GetEntry(image), entry))
                image.Source = loaded;
        });
    }

    public static ImageSource? LoadThumbnailSync(string filePath, int decodeWidth = DefaultDecodeWidth)
    {
        if (string.IsNullOrWhiteSpace(filePath) || decodeWidth <= 0)
            return null;

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists
                || !FilePreviewService.IsImageExtension(info.Extension)
                || info.Length <= 0
                || info.Length > FilePreviewService.MaxImagePreviewBytes)
                return null;

            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream((int)Math.Min(info.Length, 1024 * 1024));
            stream.CopyTo(memory);
            memory.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = decodeWidth;
            bitmap.StreamSource = memory;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or NotSupportedException or ArgumentException
                                   or InvalidOperationException)
        {
            return null;
        }
    }
}
