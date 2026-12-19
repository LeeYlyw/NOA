# NOA 인터넷 및 학교 멀티플레이 실행 안내

NOA는 Windows x64 C++ 전용 서버에 Unity 클라이언트가 TCP 7777로 연결되는 방식이다. VPN이나 별도의 멀티플레이 서비스 설치는 필요하지 않다.

## 서버 노트북 준비

- `GameServer.exe`, `StartServer.ps1`, `ConfigureServerFirewall.ps1`을 같은 폴더에 복사한다.
- 서버 실행 시 `MSVCP140.dll` 또는 `VCRUNTIME140.dll` 관련 오류가 발생하면 [Microsoft Visual C++ x64 재배포 패키지](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)를 설치한다.
- 모든 플레이어 PC에는 같은 버전의 `Builds/WindowsClient` 폴더 전체를 복사한다. `NOA.exe`만 복사하면 안 된다.

## 학교에서 같은 네트워크로 시연

1. 서버 노트북과 플레이어 PC를 학교에서 허용한 동일한 유선 또는 무선 네트워크에 연결한다.
2. 서버 노트북에서 관리자 PowerShell을 열고 복사한 서버 폴더 안에서 `./ConfigureServerFirewall.ps1`을 실행한다. 기본값은 `LocalSubnet`이며 NOA 서버 실행 파일의 TCP 7777만 허용한다. 기존 방화벽 규칙은 그대로 유지된다.
3. 일반 PowerShell에서 `./StartServer.ps1`을 실행한다. 표시된 서버 노트북 IPv4와 `Lobby join code`를 사용한다.
4. 다른 PC에서 `Test-NetConnection <서버-IPv4> -Port 7777`을 실행한다. `TcpTestSucceeded : True`가 나오면 Unity 로비에 해당 IPv4와 접속 코드를 입력한다. 서버 노트북에서 게임도 실행하는 경우 `127.0.0.1`로 접속한다.

학교 Wi-Fi 단말 격리 또는 네트워크 방화벽 정책 때문에 같은 네트워크에서도 TCP 연결이 실패할 수 있다. 학교에서 허용한 유선망이나 개인 핫스팟으로 같은 로컬 네트워크를 구성하거나 학교 네트워크 담당자의 연결 허용을 받아야 한다. 학교에 사설 IP가 할당되는 경우 외부 집에서 학교 서버로 접속하려면 학교 측의 공인 주소 및 인바운드 정책 설정이 별도로 필요하다.

## 서로 다른 집에서 직접 인터넷 접속

- 서버 PC의 `ipconfig` IPv4와 인터넷에서 보이는 IPv4가 같은 공인 주소이면 해당 주소로 직접 접속할 수 있다. 사설 주소가 할당되면 공유기에서 TCP 7777을 서버 PC 주소로 전달한다. 통신사 CGNAT 환경에서는 통신사 공인 IP 제공 여부도 확인해야 한다.
- 팀원의 공인 IPv4를 받으면 관리자 PowerShell에서 `./ConfigureServerFirewall.ps1 -RemoteAddress LocalSubnet,<팀원-공인-IPv4>`로 NOA 전용 규칙을 설정한다. 이미 넓게 허용된 기존 규칙이 있으면 필요한 범위로 정리해야 실제로 제한된다.
- 기존 방화벽이 프로젝트의 `Server/GameServer.exe` 경로를 허용하고 있는 PC에서는 원본 경로의 서버를 실행한다. 배포 폴더의 다른 경로에서 실행할 경우 해당 실행 파일에도 별도 허용 규칙이 필요할 수 있다.
- `GameServer.exe`를 실행한 상태에서 팀원이 `Test-NetConnection <서버-공인-IPv4> -Port 7777`을 실행하고 게임 로비에 공인 IPv4와 서버 콘솔의 `Lobby join code`를 입력한다. 주소가 변경되면 새로운 주소를 사용한다. 접속 코드는 실행할 때 생성되며 프로토콜 버전도 확인한다.
- 접속 코드는 팀원만 공유하는 간단한 입장 검증이다. 계정 로그인이나 암호화된 통신은 제공하지 않는다. 인터넷에 계속 열어두기보다 팀 테스트 시간에만 서버를 운영한다. 테스트 종료 후 서버 콘솔에서 Ctrl+C로 종료한다.
- F8로 Unity에서 서버 송수신량, 처리 시간, 대기열, 재접속·오류 수를 확인할 수 있다. 로비에는 현재 RTT가 표시되며 서버 콘솔은 5초 단위로 `[NET METRICS]`를 기록한다.
