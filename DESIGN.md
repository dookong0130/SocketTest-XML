# SocketTest XML 설계

서버와 클라이언트 양쪽에서 XML을 직접 송신하고 수신 요청에 수동 또는 자동으로 응답한다. 아래 내용은 현재 구현 기준이다. [실행 예제](README.md)를 참조한다.

## 구성과 연결 수명

- [서버 MainForm](SocketTestServer/MainForm.cs)과 [클라이언트 MainForm](SocketTestClient/MainForm.cs)은 별도 소스다. 현재 처리 코드는 동일한 구조이며 `serverMode`로 역할을 구분한다. 공통 동작 변경 시 양쪽 이벤트 처리와 Designer 연결을 확인한다.
- 서버는 TcpListener에서 연결을 하나 수락하고 그 세션의 읽기가 끝난 뒤 다음 연결을 처리한다. 동시에 여러 클라이언트에 송신하는 구조가 아니다.
- 클라이언트는 TcpClient 연결을 최대 5초 기다린다. 연결 종료 후 자동 재접속이 켜져 있으면 지정한 간격만큼 기다린다. Stop은 세대 번호를 변경해 이전 비동기 작업이 새 연결 상태를 덮어쓰지 않게 한다.
- [Transport.cs](Common/Transport.cs)의 Session은 소켓과 스트림, 인코딩, 송신 잠금을 관리한다. 연결마다 수신 파서와 응답 대기 목록을 새로 시작한다.

## TCP에서 XML까지

1. 송신 형식은 `0x02(STX) + XML 바이트 + 0x03(ETX)`다. 본문 최대 크기는 4 MiB(4,194,304바이트)다. 본문에 구분 문자가 있거나 크기를 초과하면 송신을 거부한다.
2. Session은 SemaphoreSlim으로 쓰기를 직렬화한다. 스트림 쓰기가 5초 내 완료되지 않으면 연결을 닫는다.
3. FrameParser는 8192바이트씩 읽은 데이터를 누적한다. STX 전의 바이트는 무시하고 새 STX가 오면 미완성 내용을 버린다. ETX마다 완성한 본문을 반환하므로 분할 수신과 한 번에 여러 프레임이 도착하는 경우를 처리한다.
4. 수신 크기 초과는 예외로 읽기를 종료한다. 디코딩 실패는 로그에 남기고 해당 프레임만 건너뛴다. [XmlText.cs](Common/XmlText.cs)는 DTD를 금지하고 XML의 표시 형식과 헤더 변환을 담당한다.

## 거래 ID와 시간

`message/header` 아래에서 요소의 로컬 이름으로 `messageName`, `transactionId`, `timeStamp`를 찾는다. 대소문자는 샘플과 일치시킨다. 자동으로 채울 요소는 빈 요소라도 미리 있어야 한다.

| 설정 mode | 수동 송신 시 ID 처리 |
| --- | --- |
| 0 · Auto Request/Report/Reply | REQUEST_와 REPORT_는 새 GUID를 만든다. REPLY_는 같은 접미사의 요청·보고 또는 응답 파일 규칙으로 후보를 찾는다. |
| 1 · New GUID | 메시지 이름과 무관하게 새 GUID를 만든다. |
| 2 · Copy Received | 대기 목록에서 이름 제한 없이 수신 ID를 선택한다. |
| 3 · Manual | 작성한 ID를 유지한다. Auto TimeStamp도 끄면 헤더 치환 단계를 건너뛴다. |

수동 송신의 Auto TimeStamp는 기본으로 켜져 있다. 기본 형식은 `yyyyMMddHHmmssfff`이며 로컬 시각을 사용한다. **자동 응답은 수동 시간 옵션과 무관하게** 수신 ID와 설정한 형식의 현재 시각을 넣는다.

## 자동 응답과 상태 관리

메시지 폴더의 `AutoResponse.config`는 XML이다. 루트 `options`의 속성은 `enabled`, `autoTime`, `format`, `mode`이며 각 `rule`에 `enabled`, `request`, `file`을 저장한다. 기본 자동 응답은 꺼져 있다.

1. 수신 이름과 대소문자를 구분하지 않고 처음 일치하는 규칙을 찾는다. REQUEST_ 또는 규칙이 있는 REPORT_만 처리하며 ID가 비어 있으면 로그를 남기고 중단한다.
2. 이름과 ID를 PendingRequest에 보관한다. 1000건을 넘으면 가장 오래된 항목부터 제거한다.
3. 전체 설정과 해당 규칙이 모두 활성화돼 있으면 같은 폴더의 XML 파일을 읽어 응답한다. 정상 송신 후 사용한 항목을 제거한다. 자동 처리 오류는 `AUTO/RECV` 로그에서 확인한다.

## 검증 범위와 변경 이력

- 최초 문서화 시 연결, 프레임, ID 처리와 응답 규칙을 기존 소스 기준으로 정리했다. 통신 사양 변경은 없다.
- 회귀 시험 시 분할·연속 프레임, 동일 이름의 복수 요청, 자동 응답 파일 누락, 재접속 뒤 이전 ID가 남지 않는지 확인한다. 간헐적 설정 화면 COM 예외는 재현과 원인 확인이 필요하다.
