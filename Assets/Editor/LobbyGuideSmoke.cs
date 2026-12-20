using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class LobbyGuideSmoke
{
    const string Pending = "NOA.LobbyGuideSmoke";
    static int frames;
    static int page;
    static bool connecting;
    static double deadline;
    static bool initialized;

    static LobbyGuideSmoke() { EditorApplication.update += Tick; }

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

    static void Tick()
    {
        if (!SessionState.GetBool(Pending, false) || !EditorApplication.isPlaying) return;
        AudioListener.volume = 0f;
        AudioListener.pause = true;
        if (deadline == 0) deadline = EditorApplication.timeSinceStartup + 60;
        try
        {
            NetworkClient network = NetworkClient.Instance;
            LobbyManager lobby = LobbyManager.Instance;
            if (network == null || lobby == null) return;
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("Lobby smoke timed out");
            FieldInfo activePage = typeof(LobbyManager).GetField("activePage", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!initialized)
            {
                initialized = true;
                activePage.SetValue(lobby, page);
            }
            if (++frames < 20) return;
            if (connecting && (!network.HasAssignedPlayerId || !lobby.HasCompatibleServerState)) return;
            if (++page <= 2)
            {
                activePage.SetValue(lobby, page);
                frames = 0;
                return;
            }
            if (!connecting)
            {
                connecting = true;
                page = 0;
                frames = 0;
                activePage.SetValue(lobby, 0);
                network.serverPort = 17777;
                network.joinCode = "NOATEST2";
                network.ConnectToServer("127.0.0.1");
                return;
            }
            Debug.Log("[LOBBY_GUIDE] PASS three pages before and after server admission");
            Finish(0);
        }
        catch (Exception error) { Debug.LogError("[LOBBY_GUIDE] " + error); Finish(1); }
    }

    static void Finish(int code)
    {
        SessionState.SetBool(Pending, false);
        if (SessionState.GetBool(Pending + ".HadAddress", false))
            PlayerPrefs.SetString("NOA.ServerAddress", SessionState.GetString(Pending + ".Address", ""));
        else PlayerPrefs.DeleteKey("NOA.ServerAddress");
        PlayerPrefs.Save();
        EditorApplication.Exit(code);
    }
}
