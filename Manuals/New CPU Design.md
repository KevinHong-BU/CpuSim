**결론:** `CpuSimNext`에서 새로운 CPU를 설계하려면 CPUSim 4.0.11 DTD 호환 XML(`.cpu`) 명세에 따라 **① ISA 비트 필드(`<Field>`) → ② 데이터패스 하드웨어 모듈(`<Register>`, `<RegisterArray>`, `<RAM>`, `<ConditionBit>`) → ③ 15종 마이크로명령어(RTL 연산) → ④ Fetch/Execute 제어 시퀀스(`<FetchSequence>`, `<MachineInstruction>`)** 순으로 정의한 뒤, `CpuSim.Desktop`에서 로드·어셈블·검증하면 된다.

**근거:** `CpuSim.Serialization`의 `LegacyCpuXmlLoader`는 3-패스 파서(Pass 1: 하드웨어·필드 인스턴스화, Pass 2: `ConditionBit` IDREF 바인딩, Pass 3: 15종 마이크로명령어 및 명령어 집합 해석)로 동작하며, `CpuSim.Assembler`와 `RtlSequentialEngine`은 `.cpu` 파일에 선언된 메타데이터만으로 어셈블러와 실행 엔진을 동적 구성하기 때문이다.

---

## 1. `.cpu` XML 최상위 구조 및 필수 메타데이터

새로운 CPU 명세 파일(`MyCpu.cpu`)은 루트 `<Machine name="...">` 아래에 선언적 하드웨어·제어 블록을 배치하는 구조다. `LegacyCpuXmlLoader`가 반드시 참조하는 핵심 메타데이터 태그는 다음과 같다.

| XML 태그 | 필수 속성 | 역할 및 `CpuSimNext` 해석 규칙 |
| --- | --- | --- |
| `<IndexingInfo>` | `indexFromRight` | `false`(기본값): MSB=0 기준 비트 인덱싱, `true`: LSB=0 기준 |
| `<ProgramCounterInfo>` | `programCounter` | PC 역할을 수행할 `<Register>`의 `id` 참조 (`IDREF`) |
| `<LoadingInfo>` | `ram`, `startingAddress` | 어셈블된 기계어 이미지가 적재될 주 `<RAM>`과 시작 주소 |
| `<PunctChar>` | `char`, `use` | 어셈블러 렉서 구두점 규칙 (`label=":"`, `comment=";"`, `pseudo="."`) |
| `<EQU>` | `name`, `value` | 전역 기호 상수(예: `R0=0`..`R7=7`). 어셈블러 Pass 1에 자동 주입

 |

---

## 2. 단계별 CPU 설계 절차

### 2.1 1단계: 명령어 비트 필드(`<Field>`) 설계

고정 길이 명령어(예: 16-bit 또는 32-bit)를 구성하는 비트 슬라이스를 정의한다. 모든 `<MachineInstruction>`의 `instructionFormat`에 나열된 필드들의 `numBits` 합은 명령어 워드 폭과 정확히 일치해야 한다.

```xml
<Field name="op"      type="required" numBits="4" relativity="absolute" signed="false" defaultValue="0" id="f_op" />
<Field name="rd"      type="required" numBits="3" relativity="absolute" signed="false" defaultValue="0" id="f_rd" />
<Field name="rs1"     type="required" numBits="3" relativity="absolute" signed="false" defaultValue="0" id="f_rs1" />
<Field name="imm6"    type="required" numBits="6" relativity="absolute" signed="false" defaultValue="0" id="f_imm6" />
<Field name="unused6" type="ignored"  numBits="6" relativity="absolute" signed="false" defaultValue="0" id="f_u6" />

```

* `type="required"`: 어셈블리 피연산자로 반드시 입력받는 필드.
* `type="ignored"`: 어셈블리 구문에서 생략되며 `defaultValue`로 패딩되는 필드.
* `instructionFormat`의 **첫 번째 필드**는 반드시 오피코드(Opcode) 필드여야 한다.

### 2.2 2단계: 데이터패스 하드웨어 모듈 설계

* **개별 레지스터 (`<Register>`):** `pc`, `ir`, `mar`, `mdr`, `aluA`, `aluB`, `aluOut`, `status` 등 데이터패스 래치를 정의한다. `width`는 1~64비트, `readOnly="true"`는 쓰기 무시(하드와이어드 상수 레지스터)로 동작한다.
* **범용 레지스터 파일 (`<RegisterArray>`):** RISC 구조의 GPR(`R0`~`R7` 등)은 `<RegisterArray>` 하위에 `<Register>`를 열거한다. `CpuSimNext`는 배열 인덱싱과 개별 레지스터 IDREF 참조를 모두 지원하며, WPF **Registers** 탭에 자동 바인딩된다.
* **컨디션 비트 (`<ConditionBit>`):** `status` 레지스터의 특정 비트(`bit="0"`)를 플래그로 매핑한다. **`halt="true"`** 속성을 가진 비트가 `1`로 설정되면 `RtlSequentialEngine`이 실행을 종료하고 5단계 파이프라인 드레인을 시작한다.
* **메모리 (`<RAM>`):** `length`(바이트 수)와 `cellSize="8"`을 지정한다. *(제약: 현재 `FlatRam` 구현은 8-bit 셀 단위만 지원한다.)*



### 2.3 3단계: 마이크로명령어(RTL) 정의

`CpuSimNext` 코어(`Microinstructions.cs`)는 아래 **15종 마이크로명령어**를 지원한다. 모든 요소는 고유한 `id`를 가져야 하며, 참조 대상은 반드시 앞서 선언된 `id`와 일치해야 한다.

