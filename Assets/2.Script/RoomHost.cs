using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using UnityEngine;

// Owns only the dedicated C++ server launched by this game instance.
// It outlives scene reloads and never searches for or kills unrelated processes.
public sealed class RoomHost : MonoBehaviour
{
    [Serializable]
    private sealed class HomeNetworkAddress
    {
        public string publicAddress;
        public string localAddress;
        public string gatewayAddress;
        public string adapterId;
        public long expiresUtc;
    }

    public static RoomHost Instance { get; private set; }
    private Process server;
    private volatile bool serverReady;
    private volatile string lastServerLine;
    private float launchDeadline;
    private bool connectOnReady;
    private string roomCode;

    public string AdvertisedAddress { get; set; }
    public int Port { get; private set; }
    public string Status { get; private set; } = "";
    public bool HasRoom => server != null;
    public bool IsReady => HasRoom && serverReady;
    public IReadOnlyList<string> Addresses { get; private set; } = new[] { "127.0.0.1" };
    public string InviteCode => IsReady && RoomInvite.TryCreate(AdvertisedAddress, Port, roomCode, out string invite) ? invite : "";

    public static RoomHost Ensure()
    {
        if (Instance != null) return Instance;
        GameObject root = new GameObject("Owned C++ Room");
        Instance = root.AddComponent<RoomHost>();
        DontDestroyOnLoad(root);
        return Instance;
    }

    public bool StartRoom(NetworkClient network, int port = 7777)
    {
        if (HasRoom || network == null || network.IsConnected || network.IsConnecting || network.GameStarted) return false;
        if (port < 1 || port > 65535) { Status = "올바른 포트를 입력하세요."; return false; }
        try
        {
            foreach (IPEndPoint endpoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                if (endpoint.Port == port)
                {
                    Status = "서버 포트가 이미 사용 중입니다. 기존 방을 확인하세요.";
                    return false;
                }
        }
        catch (NetworkInformationException) { /* The server itself also uses exclusive binding. */ }
        string executable = ResolveExecutable();
        if (executable == null)
        {
            Status = "서버 실행 파일이 없습니다. 최신 게임 배포 폴더를 통째로 실행하세요.";
            return false;
        }
        try
        {
            byte[] random = new byte[8];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create()) generator.GetBytes(random);
            roomCode = BitConverter.ToString(random).Replace("-", "");
            Addresses = FindAddresses();
            AdvertisedAddress = Addresses[0];
            if (TryReadHomeAddress(executable, out string homeAddress)) AdvertisedAddress = homeAddress;
            Port = port;
            serverReady = false;
            lastServerLine = "";
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.EnvironmentVariables["NOA_SERVER_PORT"] = port.ToString();
            start.EnvironmentVariables["NOA_JOIN_CODE"] = roomCode;
            start.EnvironmentVariables["NOA_BIND_LOOPBACK"] = "0";
            Process process = new Process { StartInfo = start };
            string expected = "Lobby join code: " + roomCode + " (protocol " + NetworkClient.ProtocolVersion + ")";
            process.OutputDataReceived += (_, e) =>
            {
                if (!ReferenceEquals(server, process)) return;
                if (e.Data == expected) serverReady = true;
                else if (e.Data != null) lastServerLine = e.Data;
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (ReferenceEquals(server, process) && e.Data != null) lastServerLine = e.Data;
            };
            server = process;
            if (!process.Start()) throw new InvalidOperationException("Server process did not start");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            launchDeadline = Time.realtimeSinceStartup + 10f;
            connectOnReady = true;
            Status = "방을 만드는 중입니다.";
            return true;
        }
        catch (Exception error)
        {
            StopOwnedProcess();
            Status = "서버 실행 실패: " + error.Message;
            return false;
        }
    }

    private void Update()
    {
        if (!HasRoom) return;
        if (server.HasExited)
        {
            string failure = lastServerLine;
            StopOwnedProcess();
            Status = failure != null && failure.Contains("bind failed")
                ? "서버 포트가 이미 사용 중입니다. 기존 방을 확인하세요."
                : "서버가 종료되었습니다. " + failure;
            return;
        }
        if (!IsReady && Time.realtimeSinceStartup >= launchDeadline)
        {
            StopOwnedProcess();
            Status = "서버 시작 시간이 초과되었습니다.";
            return;
        }
        if (IsReady && connectOnReady)
        {
            connectOnReady = false;
            Status = "방이 열렸습니다.";
            ConnectOwner(NetworkClient.Instance);
        }
    }

