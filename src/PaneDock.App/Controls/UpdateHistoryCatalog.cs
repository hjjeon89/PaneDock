using System.Text;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

internal sealed record BuiltInReleaseEntry(
    Version Version,
    string Date,
    string Notes);

/// <summary>
/// Built-in changelog entries combined with live GitHub Releases notes (top 5).
/// </summary>
internal static class UpdateHistoryCatalog
{
    internal const int MaxDisplayedReleases = 5;

    internal static IReadOnlyList<BuiltInReleaseEntry> Entries { get; } =
    [
        new(new Version(1, 5, 0), "2026-12-29",
            "• 멀티컬러 벡터 아이콘 세트 적용, 창 크기에 따른 반응형 툴바·레이아웃 콤보박스 전환 및 다운로드 폴더 고정 버튼 추가\n" +
            "• Windows 탐색기 스타일 '날짜별 그룹 보기(폴더·파일 통합)', '썸네일(격자) 보기' 및 상시 '숨김 파일 표시(Ctrl+H)' 버튼·반투명 표시 추가\n" +
            "• ZIP 압축·해제(폴더별/현재 폴더/반대쪽 패널) 및 Alt+P ZIP 내부 미리보기 지원\n" +
            "• 하위 폴더 용량 점유율 막대 시각화(클릭 이동), 중복 파일 찾기(SHA-256), 파일 내용 검색(Grep · Ctrl+Shift+F), 일괄 변경(정규식·날짜·연번), 미리보기(JSON 정렬·Tail·SHA-256) 추가"),
        new(new Version(1, 4, 0), "2026-12-28",
            "• 즐겨찾기에 등록된 폴더 탭 머리글에 ★ 표시 및 탭 우클릭 즐겨찾기 추가/해제, 탭 잠금(🔒)·닫은 탭 복원(Ctrl+Shift+T) 추가\n" +
            "• Git 저장소 폴더에서 상단 '⑂ Git ▾' 메뉴 및 패널 브랜치 배지 클릭으로 Commit, Push, Pull, Fetch, Revert, Clean up, Switch/Checkout, Stash 등 실행 지원 (TortoiseGit 우선 / Git CLI 폴백)\n" +
            "• 주소창 한 번 클릭 바로 편집 및 cmd/wt/pwsh/powershell 실행, 파일 목록 전체 경로 복사(Ctrl+Shift+C)\n" +
            "• 작업공간 프리셋(⊞ 프리셋 ▾) 저장/전환, 폴더 비교 차이 항목 복사(차이 복사 ▾), 선택 파일 빠른 미리보기(👁 미리보기 · Alt+P) 추가"),
        new(new Version(1, 3, 1), "2026-12-18",
            "• Windows 탐색기에서 복사(Ctrl+C) 또는 잘라내기(Ctrl+X)한 파일을 PaneDock에 붙여넣기(Ctrl+V)할 때 실패하던 클립보드 비트마스크 처리 오류 수정"),
        new(new Version(1, 3, 0), "2026-12-18",
            "• 즐겨찾기(최대 9개 고정 폴더) 추가/관리 및 Ctrl+B, Ctrl+Shift+B, Ctrl+1–9 빠른 이동 지원\n" +
            "• 지정한 패널(1~4) 새 탭으로 경로 보내기(Ctrl+M) 및 두 패널 폴더 비교·차이만 보기(F8) 추가\n" +
            "• 검색 결과 팝업에서 Ctrl+C 파일 복사, Ctrl+Shift+C 경로 복사 및 우클릭/Windows Shell 메뉴(Shift+F10) 지원"),
        new(new Version(1, 2, 0), "2026-12-17",
            "• 실행 시 백그라운드(12시간 주기)로 GitHub 최신 릴리스를 확인해 새 버전이 있으면 상단 아이콘 배지로 안내\n" +
            "• 상단 아이콘 버튼으로 최근 5개 업데이트 내용 확인 및 릴리스/다운로드 링크 열기\n" +
            "• 상단 'ⓘ 기능' 버튼으로 주요 기능 안내 창 표시"),
        new(new Version(1, 1, 2), "2026-12-17",
            "• 설치/재설치 전 실행 중이던 PaneDock이 있으면 완료 후 자동 재실행"),
        new(new Version(1, 1, 1), "2026-12-17",
            "• 루트 폴더 잠금 시 제자리 안전 교체, Modify 미설치 폴백 및 프로세스 종료 확인 보완"),
        new(new Version(1, 1, 0), "2026-12-17",
            "• 설치 시 Everything 미설치 PC 자동 설치 및 Setup 내장"),
        new(new Version(1, 0, 0), "2026-11-27",
            "• PaneDock V1.0.0 정식 릴리스 (다중 패널, Everything 검색, 폴더 분석, 일괄 변경, Git 상태 표시)")
    ];

    internal static string BuildSummaryText(
        Version currentVersion, UpdateCheckResult? remote, int maxCount = MaxDisplayedReleases)
    {
        var normalizedCurrent = UpdateCheckService.NormalizeVersion(currentVersion);
        var byVersion = new Dictionary<Version, (string Date, string Notes)>();

        if (remote?.Succeeded == true)
        {
            foreach (var release in remote.Releases)
            {
                var ver = UpdateCheckService.NormalizeVersion(release.Version);
                var date = release.PublishedAt?.ToLocalTime().ToString("yyyy-MM-dd") ?? "";
                var notes = string.IsNullOrWhiteSpace(release.Notes)
                    ? Entries.FirstOrDefault(e => e.Version == ver)?.Notes ?? release.Title
                    : release.Notes;
                byVersion[ver] = (date, notes.Trim());
            }
        }

        foreach (var entry in Entries)
        {
            if (!byVersion.ContainsKey(entry.Version))
                byVersion[entry.Version] = (entry.Date, entry.Notes);
        }

        var items = byVersion
            .OrderByDescending(pair => pair.Key)
            .Take(Math.Max(1, maxCount))
            .ToArray();

        var sb = new StringBuilder();
        for (var i = 0; i < items.Length; i++)
        {
            var (version, (date, notes)) = items[i];
            var tag = version > normalizedCurrent ? " [새 버전]"
                : version == normalizedCurrent ? " [현재 버전]" : "";
            var datePart = string.IsNullOrWhiteSpace(date) ? "" : "  " + date;
            sb.Append($"V{version}{datePart}{tag}");
            sb.AppendLine();
            sb.AppendLine(notes);
            if (i + 1 < items.Length)
                sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }
}
