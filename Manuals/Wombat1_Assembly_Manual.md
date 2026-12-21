# Wombat1 어셈블리 프로그래밍 매뉴얼 (`Wombat1.cpu`)

## 1. 아키텍처 개요
Wombat1은 단일 누산기(`acc`) 기반의 16비트 고정 길이 명령어 아키텍처(Accumulator Architecture)로, 모든 산술·입출력 연산이 `acc`를 중심으로 수행된다.

* **명령어 폭:** 16-bit 고정 (`PC` 증분 = 2 bytes)
* **데이터 폭:** 16-bit 2의 보수 부호 있는 정수 ($-32,768 \sim +32,767$)
* **주 메모리 (`Main` RAM):** 128 bytes (`cellSize = 8`, 주소 범위 `0x0000` ~ `0x007F`, 최대 64개 16-bit 워드)
* **레지스터 구성:**
  * `acc` (16-bit): 누산기(Accumulator) — 산술·메모리·I/O 연산의 암묵적 피연산자
  * `pc` (12-bit): 프로그램 카운터 (Program Counter)
  * `ir` (16-bit): 명령어 레지스터 (Instruction Register)
  * `mar` (12-bit): 메모리 주소 레지스터
  * `mdr` (16-bit): 메모리 데이터 레지스터
  * `status` (3-bit): 상태 레지스터 (`halt-bit` 포함)

---

## 2. 명령어 인코딩 포맷
Wombat1의 모든 명령어는 상위 4비트 오피코드(`op`)와 하위 12비트 필드(`addr` 또는 `unused`)로 구성된다.

| 포맷 | 비트 레이아웃 (`b15..b12` \| `b11..b0`) | 해당 명령어 |
| :--- | :--- | :--- |
| Memory / Branch | `op (4-bit)` \| `addr (12-bit, unsigned)` | `load`, `store`, `add`, `subtract`, `multiply`, `divide`, `jump`, `jmpz`, `jmpn` |
| No-Operand | `op (4-bit)` \| `unused (12-bit, 0)` | `stop`, `read`, `write` |

---

## 3. 명령어 집합 (ISA) 레퍼런스 (총 12개)

| 니모닉 | Opcode (Hex) | 어셈블리 구문 | RTL 동작 |
| :--- | :---: | :--- | :--- |
| `stop` | `0x0` | `stop` | `halt-bit <- 1` (실행 정지) |
| `load` | `0x1` | `load addr` | `acc <- Main[addr]` (16-bit) |
| `store` | `0x2` | `store addr` | `Main[addr] <- acc` (16-bit) |
| `read` | `0x3` | `read` | `acc <- IO_Input()` (상단 IO Input 큐에서 정수 1개 소비) |
| `write` | `0x4` | `write` | `IO_Output(acc)` (Output Log에 10진수/16진수 출력) |
| `add` | `0x5` | `add addr` | `acc <- acc + Main[addr]` |
| `subtract` | `0x6` | `subtract addr` | `acc <- acc - Main[addr]` |
| `multiply` | `0x7` | `multiply addr` | `acc <- acc * Main[addr]` |
| `divide` | `0x8` | `divide addr` | `acc <- acc / Main[addr]` (0으로 나누기 시 런타임 오류) |
| `jump` | `0x9` | `jump addr` | `pc <- addr` (무조건 분기) |
| `jmpz` | `0xA` | `jmpz addr` | `if (acc == 0) pc <- addr` |
| `jmpn` | `0xB` | `jmpn addr` | `if (acc < 0) pc <- addr` (부호 비트 기준) |

---

## 4. 어셈블러 문법 및 지시어
* **레이블:** `Label:` 형태로 선언하며 대소문자를 구분하지 않는다.
* **주석:** `;` 이후 줄 끝까지 무시된다.
* **기호 상수:** `NAME EQU value`
* **데이터 선언:** `.data <바이트 수> <초기값>` — Wombat1의 워드 크기는 2바이트이므로 변수는 항상 `.data 2 <값>`으로 선언한다.

---

## 5. 프로그래밍 패턴 및 주의사항
1. **즉치(Immediate) 피연산자 부재:** 상수 연산(예: `n - 1`)은 반드시 `one: .data 2 1`처럼 메모리에 상수를 배치한 뒤 `subtract one`으로 참조해야 한다.
2. **메모리 용량 제약:** RAM이 128바이트이므로 코드와 데이터 합계가 64워드(128바이트)를 초과하지 않도록 작성한다.
3. **`read` 명령어 테스트:** WPF 상단 툴바의 **IO Input** 칸에 쉼표로 구분된 정수열(예: `10, 20, 30, -1`)을 입력하고 **Assemble & Load** 또는 **Reset**을 누른 뒤 실행한다.

---

## 6. 대표 예제 (`Wombat1_Sum100.a`: 1~100 합계 = 5050)
```assembly
Loop:   load     n          ; acc <- n
        jmpz     Done       ; n == 0이면 종료
        add      sum        ; acc <- n + sum
        store    sum        ; sum <- acc
        load     n          ; acc <- n
        subtract one        ; acc <- n - 1
        store    n          ; n <- acc
        jump     Loop

Done:   load     sum        ; acc <- 5050 (0x13BA)
        write               ; Output Log에 5050 출력
        stop

n:      .data 2 100
one:    .data 2 1
sum:    .data 2 0
```
