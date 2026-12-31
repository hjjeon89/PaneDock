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
        new(new Version(1, 4, 3), "2026-12-31",
            "• 날짜별 그룹 보기에서 파일 클릭 시 간헐적으로 체크박스처럼 누적 선택·해제되거나 더블클릭 시 이전 선택 항목이 실행되던 버그 수정(그룹 Expander Focusable 비활성화, 날짜별 보기 중 DataGrid VirtualizationMode.Standard 전환, 일반 좌클릭 단일 선택 및 더블클릭 클릭 대상 직접 실행 보장, 드래그 시작 전 마우스 캡처 정리)"),
        new(new Version(1, 4, 2), "2026-12-31",
            "• 세로 모니터용 '세로 3분할(3↕)'·'세로 4분할(4↕)' 레이아웃 추가(다중 분할선 드래그 및 행별 분할 비율 자동 저장/복원, 총 8가지 레이아웃 지원)\n" +
            "• 비-Git 폴더에서도 상단 'Git ▾' 메뉴로 원격 저장소 Clone(복제) 지원(TortoiseGit / Git CLI 대화상자·URL 기반 폴더명 자동 추천)\n" +
            "• 패널별 개별 폴더 트리를 좌측 단일 공유 폴더 트리(활성 패널 PANE 1~4 배지·연동 경로 표시, 드라이브/폴더 아이콘·다크모드 셰브론·선택 강조 UI 개선 및 F6 전환)로 통합\n" +
            "• 좌측 공유 폴더 트리에 로컬 Git 저장소 루트 배지 표시(비-검정 멀티컬러 브랜치 배지, 네트워크 경로 제외)\n" +
            "• 종료 및 Windows 로그오프 시 레이아웃·좌측 폴더 트리·우측 미리보기 열림 상태 및 너비 자동 저장·복원, 우측 상단 '환경 설정(⚙)' 팝업에 'Windows 시작 시 자동 실행' 옵션 추가(제거 시 자동 정리)\n" +
            "• 앱 실행 시 GitHub 최신 버전을 확인해 새 버전이 있으면 업데이트 여부 확인 팝업(원클릭 설치 파일 다운로드·자동 업데이트 실행 및 '이 버전 다시 알리지 않기' 지원)을 자동 표시\n" +
            "• 상단 레이아웃 선택을 콤보박스로 단일화하고 드롭다운 열기 시 너비가 우측으로 계속 늘어나던 ComboBox 템플릿 레이아웃 루프 수정\n" +
            "• 반응형 툴바·패널 주소창 크기 감지 대상을 외부 컨테이너(RootLayoutGrid/ExplorerPane)로 분리하고 히스테리시스(24px) 적용으로 경계 떨림 방지"),
        new(new Version(1, 4, 1), "2026-12-30",
            "• 우클릭 드래그 앤 드롭 지원: Windows 탐색기/바탕화면으로 우클릭 드래그 시 네이티브 Shell 메뉴(여기에 복사·여기에 이동·여기에 바로 가기 만들기) 표시 및 PaneDock 내부(패널·폴더·트리·탭) 우클릭 드롭 메뉴·.lnk 바로 가기 생성 추가\n" +
            "• Everything 검색, 직접 검색 및 현재 폴더 필터(Ctrl+F)에서 Windows 탐색기 방식의 와일드카드(dev*.exe, *.pdf, ?, |, !) 검색 지원"),
        new(new Version(1, 4, 0), "2026-12-29",
            "• 멀티컬러 벡터 아이콘 세트 적용, 창 크기에 따른 반응형 툴바·레이아웃 콤보박스 전환 및 다운로드 폴더 고정 버튼 추가\n" +
            "• Windows 탐색기 스타일 '날짜별 그룹 보기(폴더·파일 통합)', '썸네일(격자) 보기' 및 상시 '숨김 파일 표시(Ctrl+H)' 버튼·반투명 표시 추가\n" +
            "• ZIP 압축·해제(폴더별/현재 폴더/반대쪽 패널) 및 Alt+P ZIP 내부 미리보기, JSON 정렬·대용량 Tail·SHA-256 해시 복사 지원\n" +
            "• 하위 폴더 용량 점유율 막대 시각화(클릭 이동), 중복 파일 찾기(SHA-256), 파일 내용 검색(Grep · Ctrl+Shift+F), 일괄 변경(정규식·날짜·연번) 추가\n" +
            "• 즐겨찾기 탭 머리글 ★ 표시, 탭 잠금(🔒)·닫은 탭 복원(Ctrl+Shift+T), Git 메뉴(TortoiseGit 우선 / Git CLI 폴백), 주소창 터미널 실행, 작업공간 프리셋, 비교 차이 복사 추가"),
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
