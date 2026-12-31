using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

namespace PaneDock.App;

/// <summary>
/// Theme-aware confirmation and output dialogs used when TortoiseGit is not
/// installed and PaneDock runs Git actions directly via the Git CLI.
/// </summary>
internal static class GitCliDialogs
{
    public static (string Url, string? FolderName)? ShowCloneDialog(
        Window owner,
        string destinationDirectory)
    {
        var dialog = CreateDialogWindow(owner, "Git Clone (저장소 복제)", 540, 290, minHeight: 260);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(CreatePrimaryText($"대상 위치: {destinationDirectory}", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText("원격 Git 저장소 URL을 입력해 현재 폴더에 복제합니다.", 11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var urlPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        urlPanel.Children.Add(CreateSecondaryText("저장소 URL (HTTPS 또는 SSH)", 11, new Thickness(0, 0, 0, 4)));
        var urlBox = new TextBox { Padding = new Thickness(8, 6, 8, 6), FontSize = 12 };
        urlPanel.Children.Add(urlBox);
        Grid.SetRow(urlPanel, 1);
        root.Children.Add(urlPanel);

        var folderPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        folderPanel.Children.Add(CreateSecondaryText("대상 폴더 이름 (비우면 저장소 이름 자동 사용)", 11, new Thickness(0, 0, 0, 4)));
        var folderBox = new TextBox { Padding = new Thickness(8, 6, 8, 6), FontSize = 12 };
        folderPanel.Children.Add(folderBox);
        Grid.SetRow(folderPanel, 2);
        root.Children.Add(folderPanel);

        var validationText = CreateSecondaryText("", 11, new Thickness(0, 0, 0, 10));
        validationText.Foreground = Brushes.IndianRed;
        Grid.SetRow(validationText, 3);
        root.Children.Add(validationText);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cloneButton = new Button { Content = "Clone 실행", MinWidth = 96, IsDefault = true, IsEnabled = false };
        cloneButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        cloneButton.Click += (_, _) => dialog.DialogResult = true;
        footer.Children.Add(cloneButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        var folderEditedByUser = false;
        var syncingFolder = false;

        void RefreshValidation()
        {
            var error = GitCommandService.ValidateCloneInputs(urlBox.Text, folderBox.Text);
            validationText.Text = error ?? "";
            validationText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
            cloneButton.IsEnabled = error is null;
        }

        urlBox.TextChanged += (_, _) =>
        {
            if (!folderEditedByUser)
            {
                syncingFolder = true;
                folderBox.Text = GitCommandService.SuggestCloneDirectoryName(urlBox.Text);
                syncingFolder = false;
            }
            RefreshValidation();
        };

        folderBox.TextChanged += (_, _) =>
        {
            if (!syncingFolder)
                folderEditedByUser = !string.IsNullOrWhiteSpace(folderBox.Text);
            RefreshValidation();
        };

        dialog.Content = root;
        dialog.Loaded += (_, _) =>
        {
            RefreshValidation();
            urlBox.Focus();
        };

        if (dialog.ShowDialog() != true)
            return null;

        var trimmedFolder = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
        return (urlBox.Text.Trim(), trimmedFolder);
    }

    public static async Task<(string Message, bool StageAll)?> ShowCommitDialogAsync(
        Window owner,
        string gitCliPath,
        string repoRoot,
        string branch)
    {
        var dialog = CreateDialogWindow(owner, "Git Commit (커밋)", 540, 440, minHeight: 360);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(CreatePrimaryText($"저장소: {repoRoot}  (⑂ {branch})", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText("변경 사항 확인 후 커밋 메시지를 입력하세요.", 11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var statusBox = CreateMonospaceTextBox("변경 상태를 불러오는 중…");
        statusBox.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetRow(statusBox, 1);
        root.Children.Add(statusBox);

        var stageAllCheck = new CheckBox
        {
            Content = "모든 변경·미추적 파일 스테이징 (git add -A)",
            IsChecked = true,
            Margin = new Thickness(0, 0, 0, 10),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        stageAllCheck.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        Grid.SetRow(stageAllCheck, 2);
        root.Children.Add(stageAllCheck);

        var messagePanel = new Grid();
        messagePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        messagePanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var msgLabel = CreateSecondaryText("커밋 메시지 (Ctrl+Enter: 커밋 실행)", 11, new Thickness(0, 0, 0, 4));
        Grid.SetRow(msgLabel, 0);
        messagePanel.Children.Add(msgLabel);

        var messageBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12
        };
        Grid.SetRow(messageBox, 1);
        messagePanel.Children.Add(messageBox);
        Grid.SetRow(messagePanel, 3);
        root.Children.Add(messagePanel);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Right);
        var commitButton = new Button { Content = "커밋 실행", MinWidth = 96, IsEnabled = false };
        commitButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        buttons.Children.Add(commitButton);
        buttons.Children.Add(cancelButton);
        footer.Children.Add(buttons);
        var hintText = CreateSecondaryText("", 11);
        hintText.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(hintText);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        dialog.Content = root;

        using var cts = new CancellationTokenSource();
        dialog.Closed += (_, _) => cts.Cancel();
        dialog.Loaded += async (_, _) =>
        {
            messageBox.Focus();
            var statusResult = await GitCommandService.RunGitCliAsync(
                gitCliPath, repoRoot, ["status", "--short", "--branch"], cts.Token);
            if (!dialog.IsLoaded)
                return;
            statusBox.Text = statusResult.Succeeded
                ? statusResult.GetCombinedOutput()
                : $"상태 조회 실패: {statusResult.GetCombinedOutput()}";
        };

        messageBox.TextChanged += (_, _) =>
            commitButton.IsEnabled = !string.IsNullOrWhiteSpace(messageBox.Text);
        messageBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control
                && !string.IsNullOrWhiteSpace(messageBox.Text))
            {
                e.Handled = true;
                dialog.DialogResult = true;
            }
        };
        commitButton.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(messageBox.Text))
            {
                hintText.Text = "커밋 메시지를 입력하세요.";
                return;
            }
            dialog.DialogResult = true;
        };

        return dialog.ShowDialog() == true
            ? (messageBox.Text.Trim(), stageAllCheck.IsChecked == true)
            : null;
    }

    public static IReadOnlyList<GitRevertCandidate>? ShowRevertDialog(
        Window owner,
        string repoRoot,
        IReadOnlyList<GitRevertCandidate> candidates)
    {
        var dialog = CreateDialogWindow(owner, "Git Revert (변경 되돌리기)", 560, 440, minHeight: 340);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(CreatePrimaryText($"저장소: {repoRoot}", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText(
            "선택한 추적 파일의 로컬 수정 사항을 마지막 커밋 상태로 되돌립니다. 새로 추가된(A) 파일은 스테이징만 해제되고 파일은 보존됩니다.",
            11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var checkBoxes = new List<(CheckBox Box, GitRevertCandidate Candidate)>();
        var selectBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var selectAllBtn = new Button { Content = "전체 선택", MinHeight = 0, Padding = new Thickness(8, 3, 8, 3), FontSize = 11 };
        var unselectAllBtn = new Button { Content = "전체 해제", MinHeight = 0, Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(4, 2, 2, 2) };
        selectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes) box.IsChecked = true;
        };
        unselectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes) box.IsChecked = false;
        };
        selectBar.Children.Add(selectAllBtn);
        selectBar.Children.Add(unselectAllBtn);
        Grid.SetRow(selectBar, 1);
        root.Children.Add(selectBar);

        var listBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8)
        };
        listBorder.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
        listBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        var listPanel = new StackPanel();
        foreach (var item in candidates)
        {
            var tag = item.IsNewlyAdded ? $"[{item.StatusCode.Trim()} 스테이징 해제]" : $"[{item.StatusCode.Trim()}]";
            var box = new CheckBox
            {
                Content = $"{tag}  {item.RelativePath}",
                IsChecked = true,
                Margin = new Thickness(2, 3, 2, 3),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12
            };
            box.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            checkBoxes.Add((box, item));
            listPanel.Children.Add(box);
        }