    public void ConnectOwner(NetworkClient network)
    {
        if (!IsReady || network == null || network.IsConnected || network.IsConnecting || network.GameStarted) return;
        network.serverPort = Port;
        network.joinCode = roomCode;
        network.ConnectToServer("127.0.0.1");
    }

    public void CloseRoom(NetworkClient network)
    {
        if (!HasRoom) return;
        if (network != null && !network.GameStarted) network.LeaveLobby();
        if (StopOwnedProcess()) Status = "방을 닫았습니다.";
    }

    private bool StopOwnedProcess()
    {
        connectOnReady = false;
        serverReady = false;
        if (server == null) return true;
        try
        {
            if (!server.HasExited)
            {
                server.Kill();
                if (!server.WaitForExit(2000))
                {
                    Status = "서버 종료를 확인하지 못했습니다. 다시 방 닫기를 누르세요.";
                    return false;
                }
            }
        }
        catch (InvalidOperationException) { /* Start failed before a process was created. */ }
        catch (Exception error) { Status = "서버 종료 실패: " + error.Message; return false; }
        server.Dispose();
        server = null;
        roomCode = null;
        return true;
    }

    private static string ResolveExecutable()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        // The integrated demo already has a firewall-approved sibling server.
        string sibling = Path.GetFullPath(Path.Combine(root, "..", "Server", "GameServer.exe"));
        string bundled = Path.Combine(root, "Server", "GameServer.exe");
        if (!Application.isEditor && File.Exists(Path.Combine(root, "..", "01_서버켜기.bat")) && File.Exists(sibling))
            return sibling;
        return File.Exists(bundled) ? bundled : null;
    }

    private static bool TryReadHomeAddress(string executable, out string address)
    {
        address = null;
        string path = Path.Combine(Path.GetDirectoryName(executable), "NOA_HomeAddress.json");
        if (!File.Exists(path)) return false;
        try
        {
            var home = JsonUtility.FromJson<HomeNetworkAddress>(File.ReadAllText(path));
            if (home == null || home.expiresUtc <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
                !RoomInvite.IsIPv4(home.publicAddress) || IsPrivateAddress(home.publicAddress)) return false;
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!string.Equals(adapter.Id.Trim('{', '}'), home.adapterId?.Trim('{', '}'), StringComparison.OrdinalIgnoreCase) ||
                    adapter.OperationalStatus != OperationalStatus.Up) continue;
                IPInterfaceProperties properties = adapter.GetIPProperties();
                bool localMatches = false, gatewayMatches = false;
                foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                    if (unicast.Address.ToString() == home.localAddress) localMatches = true;
                foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
                    if (gateway.Address.ToString() == home.gatewayAddress) gatewayMatches = true;
                if (!localMatches || !gatewayMatches) continue;
                address = home.publicAddress;
                return true;
            }
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogWarning("[RoomHost] Home address settings unavailable: " + error.Message);
        }
        return false;
    }

    private static IReadOnlyList<string> FindAddresses()
    {
        var routed = new List<string>();
        var others = new List<string>();
        try
        {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties properties = adapter.GetIPProperties();
                bool hasGateway = false;
                foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
                    if (gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !gateway.Address.Equals(IPAddress.Any)) hasGateway = true;
                foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                {
                    string address = unicast.Address.ToString();
                    if (!RoomInvite.IsIPv4(address) || address.StartsWith("169.254.") ||
                        IPAddress.IsLoopback(unicast.Address)) continue;
                    List<string> list = hasGateway ? routed : others;
                    if (!list.Contains(address)) list.Add(address);
                }
            }
        }
        catch (NetworkInformationException) { }
        // Prefer a routed public IPv4; otherwise prefer the active LAN adapter.
        routed.Sort((a, b) => IsPrivateAddress(a).CompareTo(IsPrivateAddress(b)));
        foreach (string address in others) if (!routed.Contains(address)) routed.Add(address);
        routed.Add("127.0.0.1");
        return routed;
    }

    public static bool IsPrivateAddress(string address)
    {
        if (!RoomInvite.IsIPv4(address)) return true;
        byte[] bytes = IPAddress.Parse(address).GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 127 || bytes[0] == 169 && bytes[1] == 254 ||
            bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31 ||
            bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
    }

    private void OnApplicationQuit() { StopOwnedProcess(); }
    private void OnDestroy()
    {
        if (Instance != this) return;
        StopOwnedProcess();
        Instance = null;
    }
}
