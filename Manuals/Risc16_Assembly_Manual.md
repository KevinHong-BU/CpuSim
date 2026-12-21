# Risc16 어셈블리 프로그래밍 매뉴얼 (`Risc16.cpu`)

## 1. 아키텍처 개요
Risc16은 Load-Store 구조의 16비트 고정 길이 RISC 아키텍처로, 8개의 16비트 범용 레지스터(`R0`~`R7`)와 3-주소(3-address) 연산 형식을 지원한다.

* **명령어 폭:** 16-bit 고정 (`PC` 증분 = 2 bytes)
* **데이터 폭:** 16-bit 2의 보수 정수 ($-32,768 \sim +32,767$)
* **주 메모리 (`Main` RAM):** 256 bytes (`cellSize = 8`, 주소 범위 `0x0000` ~ `0x00FF`)
* **범용 레지스터 파일 (`GPR`, 8×16-bit):** `R0` ~ `R7` (전역 `EQU`로 `R0=0` .. `R7=7` 자동 등록)
  * **`R0`:** 하드와이어드 `0`으로 사용하는 것이 관례(초기값 `0`)
* **제어/데이터패스 레지스터:** `pc` (12-bit), `ir` (16-bit), `mar` (12-bit), `mdr` (16-bit), `aluA`/`aluB`/`aluOut` (16-bit), `status` (4-bit, `halt-bit` 포함)

---

## 2. 명령어 인코딩 포맷 (16-bit)

| 형식 | 비트 레이아웃 (`b15..b0`) | 해당 명령어 |
| :--- | :--- | :--- |
| **R-Type (3-reg)** | `op(4) \| rd(3) \| rs1(3) \| rs2(3) \| unused3(3)` | `add`, `sub`, `and`, `or`, `xor` |
| **R-Type (2-reg)** | `op(4) \| rd(3) \| rs1(3) \| unused6(6)` | `sll`, `srl` |
| **I-Type** | `op(4) \| rd(3) \| rs1(3) \| imm6(6, unsigned)` | `addi`, `lw`, `sw`, `beq` |
| **J-Type** | `op(4) \| addr12(12, unsigned)` | `j`, `jal` |
| **IO / Sys** | `op(4) \| rd(3) \| unused9(9)` / `op(4) \| unused12(12)` | `in`, `out` / `halt` |

---

## 3. 명령어 집합 (ISA) 레퍼런스 (총 16개)

| 니모닉 | Opcode (Hex) | 어셈블리 구문 | RTL 동작 |
| :--- | :---: | :--- | :--- |
| `halt` | `0x0` | `halt` | `halt-bit <- 1` (실행 정지) |
| `add` | `0x1` | `add rd rs1 rs2` | `rd <- rs1 + rs2` |
| `sub` | `0x2` | `sub rd rs1 rs2` | `rd <- rs1 - rs2` |
| `and` | `0x3` | `and rd rs1 rs2` | `rd <- rs1 & rs2` |
| `or` | `0x4` | `or rd rs1 rs2` | `rd <- rs1 \| rs2` |
| `xor` | `0x5` | `xor rd rs1 rs2` | `rd <- rs1 ^ rs2` |
| `sll` | `0x6` | `sll rd rs1` | `rd <- rs1 << 1` (논리 좌시프트 1비트) |
| `srl` | `0x7` | `srl rd rs1` | `rd <- rs1 >> 1` (논리 우시프트 1비트) |
| `addi` | `0x8` | `addi rd rs1 imm6` | `rd <- rs1 + imm6` (`0 <= imm6 <= 63`) |
| `lw` | `0x9` | `lw rd rs1 imm6` | `rd <- Main[rs1 + imm6]` (16-bit 로드) |
| `sw` | `0xA` | `sw rd rs1 imm6` | `Main[rs1 + imm6] <- rd` (16-bit 저장) |
| `beq` | `0xB` | `beq rd rs1 imm6` | `if (rd == rs1) pc <- imm6` (절대 주소 분기) |
| `j` | `0xC` | `j addr12` | `pc <- addr12` (무조건 점프) |
| `in` | `0xD` | `in rd` | `rd <- IO_Input()` |
| `out` | `0xE` | `out rd` | `IO_Output(rd)` |
| `jal` | `0xF` | `jal addr12` | `R7 <- pc; pc <- addr12` (서브루틴 호출) |

---

## 4. 프로그래밍 패턴 및 주의사항
1. **`imm6` 범위 제한 (`0 ~ 63`):** `imm6` 필드는 6비트 부호 없는 정수이다. 따라서 `lw`/`sw`의 베이스(`rs1`)가 `R0`일 때 참조하는 데이터 레이블이나 `beq`의 분기 타깃 레이블은 주소 `0x003F`(63) 이내에 배치해야 한다. (64 이상의 주소로 분기할 때는 `j addr12` 사용)
2. **레지스터 간 복사:** 별도의 `mov` 명령어가 없으므로 `addi rd rs1 0` 패턴을 사용한다.
3. **파이프라인 Load-Use 해저드:** `lw` 직후에 로드된 레지스터를 바로 사용하는 명령어가 오면 5단계 파이프라인 모니터에서 1사이클 스톨(`BUBBLE`)이 자동 삽입된다.

---

## 5. 대표 예제 (`Risc16_Fibonacci.a`: $F(10) = 55$)
```assembly
Start:  addi R1 R0 0        ; R1 = F(0) = 0
        addi R2 R0 1        ; R2 = F(1) = 1
        addi R3 R0 1        ; R3 = counter = 1
        addi R4 R0 10       ; R4 = target = 10

Loop:   beq  R3 R4 Done     ; counter == 10이면 종료
        add  R5 R1 R2       ; next = prev + curr
        addi R1 R2 0        ; prev = curr
        addi R2 R5 0        ; curr = next
        addi R3 R3 1        ; counter++
        j    Loop

Done:   sw   R2 R0 result   ; RAM[result] <- 55
        out  R2             ; 55 출력
        halt

result: .data 2 0
```
