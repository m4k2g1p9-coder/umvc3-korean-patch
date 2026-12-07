# 도구

패치를 만들고 검사하는 데 쓴 C# 소스와 표입니다. 패치를 설치만 할 사람에게는 필요 없습니다. 전체 흐름은 [기술 노트](../docs/technical-notes.md)에 있습니다.

모두 .NET Framework 4의 C# 컴파일러(`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, `-codepage:65001`)로 빌드합니다. `Arc.cs`, `Msd.cs`, `Gfd.cs`, `Tex.cs`, `Encode.cs`는 여러 도구가 함께 쓰는 공용 코드이고, `Tex.cs`를 쓰는 도구는 `-r:System.Drawing.dll`이 필요합니다.

## `src/`

| 파일 | 하는 일 |
|---|---|
| `Arc.cs` | ARC 읽기와 쓰기 |
| `Msd.cs` | MSD(메시지) 읽기와 쓰기 |
| `Gfd.cs` | FSD(글자 폭 표) 읽기와 쓰기 |
| `Tex.cs` | TEX(BC3 텍스처) 읽기, 쓰기, 복호화 |
| `Encode.cs` | 번역문 ↔ 글리프 코드 변환 |
| `Dump.cs`, `RepackTest.cs` | ARC 항목을 풀어 보고, 다시 묶어도 같은지 확인 |
| `Analyze.cs` | 글리프 코드 → 글자 표(`charmap.tsv`) 작성 |
| `MsdScan.cs` | 게임 전체 MSD의 언어별 글리프 코드 사용량 집계 |
| `AddGlyphs.cs` | TTF로 한글 글리프를 그려 글꼴 텍스처에 추가. 필요한 글꼴은 아래 참고 |
| `Compact.cs`, `Relayout.cs`, `Relay.cs` | 글꼴 텍스처의 칸 배치와 크기 변경 |
| `MkPerm.cs` | 한글과 한자의 자리 교환표(`perm.tsv`, `reloc.tsv`) 작성 |
| `PermFont.cs` | 교환표를 글꼴에 적용 |
| `PermMsd.cs` | 교환표를 다른 언어 MSD에 적용 |
| `Build.cs` | 검수에서 고친 행(`fix`)만 글리프 코드로 부호화해 이전 판(이 프로젝트의 첫 초안) ARC의 영어 슬롯 MSD에 덮어쓰고 글꼴을 교체해 ARC를 만듦. 나머지 행은 입력 ARC의 내용을 그대로 둠 |
| `Verify.cs` | 만든 ARC의 MSD를 다시 풀어 번역문과 대조 |
| `ArcEdit.cs`, `Swap.cs` | ARC 항목 추가, 삭제, 교체 |
| `ParseFixes.cs`, `Sync.cs` | 번역 검수 문서와 `final_ko.tsv` 사이의 변환. 검수 문서에는 게임 원문이 들어 있어 이 저장소에 싣지 않았습니다 |
| `MkPatch.cs` | 원본과 패치된 ARC에서 배포용 차분 패치(`.kpatch`) 작성. `installer/KoPatch.cs`와 함께 빌드 |
| `KpAudit.cs` | `.kpatch`에 실린 바이트가 무엇인지 글리프 칸과 문자 종류별로 집계. `installer/KoPatch.cs`, `Tex.cs`와 함께 빌드 |
| `FixBody.cs` | 빌드 3에서 빌드 4를 만든 단계. 본문 글꼴 `nrodinpro`에 Noto Sans KR Regular로 다시 그린 97자를 최종 코드에 넣고, 메시지가 쓰지 않는데 원본과 달랐던 칸 160개를 원본 픽셀과 폭으로 되돌림. 그 전에 코드 대응이 맞는지와 그 칸을 쓰는 메시지가 없는지 확인 |

### `AddGlyphs.cs`에 필요한 글꼴

Windows 시스템 글꼴 가운데에는 Windows에 함께 설치되는 Noto Sans KR 가변 글꼴(`NotoSansKR-VF.ttf`)만 씁니다. 제목 글꼴 `bada_b`를 그리고, 검은고딕과 개구체에 없는 글자를 대신 그리는 데 씁니다. 나머지는 `--fonts`로 지정한 폴더에 넣어 둡니다. 필요한 글꼴이 없으면 메시지를 내고 멈춥니다.

