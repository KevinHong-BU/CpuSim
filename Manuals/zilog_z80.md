# Zilog Z80 어셈블리 프로그래밍 매뉴얼 (`ZilogZ80.cpu`)

## 1. 아키텍처 개요
`ZilogZ80.cpu`는 Zilog Z80 CPU User Manual(`UM008011-0816`)의 8비트 레지스터 파일, 간접 주소 지정, 레지스터 쌍 교환, 순환 시프트 및 `DJNZ` 루프 제어 명령어(총 47개)를 `CpuSimNext`의 16비트 고정 길이 포맷(`[op(8) | operand(8)]`)으로 모델링한 교육용 Z80 아키텍처입니다.

* **명령어 폭:** 16-bit 고정 (`PC` 증분 = 2 bytes)
* **데이터 폭:** 8-bit 정수 (`-128 ~ +127` signed / `0 ~ 255` unsigned)
* **주 메모리 (`Main` RAM):** 256 bytes (`cellSize = 8`, 주소 범위 `0x00` ~ `0xFF`)
* **범용 레지스터 파일 (`GPR`, 8×8-bit):** Z80 표준 3비트 인코딩으로 배치되며 전역 `EQU`로 자동 등록됩니다.
  * `B(0)`, `C(1)`, `D(2)`, `E(3)`, `H(4)`, `L(5)`, `M(6)`, `A(7)`
* **특수 목적 및 제어 레지스터:**
  * `PC` (8-bit): 프로그램 카운터
  * `SP` (8-bit): 스택 포인터 (초기값 `255`)
  * `IX`, `IY` (8-bit): 인덱스 레지스터
  * `F` (8-bit): 플래그 레지스터 (`halt-bit`, `PV`, `C`)
  * 내부 데이터패스: `IR` (16-bit), `MAR` (8-bit), `MDR16` (16-bit), `TMP` (8-bit), `ZVAL` (8-bit Zero-flag 섀도 레지스터)

---

## 2. 명령어 인코딩 포맷 (16-bit)

| 형식 | 비트 레이아웃 (`b15..b8` \| `b7..b0`) | 해당 명령어 |
| :--- | :--- | :--- |
| **No-Operand** | `op(8)` \| `unused8(8)` | `NOP`, `HALT`, `IN_A`, `OUT_A`, `LD_A_HL`, `LD_HL_A`, `EX_DE_HL`, `ADD_A_*`, `SUB_B`, `XOR_A`, `CPL`, `CP_B`, `INC_*`, `DEC_*`, `RLCA`, `RRCA`, `SLA_A`, `SRL_A` |
| **Reg-to-Reg** | `op(8)` \| `rd(3) \| rs(3) \| unused2(2)` | `LD_R rd rs` |
| **Immediate** | `op(8)` \| `imm8(8)` | `LD_*_N`, `ADD_A_N`, `SUB_N`, `AND_N`, `OR_N`, `XOR_N`, `CP_N` |
| **Direct / Branch** | `op(8)` \| `addr8(8)` | `LD_A_MEM`, `LD_MEM_A`, `DJNZ`, `JP`, `JP_Z`, `JP_NZ` |

---

## 3. 명령어 집합 (ISA) 레퍼런스 (총 47개)

> 표의 `(Z)` 표시는 해당 명령어 실행 시 결과가 내부 `ZVAL` 레지스터에 자동 반영되어 직후 `JP_Z`/`JP_NZ` 조건 분기에 즉시 사용할 수 있음을 의미합니다.

| 분류 | 니모닉 | Opcode (Hex) | 구문 | RTL 동작 |
| :--- | :--- | :---: | :--- | :--- |
| **제어 / I/O** | `NOP` / `HALT` | `0x00` / `0x76` | `NOP` / `HALT` | 무연산 / `halt-bit <- 1` (정지) |
| | `IN_A` / `OUT_A` | `0xDB` / `0xD3` | `IN_A` / `OUT_A` | `A <- IO_Input()` (Z) / `IO_Output(A)` |
| **8비트 로드** | `LD_R` | `0x40` | `LD_R rd rs` | `GPR[rd] <- GPR[rs]` |
| | `LD_A_N` / `LD_B_N` / `LD_C_N` | `0x3E` / `0x06` / `0x0E` | `LD_r_N imm8` | `r <- imm8` |
| | `LD_D_N` / `LD_E_N` / `LD_H_N` / `LD_L_N` | `0x16` / `0x1E` / `0x26` / `0x2E` | `LD_r_N imm8` | `r <- imm8` |
| | `LD_A_MEM` / `LD_MEM_A` | `0x3A` / `0x32` | `LD_A_MEM a` / `LD_MEM_A a` | `A <- Main[a]` / `Main[a] <- A` |
| **간접 / 교환** | `LD_A_HL` / `LD_HL_A` | `0x7E` / `0x77` | `LD_A_HL` / `LD_HL_A` | `A <- Main[L]` / `Main[L] <- A` (256B 주소공간 기준 `L` 포인터) |
| | `EX_DE_HL` | `0xEB` | `EX_DE_HL` | `D <-> H`, `E <-> L` 레지스터 쌍 교환 |
| **산술 연산** | `ADD_A_B` / `ADD_A_C` / `ADD_A_D` / `ADD_A_E` | `0x80`..`0x83` | `ADD_A_r` | `A <- A + r` (Z) |
| | `SUB_B` | `0x90` | `SUB_B` | `A <- A - B` (Z) |
| | `ADD_A_N` / `SUB_N` | `0xC6` / `0xD6` | `ADD_A_N v` / `SUB_N v` | `A <- A + v` / `A <- A - v` (Z) |
| **논리 / 비교** | `AND_N` / `OR_N` / `XOR_N` | `0xE6` / `0xF6` / `0xEE` | `op imm8` | `A <- A & v` / `A \| v` / `A ^ v` (Z) |
| | `XOR_A` / `CPL` | `0xAF` / `0x2F` | `XOR_A` / `CPL` | `A <- 0` (Z) / `A <- ~A` (1의 보수) |
| | `CP_B` / `CP_N` | `0xB8` / `0xFE` | `CP_B` / `CP_N v` | `ZVAL <- A - B` / `ZVAL <- A - v` (`A` 미변경) |
| **증감** | `INC_A` / `DEC_A` | `0x3C` / `0x3D` | `INC_A` / `DEC_A` | `A <- A + 1` / `A <- A - 1` (Z) |
| | `INC_B` / `DEC_B` | `0x04` / `0x05` | `INC_B` / `DEC_B` | `B <- B + 1` / `B <- B - 1` (Z) |
| | `INC_C` / `DEC_C` | `0x0C` / `0x0D` | `INC_C` / `DEC_C` | `C <- C + 1` / `C <- C - 1` (Z) |
| | `INC_L` / `DEC_L` | `0x2C` / `0x2D` | `INC_L` / `DEC_L` | `L <- L + 1` / `L <- L - 1` (Z) |
| **순환 / 시프트** | `RLCA` / `RRCA` | `0x07` / `0x0F` | `RLCA` / `RRCA` | `A` 1비트 좌/우 순환 시프트(Cyclic) |
| | `SLA_A` / `SRL_A` | `0x17` / `0x1F` | `SLA_A` / `SRL_A` | `A <- A << 1` / `A <- A >> 1` (논리 시프트) |
| **분기 / 루프** | `DJNZ` | `0x10` | `DJNZ addr8` | `B <- B - 1`; `if (B != 0) PC <- addr8` |
| | `JP` | `0xC3` | `JP addr8` | `PC <- addr8` (무조건 점프) |
| | `JP_Z` / `JP_NZ` | `0xCA` / `0xC2` | `JP_Z/JP_NZ addr8` | `if (ZVAL == 0)` / `if (ZVAL != 0) PC <- addr8` |

