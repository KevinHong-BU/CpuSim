# CpuSimNext 예제 프로그램 상세 동작 가이드

본 문서는 `CpuSimNext`의 `SampleAssignments` 폴더에 포함된 4개 CPU 아키텍처별 3종, **총 12개 예제 프로그램**의 실제 실행 흐름, 레지스터 및 RAM 상태 변화, 그리고 시뮬레이터(파이프라인·RAM Viewer·Output Log)에서의 주요 관찰 포인트를 정리한 해설서입니다.

## 1. Wombat1 (`Wombat1.cpu`)

Wombat1은 16비트 단일 누산기(`acc`) 기반 아키텍처입니다. 즉치(Immediate) 피연산자가 없으므로 모든 상수와 변수를 `.data 2`로 128바이트 RAM에 배치하여 사용하며, 분기 조건(`jmpz`, `jmpn`)은 항상 `acc`의 현재 값을 기준으로 판단합니다.

### 1.1 `W1-0.a` — 음수 입력 전까지 정수 합산

* **실행 조건:** 상단 `IO Input`에 `10, 20, 30, -1` 입력 후 `Assemble & Load`

* **기대 출력:** `[IO OUT] 60 (0x003C)` | **총 실행 명령어:** 20개

#### 단계별 동작 흐름

1. **입력 및 종료 검사 (`read` → `jmpn Done`):**

   * `read`가 상단 `IO Input` 큐에서 정수 1개를 꺼내 `acc`에 적재합니다.

   * `jmpn Done`은 `acc < 0`인지 검사합니다. 양수(`10`, `20`, `30`)인 경우 분기하지 않고 다음 명령어로 진행합니다.

2. **누적 합산 (`add sum` → `store sum` → `jump Loop`):**

   * 1회차: `acc = 10` → `add sum(0)` → `acc = 10` → `sum = 10`

   * 2회차: `acc = 20` → `add sum(10)` → `acc = 30` → `sum = 30`

   * 3회차: `acc = 30` → `add sum(30)` → `acc = 60` → `sum = 60`

3. **종료 처리 (`Done`):**

   * 4회차 `read`에서 `-1`이 입력되면 `jmpn Done`이 참이 되어 `Done` 레이블로 분기합니다.

   * `load sum`으로 최종 합계 `60`을 `acc`에 불러온 뒤 `write`로 출력하고 `stop`으로 `halt-bit = 1`을 설정해 정지합니다.

#### 시뮬레이터 관찰 포인트

* **Load-Use 스톨:** `read` 직후 `jmpn`이 `acc`를 참조할 때 5단계 파이프라인 모니터에 1사이클 `BUBBLE`이 삽입됩니다.

* **RAM Viewer:** 실행 종료 후 `sum` 주소(`0x0010`)에서 `Word16 = 0x003C`, `Val(Dec) = 60`을 확인할 수 있습니다.

### 1.2 `Wombat1_Sum100.a` — $1$부터 $100$까지의 합 계산

* **기대 출력:** `[IO OUT] 5050 (0x13BA)` | **총 실행 명령어:** 805개

#### 단계별 동작 흐름

1. **메모리 변수 구성:** `n = 100`(카운터), `one = 1`(감소 상수), `sum = 0`(누적 합계)이 각각 2바이트씩 RAM에 배치됩니다.

2. **역순 루프 (`Loop`):**

   * `load n`으로 현재 카운터 값을 `acc`에 불러오고, `jmpz Done`으로 `n == 0`인지 확인합니다.

   * `add sum` → `store sum`으로 현재 `n`을 `sum`에 더합니다($100 + 99 + \dots + 1$).

   * `load n` → `subtract one` → `store n`으로 `n`을 $1$ 감소시킨 뒤 `jump Loop`로 되돌아갑니다.

3. **종료 (`Done`):**

   * `n`이 `0`이 되어 `Loop`로 돌아온 직후 `load n` → `jmpz Done`이 분기합니다.

   * `load sum` → `write`로 $5050$을 출력하고 `stop`으로 종료합니다.

#### 시뮬레이터 관찰 포인트

* 128바이트 RAM에서 805개 명령어를 반복 실행하므로, **Run to Halt**를 통해 분기 루프와 파이프라인 트레이스가 메모리 범위 초과 없이 안정적으로 완료되는 것을 확인할 수 있습니다.

### 1.3 `Wombat1_Factorial.a` — 계승 $6!$ 계산

* **기대 출력:** `[IO OUT] 720 (0x02D0)` | **총 실행 명령어:** 53개

#### 단계별 동작 흐름

1. **초기 변수:** `n = 6`, `one = 1`, `fact = 1`(누적 곱)로 초기화됩니다.