| 파일 | 쓰는 곳 |
|---|---|
| `NotoSansKR-Regular.ttf` (`NotoSansKR-Medium.ttf`도 있으면 후보로 함께 비교) | 본문 `nrodinpro`. Google Fonts의 정적 TTF |
| `BlackHanSans-Regular.ttf` | `bada`, `news` |
| `Gaegu-Regular.ttf`, `Gaegu-Bold.ttf` | `acme` |

- GDI+는 정적 파일을 읽어도 같은 이름으로 설치된 가변 글꼴로 그려 버리므로, 정적 파일은 고유한 글꼴 이름을 붙인 임시 사본으로 읽습니다.
- 32px인 본문 글꼴 칸에서 처음 고른 크기로 그린 글리프 일부가 칸 밖으로 나가면, 글리프를 칸 안으로 옮긴 상태로 크기와 위치 맞춤을 다시 합니다. 이 과정 없이 칸에 들어가는 글꼴은 결과가 전과 똑같습니다.

## `data/`

| 파일 | 내용 |
|---|---|
| `charmap.tsv` | 글리프 코드 → 글자 (코드 재배치 전 기준, 영어 슬롯에서의 사용 횟수 포함). 마지막 열의 `patch`와 머리말의 "previous Korean patch"는 이 프로젝트의 첫 초안에서 넣은 글리프라는 뜻이며, 다른 사람의 패치가 아닙니다 |
| `newglyphs.tsv` | 첫 초안 뒤에 새로 그려 넣은 97자(한글 96자와 `氣`)의 재배치 전 코드와 글자 |
| `reloc.tsv` | 재배치 전 코드 → 최종 코드 |
| `perm.tsv` | 한글 342자와 한자 342자의 자리 교환표 (양방향) |
| `final_codes.tsv` | 최종 글리프 코드 → 글자 |
| `final_codes_build2.tsv`, `reloc_build2.tsv` | `MkPerm.cs`의 입력 (자리 교환 전 단계) |
| `msdmap.tsv` | 번역을 넣는 영어 슬롯 MSD 167개의 위치와 메시지 수 |

번역문은 [`translation/final_ko.tsv`](../translation/final_ko.tsv)에 있습니다. 열은 `id`(메시지 묶음과 번호), `ko`(번역문), `flag`(`base` 초안 그대로, `fix` 검수에서 고침, `hold` 보류), `kind`, `en_empty`(영어 원문이 비어 있으면 1)입니다. `kind`는 비어 있거나 `더미`, `빈 슬롯`, `글꼴 시험`, `일본어 기준`, `일본어 기준 · 대조용`, `길이` 가운데 하나입니다. `길이`는 초안에서 원문보다 줄 수가 많아 검수에서 줄 수를 맞춘 150행입니다.

번역문 칸의 표기는 다음과 같습니다.

- `\n`(역슬래시와 n 두 글자)은 줄바꿈, `\\`는 역슬래시 한 글자입니다.
- 이렇게 얻은 역슬래시 바로 뒤에 문장부호가 오면 역슬래시는 빠지고 그 문장부호만 들어갑니다(Markdown식 이스케이프). 그래서 `\\[레벨 3\\]`은 게임에 `[레벨 3]`으로 들어갑니다. 파일에는 `\\[`, `\\]`, `\\_`, `\\*`가 있습니다.
- `&amp;`, `&lt;`, `&gt;`는 `&`, `<`, `>`입니다.
- `{FF09}`처럼 중괄호 안에 16진수 네 자리를 쓴 표기는 그 코드를 그대로 넣습니다. 대부분 제어 코드(버튼 그림, 색, 변수 자리)이고, `{005F}`, `{0E21}`처럼 글리프 코드를 직접 적은 것도 몇 개 있습니다.
- 칸 전체가 `∅`이면 빈 메시지입니다.

`src/`의 도구 일부(`Build.cs`, `Analyze.cs`, `ParseFixes.cs`, `Sync.cs`)는 작업할 때의 폴더 구성을 그대로 전제합니다. `<루트>/도구`에 표, `<루트>/패치`에 패치된 ARC, `<루트>/원본백업`에 원본 ARC가 있다고 보고 읽습니다. 이 저장소의 `data/`와 `translation/`을 그 구성으로 옮겨 놓고 써야 합니다.
