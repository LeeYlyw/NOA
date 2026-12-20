using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class ServerMapFixtureExport
{
    const string Pending = "NOA.ServerMapFixtureExport";
    static readonly int[] Seeds = GetSeeds();
    static TcpListener listener;
    static Task receiver;
    static int received;
    static int requested;
    static double deadline;
    static string directory;

    static ServerMapFixtureExport() { EditorApplication.update += Tick; }
    static int[] GetSeeds()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-fixtureSeed");
        if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int seed))
            return new[] { seed };
        return new[] { 304992, 522364, 1, 999999 }
            .Concat(Enumerable.Range(0, 96).Select(i => 1009 + i * 10007)).ToArray();
    }
    public static void Run()
    {
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        SessionState.SetBool(Pending + ".HadAddress", PlayerPrefs.HasKey("NOA.ServerAddress"));
        SessionState.SetString(Pending + ".Address", PlayerPrefs.GetString("NOA.ServerAddress", ""));
        EditorSceneManager.OpenScene("Assets/1.Scenes/MapGeneration_Test.unity");
        UnityEngine.Object.FindFirstObjectByType<NetworkClient>().offlineMode = false;
        SessionState.SetBool(Pending, true);
        EditorApplication.isPlaying = true;
    }

    // This receiver only records the production client's actual navigation
    // upload. No monster packets or AI results are simulated.
    static void Receive()
    {
        using (TcpClient client = listener.AcceptTcpClient())
        using (var reader = new StreamReader(client.GetStream()))
        using (var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\n" })
        {
            writer.WriteLine("S_HELLO_REQUIRED|" + NetworkClient.ProtocolVersion);
            if (reader.ReadLine() != "C_HELLO|" + NetworkClient.ProtocolVersion + "|NOATEST2")
                throw new Exception("Fixture authentication failed");
            writer.WriteLine("ID|1");
            writer.WriteLine("START|" + Seeds[0] + "|2|0|2");
            var packets = new System.Collections.Generic.List<string>();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.StartsWith("C_PING|")) writer.WriteLine("S_PONG|" + line.Substring(7));
                if (!line.StartsWith("C_NAV_")) continue;
                packets.Add(line);
                if (!line.StartsWith("C_NAV_END|")) continue;
                int index = received;
                File.WriteAllLines(Path.Combine(directory, Seeds[index] + ".txt"), packets);
                packets.Clear();
                Interlocked.Increment(ref received);
                if (received == Seeds.Length) return;
            }
            throw new Exception("Fixture connection closed before all maps were uploaded");
        }
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Pending, false) || !EditorApplication.isPlaying) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        try
        {
            if (receiver == null)
            {
                directory = Path.GetFullPath(Seeds.Length == 1 ? "Library/CrossBuildMapTest/editor" : "Library/ServerMap100/fixtures");
                Directory.CreateDirectory(directory);
                listener = new TcpListener(IPAddress.Loopback, 17777);
                listener.Start();
                receiver = Task.Run(Receive);
                deadline = EditorApplication.timeSinceStartup + 900;
                NetworkClient network = NetworkClient.Instance;
                network.serverPort = 17777;
                network.joinCode = "NOATEST2";
                network.ConnectToServer("127.0.0.1");
                requested = 1;
                return;
            }
            if (receiver.IsFaulted) throw receiver.Exception;
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("Fixture export timed out");
            int count = Volatile.Read(ref received);
            if (count != requested) return;
            Debug.Log($"[SERVER_MAP_EXPORT] {count}/{Seeds.Length} seed={Seeds[count - 1]}");
            if (count == Seeds.Length) { Finish(0); return; }
            requested++;
            UnityEngine.Object.FindFirstObjectByType<MapGenerator>().GenerateMap(Seeds[count]);
        }
        catch (Exception error) { Debug.LogError("[SERVER_MAP_EXPORT] " + error); Finish(1); }
    }

    static void Finish(int code)
    {
        SessionState.SetBool(Pending, false);
        if (SessionState.GetBool(Pending + ".HadAddress", false))
            PlayerPrefs.SetString("NOA.ServerAddress", SessionState.GetString(Pending + ".Address", ""));
        else PlayerPrefs.DeleteKey("NOA.ServerAddress");
        PlayerPrefs.Save();
        listener?.Stop();
        EditorApplication.Exit(code);
    }
}