2. **곱셈 루프:**

   * `load n` → `jmpz Done`으로 `n == 0` 여부를 확인합니다.

   * `multiply fact` → `store fact`로 누적 곱을 갱신합니다.

     * 변화 과정: $1 \times 6 = 6 \rightarrow 6 \times 5 = 30 \rightarrow 30 \times 4 = 120 \rightarrow 120 \times 3 = 360 \rightarrow 360 \times 2 = 720 \rightarrow 720 \times 1 = 720$

   * `load n` → `subtract one` → `store n`으로 `n`을 감소시키고 `jump Loop`로 반복합니다.

3. **종료:** `n == 0`이 되면 `load fact` → `write`로 `720`을 출력하고 `stop`합니다.

## 2. Risc16 (`Risc16.cpu`)

Risc16은 8개의 16비트 범용 레지스터(`R0`\~`R7`, `R0 = 0` 관례)를 사용하는 Load-Store RISC 아키텍처입니다. 산술·논리 연산은 레지스터 간에만 수행되며, 메모리 접근은 `lw`/`sw`로만 이루어집니다.

### 2.1 `Risc16_Sum.a` — $1$부터 $10$까지의 합 계산

* **기대 출력:** `[IO OUT] 55 (0x0037)` | **총 실행 명령어:** 48개

#### 단계별 동작 흐름

1. **초기화:** `lw`로 메모리에서 초기 상수(`10`)를 로드하거나 `addi`로 카운터와 누적 합계 레지스터(`R2 = 0`)를 설정합니다.

2. **누적 루프:**

   * `beq` 명령어로 카운터가 종료 조건에 도달했는지 비교합니다.

   * `add` 명령어로 현재 카운터 값을 누적 레지스터 `R2`에 더하고, 카운터를 갱신한 뒤 `j Loop`로 분기합니다.

3. **결과 저장 및 출력:**

   * 루프 종료 후 `sw R2 R0 result`로 RAM의 `result` 주소에 `55`를 저장합니다.

   * `out R2`로 `55`를 출력하고 `halt`로 실행을 마칩니다.

#### 시뮬레이터 관찰 포인트

* **Load-Use 해저드:** `lw` 명령어 직후 해당 레지스터를 바로 사용하는 명령어가 오면 5단계 파이프라인에서 1사이클 스톨(`BUBBLE`)이 발생하는 과정을 **Step**으로 확인할 수 있습니다.

* **Precise Halt:** `halt` 실행 후에도 파이프라인의 `5. WB (Write-Back)` 단계까지 드레인된 뒤 종료됩니다.

### 2.2 `Risc16_Fibonacci.a` — 10번째 피보나치 수 $F(10)$ 계산

* **기대 출력:** `[IO OUT] 55 (0x0037)` | **총 실행 명령어:** 62개

#### 단계별 동작 흐름

1. **레지스터 초기화:**

   * `R1 = 0` ($F(0)$), `R2 = 1` ($F(1)$), `R3 = 1` (현재 인덱스), `R4 = 10` (목표 인덱스)

2. **점화식 반복 (`Loop`):**

   * `beq R3 R4 Done`: `R3 == 10`이면 종료합니다.

   * `add R5 R1 R2`: 다음 항 `next = prev + curr` 계산

   * `addi R1 R2 0` / `addi R2 R5 0`: Risc16에는 별도 `mov`가 없으므로 `addi`에 `0`을 더해 레지스터 값을 이동합니다(`prev = curr`, `curr = next`).

   * `addi R3 R3 1` → `j Loop`

   * `R2` 변화: $1 \rightarrow 1 \rightarrow 2 \rightarrow 3 \rightarrow 5 \rightarrow 8 \rightarrow 13 \rightarrow 21 \rightarrow 34 \rightarrow 55$

3. **종료 (`Done`):** `sw R2 R0 result`로 RAM에 `55`를 기록하고 `out R2` 후 `halt`합니다.

### 2.3 `Risc16_BitShift.a` — 비트 논리 및 시프트 연산 검증

* **수식:** $((5 \ll 2) \mid 3) \oplus 1 = 22$

* **기대 출력:** `[IO OUT] 22 (0x0016)` | **총 실행 명령어:** 10개

#### 단계별 동작 흐름

1. `addi R1 R0 5`: `R1 = 5` (`0b0000_0101`)

2. `sll R1 R1` 2회 실행: 논리 좌시프트 1비트씩 총 2회 수행 → `R1 = 20` (`0b0001_0100`)

3. `addi R2 R0 3` → `or R1 R1 R2`: `20 | 3 = 23` (`0b0001_0111`)

4. `addi R3 R0 1` → `xor R1 R1 R3`: `23 ^ 1 = 22` (`0b0001_0110`)

5. `out R1`로 `22`를 출력하고 `halt`합니다.

