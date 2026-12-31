namespace PaneDock.App.Controls;

internal sealed record FeatureGuideItem(string Title, string Description);

internal sealed record FeatureGuideGroup(string Title, IReadOnlyList<FeatureGuideItem> Items);

/// <summary>
/// Structured feature overview shown by <see cref="FeatureGuideWindow"/>.
/// Keep descriptions aligned with implemented PaneDock capabilities.
/// </summary>
internal static class FeatureGuideCatalog
{
    internal static IReadOnlyList<FeatureGuideGroup> Groups { get; } =
    [
        new("1. 다중 패널 · 레이아웃 · 탭",
        [
            new("1~4개 패널과 8가지 반응형 레이아웃",
                "단일(1), 좌우·상하 2분할(2↔/2↕), 3분할 3종(3L/3T/세로 3↕), 4분할 2종(2×2/세로 4↕)을 상단 레이아웃 콤보박스에서 선택하고 분할선 드래그로 크기를 조절합니다. 창 폭이 좁아지면 툴바 버튼이 아이콘 모드로 자동 전환됩니다."),
            new("패널별 독립 탭 · 드래그 이동 · 잠금 · 복원",
                "각 패널에서 독립 탭을 열고 탭 머리글을 끌어 순서를 바꾸거나 다른 패널로 이동할 수 있습니다. 우클릭 메뉴로 탭 복제·잠금(🔒)·날짜별 보기·썸네일 보기·패널 이동을 지원하며 Ctrl+Shift+T로 최근 닫은 탭을 복원합니다."),
            new("경로 보내기 · 폴더 비교 & 차이 복사",
                "상단 '보내기 ▾'로 대상 패널(1~4) 새 탭으로 보내거나 Ctrl+M으로 다음 패널에 바로 보냅니다. '비교'(F8)로 두 패널의 차이를 표시하고 '차이 복사 ▾'로 유일·최신 항목을 반대쪽 패널에 바로 복사할 수 있습니다."),
            new("작업공간 자동 저장 · 프리셋 전환",
                "종료 시 패널 배치·탭·테마·분할 비율을 workspace.json에 자동 저장하며, 상단 '프리셋 ▾'에서 자주 쓰는 작업공간 구성을 이름으로 최대 12개까지 저장·전환할 수 있습니다."),
        ]),
        new("2. 탐색 · 보기 모드 · 파일 목록",
        [
            new("PC · 바탕화면 · 다운로드 고정 바로가기 & Breadcrumb",
                "각 패널 상단의 PC·바탕화면·다운로드 고정 버튼으로 즉시 이동하며, 주소창 한 번 클릭 / Ctrl+L / Alt+D / F4 직접 경로 입력과 cmd/wt/pwsh/powershell 터미널 실행을 지원합니다."),
            new("날짜별 그룹 보기 · 썸네일 보기 · 숨김 파일 표시 (Ctrl+H)",
                "주소창 옆 달력 버튼으로 폴더와 파일을 통합해 날짜 그룹으로 묶어 보고, 격자 버튼으로 이미지 썸네일 모드로 전환하며, 숨김 파일 표시 버튼(Ctrl+H)으로 숨김 항목을 반투명하게 바로 표시할 수 있습니다."),
            new("즐겨찾기(고정 폴더) & 빠른 이동",
                "상단 ☆ 버튼, 탭 우클릭 또는 Ctrl+B로 최대 9개 폴더를 고정하고, 즐겨찾기 폴더를 연 탭 머리글에 ★ 표시를 보여줍니다. '즐겨찾기'(Ctrl+Shift+B) 목록에서 클릭·새 탭 열기·순서 변경 및 Ctrl+1–9 빠른 이동을 지원합니다."),
            new("폴더 트리 · 정렬 · 이름으로 빠른 선택 · 우클릭 드래그 · 실시간 감시",
                "패널별 폴더 트리와 정렬(이름·확장자·크기·유형·수정/생성 날짜), 영문자(A–Z) 빠른 선택을 제공합니다. 우클릭 드래그 앤 드롭으로 복사·이동·바로 가기 만들기(.lnk)를 지원하며 외부 파일 변경과 드라이브 연결 변화를 자동 감지합니다.")
        ]),
        new("3. 빠른 파일 검색 & 내용 검색 (Grep)",
        [
            new("상단 통합 검색 & Everything 인덱스 · 와일드카드",
                "상단 검색창에 입력하면 Everything 인덱스를 조회해 약 230ms 후 결과 팝업을 표시합니다. dev*.exe, *.pdf, ? 등 Windows 탐색기 방식의 와일드카드(현재 폴더 필터 Ctrl+F 포함)와 Everything 문법, 현재 폴더/전체 PC 범위 지정을 지원합니다."),
            new("폴더 내 파일 내용 검색 (Grep · Ctrl+Shift+F)",
                "검색 팝업의 '내용 검색 (Grep)' 탭 또는 Ctrl+Shift+F로 텍스트·코드·로그 파일 내부 문자열과 정규식을 검색하고, 일치 행을 더블클릭해 미리보기로 바로 확인할 수 있습니다."),
            new("검색 결과 정리 · 복사 · 우클릭 메뉴",
                "검색 결과에서 Ctrl/Shift 다중 선택, Ctrl+A 전체 선택, Ctrl+C 파일 복사, Ctrl+Shift+C 전체 경로 복사, Delete 휴지통 이동과 우클릭 메뉴(파일 열기·PaneDock/탐색기 위치 열기·Windows Shell 메뉴)를 바로 사용할 수 있습니다."),
        ]),
        new("4. 압축 · 일괄 변경 · 용량 분석 · 중복 찾기 · 미리보기",
        [
            new("ZIP 압축 · 압축 풀기 & 내부 미리보기",
                "상단 '압축 ▾' 메뉴에서 선택 항목을 덮어쓰기 없이 ZIP으로 압축하거나 폴더별/현재 위치/반대쪽 패널로 압축을 풀 수 있으며, 미리보기(Alt+P)로 ZIP 내부 파일 목록과 절감률을 확인합니다."),
            new("일괄 파일명 · 확장자 변경 (정규식 · 날짜 · 연번)",
                "상단 '일괄 변경' 창에서 문자열 치환·정규식(Regex)·수정 날짜 접두사(yyyyMMdd_)·연번 추가(001…)·확장자 변경을 미리보기하고 충돌을 사전 차단합니다. 마지막 변경 되돌리기도 지원합니다."),
            new("하단 용량 점유율 막대 & 중복 파일 찾기",
                "하단 폴더 분석 버튼을 클릭하면 하위 폴더별 용량 점유율(%) 막대(클릭 시 해당 폴더 이동)를 보여주고, '중복 파일 찾기' 탭에서 크기+SHA-256 검증으로 중복 파일을 찾아 휴지통으로 정리할 수 있습니다."),
            new("빠른 미리보기 (Alt+P · JSON 정렬 · Tail · SHA-256)",
                "상단 '미리보기' 버튼 또는 Alt+P로 텍스트·코드·이미지·ZIP을 파일 잠금 없이 확인하며, JSON 들여쓰기 정렬, 대용량 로그 끝부분(Tail) 보기, SHA-256 해시 계산·복사를 지원합니다."),
        ]),
        new("5. Git 상태 · 테마 · 단축키",
        [
            new("Git 브랜치 · 상태 오버레이 & 작업 메뉴",
                "Git 저장소에서 현재 브랜치와 파일·폴더 상태(✓ 정상, ● 수정, + 스테이징, ? 미추적, ! 충돌)를 표시하며, 상단 '⑂ Git ▾' 메뉴나 브랜치 배지를 클릭해 Commit·Push·Pull·Fetch·Revert·Clean up·Switch/Checkout·Stash 등을 실행합니다. TortoiseGit 설치 환경에서는 TortoiseGit 대화상자를, Git CLI만 설치된 환경에서는 내장 확인·결과 창을 자동 사용합니다."),
            new("Light / Dark 테마 · 단축키 · 버전 확인",
                "상단 테마 버튼으로 Light/Dark 모드를 전환하고, '?' 버튼(F1)으로 단축키 목록을, 상단 동기화 아이콘 버튼으로 새 버전 여부와 최신 변경 내용을 확인할 수 있습니다.")
        ])
    ];
}
