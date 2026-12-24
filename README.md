# SocketTest XML

Windows에서 XML 요청과 응답을 주고받는 TCP 서버·클라이언트 테스트 도구다. 두 프로그램을 한 PC에서 실행해 메시지 형식, 거래 ID, 자동 응답과 재접속을 확인할 수 있다. 프레임 규격과 처리 순서는 [설계 문서](DESIGN.md)에 정리했다.

## 빌드와 실행

Visual Studio 2022의 .NET 데스크톱 개발 워크로드와 .NET Framework 4.6.2 대상 팩을 준비한다. [SocketTest.sln](SocketTest.sln)을 열고 Debug / Any CPU로 솔루션을 빌드한다. 별도 통신 SDK는 필요 없다. 개발자 명령 프롬프트에서는 저장소 루트에서 다음 명령을 사용한다.

```bat
msbuild SocketTest.sln /t:Build /p:Configuration=Debug /p:Platform="Any CPU"
```

두 프로젝트를 다중 시작 프로젝트로 지정하거나 각 프로젝트의 `bin\Debug`에서 `SocketTestServer.exe`와 `SocketTestClient.exe`를 실행한다.

## 첫 요청과 응답

1. 양쪽에서 **Open Folder**를 누른다. 실행 파일 기준으로 서버는 `Messages\Server`, 클라이언트는 `Messages\Client`를 사용한다.
2. 클라이언트 폴더에 [REQUEST_TEST.xml](Samples/REQUEST_TEST.xml), 서버 폴더에 [REPLY_TEST.xml](Samples/REPLY_TEST.xml)을 복사하고 각각 **Refresh**를 누른다.
3. IP와 포트는 기본값 `127.0.0.1`과 `9000`을 사용한다. 인코딩은 양쪽 모두 CP949(기본값) 또는 UTF-8로 맞춘다. 서버 **Start** 후 클라이언트 **Connect**를 누르고 양쪽의 Connected 표시를 확인한다.
4. 기본 설정에서 클라이언트 목록의 REQUEST_TEST를 선택하고 **Send XML**을 누른다. 서버의 **Received XML**에서 새로 채워진 `transactionId`를 확인한다.
5. 서버에서 REPLY_TEST를 선택하고 **Send XML**을 누른다. 후보가 여러 개면 해당 요청을 선택한다. 클라이언트에 도착한 응답의 ID가 요청과 같으면 왕복 확인이 끝난다.

### 자동 응답으로 바꾸기

서버 **Settings**에서 **Enable Auto Response**를 켠다. 규칙 행의 **Enabled**를 체크하고 요청 이름에 `REQUEST_TEST`를 입력한 뒤 응답 파일로 `REPLY_TEST.xml`을 선택해 **Save**한다. 다시 요청을 보내면 서버 로그에 `AUTO SEND`가 표시되는지 확인한다. [REPORT_TEST.xml](Samples/REPORT_TEST.xml)을 시험할 때는 `REPORT_TEST` 규칙도 등록한다. REPORT는 일치하는 규칙이 있어야 수동 응답 후보에도 남는다.

## 화면과 설정

| 항목 | 동작 |
| --- | --- |
| New / Save / Save As / Delete | 송신 템플릿을 만들거나 저장·삭제한다. 저장 위치는 해당 메시지 폴더이며 파일은 UTF-8 XML이다. |
| Single Line Send | 기본으로 켜져 있다. 송신할 때 XML을 한 줄로 정리한다. 로그는 읽기 좋게 다시 표시하므로 실제 줄바꿈과 다를 수 있다. |
| Settings | ID 처리 방식과 시간 형식, 자동 응답 규칙을 메시지 폴더의 `AutoResponse.config`에 저장한다. |
| Auto reconnect / Retry ms | 클라이언트 재시도 간격은 기본 5000ms, 최소 100ms다. |
| Disconnect / Stop | Disconnect는 현재 연결만 끊는다. 재접속이나 서버 대기까지 끝내려면 Stop을 사용한다. |
| Clear log | 화면의 로그를 비운다. |

## 문제 확인

- 연결이 안 되면 서버가 먼저 시작됐는지, 포트가 1~65535 범위인지, 다른 프로그램이 같은 포트를 사용 중인지 확인한다. IP에는 숫자 주소를 입력한다.
- 외부 상대와 연결만 되고 수신이 안 되면 XML 앞뒤의 STX와 ETX 바이트를 확인한다. 한글이 깨지면 파일 저장 형식과 별도로 양쪽 통신 인코딩을 확인한다.
- `No matching request`가 표시되면 같은 연결에서 아직 응답하지 않은 요청인지, 헤더 이름이 맞는지 확인한다. 새 연결에서는 이전 요청 목록이 비워진다.
- 설정 화면 오류는 실행 폴더에 쓰기 권한이 있으면 `SettingsErrors.log`에 기록된다. 기존 문서에 보고된 간헐적 COM 예외의 원인과 재현 조건은 미확인이다.
