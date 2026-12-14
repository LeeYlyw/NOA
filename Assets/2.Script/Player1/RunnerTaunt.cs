using UnityEngine;

// The server owns multiplayer target priority; this component only sends Q and displays its result.
public class RunnerTaunt : MonoBehaviour
{
    const float Range = 12f;
    const float Duration = 5f;
    const float Cooldown = 20f;
    PlayerRoleSetup role;
    PlayerController controller;
    float activeUntil;
    float readyAt;
    float pendingUntil;
    string feedback;
    float feedbackUntil;

    public bool IsActive => Time.time < activeUntil && role != null && role.role == PlayerRole.Runner &&
                            controller != null && !controller.IsDeadState;

    void Awake()
    {
        role = GetComponent<PlayerRoleSetup>();
        controller = GetComponent<PlayerController>();
    }

    void Update()
    {
        NetworkClient network = NetworkClient.Instance;
        if (role == null || role.role != PlayerRole.Runner || !role.IsLocalOwner ||
            controller == null || controller.IsDeadState || network == null || !network.GameStarted ||
            (ClueManager.instance != null && ClueManager.instance.IsEnding) ||
            !Input.GetKeyDown(KeyCode.Q) || Time.time < readyAt || Time.time < pendingUntil) return;

        if (network.offlineMode)
        {
            bool nearby = false;
            foreach (MonsterNetworkSetup monster in FindObjectsOfType<MonsterNetworkSetup>())
            {
                if (monster == null || Vector3.Distance(monster.transform.position, transform.position) > Range) continue;
                nearby = true;
                break;
            }
            if (!nearby) { Show("근처에 도발할 몬스터가 없습니다"); return; }
            activeUntil = Time.time + Duration;
            readyAt = Time.time + Cooldown;
            Show("도발! 몬스터의 주의를 끌었습니다");
        }
        else if (network.SendRunnerTauntRequest()) pendingUntil = Time.time + 3f;
    }

    public void ApplyServerResult(int result, float cooldown, float duration)
    {
        pendingUntil = 0f;
        readyAt = Time.time + Mathf.Max(0f, cooldown);
        activeUntil = Time.time + Mathf.Max(0f, duration);
        if (result != 2)
            Show(result == 1 ? "도발! 몬스터의 주의를 끌었습니다" :
                "도발할 몬스터가 없거나 사용할 수 없습니다");
    }

    void Show(string message)
    {
        feedback = message;
        feedbackUntil = Time.time + 2f;
    }

    void OnGUI()
    {
        if (role == null || !role.IsLocalOwner || role.role != PlayerRole.Runner ||
            NetworkClient.Instance == null || !NetworkClient.Instance.GameStarted) return;
        string status = IsActive ? "도발 중" :
            Time.time < readyAt ? "재사용 " + Mathf.CeilToInt(readyAt - Time.time) + "초" : "사용 가능";
        GUI.Label(new Rect(20, Screen.height - 110, 300, 28), "Q 도발 · " + status);
        if (Time.time < feedbackUntil) GUI.Label(new Rect(20, Screen.height - 82, 340, 28), feedback);
    }
}
