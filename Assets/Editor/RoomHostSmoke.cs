using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class RoomHostSmoke
{
    private const string Pending = "NOA.RoomHostSmoke";
    private const int Port = 17777;
    private const string ResumeKey = "NOA.Resume.127.0.0.1.17777";
    private static int phase;
    private static double deadline;
    private static string firstInvite;
    private static Task<TcpClient> guest;
    private static TcpClient guestClient;
    private static TcpListener conflict;
    private static NetworkClient previousNetwork;
    private static string reopenedInvite;

    static RoomHostSmoke() { EditorApplication.update += Tick; }

    public static void Run()
    {
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        SavePreference("NOA.ServerAddress");
        SavePreference(ResumeKey);
        PlayerPrefs.SetString("NOA.ServerAddress", "127.0.0.1");
        PlayerPrefs.DeleteKey(ResumeKey);
        PlayerPrefs.Save();
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        NetworkClient network = UnityEngine.Object.FindFirstObjectByType<NetworkClient>();
        network.offlineMode = false;
        network.serverPort = Port;
        SessionState.SetBool(Pending, true);
        EditorApplication.isPlaying = true;
    }

    private static TcpClient ConnectGuest(string invite)
    {
        if (!RoomInvite.TryDecode(invite, out string address, out int port, out string code))
            throw new Exception("Real invite did not decode");
        TcpClient client = new TcpClient();
        try
        {
            client.Connect(address, port);
            client.ReceiveTimeout = 5000;
            var reader = new StreamReader(client.GetStream());
            var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\n" };
            if (reader.ReadLine() != "S_HELLO_REQUIRED|" + NetworkClient.ProtocolVersion)
                throw new Exception("Guest did not receive the server handshake");
            writer.WriteLine("C_HELLO|" + NetworkClient.ProtocolVersion + "|" + code);
            string line;
            do { line = reader.ReadLine(); } while (line != null && !line.StartsWith("ID|"));
            if (line != "ID|2") throw new Exception("Guest did not enter the owner's room");
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(Pending, false) || !EditorApplication.isPlaying) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        try
        {
            if (deadline == 0) deadline = EditorApplication.timeSinceStartup + 90;
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("Room host test timed out in phase " + phase);
            NetworkClient network = NetworkClient.Instance;
            LobbyManager lobby = LobbyManager.Instance;
            if (network == null || lobby == null) return;
            RoomHost host = RoomHost.Ensure();
            if (phase == 0)
            {
                if (RoomInvite.TryDecode("invalid", out _, out _, out _) ||
                    network.ConnectUsingInvite("NOA0-invalid"))
                    throw new Exception("Invalid invite accepted");
                if (!host.StartRoom(network, Port)) throw new Exception(host.Status);
                phase++;
            }
            else if (phase == 1 && network.HasAssignedPlayerId && lobby.HasCompatibleServerState)
            {
                if (!host.IsReady || network.playerId != 1 || string.IsNullOrEmpty(host.InviteCode))
                    throw new Exception("Owner did not enter the new room");
                firstInvite = host.InviteCode;
                guest = Task.Run(() => ConnectGuest(firstInvite));
                phase++;
            }
            else if (phase == 2 && guest.IsCompleted)
            {
                if (guest.IsFaulted) throw guest.Exception;
                guestClient = guest.Result;
                Debug.Log("[ROOM_SMOKE] PASS hidden C++ process, owner connected and guest joined with one invite code");
                network.LeaveLobby();
                if (!network.ConnectUsingInvite(firstInvite))
                    throw new Exception("Unity invite join did not start");
                phase++;
            }
            else if (phase == 3 && network.HasAssignedPlayerId && lobby.HasCompatibleServerState)
            {
                Debug.Log("[ROOM_SMOKE] PASS Unity invite decoding and connection");
                host.CloseRoom(network);
                if (host.HasRoom || network.IsConnected) throw new Exception("Owned room did not close");
                guestClient.Dispose();
                guestClient = null;
                conflict = new TcpListener(IPAddress.Loopback, Port);
                conflict.Start();
                if (host.StartRoom(network, Port)) throw new Exception("Existing listener did not block room creation");
                phase++;
            }
            else if (phase == 4 && !host.HasRoom)
            {
                using (TcpClient probe = new TcpClient())
                {
                    probe.Connect("127.0.0.1", Port);
                    using (TcpClient accepted = conflict.AcceptTcpClient()) { }
                }
                conflict.Stop();
                conflict = null;
                Debug.Log("[ROOM_SMOKE] PASS existing listener preserved when room creation fails");
                if (!host.StartRoom(network, Port)) throw new Exception(host.Status);
                phase++;
            }
            else if (phase == 5 && network.HasAssignedPlayerId && lobby.HasCompatibleServerState)
            {
                if (!host.IsReady || host.InviteCode == firstInvite)
                    throw new Exception("Room reopening did not create a fresh invite");
                Debug.Log("[ROOM_SMOKE] PASS room closed, port released, new room receives fresh invite");
                reopenedInvite = host.InviteCode;
                previousNetwork = network;
                network.ReturnToLobby();
                phase++;
            }
            else if (phase == 6 && !ReferenceEquals(network, previousNetwork))
            {
                if (!host.IsReady || host.InviteCode != reopenedInvite)
                    throw new Exception("Owned room was lost during lobby reload");
                host.ConnectOwner(network);
                phase++;
            }
            else if (phase == 7 && network.HasAssignedPlayerId && lobby.HasCompatibleServerState)
            {
                Debug.Log("[ROOM_SMOKE] PASS owned room and invite preserved across lobby scene reload");
                // Leave the test room running here to exercise normal application quit cleanup.
                Finish(0);
            }
        }
        catch (Exception error)
        {
            Debug.LogError("[ROOM_SMOKE] FAIL " + error);
            RoomHost.Instance?.CloseRoom(NetworkClient.Instance);
            Finish(1);
        }
    }

    private static void SavePreference(string key)
    {
        SessionState.SetBool(Pending + ".Had." + key, PlayerPrefs.HasKey(key));
        SessionState.SetString(Pending + ".Value." + key, PlayerPrefs.GetString(key, ""));
    }

    private static void RestorePreference(string key)
    {
        if (SessionState.GetBool(Pending + ".Had." + key, false))
            PlayerPrefs.SetString(key, SessionState.GetString(Pending + ".Value." + key, ""));
        else PlayerPrefs.DeleteKey(key);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(Pending, false);
        conflict?.Stop();
        guestClient?.Dispose();
        RestorePreference("NOA.ServerAddress");
        RestorePreference(ResumeKey);
        PlayerPrefs.Save();
        EditorApplication.Exit(code);
    }
}