## 3. Intel 8085 (`Intel8085.cpu`)

Intel 8085는 8비트 누산기 `A`와 8비트 범용 레지스터(`B, C, D, E, H, L`)를 사용합니다. `CpuSimNext` 모델에서 `JZ`/`JNZ` 분기는 항상 **누산기 `A`가 0인지 여부**를 검사하므로, 다른 레지스터(`B` 등)로 분기할 때는 `MOV A B`로 복사하는 패턴이 핵심입니다.

### 3.1 `Intel8085_Sum.a` — $1$부터 $10$까지의 합 계산

* **기대 출력:** `[IO OUT] 55 (0x0037)` | **총 실행 명령어:** 67개

#### 단계별 동작 흐름

1. **초기화:** `XRA_A`(`A = A ^ A = 0`), `MVI_B 10`(카운터), `MVI_C 0`(누적 합계 보관용)

2. **누적 루프 (`Loop`):**

   * `MOV A C` → `ADD_B` → `MOV C A`: `C`에 저장된 합계를 `A`로 가져와 `B`를 더한 뒤 다시 `C`에 저장합니다.

   * `DCR_B`: 카운터 `B`를 $1$ 감소시킵니다.

   * `MOV A B` → `JNZ Loop`: `JNZ` 검사를 위해 `B` 값을 `A`로 복사한 뒤, `A != 0`이면 `Loop`로 분기합니다.

3. **종료 (`Done`):** `MOV A C`로 최종 합계 `55`를 `A`로 가져온 뒤 `STA result`로 1바이트 RAM에 저장하고 `OUT` → `HLT`로 종료합니다.

### 3.2 `Intel8085_Multiply.a` — 소프트웨어 곱셈 ($7 \times 8$)

* **기대 출력:** `[IO OUT] 56 (0x0038)` | **총 실행 명령어:** 55개

#### 단계별 동작 흐름

* 8085에는 하드웨어 곱셈 명령어가 없으므로 반복 덧셈으로 구현합니다.

1. **초기화:** 피승수(`7`)와 승수(`8`, 카운터)를 레지스터에 적재하고 누적 결과를 `0`으로 초기화합니다.

2. **반복 덧셈 루프:**

   * 매 반복마다 누적 합계에 `7`을 더하고 카운터를 `1`씩 감소(`DCR_B`)시킵니다.

   * `MOV A B` → `JNZ Loop`로 카운터가 `0`이 될 때까지 총 8회 반복하여 $7 \times 8 = 56$ (`0x38`)을 완성합니다.

3. **종료:** 결과를 `A`에 적재하고 `STA` 및 `OUT`으로 `56`을 출력한 뒤 `HLT`합니다.

### 3.3 `Intel8085_BitMask.a` — 비트 마스킹 및 가산

* **수식:** $((\text{0x5A} \mathbin{\&} \text{0x0F}) \mid \text{0x30}) + 5 = 63$

* **기대 출력:** `[IO OUT] 63 (0x003F)` | **총 실행 명령어:** 9개

#### 단계별 동작 흐름

1. `MVI_A 90` (`0x5A`, `0b0101_1010`), `MVI_B 15` (`0x0F`, 하위 4비트 마스크)

2. `ANA_B`: `A = 0x5A & 0x0F = 0x0A` (`10`) — 상위 니블(4비트)을 제거합니다.

3. `MVI_B 48` (`0x30`) → `ORA_B`: `A = 0x0A | 0x30 = 0x3A` (`58`) — 상위 니블에 `0x3`을 합성합니다.

4. `ADI 5`: `A = 58 + 5 = 63` (`0x3F`)

5. `OUT`으로 `63`을 출력하고 `HLT`합니다.

## 4. MOS 6502 (`MOS6502.cpu`)

MOS 6502는 8비트 누산기 `A`, 인덱스/카운터 레지스터 `X`·`Y`, 그리고 256바이트 Zero-Page RAM을 사용합니다. `DEX`, `DEY`, `LDA_*`, `ADC_*` 등의 명령어가 실행될 때마다 내부 `ZVAL` 레지스터가 자동 갱신되므로, 8085와 달리 레지스터 복사 없이 즉시 `BEQ`/`BNE`로 분기할 수 있습니다.

### 4.1 `MOS6502_Sum.a` — $1$부터 $10$까지의 합 계산

* **기대 출력:** `[IO OUT] 55 (0x0037)` | **총 실행 명령어:** 66개

#### 단계별 동작 흐름

1. **초기화:** `LDA_IMM 0` → `STA_ZP sum`(합계 초기화), `LDX_IMM 10`(카운터 `X = 10`)

