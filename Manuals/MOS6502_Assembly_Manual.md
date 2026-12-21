# MOS 6502 어셈블리 프로그래밍 매뉴얼 (`MOS6502.cpu`)

## 1. 아키텍처 개요
`MOS6502.cpu`는 MOS Technology 6502의 핵심 레지스터(`A`, `X`, `Y`, `SP`, `PC`, `P`), Zero-Page 메모리 모델(256B), 그리고 표준 8비트 오피코드(`LDA_IMM=0xA9`, `STA_ZP=0x85`, `BNE=0xD0`, `BRK=0x00` 등 36개)를 16비트 고정 길이 포맷(`[op(8) | operand(8)]`)으로 구현한 교육용 6502 아키텍처다.

* **명령어 폭:** 16-bit 고정 (`PC` 증분 = 2 bytes)
* **데이터 폭:** 8-bit 정수
* **주 메모리 (`Main` RAM):** 256 bytes Zero-Page RAM (`cellSize = 8`, 주소 범위 `0x00` ~ `0xFF`)
* **프로그래머 가시 레지스터:**
  * `A` (8-bit): 누산기 (Accumulator)
  * `X`, `Y` (8-bit): 인덱스/카운터 레지스터
  * `PC` (8-bit): 프로그램 카운터
  * `SP` (8-bit): 스택 포인터 (초기값 `255`)
  * `P` (8-bit): 프로세서 상태 레지스터 (`halt-bit`, `V`, `C`)
* **내부 제어 레지스터:** `IR` (16-bit), `MAR` (8-bit), `MDR16` (16-bit), `TMP` (8-bit), `ZVAL` (8-bit Zero-flag 섀도 레지스터)

---

## 2. 명령어 인코딩 포맷 (16-bit)

| 형식 | 비트 레이아웃 (`b15..b8` \| `b7..b0`) | 해당 명령어 |
| :--- | :--- | :--- |
| **Implied** | `op(8)` \| `unused8(8)` | `BRK`, `NOP`, `TAX`, `TXA`, `TAY`, `TYA`, `ASL_A`, `LSR_A`, `INX`, `DEX`, `INY`, `DEY`, `IN_A`, `OUT_A` |
| **Immediate** | `op(8)` \| `imm8(8)` | `LDA_IMM`, `LDX_IMM`, `LDY_IMM`, `ADC_IMM`, `SBC_IMM`, `AND_IMM`, `ORA_IMM`, `EOR_IMM`, `CMP_IMM`, `CPX_IMM`, `CPY_IMM` |
| **Zero-Page** | `op(8)` \| `zp(8)` | `LDA_ZP`, `STA_ZP`, `LDX_ZP`, `STX_ZP`, `LDY_ZP`, `STY_ZP`, `ADC_ZP`, `SBC_ZP` |
| **Branch/Jump** | `op(8)` \| `addr8(8)` | `JMP`, `BEQ`, `BNE` |

---

## 3. 명령어 집합 (ISA) 레퍼런스 (총 36개)

