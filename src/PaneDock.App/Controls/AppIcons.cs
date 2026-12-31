using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

/// <summary>
/// Resolves multi-color vector <see cref="DrawingImage"/> resources defined in
/// <c>Resources/Icons.xaml</c> and constructs crisp <see cref="Image"/> elements.
/// </summary>
public static class AppIcons
{
    public static IReadOnlyList<string> AllRequiredKeys { get; } =
    [
        "IconSearch",
        "IconInfo",
        "IconRefresh",
        "IconHelp",
        "IconSun",
        "IconMoon",
        "IconPreset",
        "IconStarOutline",
        "IconStarFilled",
        "IconSendTo",
        "IconCompare",
        "IconCopyDiff",
        "IconGitBranch",
        "IconPreview",
        "IconEdit",
        "IconFolder",
        "IconFolderOpen",
        "IconPc",
        "IconDesktop",
        "IconDownloads",
        "IconFilter",
        "IconKeyboard",
        "IconLock",
        "IconUnlock",
        "IconAdd",
        "IconBlocked",
        "IconDuplicate",
        "IconUndo",
        "IconLayoutSingle",
        "IconLayoutTwoColumns",
        "IconLayoutTwoRows",
        "IconLayoutThreeLeft",
        "IconLayoutThreeTop",
        "IconLayoutThreeRows",
        "IconLayoutFourGrid",
        "IconLayoutFourRows",
        "IconGitClone",
        "IconGitCommit",
        "IconGitPush",
        "IconGitPull",
        "IconGitFetch",
        "IconGitRevert",
        "IconGitClean",
        "IconGitSwitch",
        "IconGitStashSave",
        "IconGitStashPop",
        "IconGitLog",
        "IconGitDiff",
        "IconCalendar",
        "IconZip",
        "IconChartBar",
        "IconThumbnails",
        "IconHiddenFiles",
        "IconSettings"
    ];

    public static ImageSource? Get(string resourceKey) =>
        Application.Current?.TryFindResource(resourceKey) as ImageSource;

    public static Image Create(string resourceKey, double size = 14, Thickness? margin = null)
    {
        var image = new Image
        {
            Source = Get(resourceKey),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = margin ?? default
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    public static string GetLayoutIconKey(PaneLayout layout) => layout switch
    {
        PaneLayout.Single => "IconLayoutSingle",
        PaneLayout.TwoColumns => "IconLayoutTwoColumns",
        PaneLayout.TwoRows => "IconLayoutTwoRows",
        PaneLayout.ThreeLeft => "IconLayoutThreeLeft",
        PaneLayout.ThreeTop => "IconLayoutThreeTop",
        PaneLayout.ThreeRows => "IconLayoutThreeRows",
        PaneLayout.FourGrid => "IconLayoutFourGrid",
        PaneLayout.FourRows => "IconLayoutFourRows",
        _ => "IconLayoutSingle"
    };

    public static string GetGitActionIconKey(GitActionKind action) => action switch
    {
        GitActionKind.Clone => "IconGitClone",
        GitActionKind.Commit => "IconGitCommit",
        GitActionKind.Push => "IconGitPush",
        GitActionKind.Pull => "IconGitPull",
        GitActionKind.Fetch => "IconGitFetch",
        GitActionKind.Revert => "IconGitRevert",
        GitActionKind.CleanUp => "IconGitClean",
        GitActionKind.SwitchBranch => "IconGitSwitch",
        GitActionKind.StashSave => "IconGitStashSave",
        GitActionKind.StashPop => "IconGitStashPop",
        GitActionKind.Log => "IconGitLog",
        GitActionKind.StatusDiff => "IconGitDiff",
        GitActionKind.Sync => "IconRefresh",
        _ => "IconGitBranch"
    };
}