| 분류 | XML 태그 | 주요 속성 및 RTL 동작 |
| --- | --- | --- |
| 레지스터 전송 | `<TransferRtoR>` | `source`, `srcStartBit`, `dest`, `destStartBit`, `numBits` |
| 레지스터 파일 | `<TransferAtoR>`, `<TransferRtoA>` | `index`, `indexStart`, `indexNumBits`로 `RegisterArray` 동적 인덱싱 |
| 메모리 접근 | `<MemoryAccess>` | `direction` (`read`|`write`), `memory`, `data`, `address` |
| 산술 연산 | `<Arithmetic>` | `type` (`ADD`|`SUBTRACT`|`MULTIPLY`|`DIVIDE`), `source1`, `source2`, `destination`, `overflowBit`, `carryBit` |
| 논리 연산 | `<Logical>` | `type` (`AND`|`OR`|`NAND`|`NOR`|`XOR`|`NOT`) |
| 시프트 연산 | `<Shift>` | `type` (`logical`|`arithmetic`|`cyclic`), `direction` (`left`|`right`), `distance` |
| 증감 / 상수 | `<Increment>`, `<Set>` | `register`에 `delta` 가산 / 특정 비트 슬라이스에 `value` 직접 설정 |
| 조건 제어 | `<Test>`, `<Branch>` | 비교(`EQ`|`NE`|`LT`|`GT`|`LE`|`GE`) 참일 때 `omission`만큼 스킵 / 무조건 `amount` 분기 |
| 시스템 제어 | `<Decode>`, `<SetCondBit>`, `<IO>`, `<End>` | `ir` 디코드 / 컨디션 비트 설정 / 정수 I/O (`input`|`output`) / 명령어 사이클 종료

 |

### 2.4 4단계: `<FetchSequence>` 및 `<MachineInstruction>` 구성

1. **`<FetchSequence>`:** 매 명령어 사이클 시작 시 실행되는 공통 시퀀스다. 일반적으로 `pc→mar` → `Main[mar]→mdr` → `mdr→ir` → `Inc-pc` → `decode-ir` 순으로 구성한다.
2. **`<MachineInstruction>`:** 각 명령어의 `opcode`(16진수 문자열), `instructionFormat`, `assemblyFormat`, `instructionColors`(WPF **Machine ISA** 비트 패턴 뷰어 색상, `#RRGGBB` 공백 구분)를 지정하고, 내부에 실행할 `<Microinstruction microRef="..."/>` 시퀀스를 배치한다. 마지막은 반드시 `<End>`를 참조해야 한다.

```xml
<MachineInstruction name="addi" opcode="8"
    instructionFormat="op rd rs1 imm6"
    assemblyFormat="op rd rs1 imm6"
    instructionColors="#ae92d7 #acd0a5 #b68699 #f1fda3"
    assemblyColors="#ae92d7 #acd0a5 #b68699 #f1fda3">
    <Microinstruction microRef="TrR_rs1toA" />
    <Microinstruction microRef="Set_clearB" />
    <Microinstruction microRef="Tr_imm2B" />
    <Microinstruction microRef="Arith_add" />
    <Microinstruction microRef="TrA_out2rd" />
    <Microinstruction microRef="End_cycle" />
</MachineInstruction>

```

---

## 3. 검증 및 디버깅 체크리스트

1. **XML/IDREF 정합성 확인:** `CpuSim.Desktop`에서 **Open .cpu**로 로드 시 파싱 오류나 `KeyNotFoundException`이 발생하면 `id`/`IDREF` 오타 또는 선언 누락을 점검한다.
2. **ISA 비트 패턴 검증:** **Machine ISA** 탭에서 각 명령어를 클릭하여 하단 `Instruction Bit Pattern` 패널의 비트 범위(`b15..b0`)와 Opcode 이진값이 의도대로 정렬되었는지 확인한다.
3. **비트 인덱싱 방향 주의:** `indexFromRight="false"`(MSB=0) 기준에서 16비트 `IR`의 하위 6비트 `imm6`는 `srcStartBit="10"`, `numBits="6"`이다. `aluB` 하위 6비트로 복사할 때도 `destStartBit="10"`으로 맞추고, 사전에 `<Set>`으로 `aluB`를 `0`으로 초기화해야 상위 비트 오염을 막을 수 있다.
4. **단위 테스트 자동화:** `tests/CpuSim.Integration.Tests/Wombat1IntegrationTests.cs`의 `Execute_Risc16_Sum_Computes55InR2AndRamResult` 패턴을 복제해 새 `.cpu`와 테스트 `.a` 파일에 대한 종단간(End-to-End) xUnit 테스트를 추가하고 `dotnet test`로 회귀 검증한다.



---

### 설계 시 참고할 현재 시스템의 제약 사항

* **파이프라인 해저드 메타데이터:** `MainViewModel.BuildPipelineMeta()`는 명령어 이름(`lw`/`load`, `sw`/`store`, `beq`/`j`/`jump` 등) 기반 휴리스틱으로 Load/Store/Branch 여부를 판별하므로, 파이프라인 스톨·플러시 시각화를 활용하려면 표준 니모닉을 사용하거나 `BuildPipelineMeta()`에 새 니모닉을 등록하는 것이 좋다.
* **RAM 셀 크기:** `FlatRam`은 8-bit 셀(`cellSize="8"`)만 지원하므로 16비트 명령어는 `Increment`의 `delta="2"`, 32비트 명령어는 `delta="4"`로 PC 증가폭을 맞춰야 한다.