---

## 4. 어셈블러 문법 및 지시어
* **레이블:** `Label:` 형태로 선언하며 대소문자를 구분하지 않습니다.
* **주석:** `;` 이후 줄 끝까지 주석으로 처리됩니다.
* **기호 상수:** `NAME EQU value` (레지스터 `B`, `C`, `D`, `E`, `H`, `L`, `M`, `A`는 이미 `0`~`7`로 사전 정의됨)
* **데이터 변수 선언:** 8비트 데이터 버스를 사용하므로 변수는 `.data 1 <초기값>`으로 1바이트씩 선언합니다. 배열은 연속된 `.data 1` 행으로 배치합니다.

---

## 5. 핵심 프로그래밍 패턴 및 주의사항
1. **`DJNZ` 단일 명령어 루프:** Z80의 대표 기능인 `DJNZ Loop`는 레지스터 `B`를 `1` 감소시키고 `B != 0`이면 즉시 분기합니다. Intel 8085처럼 `DCR_B` → `MOV A B` → `JNZ Loop`의 3단계를 거칠 필요가 없어 루프 코드가 매우 간결합니다.
2. **`HL` 간접 주소 지정 (`LD_A_HL` / `LD_HL_A`):** `Main` RAM이 256바이트(8비트 주소 공간)이므로, 배열 시작 주소를 `LD_L_N arr`로 `L` 레지스터에 적재한 뒤 `LD_A_HL`로 요소를 읽고 `INC_L`로 다음 바이트로 이동하는 포인터 순회 패턴을 사용합니다.
3. **`EX_DE_HL` 레지스터 쌍 교환:** 임시 저장소 없이 `D↔H`, `E↔L`을 한 명령어로 맞바꿀 수 있습니다.
4. **비교 분기 (`CP_N` / `CP_B`):** `A`의 값을 훼손하지 않고 `ZVAL`만 갱신하므로, 조건 분기 후에도 `A` 값을 그대로 활용할 수 있습니다.

---

## 6. 대표 예제 코드

### 예제 1: `DJNZ`를 이용한 $1 \sim 10$ 합계 (`ZilogZ80_Sum.a`, 출력 = `55`)
```assembly
Start:  XOR_A               ; A <- 0 (누적 합계 초기화)
        LD_B_N  10          ; B <- 10 (DJNZ 루프 카운터)

Loop:   ADD_A_B             ; A <- A + B (10 + 9 + ... + 1)
        DJNZ    Loop        ; B <- B - 1; B != 0이면 Loop로 분기

Done:   LD_MEM_A result     ; RAM[result] <- 55 (0x37)
        OUT_A               ; 55 출력
        HALT

result: .data   1 0
```

### 예제 2: `LD_A_HL` 간접 주소 지정 배열 합산 (`ZilogZ80_ArraySum.a`, 출력 = `100`)
```assembly
Start:  LD_L_N  arr         ; L <- 배열 시작 주소
        LD_B_N  5           ; B <- 배열 길이 (5)
        LD_C_N  0           ; C <- 누적 합계

Loop:   LD_A_HL             ; A <- Main[L]
        ADD_A_C             ; A <- A + C
        LD_R    C A         ; C <- A
        INC_L               ; L <- L + 1 (다음 배열 요소)
        DJNZ    Loop        ; B--; B != 0이면 반복

Done:   LD_R    A C         ; A <- 100 (0x64)
        LD_MEM_A result
        OUT_A
        HALT

arr:    .data   1 10
        .data   1 20
        .data   1 30
        .data   1 15
        .data   1 25
result: .data   1 0
```