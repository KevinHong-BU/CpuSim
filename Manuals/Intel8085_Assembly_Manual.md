# Intel 8085 어셈블리 프로그래밍 매뉴얼 (`Intel8085.cpu`)

## 1. 아키텍처 개요
`Intel8085.cpu`는 Intel 8085의 8비트 누산기(`A`), 8비트 레지스터 파일(`B, C, D, E, H, L, M, A`), 그리고 표준 8비트 오피코드 체계를 `CpuSimNext`의 16비트 고정 길이 포맷(`[op(8) | operand(8)]`)으로 모델링한 교육용 8085 아키텍처다.

* **명령어 폭:** 16-bit 고정 (`PC` 증분 = 2 bytes)
* **데이터 폭:** 8-bit 정수 (`-128 ~ +127` signed / `0 ~ 255` unsigned)
* **주 메모리 (`Main` RAM):** 256 bytes (`cellSize = 8`, 주소 범위 `0x00` ~ `0xFF`)
* **8085 레지스터 파일 (`GPR`, 8×8-bit):** `B(0)`, `C(1)`, `D(2)`, `E(3)`, `H(4)`, `L(5)`, `M(6)`, `A(7)` (전역 `EQU` 자동 등록)
* **제어/상태 레지스터:** `PC` (8-bit), `SP` (8-bit, 초기값 `255`), `FLAGS` (8-bit: `halt-bit`, `CY`, `OVF`), `IR` (16-bit), `MAR` (8-bit), `MDR16` (16-bit), `TMP` (8-bit)

---

## 2. 명령어 인코딩 포맷 (16-bit)

| 형식 | 비트 레이아웃 (`b15..b8` \| `b7..b0`) | 해당 명령어 |
| :--- | :--- | :--- |
| **No-Operand** | `op(8)` \| `unused8(8)` | `NOP`, `HLT`, `ADD_B`, `ADD_C`, `SUB_B`, `INR_A/B`, `DCR_A/B`, `ANA_B`, `ORA_B`, `XRA_A`, `IN`, `OUT` |
| **Reg-to-Reg** | `op(8)` \| `rd(3) \| rs(3) \| unused2(2)` | `MOV rd rs` |
| **Immediate** | `op(8)` \| `imm8(8)` | `MVI_A`, `MVI_B`, `MVI_C`, `ADI`, `SUI` |
| **Direct / Jump** | `op(8)` \| `addr8(8)` | `LDA`, `STA`, `JMP`, `JZ`, `JNZ` |

---

## 3. 명령어 집합 (ISA) 레퍼런스 (총 25개)

| 분류 | 니모닉 | Opcode (Hex) | 구문 | RTL 동작 |
| :--- | :--- | :---: | :--- | :--- |
| **제어/I/O** | `NOP` | `0x00` | `NOP` | 무연산 |
| | `HLT` | `0x76` | `HLT` | `halt-bit <- 1` (정지) |
| | `IN` | `0xDB` | `IN` | `A <- IO_Input()` |
| | `OUT` | `0xD3` | `OUT` | `IO_Output(A)` |
| **데이터 전송** | `MOV` | `0x40` | `MOV rd rs` | `GPR[rd] <- GPR[rs]` (예: `MOV A C`) |
| | `MVI_A` / `MVI_B` / `MVI_C` | `0x3E` / `0x06` / `0x0E` | `MVI_r imm8` | `r <- imm8` |
| | `LDA` / `STA` | `0x3A` / `0x32` | `LDA/STA addr8` | `A <- Main[addr8]` / `Main[addr8] <- A` (8-bit) |
| **산술** | `ADD_B` / `ADD_C` | `0x80` / `0x81` | `ADD_B` / `ADD_C` | `A <- A + B` / `A <- A + C` |
| | `SUB_B` | `0x90` | `SUB_B` | `A <- A - B` |
| | `ADI` / `SUI` | `0xC6` / `0xD6` | `ADI/SUI imm8` | `A <- A + imm8` / `A <- A - imm8` |
| | `INR_A` / `DCR_A` | `0x3C` / `0x3D` | `INR_A` / `DCR_A` | `A <- A + 1` / `A <- A - 1` |
| | `INR_B` / `DCR_B` | `0x04` / `0x05` | `INR_B` / `DCR_B` | `B <- B + 1` / `B <- B - 1` |
| **논리** | `ANA_B` / `ORA_B` | `0xA0` / `0xB0` | `ANA_B` / `ORA_B` | `A <- A & B` / `A <- A \| B` |
| | `XRA_A` | `0xAF` | `XRA_A` | `A <- A ^ A` (누산기 0 초기화) |
| **분기** | `JMP` | `0xC3` | `JMP addr8` | `PC <- addr8` |
| | `JZ` / `JNZ` | `0xCA` / `0xC2` | `JZ/JNZ addr8` | `if (A == 0)` / `if (A != 0) PC <- addr8` |

---

## 4. 프로그래밍 패턴 및 주의사항
1. **조건 분기 기준 레지스터:** `JZ`와 `JNZ`는 **누산기 `A`의 현재 값**을 검사한다. `DCR_B`로 카운터 `B`를 감소시킨 뒤 분기하려면 반드시 `MOV A B`로 `B` 값을 `A`에 복사한 후 `JNZ Loop`를 실행해야 한다.
2. **데이터 변수 선언:** 8비트 데이터 버스를 사용하므로 변수는 `.data 1 <초기값>`으로 선언한다.
3. **8비트 오버플로 주의:** 결과값이 127(signed) 또는 255(unsigned)를 넘지 않도록 범위를 관리한다.

---

## 5. 대표 예제 (`Intel8085_Sum.a`: 1~10 합계 = 55)
```assembly
Start:  XRA_A               ; A <- 0
        MVI_B   10          ; B <- 10 (카운터)
        MVI_C   0           ; C <- 0 (누적 합계 보관)

Loop:   MOV     A C         ; A <- C
        ADD_B               ; A <- A + B
        MOV     C A         ; C <- A
        DCR_B               ; B <- B - 1
        MOV     A B         ; JNZ 검사를 위해 B를 A로 복사
        JNZ     Loop        ; A != 0이면 반복

Done:   MOV     A C         ; A <- 55 (0x37)
        STA     result      ; RAM[result] <- 55
        OUT                 ; 55 출력
        HLT

result: .data   1 0
```
