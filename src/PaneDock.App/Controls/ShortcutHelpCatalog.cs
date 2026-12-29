namespace PaneDock.App.Controls;

internal sealed record ShortcutHelpEntry(string Keys, string Description,
    ExplorerShortcutAction? Action = null);

internal sealed record ShortcutHelpGroup(string Title, IReadOnlyList<ShortcutHelpEntry> Entries);

/// <summary>
/// Shortcuts shown by the in-app help panel. Keep action labels aligned with
/// ExplorerKeyboardShortcuts.Resolve; the corresponding regression test checks
/// that every supported explorer action has a help entry.
/// </summary>
internal static class ShortcutHelpCatalog
{
    internal static IReadOnlyList<ShortcutHelpGroup> Groups { get; } =
    [
        new("탐색 · 검색",
        [
            new("Backspace / Alt+←", "이전 방문 폴더", ExplorerShortcutAction.Back),
            new("Alt+→", "앞으로 이동", ExplorerShortcutAction.Forward),
            new("Alt+↑", "상위 폴더", ExplorerShortcutAction.Up),
            new("F5 / Ctrl+R", "새로 고침", ExplorerShortcutAction.Refresh),
            new("Ctrl+L / Alt+D / F4", "주소 입력", ExplorerShortcutAction.EditAddress),
            new("Ctrl+F", "현재 폴더 필터", ExplorerShortcutAction.Filter),
            new("Ctrl+H", "숨김 파일 · 폴더 표시 켜기 / 끄기", ExplorerShortcutAction.ToggleHiddenFiles),
            new("Ctrl+Shift+F", "폴더 내 파일 내용 검색 (Grep)", ExplorerShortcutAction.ContentSearch),
            new("Ctrl+E / F3", "전체 파일 검색", ExplorerShortcutAction.GlobalSearch),
            new("A–Z / Shift+A–Z", "파일 목록에서 이름 앞부분으로 선택 이동"),
            new("F6", "파일 목록·폴더 트리 포커스", ExplorerShortcutAction.FocusNextArea),
            new("Ctrl+M", "반대쪽(다음) 패널의 새 탭으로 현재 폴더 열기", ExplorerShortcutAction.MirrorPathToOtherPane),
            new("F8", "두 패널 폴더 비교 켜기 / 끄기", ExplorerShortcutAction.ToggleFolderCompare),
            new("Alt+P", "선택 파일 빠른 미리보기 열기 / 닫기", ExplorerShortcutAction.TogglePreview)
        ]),
        new("파일 · 폴더",
        [
            new("Enter", "선택 파일 열기 / 폴더 진입", ExplorerShortcutAction.Open),
            new("Ctrl+A", "전체 선택", ExplorerShortcutAction.SelectAll),
            new("Ctrl+C", "복사", ExplorerShortcutAction.Copy),
            new("Ctrl+Shift+C", "선택 항목(또는 현재 폴더) 전체 경로 복사", ExplorerShortcutAction.CopyPath),
            new("Ctrl+X", "잘라내기", ExplorerShortcutAction.Cut),
            new("Ctrl+V", "붙여넣기", ExplorerShortcutAction.Paste),
            new("F2", "이름 변경", ExplorerShortcutAction.Rename),
            new("Delete / Ctrl+D", "휴지통으로 삭제", ExplorerShortcutAction.Delete),
            new("Shift+Delete", "확인 후 영구 삭제", ExplorerShortcutAction.DeletePermanently),
            new("Ctrl+Shift+N", "새 폴더", ExplorerShortcutAction.NewFolder),
            new("Ctrl+Alt+N", "새 파일", ExplorerShortcutAction.NewFile),
            new("Alt+Enter", "선택 항목 속성", ExplorerShortcutAction.Properties),
            new("Shift+F10", "Windows Shell 파일 메뉴 열기", ExplorerShortcutAction.ContextMenu)
        ]),
        new("탭 관리",
        [
            new("Ctrl+T", "새 탭", ExplorerShortcutAction.NewTab),
            new("Ctrl+Shift+T", "최근 닫은 탭 복원", ExplorerShortcutAction.ReopenClosedTab),
            new("Ctrl+W", "현재 탭 닫기", ExplorerShortcutAction.CloseTab),
            new("Ctrl+Tab / Ctrl+PageDown", "다음 탭", ExplorerShortcutAction.NextTab),
            new("Ctrl+Shift+Tab / Ctrl+PageUp", "이전 탭", ExplorerShortcutAction.PreviousTab)
        ]),
        new("즐겨찾기",
        [
            new("Ctrl+B", "현재 폴더 즐겨찾기 추가/해제", ExplorerShortcutAction.ToggleBookmark),
            new("Ctrl+Shift+B", "즐겨찾기 목록 열기 / 닫기", ExplorerShortcutAction.OpenBookmarks),
            new("Ctrl+1–9", "즐겨찾기 1~9번 폴더 바로 열기", ExplorerShortcutAction.OpenBookmarkSlot)
        ]),
        new("도움말",
        [
            new("F1", "단축키 도움말 열기 / 닫기")
        ])
    ];
}