        listBorder.Child = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listPanel
        };
        Grid.SetRow(listBorder, 2);
        root.Children.Add(listBorder);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var revertButton = new Button { Content = "선택 항목 되돌리기", MinWidth = 128 };
        revertButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        revertButton.Click += (_, _) =>
        {
            if (checkBoxes.Any(pair => pair.Box.IsChecked == true))
                dialog.DialogResult = true;
        };
        footer.Children.Add(revertButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        dialog.Content = root;
        if (dialog.ShowDialog() != true)
            return null;

        return checkBoxes
            .Where(pair => pair.Box.IsChecked == true)
            .Select(pair => pair.Candidate)
            .ToArray();
    }

    public static async Task<bool?> ShowCleanUpDialogAsync(
        Window owner,
        string gitCliPath,
        string repoRoot,
        string? scopeDirectory)
    {
        var dialog = CreateDialogWindow(owner, "Git Clean up (미추적 파일 정리)", 560, 440, minHeight: 340);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var scopeLabel = string.IsNullOrWhiteSpace(scopeDirectory) ? repoRoot : scopeDirectory;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(CreatePrimaryText($"대상 위치: {scopeLabel}", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText(
            "아래 목록의 추적되지 않은 파일·폴더를 영구 삭제합니다(git clean). 실행 전 대상 목록을 확인하세요.",
            11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var includeIgnoredCheck = new CheckBox
        {
            Content = "무시된 파일(.gitignore)도 포함하여 정리 (-x)",
            IsChecked = false,
            Margin = new Thickness(0, 0, 0, 8)
        };
        includeIgnoredCheck.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        Grid.SetRow(includeIgnoredCheck, 1);
        root.Children.Add(includeIgnoredCheck);

        var previewBox = CreateMonospaceTextBox("정리 대상 목록을 확인하는 중…");
        Grid.SetRow(previewBox, 2);
        root.Children.Add(previewBox);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cleanButton = new Button { Content = "정리 실행", MinWidth = 96, IsEnabled = false };
        cleanButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        cleanButton.Click += (_, _) => dialog.DialogResult = true;
        footer.Children.Add(cleanButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        dialog.Content = root;

        CancellationTokenSource? previewCts = null;
        async Task RefreshPreviewAsync()
        {
            previewCts?.Cancel();
            previewCts?.Dispose();
            previewCts = new CancellationTokenSource();
            var token = previewCts.Token;

            cleanButton.IsEnabled = false;
            previewBox.Text = "정리 대상 목록을 확인하는 중…";
            var items = await GitCommandService.GetCleanUpPreviewAsync(
                gitCliPath, repoRoot, scopeDirectory, includeIgnoredCheck.IsChecked == true, token);
            if (token.IsCancellationRequested || !dialog.IsLoaded)
                return;

            if (items.Count == 0)
            {
                previewBox.Text = "정리할 미추적 파일이나 폴더가 없습니다.";
                cleanButton.IsEnabled = false;
            }
            else
            {
                previewBox.Text = $"총 {items.Count:N0}개 항목이 영구 삭제됩니다:{Environment.NewLine}{Environment.NewLine}"
                    + string.Join(Environment.NewLine, items);
                cleanButton.IsEnabled = true;
            }
        }

        includeIgnoredCheck.Checked += async (_, _) => await RefreshPreviewAsync();
        includeIgnoredCheck.Unchecked += async (_, _) => await RefreshPreviewAsync();
        dialog.Closed += (_, _) =>
        {
            previewCts?.Cancel();
            previewCts?.Dispose();
        };
        dialog.Loaded += async (_, _) => await RefreshPreviewAsync();

        return dialog.ShowDialog() == true ? includeIgnoredCheck.IsChecked == true : null;
    }

    public static async Task<(string BranchName, bool CreateNew)?> ShowSwitchBranchDialogAsync(
        Window owner,
        string gitCliPath,
        string repoRoot,
        string currentBranch)
    {
        var dialog = CreateDialogWindow(owner, "Git Switch / Checkout (브랜치 전환)", 500, 420, minHeight: 320);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(CreatePrimaryText($"저장소: {repoRoot}  (현재: ⑂ {currentBranch})", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText("전환할 로컬 브랜치를 선택하거나 새 브랜치 이름을 입력하세요.", 11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var branchList = new ListBox
        {
            Margin = new Thickness(0, 0, 0, 10),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12
        };
        branchList.SetResourceReference(Control.BackgroundProperty, "PanelBackground");
        branchList.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        branchList.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        Grid.SetRow(branchList, 1);
        root.Children.Add(branchList);

        var createNewCheck = new CheckBox
        {
            Content = "새 브랜치 생성 후 전환 (-c)",
            IsChecked = false,
            Margin = new Thickness(0, 0, 0, 6)
        };
        createNewCheck.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        Grid.SetRow(createNewCheck, 2);
        root.Children.Add(createNewCheck);

        var branchInput = new TextBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(branchInput, 3);
        root.Children.Add(branchInput);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var switchButton = new Button { Content = "브랜치 전환", MinWidth = 96, IsEnabled = false };
        switchButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        footer.Children.Add(switchButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        dialog.Content = root;

        using var cts = new CancellationTokenSource();
        dialog.Closed += (_, _) => cts.Cancel();
        dialog.Loaded += async (_, _) =>
        {
            var branches = await GitCommandService.GetLocalBranchesAsync(gitCliPath, repoRoot, cts.Token);
            if (!dialog.IsLoaded)
                return;
            foreach (var b in branches)
                branchList.Items.Add(b);
            branchInput.Focus();
        };

        branchList.SelectionChanged += (_, _) =>
        {
            if (branchList.SelectedItem is string selected)
                branchInput.Text = selected;
        };
        branchList.MouseDoubleClick += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(branchInput.Text))
                dialog.DialogResult = true;
        };
        branchInput.TextChanged += (_, _) =>
            switchButton.IsEnabled = !string.IsNullOrWhiteSpace(branchInput.Text);
        branchInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(branchInput.Text))
            {
                e.Handled = true;
                dialog.DialogResult = true;
            }
        };
        switchButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(branchInput.Text))
                dialog.DialogResult = true;
        };

        return dialog.ShowDialog() == true
            ? (branchInput.Text.Trim(), createNewCheck.IsChecked == true)
            : null;
    }

    public static (string? Message, bool IncludeUntracked)? ShowStashSaveDialog(
        Window owner,
        string repoRoot,
        string branch)
    {
        var dialog = CreateDialogWindow(owner, "Git Stash Save (임시 저장)", 480, 250, minHeight: 220);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(CreatePrimaryText($"저장소: {repoRoot}  (⑂ {branch})", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText("현재 작업 트리의 변경 사항을 Stash에 임시 저장합니다.", 11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var msgPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        msgPanel.Children.Add(CreateSecondaryText("Stash 설명 메시지 (선택 사항)", 11, new Thickness(0, 0, 0, 4)));
        var messageBox = new TextBox { Padding = new Thickness(8, 6, 8, 6), FontSize = 12 };
        msgPanel.Children.Add(messageBox);
        Grid.SetRow(msgPanel, 1);
        root.Children.Add(msgPanel);

        var includeUntrackedCheck = new CheckBox
        {
            Content = "추적되지 않은 파일도 포함 (-u)",
            IsChecked = true,
            Margin = new Thickness(0, 0, 0, 12)
        };
        includeUntrackedCheck.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        Grid.SetRow(includeUntrackedCheck, 2);
        root.Children.Add(includeUntrackedCheck);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var saveButton = new Button { Content = "임시 저장", MinWidth = 90, IsDefault = true };
        saveButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        saveButton.Click += (_, _) => dialog.DialogResult = true;
        footer.Children.Add(saveButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        dialog.Content = root;
        dialog.Loaded += (_, _) => messageBox.Focus();

        return dialog.ShowDialog() == true
            ? (string.IsNullOrWhiteSpace(messageBox.Text) ? null : messageBox.Text.Trim(),
                includeUntrackedCheck.IsChecked == true)
            : null;
    }

    public static GitStashEntry? ShowStashPopDialog(
        Window owner,
        string repoRoot,
        IReadOnlyList<GitStashEntry> stashes)
    {
        var dialog = CreateDialogWindow(owner, "Git Stash Pop (임시 저장 복원)", 560, 380, minHeight: 280);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(CreatePrimaryText($"저장소: {repoRoot}", 13, FontWeights.SemiBold));
        header.Children.Add(CreateSecondaryText("작업 트리에 복원하고 목록에서 제거할 Stash를 선택하세요.", 11, new Thickness(0, 3, 0, 0)));
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var listBox = new ListBox
        {
            Margin = new Thickness(0, 0, 0, 12),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12
        };
        listBox.SetResourceReference(Control.BackgroundProperty, "PanelBackground");
        listBox.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        listBox.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        foreach (var entry in stashes)
            listBox.Items.Add($"{entry.Reference}: {entry.Summary}");
        if (listBox.Items.Count > 0)
            listBox.SelectedIndex = 0;
        Grid.SetRow(listBox, 1);
        root.Children.Add(listBox);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var popButton = new Button { Content = "Stash Pop 실행", MinWidth = 112, IsDefault = true };
        popButton.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
        var cancelButton = new Button { Content = "취소", MinWidth = 76, IsCancel = true, Margin = new Thickness(6, 2, 0, 2) };
        popButton.Click += (_, _) =>
        {
            if (listBox.SelectedIndex >= 0)
                dialog.DialogResult = true;
        };
        listBox.MouseDoubleClick += (_, _) =>
        {
            if (listBox.SelectedIndex >= 0)
                dialog.DialogResult = true;
        };
        footer.Children.Add(popButton);
        footer.Children.Add(cancelButton);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        dialog.Content = root;
        return dialog.ShowDialog() == true && listBox.SelectedIndex >= 0 && listBox.SelectedIndex < stashes.Count
            ? stashes[listBox.SelectedIndex]
            : null;
    }

    public static async Task<GitCliExecutionResult?> RunWithOutputWindowAsync(
        Window owner,
        string title,
        string repoRoot,
        string branch,
        Func<CancellationToken, Task<GitCliExecutionResult>> operation)
    {
        var dialog = CreateDialogWindow(owner, title, 640, 440, minHeight: 320);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var statusText = CreatePrimaryText($"{title} 실행 중… (⑂ {branch})", 13, FontWeights.SemiBold);
        var commandText = CreateSecondaryText($"저장소: {repoRoot}", 11, new Thickness(0, 3, 0, 0));
        header.Children.Add(statusText);
        header.Children.Add(commandText);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var outputBox = CreateMonospaceTextBox("Git 명령을 실행하고 있습니다…");
        Grid.SetRow(outputBox, 1);
        root.Children.Add(outputBox);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var copyButton = new Button { Content = "결과 복사", MinWidth = 86, IsEnabled = false };
        var cancelButton = new Button { Content = "중단", MinWidth = 76, Margin = new Thickness(6, 2, 0, 2) };
        var closeButton = new Button { Content = "닫기", MinWidth = 76, IsCancel = true, IsEnabled = false, Margin = new Thickness(6, 2, 0, 2) };
        footer.Children.Add(copyButton);
        footer.Children.Add(cancelButton);
        footer.Children.Add(closeButton);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        dialog.Content = root;

        using var cts = new CancellationTokenSource();
        GitCliExecutionResult? result = null;
        var finished = false;

        cancelButton.Click += (_, _) =>
        {
            cancelButton.IsEnabled = false;
            statusText.Text = "작업 중단 중…";
            cts.Cancel();
        };
        copyButton.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(outputBox.Text))
                Clipboard.SetText(outputBox.Text);
        };
        closeButton.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, e) =>
        {
            if (!finished)
                cts.Cancel();
        };
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                result = await operation(cts.Token);
            }
            catch (OperationCanceledException)
            {
                result = new GitCliExecutionResult(false, -1, title, "", "사용자가 작업을 중단했습니다.", Canceled: true);
            }
            finally
            {
                finished = true;
            }

            if (!dialog.IsLoaded)
                return;

            cancelButton.IsEnabled = false;
            closeButton.IsEnabled = true;
            copyButton.IsEnabled = true;

            if (result is not null)
            {
                statusText.Text = result.Succeeded
                    ? $"{title} 완료 (⑂ {branch})"
                    : result.Canceled
                        ? $"{title} 중단됨"
                        : $"{title} 실패 (종료 코드 {result.ExitCode})";
                commandText.Text = result.CommandDisplay;
                outputBox.Text = result.GetCombinedOutput();
            }
            closeButton.Focus();
        };

        dialog.ShowDialog();
        return result;
    }

    private static Window CreateDialogWindow(Window owner, string title, double width, double height, double minHeight)
    {
        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            Width = width,
            Height = height,
            MinWidth = 440,
            MinHeight = minHeight,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SetResourceReference(Control.BackgroundProperty, "WindowBackground");
        dialog.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        return dialog;
    }

    private static TextBlock CreatePrimaryText(string text, double fontSize, FontWeight weight)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        return block;
    }

    private static TextBlock CreateSecondaryText(string text, double fontSize, Thickness? margin = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = margin ?? new Thickness(0)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return block;
    }

    private static TextBox CreateMonospaceTextBox(string initialText)
    {
        var box = new TextBox
        {
            Text = initialText,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Padding = new Thickness(8, 6, 8, 6)
        };
        return box;
    }
}