| 분류 | 니모닉 | Opcode (Hex) | 구문 | RTL 동작 (`Z` = `ZVAL` 갱신) |
| :--- | :--- | :---: | :--- | :--- |
| **제어/I/O** | `BRK` / `NOP` | `0x00` / `0xEA` | `BRK` / `NOP` | `halt-bit <- 1` / 무연산 |
| | `IN_A` / `OUT_A` | `0xF2` / `0xF4` | `IN_A` / `OUT_A` | `A <- IO_Input()` (Z) / `IO_Output(A)` |
| **Load/Store** | `LDA_IMM` / `LDA_ZP` | `0xA9` / `0xA5` | `LDA_IMM v` / `LDA_ZP a` | `A <- v` / `A <- Main[a]` (Z) |
| | `STA_ZP` | `0x85` | `STA_ZP a` | `Main[a] <- A` |
| | `LDX_IMM` / `LDX_ZP` | `0xA2` / `0xA6` | `LDX_IMM v` / `LDX_ZP a` | `X <- v` / `X <- Main[a]` (Z) |
| | `STX_ZP` | `0x86` | `STX_ZP a` | `Main[a] <- X` |
| | `LDY_IMM` / `LDY_ZP` | `0xA0` / `0xA4` | `LDY_IMM v` / `LDY_ZP a` | `Y <- v` / `Y <- Main[a]` (Z) |
| | `STY_ZP` | `0x84` | `STY_ZP a` | `Main[a] <- Y` |
| **전송** | `TAX` / `TXA` | `0xAA` / `0x8A` | `TAX` / `TXA` | `X <- A` (Z) / `A <- X` (Z) |
| | `TAY` / `TYA` | `0xA8` / `0x98` | `TAY` / `TYA` | `Y <- A` (Z) / `A <- Y` (Z) |
| **산술/논리** | `ADC_IMM` / `ADC_ZP` | `0x69` / `0x65` | `ADC_IMM v` / `ADC_ZP a` | `A <- A + v` / `A <- A + Main[a]` (Z) |
| | `SBC_IMM` / `SBC_ZP` | `0xE9` / `0xE5` | `SBC_IMM v` / `SBC_ZP a` | `A <- A - v` / `A <- A - Main[a]` (Z) |
| | `AND_IMM` / `ORA_IMM` / `EOR_IMM` | `0x29` / `0x09` / `0x49` | `op imm8` | `A <- A & v` / `A \| v` / `A ^ v` (Z) |
| | `ASL_A` / `LSR_A` | `0x0A` / `0x4A` | `ASL_A` / `LSR_A` | `A <- A << 1` / `A >> 1` (Z) |
| **증감** | `INX` / `DEX` | `0xE8` / `0xCA` | `INX` / `DEX` | `X <- X + 1` / `X <- X - 1` (Z) |
| | `INY` / `DEY` | `0xC8` / `0x88` | `INY` / `DEY` | `Y <- Y + 1` / `Y <- Y - 1` (Z) |
| **비교/분기** | `CMP_IMM` / `CPX_IMM` / `CPY_IMM` | `0xC9` / `0xE0` / `0xC0` | `CP*_IMM v` | `ZVAL <- reg - v` (레지스터 미변경) |
| | `JMP` | `0x4C` | `JMP addr8` | `PC <- addr8` |
| | `BEQ` / `BNE` | `0xF0` / `0xD0` | `BEQ/BNE addr8` | `if (ZVAL == 0)` / `if (ZVAL != 0) PC <- addr8` |

---

## 4. 프로그래밍 패턴 및 주의사항
1. **주소 지정 모드 접미사 명시:** 어셈블러가 니모닉 단위로 오피코드를 매핑하므로 즉치값은 `_IMM`(예: `LDA_IMM 10`), Zero-Page 메모리는 `_ZP`(예: `LDA_ZP sum`)를 명시한다.
2. **자동 Zero 플래그(`ZVAL`) 갱신:** `DEX`, `DEY`, `LDA_*`, `ADC_*`, `CMP_IMM` 등은 결과값을 `ZVAL`에 자동 기록하므로, 8085와 달리 별도 레지스터 복사 없이 `DEX` 직후 바로 `BNE Loop`로 분기할 수 있다.
3. **데이터 변수 선언:** 1바이트 변수이므로 `.data 1 <초기값>`으로 선언한다.

---

## 5. 대표 예제 (`MOS6502_Multiply.a`: $6 \times 9 = 54$)
```assembly
Start:  LDA_IMM 0           ; A <- 0 (곱셈 결과)
        LDX_IMM 6           ; X <- 6 (반복 횟수)

Loop:   ADC_IMM 9           ; A <- A + 9
        DEX                 ; X <- X - 1 (ZVAL 자동 갱신)
        BNE     Loop        ; X != 0이면 반복

Done:   STA_ZP  result      ; RAM[result] <- 54 (0x36)
        OUT_A               ; 54 출력
        BRK                 ; 정지

result: .data   1 0
```