2. **누적 루프 (`Loop`):**

   * `STX_ZP temp` → `LDA_ZP sum` → `ADC_ZP temp` → `STA_ZP sum`: Zero-Page 메모리를 매개로 `sum = sum + X`를 수행합니다.

   * `DEX`: `X`를 $1$ 감소시키며 동시에 `ZVAL`을 `X` 값으로 자동 갱신합니다.

   * `BNE Loop`: `ZVAL != 0`이면 `Loop`로 분기합니다.

3. **종료 (`Done`):** `LDA_ZP sum` → `OUT_A`로 `55`를 출력하고 `BRK`로 정지합니다.

### 4.2 `MOS6502_Fibonacci.a` — 10번째 피보나치 수 $F(10)$ 계산

* **기대 출력:** `[IO OUT] 55 (0x0037)` | **총 실행 명령어:** 71개

#### 단계별 동작 흐름

1. **초기화:** Zero-Page 변수 `prev = 0`, `curr = 1`을 설정하고, 반복 카운터 `Y = 9` (`LDY_IMM 9`)를 적재합니다($F(1)$에서 9회 진행하면 $F(10)$).

2. **점화식 루프 (`Loop`):**

   * `LDA_ZP prev` → `ADC_ZP curr` → `STA_ZP next`: 다음 항 계산

   * `LDA_ZP curr` → `STA_ZP prev` / `LDA_ZP next` → `STA_ZP curr`: 두 항을 한 단계씩 전진

   * `DEY` → `BNE Loop`: `Y`를 감소시키고 `0`이 될 때까지 반복합니다.

3. **종료 (`Done`):** `LDA_ZP curr`로 `55`를 `A`에 적재하고 `OUT_A` → `BRK`로 종료합니다.

### 4.3 `MOS6502_Multiply.a` — 소프트웨어 곱셈 ($6 \times 9$)

* **기대 출력:** `[IO OUT] 54 (0x0036)` | **총 실행 명령어:** 23개

#### 단계별 동작 흐름

1. **초기화:** `LDA_IMM 0` (누적 곱 `A = 0`), `LDX_IMM 6` (반복 횟수 `X = 6`)

2. **반복 덧셈 루프 (`Loop`):**

   * `ADC_IMM 9`: `A`에 즉치값 `9`를 더합니다($9 \rightarrow 18 \rightarrow 27 \rightarrow 36 \rightarrow 45 \rightarrow 54$).

   * `DEX`: `X`를 $1$ 감소시키고 `ZVAL`을 자동 갱신합니다.

   * `BNE Loop`: `X != 0`이면 `Loop`로 분기합니다.

3. **종료 (`Done`):** `STA_ZP result`로 Zero-Page의 `result` 주소에 `54` (`0x36`)를 저장하고 `OUT_A`로 출력한 뒤 `BRK`로 종료합니다.

## 5. 전체 예제 요약 및 검증 체크리스트

| CPU | 예제 파일 | 핵심 학습 개념 | 기대 출력 | 
| ----- | ----- | ----- | ----- | 
| **Wombat1** | `W1-0.a` | IO 입력 큐 소비, `jmpn` 음수 분기, Load-Use 스톨 | `60` | 
| **Wombat1** | `Wombat1_Sum100.a` | 누산기 기반 역순 루프, 805스텝 장기 루프 실행 | `5050` | 
| **Wombat1** | `Wombat1_Factorial.a` | `multiply` 명령어와 메모리 상수 활용 | `720` | 
| **Risc16** | `Risc16_Sum.a` | Load-Store 구조, `lw` Load-Use 해저드 관찰 | `55` | 
| **Risc16** | `Risc16_Fibonacci.a` | 다중 GPR 활용, `addi rd rs 0` 레지스터 복사 패턴 | `55` | 
| **Risc16** | `Risc16_BitShift.a` | `sll`, `or`, `xor` 비트 단위 연산 | `22` | 
| **Intel 8085** | `Intel8085_Sum.a` | `XRA_A` 초기화, `MOV A B` + `JNZ` 분기 패턴 | `55` | 
| **Intel 8085** | `Intel8085_Multiply.a` | 반복 덧셈 기반 소프트웨어 곱셈 | `56` | 
| **Intel 8085** | `Intel8085_BitMask.a` | `ANA_B`/`ORA_B` 니블 마스킹 및 `ADI` | `63` | 
| **MOS 6502** | `MOS6502_Sum.a` | Zero-Page 메모리 접근, `DEX` 자동 `ZVAL` 갱신 | `55` | 
| **MOS 6502** | `MOS6502_Fibonacci.a` | `A`/`X`/`Y` + Zero-Page 변수 스왑 루프 | `55` | 
| **MOS 6502** | `MOS6502_Multiply.a` | 즉치 덧셈(`ADC_IMM`)과 `DEX`/`BNE` 루프 | `54` | 
