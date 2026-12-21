# CpuSimNext (.NET 8 + WPF)

CPUSim 4.0.11(Java/JavaFX)의 아키텍처를 분석하여 C#(.NET 8)으로 재설계한 차세대 CPU 시뮬레이터 솔루션입니다.

## 프로젝트 구조
- `src/CpuSim.Core`: 하드웨어 모듈(`Register`, `RegisterArray`, `ConditionBit`, `FlatRam`), Decorator 기반 캐시(`CachedMemorySubsystem`), 5단계 파이프라인 엔진(`PipelinedEngine`)
- `src/CpuSim.Assembler`: 사용자 정의 구두점 렉서(`Lexer`), 2-패스 어셈블러(`Assembler`)
- `src/CpuSim.Serialization`: CPUSim 4.0.11 DTD XML(`.cpu`) 2-패스 로더(`LegacyCpuXmlLoader`)
- `src/CpuSim.Cli`: 커맨드라인 실행기 (`CpuSim.Cli.exe`)
- `src/CpuSim.Desktop`: **WPF 데스크톱 GUI (`CpuSim.Desktop.exe`, `net8.0-windows`)**
- `tests/CpuSim.Integration.Tests`: `Wombat1.cpu` 및 `W1-0.a` 기반 xUnit 통합 테스트

## 빌드 및 실행 방법 (Windows, .NET 8 SDK)

```powershell
dotnet restore
dotnet build
dotnet test
```

#### GUI 실행
```powershell
dotnet run --project src\CpuSim.Desktop
```
또는 빌드된 실행 파일을 직접 실행합니다:
`src\CpuSim.Desktop\bin\Debug\net8.0-windows\CpuSim.Desktop.exe`

## 단일 실행 파일(.exe) 빌드 (권장)
프로젝트 루트(CpuSimNext)에서 실행한다.

```PowerShell
dotnet publish src\CpuSim.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish\CpuSimNext-win-x64
```

출력 위치: .\publish\CpuSimNext-win-x64\CpuSim.Desktop.exe

참고: SampleAssignments 폴더(.cpu, .a 예제 파일)는 실행 파일과 같은 디렉터리에 자동 복사되므로, 배포 시 CpuSim.Desktop.exe와 SampleAssignments 폴더를 함께 전달해야 기본 샘플이 로드된다.

## 폴더 형태(다중 파일) 빌드
단일 파일 압축 해제 오버헤드 없이 즉시 실행을 원할 때 사용한다.

``` PowerShell
dotnet publish src\CpuSim.Desktop -c Release -r win-x64 --self-contained true -o .\publish\CpuSimNext-win-x64
```

<img width="1280" height="760" alt="image" src="https://github.com/user-attachments/assets/9ba5a420-7a24-4061-ad19-670625d08685" />
