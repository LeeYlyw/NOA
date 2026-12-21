#define NOMINMAX

#include <iostream>
#include <WinSock2.h>
#include <string>
#include <vector>
#include <cmath>
#include <chrono>
#include <sstream>
#include <iomanip>
#include <algorithm>
#include <cstdlib>
#include <cerrno>
#include <climits>
#include <map>
#include <iterator>
#include <random>
#include <cstdint>

#pragma comment(lib, "ws2_32.lib")

struct Vec3
{
    float x = 0.0f;
    float y = 0.0f;
    float z = 0.0f;
};

struct ItemSpawn
{
    std::string type;
    Vec3 position;
};

struct PropSpawn
{
    std::string kind;
    int id = 0;
    int rewardId = 0;
    Vec3 position;
};

struct PropState
{
    bool active = false;
    bool revealed = false;
    bool unlocked = false;
    double startedAt = 0.0;
    int holder = 0;
};

#include "ServerNavigation.h"

struct NavigationUpload
{
    int width = 0;
    int height = 0;
    int nextSequence = 0;
    bool begun = false;
    bool complete = false;
    std::string header;
    std::string mask;
    std::map<int, Vec3> doors;
    int powerRoomDoorIds[3] = {};
    int puzzleRoomDoorId = 0;
    std::map<int, ItemSpawn> items;
    std::map<std::string, PropSpawn> props;
    Vec3 pads[3];
    bool hasPad[3] = {};
    Vec3 monsterSpawns[6];
    int monsterCount = 2;
    float originX = 0.0f, originZ = 0.0f, step = 2.0f;
    float gateX = 0.0f, gateZ = 0.0f, gateHalfWidth = 0.0f;
};

static ServerNavigation navigation;
static int activeMonsterCount = 2;
static constexpr int MaxPlayers = 4;
// Must match the client, including deterministic map and item layout revisions.
static constexpr int ProtocolVersion = 15;
static constexpr double LobbyIdleSeconds = 15.0;
static constexpr double HandshakeSeconds = 5.0;
static std::string joinCode;
struct PendingConnection { SOCKET socket; std::string buffer; double deadline; };
static constexpr int DownedDurationSeconds = 60;
static constexpr double DecoyDurationSeconds = 10.0;
static constexpr float DecoyRadius = 18.0f;
struct DecoySignal { Vec3 position; double expiresAt; };
static std::vector<DecoySignal> decoySignals;
static constexpr double TeamPingCooldown = 2.0;
struct TeamPingState { int kind = -1; Vec3 position{}; double expiresAt = 0.0; };
static TeamPingState teamPings[MaxPlayers + 1];
static double nextTeamPingAt[MaxPlayers + 1] = {};
static SOCKET matchSockets[MaxPlayers + 1] = {};
static int matchPlayerCount = 0;
static std::string resumeTokens[MaxPlayers + 1];
static double reconnectUntil[MaxPlayers + 1] = {};
static double lastReceivedAt[MaxPlayers + 1] = {};
static bool restoring[MaxPlayers + 1] = {};
static int authorityPlayer = 1;
static int authorityEpoch = 1;
static bool snapshotSent[MaxPlayers + 1] = {};
static bool savedPosition[MaxPlayers + 1] = {};
static constexpr double ReconnectSeconds = 60.0;
static NavigationUpload navigationUploads[MaxPlayers + 1];
static std::map<int, ItemSpawn> trustedItemSpawns;
static std::map<std::string, PropSpawn> trustedPropSpawns;
static std::map<std::string, PropState> propStates;
static int fuseOwner[3] = {};
static bool breakerRepaired[3] = {};
static int powerRoomDoorIds[3] = {};
static int puzzleRoomDoorId = 0;
static bool powerQuestEnabled = false;
struct RepairAttempt { int objectId = 0, sequence = 0, progress = 0; double started = 0; float target = 0; };
static RepairAttempt repairs[MaxPlayers + 1];
static int repairSequence = 0;
static constexpr float RepairDuration = 2.4f;
static constexpr float RepairWindow = 0.16f;

static bool PowerRestored()
{
    return !powerQuestEnabled || (breakerRepaired[0] && breakerRepaired[1] && breakerRepaired[2]);
}

static bool IsLockedPowerRoomDoor(int doorId)
{
    if (!powerQuestEnabled) return false;
    for (int i = 0; i < 3; ++i)
        if (powerRoomDoorIds[i] == doorId && !breakerRepaired[i]) return true;
    return false;
}
static bool navigationFailed = false;
static int matchRoles[MaxPlayers + 1] = {-1, -1, -1, -1, -1};
static double nextHealAt[MaxPlayers + 1] = {};
static int fuseVisionUses[MaxPlayers + 1] = {};
static int fuseVisionTarget[MaxPlayers + 1] = {};
static double tauntUntil[MaxPlayers + 1] = {};
static double nextTauntAt[MaxPlayers + 1] = {};
static int matchResult = 0; // 0 playing, 1 clear, 2 defeat
static int escapeCodeSeed = 0;
static int previousEscapeCode = -1;
static double nextEscapeCodeAttemptAt[MaxPlayers + 1] = {};
static int EscapeDigit(int id) { return (escapeCodeSeed / (id == 1 ? 1 : id == 2 ? 10 : 100) + id * 7) % 10; }
static std::string matchEndReason;
static double matchStartedAt = 0.0;
static constexpr double MatchDurationSeconds = 10.0 * 60.0;
static bool restartVotes[MaxPlayers + 1] = {};
static bool restartRequested = false;
static Vec3 puzzlePadPositions[3];
static bool puzzlePadsReady = false;
static int puzzlePadOwner[3] = {};
static bool puzzleStarted = false;
static bool puzzleSolved = false;
static bool IsLockedMissionDoor(int doorId)
{
    return IsLockedPowerRoomDoor(doorId) ||
        (powerQuestEnabled && puzzleRoomDoorId == doorId && !puzzleSolved);
}
static int puzzleAnswer = -1;
static int puzzleChoices[4] = {};
static int puzzleRound = 0;
static double puzzleRetryAt = 0.0;

enum class MonsterType
{
    Vision,
    Sound
};

enum class MonsterAIState
{
    Idle,
    Investigate,
    Chase,
    Attack,
    Return
};


enum class ItemType
{
    Unknown,
    Teleport,
    Stealth,
    Heal,
    Resurrection,
    Clue,
    Flashlight,
    Decoy
};

struct ItemState
{
    int itemId = 0;
    ItemType type = ItemType::Unknown;
    int pickedByPlayerId = 0;
    bool isPicked = false;
    bool isConsumed = false;
};

struct MimicShot
{
    int mimicId = 0;
    int targetPlayerId = 0;
    int damage = 0;
    Vec3 start;
    Vec3 direction;
    float speed = 0.0f;
    double firedAt = 0.0;
    double expiresAt = 0.0;
};

struct ItemRespawn { int previousId; int newId; std::string type; };
static std::vector<ItemRespawn> itemRespawns;
static std::map<int, double> itemRespawnAt;
static int nextRespawnItemId = 6000;
static constexpr double ItemRespawnSeconds = 180.0;
static std::map<int, MimicShot> mimicShots;
static std::map<int, int> mimicStates;

void ResetSession()
{
    itemRespawns.clear();
    itemRespawnAt.clear();
    nextRespawnItemId = 6000;
    authorityPlayer = 1;
    authorityEpoch = 1;
    navigation = ServerNavigation{};
    decoySignals.clear();
    for (auto& ping : teamPings) ping = {};
    std::fill(std::begin(nextTeamPingAt), std::end(nextTeamPingAt), 0.0);
    matchPlayerCount = 0;
    trustedItemSpawns.clear();
    trustedPropSpawns.clear();
    propStates.clear();
    std::fill(std::begin(fuseOwner), std::end(fuseOwner), 0);
    std::fill(std::begin(breakerRepaired), std::end(breakerRepaired), false);
    powerQuestEnabled = false;
    std::fill(std::begin(powerRoomDoorIds), std::end(powerRoomDoorIds), 0);
    puzzleRoomDoorId = 0;
    activeMonsterCount = 2;
    for (auto& repair : repairs) repair = {};
    repairSequence = 0;
    mimicShots.clear();
    mimicStates.clear();
    navigationFailed = false;
    matchResult = 0;
    matchEndReason.clear();
    matchStartedAt = 0.0;
    std::fill(std::begin(nextEscapeCodeAttemptAt), std::end(nextEscapeCodeAttemptAt), 0.0);
    restartRequested = false;
    puzzlePadsReady = puzzleStarted = puzzleSolved = false;
    puzzleAnswer = -1;
    puzzleRound = 0;
    puzzleRetryAt = 0.0;
    for (int i = 0; i <= MaxPlayers; ++i) {
        matchSockets[i] = INVALID_SOCKET;
        resumeTokens[i].clear();
        reconnectUntil[i] = lastReceivedAt[i] = 0.0;
        restoring[i] = snapshotSent[i] = savedPosition[i] = false;
        navigationUploads[i] = NavigationUpload{};
        matchRoles[i] = -1;
        nextHealAt[i] = 0.0;
        fuseVisionUses[i] = 0;
        fuseVisionTarget[i] = -1;
        tauntUntil[i] = nextTauntAt[i] = 0.0;
        restartVotes[i] = false;
    }
    for (int i = 0; i < 3; ++i) {
        puzzlePadPositions[i] = Vec3{};
        puzzlePadOwner[i] = 0;
    }
    for (int& choice : puzzleChoices) choice = 0;
}

struct PlayerState
{
    int playerId = 0;
    Vec3 position;
    float rotY = 0.0f;
    float speed = 0.0f;
    bool isRunning = false;
    bool isCrouching = false;
    bool isDead = false;
    double downedUntil = 0.0;
    int hp = 100;
    int maxHp = 100;
    bool hasState = false;
    double lastMoveAt = 0.0;
    double lastCorrectionAt = -1.0;

    // [추가] 은신 상태 및 지속 시간
    bool isStealth = false;
    double stealthEndTime = 0.0;
};

static bool AllPlayersInsideExit(const PlayerState players[], const Vec3& door)
{
    if (matchPlayerCount < 1) return false;
    for (int id = 1; id <= matchPlayerCount; ++id)
    {
        const PlayerState& player = players[id];
        // The exit room in MapGeneration_Test is on the +X side of its end wall.
        if (!player.hasState || player.isDead || restoring[id] ||
            player.position.x <= door.x + 0.25f ||
            std::fabs(player.position.z - door.z) >= 3.0f)
            return false;
    }
    return true;
}

double GetTimeSeconds();
static bool OccupiesGate(const PlayerState players[], const Vec3& anchor, bool wholeLift)
{
    for (int id = 1; id <= matchPlayerCount; ++id)
    {
        const auto& player = players[id];
        if (!player.hasState || (player.isDead && player.downedUntil <= GetTimeSeconds())) continue;
        const auto& p = player.position;
        const float centerZ = anchor.z + (wholeLift ? 2.9f : 0.f);
        const bool insideX = wholeLift
            ? (p.x < anchor.x + 20.4f ||
               (p.x < anchor.x + 20.95f && std::fabs(p.z - anchor.z) < 2.4f))
            : p.x < anchor.x + 21.4f;
        if (p.x > anchor.x - (wholeLift ? 0.5f : 1.1f) && insideX &&
            std::fabs(p.z - centerZ) < (wholeLift ? 5.05f : 1.6f) && std::fabs(p.y - anchor.y) < 3.0f)
            return true;
    }
    return false;
}

static bool LiftOccupied(const PlayerState players[])
{
    auto exit = trustedPropSpawns.find("EmergencyExit:1");
    return exit != trustedPropSpawns.end() && OccupiesGate(players, exit->second.position, true);
}

struct MonsterState
{
    int monsterId = 0;
    MonsterType type = MonsterType::Vision;
    MonsterAIState state = MonsterAIState::Idle;

    Vec3 position;
    Vec3 spawnPosition;
    Vec3 targetPosition;
    Vec3 lastKnownPosition;
    Vec3 lastHeardPosition;

    float rotY = 0.0f;
    float currentSpeed = 0.0f;
    float moveSpeed = 2.0f;
    float patrolSpeed = 1.5f;
    float chaseSpeed = 3.5f;
    float searchSpeed = 2.0f;
    float patrolRadius = 12.0f;
    double searchDuration = 7.0;
    double loseSightDelay = 1.5;

    int targetPlayerId = 0;
    int pendingDoorId = 0;

    float sightRange = 8.0f;
    float sightAngle = 120.0f;
    float closeAwarenessRange = 0.0f;
    float hearingRange = 8.0f;
    float attackRange = 2.0f;
    float attackStartRange = 2.0f;
    float attackMoveSpeed = 2.8f;
    bool lunges = false;

    int damage = 10;
    double attackCooldown = 1.5;
    double attackWindup = 0.35;
    double attackRecovery = 0.35;
    double lastAttackTime = -100.0;

    bool isWalk = false;
    bool isAttack = false;
    int attackSequence = 0;
    int pendingAttackTargetId = 0;
    Vec3 pendingAttackTargetPosition{};
    double attackImpactTime = 0.0;
    double attackRecoveryTime = 0.0;
    bool attackPending = false;
    bool attackImpactApplied = false;
    std::vector<int> path;
    int pathGoal = -1;
    size_t pathCursor = 0;
    double stateUntil = 0.0;
    double lostSightAt = 0.0;
    double chaseStalledAt = 0.0;
    int blockedPlayerId = 0;
    double retryBlockedPlayerAt = 0.0;
    int searchVisits = 0;
    bool followingDecoy = false;
    Vec3 decoyPosition{};
    double decoyExpiresAt = 0.0;
    double nextDecoyCheck = 0.0;
    double nextPatrolCheck = 0.0;
    double crowdedPursuitSince = 0.0;
};

static const float PI = 3.1415926535f;

double GetTimeSeconds()
{
    using namespace std::chrono;
    return duration<double>(steady_clock::now().time_since_epoch()).count();
}

float DegToRad(float degree)
{
    return degree * PI / 180.0f;
}

float Distance2D(const Vec3& a, const Vec3& b)
{
    float dx = a.x - b.x;
    float dz = a.z - b.z;
    return std::sqrt(dx * dx + dz * dz);
}

static bool LeverRoomPowerReady()
{
    if (!powerQuestEnabled) return true;
    auto lever = trustedPropSpawns.find("Lever:1");
    if (lever == trustedPropSpawns.end()) return false;
    int nearest = -1;
    float nearestDistance = 8.0f;
    for (int index = 0; index < 3; ++index)
    {
        auto breaker = trustedItemSpawns.find(243 + index);
        if (breaker == trustedItemSpawns.end()) continue;
        float distance = Distance2D(lever->second.position, breaker->second.position);
        if (distance >= nearestDistance) continue;
        nearest = index;
        nearestDistance = distance;
    }
    return nearest >= 0 && breakerRepaired[nearest];
}

float Clamp(float value, float minValue, float maxValue)
{
    if (value < minValue)
        return minValue;

    if (value > maxValue)
        return maxValue;

    return value;
}

std::vector<std::string> Split(const std::string& text, char delimiter)
{
    std::vector<std::string> result;
    std::stringstream ss(text);
    std::string item;

    while (std::getline(ss, item, delimiter))
        result.push_back(item);

    return result;
}

bool StartsWith(const std::string& text, const std::string& prefix)
{
    return text.rfind(prefix, 0) == 0;
}

bool TryParseFloat(const std::string& value, float& result)
{
    if (value.empty()) return false;
    char* end = nullptr;
    errno = 0;
    float parsed = std::strtof(value.c_str(), &end);
    if (errno == ERANGE || end == value.c_str() || *end != '\0' || !std::isfinite(parsed))
        return false;
    result = parsed;
    return true;
}

bool TryParseInt(const std::string& value, int& result)
{
    if (value.empty()) return false;
    char* end = nullptr;
    errno = 0;
    long parsed = std::strtol(value.c_str(), &end, 10);
    if (errno == ERANGE || end == value.c_str() || *end != '\0' || parsed < INT_MIN || parsed > INT_MAX)
        return false;
    result = static_cast<int>(parsed);
    return true;
}


ItemType StringToItemType(const std::string& value)
{
    if (value == "Teleport") return ItemType::Teleport;
    if (value == "Stealth") return ItemType::Stealth;
    if (value == "Heal") return ItemType::Heal;
    if (value == "Resurrection") return ItemType::Resurrection;
    if (value == "Clue") return ItemType::Clue;
    if (value == "Flashlight") return ItemType::Flashlight;
    if (value == "Decoy") return ItemType::Decoy;
    return ItemType::Unknown;
}

std::string ItemTypeToString(ItemType type)
{
    switch (type)
    {
    case ItemType::Teleport: return "Teleport";
    case ItemType::Stealth: return "Stealth";
    case ItemType::Heal: return "Heal";
    case ItemType::Resurrection: return "Resurrection";
    case ItemType::Clue: return "Clue";
    case ItemType::Flashlight: return "Flashlight";
    case ItemType::Decoy: return "Decoy";
    default: return "Unknown";
    }
}

std::string MonsterTypeToString(MonsterType type)
{
    if (type == MonsterType::Vision)
        return "Vision";

    return "Sound";
}

std::string MonsterStateToString(MonsterAIState state)
{
    switch (state)
    {
    case MonsterAIState::Idle:
        return "Idle";
    case MonsterAIState::Investigate:
        return "Investigate";
    case MonsterAIState::Chase:
        return "Chase";
    case MonsterAIState::Attack:
        return "Attack";
    case MonsterAIState::Return:
        return "Return";
    default:
        return "Idle";
    }
}

// All peer sockets are nonblocking. A slow reader has a bounded outgoing
// queue and is disconnected without delaying the other players or AI tick.
struct OutgoingSocket {
    std::string bytes;
    size_t offset = 0;
    bool failed = false;
};
static std::map<SOCKET, OutgoingSocket> outgoing;
static constexpr size_t MaxPendingBytes = 256 * 1024;
static uint64_t bytesIn = 0, bytesOut = 0, packetsIn = 0, packetsOut = 0;
static uint64_t disconnectsTotal = 0, reconnectsTotal = 0, networkErrors = 0;

bool ConfigurePeer(SOCKET socket)
{
    u_long nonblocking = 1;
    if (ioctlsocket(socket, FIONBIO, &nonblocking) != 0) return false;
    BOOL noDelay = TRUE;
    setsockopt(socket, IPPROTO_TCP, TCP_NODELAY, reinterpret_cast<const char*>(&noDelay), sizeof(noDelay));
    outgoing.emplace(socket, OutgoingSocket{});
    return true;
}

void ClosePeer(SOCKET socket)
{
    outgoing.erase(socket);
    if (socket != INVALID_SOCKET) closesocket(socket);
}

void FailPeer(SOCKET socket, OutgoingSocket& state, const char* reason)
{
    if (state.failed) return;
    state.failed = true;
    ++networkErrors;
    std::cout << "[NETWORK ERROR] " << reason << std::endl;
    shutdown(socket, SD_BOTH);
}

void FlushPeer(SOCKET socket, OutgoingSocket& state)
{
    if (state.failed) return;
    size_t budget = 64 * 1024;
    while (state.offset < state.bytes.size() && budget > 0) {
        int count = static_cast<int>(std::min(budget, state.bytes.size() - state.offset));
        int sent = send(socket, state.bytes.data() + state.offset, count, 0);
        if (sent == SOCKET_ERROR && WSAGetLastError() == WSAEWOULDBLOCK) break;
        if (sent <= 0) { FailPeer(socket, state, "send failed"); return; }
        packetsOut += std::count(state.bytes.data() + state.offset,
            state.bytes.data() + state.offset + sent, '\n');
        state.offset += sent;
        budget -= sent;
        bytesOut += sent;
    }
    if (state.offset == state.bytes.size()) { state.bytes.clear(); state.offset = 0; }
}

void FlushOutgoing()
{
    for (auto& entry : outgoing) FlushPeer(entry.first, entry.second);
}

int ReceivePeer(SOCKET socket, char* data, int capacity, int flags)
{
    int received = recv(socket, data, capacity, flags);
    if (received > 0) {
        bytesIn += received;
        packetsIn += std::count(data, data + received, '\n');
    }
    return received;
}

void SendPacket(SOCKET socket, const std::string& packet)
{
    auto found = outgoing.find(socket);
    if (found == outgoing.end() || found->second.failed) return;
    auto& state = found->second;
    if (state.offset > 0) { state.bytes.erase(0, state.offset); state.offset = 0; }
    if (state.bytes.size() + packet.size() + 1 > MaxPendingBytes) {
        FailPeer(socket, state, "outgoing queue limit exceeded");
        return;
    }
    state.bytes += packet;
    if (packet.empty() || packet.back() != '\n') state.bytes += '\n';
    FlushPeer(socket, state);
}

void ReportNetworkStats(const SOCKET sockets[], int count, double processingMs)
{
    static double lastReport = GetTimeSeconds(), lastLog = lastReport;
    static uint64_t prevIn = 0, prevOut = 0, prevPacketsIn = 0, prevPacketsOut = 0;
    static double totalProcessingMs = 0;
    static unsigned ticks = 0;
    totalProcessingMs += processingMs;
    ++ticks;
    double now = GetTimeSeconds(), interval = now - lastReport;
    if (interval < 1.0) return;
    size_t queued = 0;
    for (const auto& entry : outgoing) queued += entry.second.bytes.size() - entry.second.offset;
    std::ostringstream report;
    report << "S_NET_STATS|" << static_cast<uint64_t>((bytesIn - prevIn) / interval) << "|"
           << static_cast<uint64_t>((bytesOut - prevOut) / interval) << "|"
           << static_cast<uint64_t>((packetsIn - prevPacketsIn) / interval) << "|"
           << static_cast<uint64_t>((packetsOut - prevPacketsOut) / interval) << "|"
           << std::fixed << std::setprecision(2) << totalProcessingMs / ticks << "|"
           << queued << "|" << disconnectsTotal << "|" << reconnectsTotal << "|" << networkErrors;
    prevIn = bytesIn; prevOut = bytesOut; prevPacketsIn = packetsIn; prevPacketsOut = packetsOut;
    totalProcessingMs = 0; ticks = 0; lastReport = now;
    for (int id = 1; id <= count; ++id)
        if (sockets[id] != INVALID_SOCKET) SendPacket(sockets[id], report.str());
    if (now - lastLog >= 5.0) {
        std::cout << "[NET METRICS] " << report.str() << std::endl;
        lastLog = now;
    }
}

void BroadcastPacket(SOCKET clientSocket1, SOCKET clientSocket2, const std::string& packet)
{
    for (int id = 1; id <= matchPlayerCount; ++id)
        if (matchSockets[id] != INVALID_SOCKET) SendPacket(matchSockets[id], packet);
}

void BroadcastExcept(int excludedId, const std::string& packet)
{
    for (int id = 1; id <= matchPlayerCount; ++id)
        if (id != excludedId && matchSockets[id] != INVALID_SOCKET)
            SendPacket(matchSockets[id], packet);
}

SOCKET GetSocketByPlayerId(int playerId, SOCKET clientSocket1, SOCKET clientSocket2)
{
    return playerId >= 1 && playerId <= matchPlayerCount
        ? matchSockets[playerId] : INVALID_SOCKET;
}

void FaceTarget(MonsterState& monster, const Vec3& target)
{
    float dx = target.x - monster.position.x;
    float dz = target.z - monster.position.z;

    if (std::fabs(dx) < 0.001f && std::fabs(dz) < 0.001f)
        return;

    // Unity 기준: Y 회전 0도는 +Z 방향이다.
    monster.rotY = std::atan2(dx, dz) * 180.0f / PI;
}

bool MoveToward(MonsterState& monster, const Vec3& target, float deltaTime,
                bool (*lockedDoor)(int) = nullptr)
{
    if (!navigation.ready) return false;
    int start = navigation.ClosestCell(monster.position);
    int goal = navigation.ClosestCell(target);
    if (start < 0 || goal < 0)
    {
        monster.path.clear();
        monster.pathGoal = -1;
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        return false;
    }
    if (!monster.path.empty() && monster.pathCursor < monster.path.size() &&
        start == monster.path[monster.pathCursor])
        ++monster.pathCursor;
    if (monster.pathGoal != goal || monster.path.empty() || monster.pathCursor == 0 ||
        start != monster.path[monster.pathCursor - 1])
    {
        // Plan through ordinary doors, then stop at a closed door until its
        // slower monster opening animation has completed on both clients.
        monster.path = navigation.FindPath(start, goal, true, lockedDoor);
        monster.pathGoal = goal;
        monster.pathCursor = monster.path.empty() ? 0 : 1;
    }
    if (monster.path.empty())
    {
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        return false;
    }

    Vec3 waypoint = monster.pathCursor < monster.path.size()
        ? navigation.Center(monster.path[monster.pathCursor]) : target;
    if (monster.pathCursor >= monster.path.size() &&
        !navigation.HasLineOfSight(monster.position, target))
        waypoint = navigation.Center(monster.path.back());
    float dx = waypoint.x - monster.position.x;
    float dz = waypoint.z - monster.position.z;
    float distance = std::sqrt(dx * dx + dz * dz);
    if (distance < 0.2f && monster.pathCursor < monster.path.size())
    {
        ++monster.pathCursor;
        waypoint = monster.pathCursor < monster.path.size()
            ? navigation.Center(monster.path[monster.pathCursor]) : target;
        if (monster.pathCursor >= monster.path.size() &&
            !navigation.HasLineOfSight(monster.position, target))
            waypoint = navigation.Center(monster.path.back());
        dx = waypoint.x - monster.position.x;
        dz = waypoint.z - monster.position.z;
        distance = std::sqrt(dx * dx + dz * dz);
    }
    if (distance < 0.2f)
    {
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        return true;
    }
    int nextCell = monster.pathCursor < monster.path.size()
        ? monster.path[monster.pathCursor] : goal;
    if (start != nextCell && !navigation.CanTraverse(start, nextCell))
    {
        monster.pendingDoorId = navigation.BlockingDoor(start, nextCell);
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        return false;
    }
    FaceTarget(monster, waypoint);
    float moveAmount = std::min(distance, monster.moveSpeed * deltaTime);
    Vec3 next = monster.position;
    next.x += dx / distance * moveAmount;
    next.z += dz / distance * moveAmount;
    int blockingDoor = navigation.BlockingDoorOnMove(monster.position, next);
    if (blockingDoor != 0) {
        monster.pendingDoorId = blockingDoor;
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        return false;
    }
    monster.position = next;
    monster.isWalk = true;
    monster.currentSpeed = monster.moveSpeed;
    return false;
}

bool IsPlayerVisible(const MonsterState& monster, const PlayerState& player)
{
    // [수정] 은신 상태(isStealth)면 감지 불가
    if (!player.hasState || player.isDead || player.isStealth)
        return false;

    float distance = Distance2D(monster.position, player.position);
    if (distance > monster.sightRange)
        return false;

    float yawRad = DegToRad(monster.rotY);
    float forwardX = std::sin(yawRad);
    float forwardZ = std::cos(yawRad);

    float toPlayerX = player.position.x - monster.position.x;
    float toPlayerZ = player.position.z - monster.position.z;
    float toPlayerLength = std::sqrt(toPlayerX * toPlayerX + toPlayerZ * toPlayerZ);

    if (toPlayerLength < 0.001f)
        return true;

    toPlayerX /= toPlayerLength;
    toPlayerZ /= toPlayerLength;

    float dot = forwardX * toPlayerX + forwardZ * toPlayerZ;
    dot = Clamp(dot, -1.0f, 1.0f);

    float angle = std::acos(dot) * 180.0f / PI;
    return (angle <= monster.sightAngle * 0.5f ||
            distance <= monster.closeAwarenessRange) &&
           navigation.HasLineOfSight(monster.position, player.position) &&
           (monster.type != MonsterType::Vision ||
            navigation.BlockingDoorOnMove(monster.position, player.position) == 0);
}
bool PursuitCrowded(const MonsterState& monster, const MonsterState monsters[],
                    const PlayerState players[], int playerId)
{
    if (!monsters || playerId < 1 || playerId > matchPlayerCount) return false;
    int pursuing = 0;
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        const MonsterState& other = monsters[i];
        if (other.monsterId == monster.monsterId || other.targetPlayerId < 1 ||
            other.targetPlayerId > matchPlayerCount ||
            (other.state != MonsterAIState::Chase && other.state != MonsterAIState::Attack)) continue;
        if (Distance2D(players[other.targetPlayerId].position, players[playerId].position) <= 12.0f && ++pursuing >= 4)
            return true;
    }
    return false;
}

bool CanKeepCrowdedPursuit(const MonsterState& monster, double now)
{
    // Stagger excess disengagement when previously separate groups meet.
    return monster.crowdedPursuitSince > 0.0 &&
        now - monster.crowdedPursuitSince < 1.0 + 0.25 * (monster.monsterId - 1);
}

PlayerState* FindVisiblePlayer(MonsterState& monster, PlayerState players[], const MonsterState monsters[] = nullptr)
{
    PlayerState* bestPlayer = nullptr;
    float bestDistance = 999999.0f;
    bool bestTaunting = false;
    PlayerState* currentPlayer = nullptr;
    float currentDistance = 0.0f;
    bool currentTaunting = false;
    const double now = GetTimeSeconds();

    for (int i = 1; i <= matchPlayerCount; ++i)
    {
        if (!players[i].hasState || players[i].isDead || players[i].isStealth) continue;
        if (monster.type == MonsterType::Vision && (matchSockets[i] == INVALID_SOCKET || restoring[i])) continue;
        if (i == monster.blockedPlayerId && now < monster.retryBlockedPlayerAt) continue;
        float distance = Distance2D(monster.position, players[i].position);
        // Taunt has its own 12 m reach. The sound monster's normal 16 m / 90 degree
        // sight check must not discard a valid taunting runner before priority is applied.
        bool taunting = matchRoles[i] == 3 && now < tauntUntil[i] && distance <= 12.0f &&
            navigation.HasLineOfSight(monster.position, players[i].position);
        if (!taunting && !IsPlayerVisible(monster, players[i])) continue;
        if (PursuitCrowded(monster, monsters, players, i) &&
            !(i == monster.targetPlayerId && CanKeepCrowdedPursuit(monster, now))) continue;
        if (monster.type == MonsterType::Vision && i == monster.targetPlayerId &&
            (monster.state == MonsterAIState::Chase || monster.state == MonsterAIState::Attack))
        {
            currentPlayer = &players[i];
            currentDistance = distance;
            currentTaunting = taunting;
        }
        if ((taunting && !bestTaunting) || (taunting == bestTaunting && distance < bestDistance))
        {
            bestDistance = distance;
            bestPlayer = &players[i];
            bestTaunting = taunting;
        }
    }

    // Keep an existing visible target unless a higher-priority taunt or a
    // substantially closer player warrants a switch.
    if (currentPlayer && currentTaunting == bestTaunting && currentDistance <= bestDistance + 3.0f)
        return currentPlayer;
    return bestPlayer;
}

PlayerState* FindNearestAttackTarget(MonsterState& monster, PlayerState players[])
{
    PlayerState* bestPlayer = nullptr;
    float bestDistance = 999999.0f;

    for (int i = 1; i <= matchPlayerCount; ++i)
    {
        if (!players[i].hasState || players[i].isDead)
            continue;

        float distance = Distance2D(monster.position, players[i].position);
        if (distance <= monster.attackRange && distance < bestDistance)
        {
            bestDistance = distance;
            bestPlayer = &players[i];
        }
    }

    return bestPlayer;
}

void SendPlayerDamageIfPossible(
    MonsterState& monster,
    PlayerState& target,
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    double now)
{
    if (target.isDead)
        return;

    float distance = Distance2D(monster.position, target.position);
    if (distance > monster.attackStartRange)
        return;
    if (!navigation.HasLineOfSight(monster.position, target.position))
        return;
    if (monster.type == MonsterType::Vision && navigation.BlockingDoorOnMove(monster.position, target.position) != 0)
        return;

    if (now - monster.lastAttackTime < monster.attackCooldown)
        return;

    monster.lastAttackTime = now;
    monster.attackSequence++;
    monster.isAttack = true;
    monster.state = MonsterAIState::Attack;
    monster.attackPending = true;
    monster.pendingAttackTargetId = target.playerId;
    monster.pendingAttackTargetPosition = target.position;
    monster.attackImpactTime = now + monster.attackWindup;
    monster.attackRecoveryTime = monster.attackImpactTime + monster.attackRecovery;
    monster.attackImpactApplied = false;
}

void MoveMonsterLunge(MonsterState& monster, float deltaTime)
{
    // Commit to the position telegraphed when the attack started, so a player
    // can evade sideways. Each movement segment must remain unobstructed.
    const Vec3& aim = monster.pendingAttackTargetPosition;
    float distance = Distance2D(monster.position, aim);
    if (distance <= 0.9f || deltaTime <= 0.0f) return;
    float amount = std::min(distance - 0.9f, monster.attackMoveSpeed * deltaTime);
    Vec3 next = monster.position;
    next.x += (aim.x - monster.position.x) / distance * amount;
    next.z += (aim.z - monster.position.z) / distance * amount;
    if (!navigation.HasLineOfSight(monster.position, next) ||
        navigation.BlockingDoorOnMove(monster.position, next) != 0) return;
    monster.position = next;
    monster.isWalk = true;
    monster.currentSpeed = amount / deltaTime;
}

bool IsInsideLungeArc(const MonsterState& monster, const Vec3& position)
{
    float distance = Distance2D(monster.position, position);
    if (distance < 0.1f) return true;
    float yaw = DegToRad(monster.rotY);
    float forward = std::sin(yaw) * (position.x - monster.position.x) +
                    std::cos(yaw) * (position.z - monster.position.z);
    return forward >= distance * 0.5f; // 120-degree forward strike.
}

bool ResolvePendingMonsterAttack(MonsterState& monster, PlayerState players[],
                                 SOCKET clientSocket1, SOCKET clientSocket2, float deltaTime, double now)
{
    if (!monster.attackPending) return false;
    monster.state = MonsterAIState::Attack;
    monster.isWalk = false;
    monster.currentSpeed = 0.0f;
    monster.isAttack = now < monster.attackImpactTime;
    if (monster.type == MonsterType::Vision && !monster.attackImpactApplied &&
        monster.pendingAttackTargetId >= 1 && monster.pendingAttackTargetId <= matchPlayerCount)
    {
        const PlayerState& target = players[monster.pendingAttackTargetId];
        if (target.hasState && !target.isDead && !target.isStealth &&
            matchSockets[target.playerId] != INVALID_SOCKET && !restoring[target.playerId])
        {
            if (monster.lunges)
            {
                float remaining = static_cast<float>(monster.attackImpactTime - (now - deltaTime));
                MoveMonsterLunge(monster, Clamp(remaining, 0.0f, deltaTime));
            }
            else if (navigation.HasLineOfSight(monster.position, target.position))
            {
                if (Distance2D(monster.position, target.position) > 0.9f && now < monster.attackImpactTime)
                {
                    monster.moveSpeed = monster.attackMoveSpeed;
                    MoveToward(monster, target.position, deltaTime, IsLockedMissionDoor);
                }
                FaceTarget(monster, target.position);
            }
        }
    }
    if (now < monster.attackImpactTime) return true;

    if (monster.attackImpactApplied)
    {
        // Melee can resume pursuit after impact. The separate attack cooldown
        // still controls when it can swing again.
        if (monster.type != MonsterType::Vision && now < monster.attackRecoveryTime) return true;
        monster.attackPending = false;
        return false;
    }
    monster.attackImpactApplied = true;
    monster.isAttack = false;
    if (monster.pendingAttackTargetId < 1 || monster.pendingAttackTargetId > matchPlayerCount) return true;
    PlayerState& target = players[monster.pendingAttackTargetId];
    if (!target.hasState || target.isDead || (monster.type == MonsterType::Vision &&
        (target.isStealth || matchSockets[target.playerId] == INVALID_SOCKET || restoring[target.playerId] ||
         navigation.BlockingDoorOnMove(monster.position, target.position) != 0)) ||
        (monster.lunges && !IsInsideLungeArc(monster, target.position)) ||
        Distance2D(monster.position, target.position) > monster.attackRange ||
        !navigation.HasLineOfSight(monster.position, target.position))
        return true;

    // Damage is committed after the windup only if the target is still hittable.
    target.hp -= monster.damage;
    if (target.hp <= 0)
    {
        target.hp = 0;
        target.isDead = true;
        target.downedUntil = GetTimeSeconds() + DownedDurationSeconds;
    }

    std::ostringstream oss;
    oss << "S_PLAYER_DAMAGE|"
        << target.playerId << "|"
        << monster.damage << "|"
        << monster.monsterId;

    BroadcastPacket(clientSocket1, clientSocket2, oss.str());
    BroadcastPacket(clientSocket1, clientSocket2,
        "S_PLAYER_HP|" + std::to_string(target.playerId) + "|" +
        std::to_string(target.hp));
    if (target.hp == 0)
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PLAYER_DOWNED|" + std::to_string(target.playerId) + "|" +
            std::to_string(DownedDurationSeconds));

    std::cout << "[SERVER DAMAGE] monster "
        << monster.monsterId
        << " -> player "
        << target.playerId
        << " damage "
        << monster.damage
        << " (Current HP: " << target.hp << ")"
        << std::endl;
    return true;
}

Vec3 PickReachablePoint(const MonsterState& monster, const Vec3& center, float radius)
{
    static std::mt19937 random(std::random_device{}());
    int origin = navigation.ClosestCell(monster.position);
    int around = navigation.ClosestCell(center);
    if (origin < 0 || around < 0) return monster.position;
    int cellRadius = std::max(1, static_cast<int>(std::ceil(radius / navigation.step)));
    std::uniform_int_distribution<int> offset(-cellRadius, cellRadius);
    for (int attempt = 0; attempt < 24; ++attempt)
    {
        int dx = offset(random), dz = offset(random);
        if (dx * dx + dz * dz > cellRadius * cellRadius) continue;
        int index = navigation.Index(around % navigation.width + dx,
                                     around / navigation.width + dz);
        if (index < 0 || navigation.edges[index] == 0 || index == origin) continue;
        if (navigation.FindPath(origin, index).empty()) continue;
        Vec3 point = navigation.Center(index);
        point.y = monster.position.y;
        return point;
    }
    return monster.position;
}

bool PatrolPointCrowded(const MonsterState& monster, const MonsterState monsters[], const Vec3& point)
{
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        if (monsters[i].monsterId == monster.monsterId) continue;
        if (Distance2D(monsters[i].position, point) < 12.0f ||
            Distance2D(monsters[i].targetPosition, point) < 12.0f) return true;
    }
    return false;
}

Vec3 PickMissionPatrolPoint(const MonsterState& monster, const MonsterState monsters[])
{
    static std::mt19937 random(std::random_device{}());
    int origin = navigation.ClosestCell(monster.position);
    if (origin < 0) return monster.position;
    // Visit mission approaches sometimes, but spend most patrols in other corridors.
    std::uniform_int_distribution<int> missionVisit(0, 3);
    std::vector<Vec3> candidates;
    if (missionVisit(random) == 0) for (int id = 240; id <= 245; ++id)
    {
        if (id < 243 && fuseOwner[id - 240] != 0) continue;
        if (id >= 243 && breakerRepaired[id - 243]) continue;
        auto spawn = trustedItemSpawns.find(id);
        if (spawn == trustedItemSpawns.end()) continue;
        int destination = navigation.ClosestCell(spawn->second.position);
        Vec3 point = destination >= 0 ? navigation.Center(destination) : monster.position;
        if (destination < 0 || Distance2D(monster.position, point) < 15.0f ||
            PatrolPointCrowded(monster, monsters, point) ||
            navigation.FindPath(origin, destination).empty()) continue;
        candidates.push_back(point);
    }
    if (!candidates.empty())
    {
        std::uniform_int_distribution<size_t> choice(0, candidates.size() - 1);
        Vec3 point = candidates[choice(random)];
        point.y = monster.position.y;
        return point;
    }
    Vec3 fallback = monster.position;
    float bestSeparation = -1.0f;
    for (int attempt = 0; attempt < 16; ++attempt)
    {
        Vec3 point = PickReachablePoint(monster, monster.position, 45.0f);
        if (Distance2D(monster.position, point) < 8.0f) continue;
        if (!PatrolPointCrowded(monster, monsters, point)) return point;
        float separation = 999999.0f;
        for (int i = 0; i < activeMonsterCount; ++i)
            if (monsters[i].monsterId != monster.monsterId)
                separation = std::min(separation, Distance2D(monsters[i].position, point));
        if (separation > bestSeparation) { fallback = point; bestSeparation = separation; }
    }
    return fallback;
}

Vec3 PickSearchPoint(const MonsterState& monster, const Vec3& center)
{
    static std::mt19937 random(std::random_device{}());
    int origin = navigation.ClosestCell(monster.position);
    int around = navigation.ClosestCell(center);
    if (origin < 0 || around < 0) return monster.position;
    int cellRadius = std::max(1, static_cast<int>(std::ceil(9.0f / navigation.step)));
    std::uniform_int_distribution<int> offset(-cellRadius, cellRadius);
    for (int attempt = 0; attempt < 40; ++attempt)
    {
        int dx = offset(random), dz = offset(random);
        if (dx * dx + dz * dz > cellRadius * cellRadius) continue;
        int index = navigation.Index(around % navigation.width + dx,
                                     around / navigation.width + dz);
        if (index < 0 || navigation.edges[index] == 0) continue;
        Vec3 point = navigation.Center(index);
        if (Distance2D(point, monster.position) < 4.0f ||
            navigation.FindPath(origin, index).empty()) continue;
        point.y = monster.position.y;
        return point;
    }
    return PickReachablePoint(monster, center, 9.0f);
}

void UpdatePatrol(MonsterState& monster, const MonsterState monsters[], float deltaTime, double now)
{
    monster.state = MonsterAIState::Idle;
    monster.moveSpeed = monster.patrolSpeed;
    if (now < monster.stateUntil)
    {
        monster.isWalk = false;
        monster.currentSpeed = 0.0f;
        monster.rotY = std::fmod(monster.rotY + 30.0f * deltaTime, 360.0f);
        return;
    }
    if (now >= monster.nextPatrolCheck)
    {
        monster.nextPatrolCheck = now + 3.0;
        if (PatrolPointCrowded(monster, monsters, monster.targetPosition)) monster.pathGoal = -1;
    }
    if (Distance2D(monster.position, monster.targetPosition) < 0.3f || monster.pathGoal < 0)
    {
        monster.targetPosition = PickMissionPatrolPoint(monster, monsters);
        if (Distance2D(monster.position, monster.targetPosition) < 0.3f)
            monster.targetPosition = PickReachablePoint(monster, monster.position, monster.patrolRadius);
    }
    bool arrived = MoveToward(monster, monster.targetPosition, deltaTime,
        monster.type == MonsterType::Vision ? IsLockedMissionDoor : nullptr);
    if (arrived || monster.path.empty() || (monster.type == MonsterType::Vision &&
        !monster.isWalk && (monster.pendingDoorId == 0 || IsLockedMissionDoor(monster.pendingDoorId))))
    {
        monster.targetPosition = monster.position;
        monster.stateUntil = now + 1.5;
        monster.pathGoal = -1;
    }
}

void BeginSearch(MonsterState& monster, const Vec3& location)
{
    monster.state = MonsterAIState::Investigate;
    monster.targetPosition = location;
    monster.searchVisits = -1;
    monster.stateUntil = 0.0;
    monster.pathGoal = -1;
}

void UpdateSearch(MonsterState& monster, float deltaTime, double now)
{
    monster.moveSpeed = monster.searchSpeed;
    if (monster.searchVisits >= 0 && now >= monster.stateUntil)
    {
        monster.state = MonsterAIState::Idle;
        monster.targetPosition = monster.position;
        monster.stateUntil = now + 1.5;
        monster.pathGoal = -1;
        return;
    }
    bool arrived = MoveToward(monster, monster.targetPosition, deltaTime,
        monster.type == MonsterType::Vision ? IsLockedMissionDoor : nullptr);
    if (!arrived && !monster.path.empty() && (monster.type != MonsterType::Vision ||
        monster.isWalk || (monster.pendingDoorId != 0 && !IsLockedMissionDoor(monster.pendingDoorId)))) return;
    if (monster.searchVisits < 0)
    {
        monster.searchVisits = 0;
        monster.stateUntil = now + monster.searchDuration;
    }
    Vec3 center = monster.type == MonsterType::Vision
        ? monster.lastKnownPosition : monster.lastHeardPosition;
    monster.targetPosition = PickSearchPoint(monster, center);
    monster.pathGoal = -1;
    ++monster.searchVisits;
}

void MoveVisionChase(MonsterState& monster, const Vec3& target, float deltaTime, double now)
{
    bool arrived = MoveToward(monster, target, deltaTime, IsLockedMissionDoor);
    // An ordinary door may need two seconds to open; this is not a failed route.
    if ((arrived && Distance2D(monster.position, target) <= 0.3f) || monster.isWalk ||
        (monster.pendingDoorId != 0 && !IsLockedMissionDoor(monster.pendingDoorId)))
    {
        monster.chaseStalledAt = 0.0;
        return;
    }
    if (monster.chaseStalledAt == 0.0) monster.chaseStalledAt = now;
    if (!monster.path.empty() && now - monster.chaseStalledAt < 0.75) return;

    // Reset the failed route and briefly reconsider other targets instead of
    // selecting the same unreachable player every update.
    monster.blockedPlayerId = monster.targetPlayerId;
    monster.retryBlockedPlayerAt = now + 2.0;
    monster.chaseStalledAt = 0.0;
    monster.targetPlayerId = 0;
    monster.lostSightAt = 0.0;
    monster.state = MonsterAIState::Idle;
    monster.stateUntil = 0.0;
    monster.targetPosition = monster.position;
    monster.path.clear();
    monster.pathGoal = -1;
}

void UpdateVisionMonster(
    MonsterState& monster,
    const MonsterState monsters[],
    PlayerState players[],
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    float deltaTime,
    double now)
{
    monster.isAttack = false;
    if (ResolvePendingMonsterAttack(monster, players, clientSocket1, clientSocket2, deltaTime, now)) return;
    PlayerState* visiblePlayer = FindVisiblePlayer(monster, players, monsters);
    if (visiblePlayer != nullptr)
    {
        monster.lostSightAt = 0.0;
        if (monster.targetPlayerId != visiblePlayer->playerId) monster.chaseStalledAt = 0.0;
        monster.targetPlayerId = visiblePlayer->playerId;
        monster.lastKnownPosition = visiblePlayer->position;
        float distance = Distance2D(monster.position, visiblePlayer->position);
        if (distance <= monster.attackStartRange && now - monster.lastAttackTime >= monster.attackCooldown &&
            navigation.BlockingDoorOnMove(monster.position, visiblePlayer->position) == 0)
        {
            monster.state = MonsterAIState::Attack;
            monster.isWalk = false;
            monster.currentSpeed = 0.0f;
            FaceTarget(monster, visiblePlayer->position);
            monster.chaseStalledAt = 0.0;
            SendPlayerDamageIfPossible(monster, *visiblePlayer, clientSocket1, clientSocket2, now);
            return;
        }
        monster.state = MonsterAIState::Chase;
        monster.moveSpeed = monster.chaseSpeed;
        if (distance <= 0.9f)
        {
            monster.isWalk = false;
            monster.currentSpeed = 0.0f;
            FaceTarget(monster, visiblePlayer->position);
            monster.chaseStalledAt = 0.0;
        }
        else
            MoveVisionChase(monster, visiblePlayer->position, deltaTime, now);
        return;
    }
    if (monster.state == MonsterAIState::Chase || monster.state == MonsterAIState::Attack)
    {
        if (PursuitCrowded(monster, monsters, players, monster.targetPlayerId) && !CanKeepCrowdedPursuit(monster, now))
        {
            monster.targetPlayerId = 0;
            monster.pathGoal = -1;
            monster.stateUntil = 0.0;
            UpdatePatrol(monster, monsters, deltaTime, now);
            return;
        }
        if (monster.lostSightAt == 0.0) monster.lostSightAt = now;
        if (now - monster.lostSightAt < monster.loseSightDelay)
        {
            monster.state = MonsterAIState::Chase;
            monster.moveSpeed = monster.chaseSpeed;
            MoveVisionChase(monster, monster.lastKnownPosition, deltaTime, now);
            return;
        }
        BeginSearch(monster, monster.lastKnownPosition);
    }
    if (monster.state == MonsterAIState::Investigate)
    {
        UpdateSearch(monster, deltaTime, now);
        return;
    }
    monster.chaseStalledAt = 0.0;
    UpdatePatrol(monster, monsters, deltaTime, now);
}

void UpdateSoundMonster(
    MonsterState& monster,
    const MonsterState monsters[],
    PlayerState players[],
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    float deltaTime,
    double now)
{
    monster.isAttack = false;
    if (ResolvePendingMonsterAttack(monster, players, clientSocket1, clientSocket2, deltaTime, now)) return;
    PlayerState* visiblePlayer = FindVisiblePlayer(monster, players, monsters);
    if (visiblePlayer != nullptr)
    {
        monster.lostSightAt = 0.0;
        monster.targetPlayerId = visiblePlayer->playerId;
        monster.lastKnownPosition = visiblePlayer->position;
        float distance = Distance2D(monster.position, visiblePlayer->position);
        if (distance <= monster.attackRange)
        {
            monster.state = MonsterAIState::Attack;
            monster.isWalk = false;
            monster.currentSpeed = 0.0f;
            FaceTarget(monster, visiblePlayer->position);
            SendPlayerDamageIfPossible(monster, *visiblePlayer, clientSocket1, clientSocket2, now);
            return;
        }
        monster.state = MonsterAIState::Chase;
        monster.moveSpeed = monster.chaseSpeed;
        MoveToward(monster, visiblePlayer->position, deltaTime);
        return;
    }
    if (monster.state == MonsterAIState::Chase || monster.state == MonsterAIState::Attack)
    {
        if (PursuitCrowded(monster, monsters, players, monster.targetPlayerId) && !CanKeepCrowdedPursuit(monster, now))
        {
            monster.targetPlayerId = 0;
            monster.pathGoal = -1;
            monster.stateUntil = 0.0;
            UpdatePatrol(monster, monsters, deltaTime, now);
            return;
        }
        if (monster.lostSightAt == 0.0) monster.lostSightAt = now;
        if (now - monster.lostSightAt < monster.loseSightDelay)
        {
            monster.state = MonsterAIState::Chase;
            monster.moveSpeed = monster.chaseSpeed;
            MoveToward(monster, monster.lastKnownPosition, deltaTime);
            return;
        }
        monster.lastHeardPosition = monster.lastKnownPosition;
        BeginSearch(monster, monster.lastKnownPosition);
    }
    if (monster.state == MonsterAIState::Investigate)
    {
        UpdateSearch(monster, deltaTime, now);
        return;
    }
    UpdatePatrol(monster, monsters, deltaTime, now);
}

void BroadcastMonsterState(SOCKET clientSocket1, SOCKET clientSocket2, const MonsterState& monster)
{
    std::ostringstream oss;
    oss << std::fixed << std::setprecision(2);
    oss << "S_MONSTER_STATE|"
        << monster.monsterId << "|"
        << MonsterTypeToString(monster.type) << "|"
        << MonsterStateToString(monster.state) << "|"
        << monster.position.x << "|"
        << monster.position.y << "|"
        << monster.position.z << "|"
        << monster.rotY << "|"
        << monster.currentSpeed << "|"
        << (monster.isWalk ? 1 : 0) << "|"
        << (monster.isAttack ? 1 : 0) << "|"
        << monster.attackSequence << "|"
        << monster.pendingAttackTargetPosition.x << "|"
        << monster.pendingAttackTargetPosition.y << "|"
        << monster.pendingAttackTargetPosition.z << "|"
        << (monster.attackPending && !monster.attackImpactApplied
            ? std::max(0.0, monster.attackImpactTime - GetTimeSeconds()) : 0.0);

    BroadcastPacket(clientSocket1, clientSocket2, oss.str());
}

bool ProcessMovePacket(const std::vector<std::string>& parts, int senderPlayerId, PlayerState players[])
{
    if (parts.size() != 11 && parts.size() != 12)
        return false;

    int playerId = 0;
    if (!TryParseInt(parts[1], playerId) || playerId != senderPlayerId)
        return false;

    PlayerState& player = players[playerId];

    // [수정된 부분] 서버 판정으로 이미 죽은 상태면 클라이언트의 억지 이동 패킷을 무시합니다.
    if (player.isDead && GetTimeSeconds() >= player.downedUntil)
        return false;

    Vec3 position;
    float rotY = 0.0f;
    float speed = 0.0f;
    int running = 0;
    int crouching = 0;
    int grounded = 0;
    int jumpSequence = 0;
    float stamina = 0.0f;
    if (!TryParseFloat(parts[2], position.x) || !TryParseFloat(parts[3], position.y) ||
        !TryParseFloat(parts[4], position.z) || !TryParseFloat(parts[5], rotY) ||
        !TryParseFloat(parts[6], speed) || !TryParseInt(parts[7], running) ||
        !TryParseInt(parts[8], crouching) || !TryParseInt(parts[9], grounded) ||
        !TryParseInt(parts[10], jumpSequence) || speed < 0.0f ||
        (running != 0 && running != 1) || (crouching != 0 && crouching != 1) ||
        (grounded != 0 && grounded != 1) || jumpSequence < 0 ||
        (parts.size() == 12 && (!TryParseFloat(parts[11], stamina) ||
            !std::isfinite(stamina) || stamina < 0.0f || stamina > 150.0f)))
        return false;

    double now = GetTimeSeconds();
    if (player.hasState && player.lastMoveAt > 0.0)
    {
        double elapsed = std::max(0.0, now - player.lastMoveAt);
        float allowed = player.isDead
            ? 0.1f + 0.65f * static_cast<float>(std::min(elapsed, 2.0))
            : 1.5f + 12.0f * static_cast<float>(std::min(elapsed, 2.0));
        if (Distance2D(position, player.position) > allowed ||
            std::fabs(position.y - player.position.y) > allowed)
        {
            // Return the last authoritative position so a lagging client can
            // recover instead of having every subsequent movement rejected.
            if (now - player.lastCorrectionAt >= 0.25) {
                player.lastCorrectionAt = now;
                std::ostringstream correction;
                correction << std::fixed << std::setprecision(3)
                           << "S_MOVE_CORRECT|" << player.position.x << "|"
                           << player.position.y << "|" << player.position.z;
                SendPacket(matchSockets[playerId], correction.str());
            }
            return false;
        }
    }
    if (player.isDead && (running != 0 || crouching != 0 || speed > 1.01f)) return false;
    player.lastMoveAt = now;
    player.playerId = playerId;
    player.position = position;
    player.rotY = rotY;
    player.speed = speed;
    player.isRunning = running == 1;
    player.isCrouching = crouching == 1;

    // [삭제된 부분] 클라이언트가 보내는 isDead(parts[9]) 값을 더 이상 신뢰하지 않음

    player.hasState = true;
    return true;
}

void ProcessNoisePacket(const std::vector<std::string>& parts, int senderPlayerId,
                        PlayerState players[], MonsterState monsters[], int maxResponders = 3)
{
    // C_NOISE|playerId|x|y|z|noiseAmount
    if (parts.size() != 6)
        return;

    int playerId = 0;
    if (!TryParseInt(parts[1], playerId) || playerId < 1 || playerId > matchPlayerCount ||
        playerId != senderPlayerId || players[playerId].isDead)
        return;

    Vec3 noisePosition;
    float noiseAmount = 0.0f;
    if (!TryParseFloat(parts[2], noisePosition.x) || !TryParseFloat(parts[3], noisePosition.y) ||
        !TryParseFloat(parts[4], noisePosition.z) || !TryParseFloat(parts[5], noiseAmount) ||
        noiseAmount < 0.0f || noiseAmount > 10.0f || !navigation.ready ||
        !players[playerId].hasState ||
        Distance2D(noisePosition, players[playerId].position) > 2.0f)
        return;

    std::vector<std::pair<float, int>> responders;
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        MonsterState& monster = monsters[i];

        // Loud mission actions can also draw a vision monster around a corner.
        if (monster.type != MonsterType::Sound && noiseAmount < 9.0f)
            continue;
        if (FindVisiblePlayer(monster, players) != nullptr)
            continue;

        float distance = Distance2D(monster.position, noisePosition);

        // noiseAmount가 클수록 더 먼 소리도 들을 수 있게 처리한다.
        float hearingDistance = noiseAmount * (monster.type == MonsterType::Sound ? 2.0f : 1.1f);
        if (distance <= hearingDistance) responders.emplace_back(distance, i);
    }
    std::sort(responders.begin(), responders.end());
    int count = std::min(maxResponders, static_cast<int>(responders.size()));
    for (int index = 0; index < count; ++index)
    {
        MonsterState& monster = monsters[responders[index].second];
        monster.state = MonsterAIState::Investigate;
        monster.targetPlayerId = playerId;
        monster.lastHeardPosition = noisePosition;
        monster.targetPosition = noisePosition;
        monster.searchVisits = -1;
        monster.stateUntil = 0.0;
        monster.pathGoal = -1;
        std::cout << "[NOISE] player " << playerId << " noiseAmount " << noiseAmount
                  << " -> monster " << monster.monsterId << " investigate" << std::endl;
    }
}

void ProcessMissionNoise(int playerId, float amount, PlayerState players[], MonsterState monsters[])
{
    const Vec3& position = players[playerId].position;
    ProcessNoisePacket({"C_NOISE", std::to_string(playerId),
        std::to_string(position.x), std::to_string(position.y), std::to_string(position.z),
        std::to_string(amount)}, playerId, players, monsters, 1);
}

void ProcessItemPickupPacket(
    const std::vector<std::string>& parts,
    int senderPlayerId,
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    PlayerState players[],
    std::map<int, ItemState>& items,
    int& clueCount,
    int needClueCount,
    bool puzzleSolved)
{
    // C_ITEM_PICKUP|playerId|itemId|itemType
    // legacy: ITEM_PICKUP|itemId|playerId
    int playerId = senderPlayerId;
    int itemId = 0;
    ItemType itemType = ItemType::Unknown;

    if (parts[0] == "C_ITEM_PICKUP")
    {
        if (parts.size() < 4)
            return;

        if (!TryParseInt(parts[1], playerId) || !TryParseInt(parts[2], itemId))
            return;
        itemType = StringToItemType(parts[3]);
    }
    else
    {
        if (parts.size() < 3)
            return;

        if (!TryParseInt(parts[1], itemId) || !TryParseInt(parts[2], playerId))
            return;
    }

    if (playerId != senderPlayerId || itemId <= 0)
        return;

    auto denyPickup = [&](const std::string& reason = "UNAVAILABLE") {
        SendPacket(GetSocketByPlayerId(senderPlayerId, clientSocket1, clientSocket2),
            "S_ITEM_PICKUP_DENIED|" + std::to_string(itemId) + "|" + reason);
    };

    auto trusted = trustedItemSpawns.find(itemId);
    bool hiddenRewardReady = true;
    for (const auto& prop : trustedPropSpawns)
        if (prop.second.rewardId == itemId) {
            hiddenRewardReady = propStates[prop.first].revealed;
            break;
        }
    if (parts[0] == "ITEM_PICKUP" && trusted != trustedItemSpawns.end())
        itemType = StringToItemType(trusted->second.type);
    if (!navigation.ready || !hiddenRewardReady || trusted == trustedItemSpawns.end() ||
        trusted->second.type != ItemTypeToString(itemType) ||
        !players[playerId].hasState || players[playerId].isDead ||
        Distance2D(players[playerId].position, trusted->second.position) >
            (itemId >= 1000 ? 3.0f : 2.0f) ||
        std::fabs(players[playerId].position.y - trusted->second.position.y) > 2.5f ||
        (itemId >= 1 && itemId <= 3 && powerQuestEnabled && !breakerRepaired[itemId - 1]) ||
        (itemId == 4 && powerQuestEnabled && !puzzleSolved) ||
        ((itemId >= 5 && itemId <= 7) && trusted != trustedItemSpawns.end() &&
            trusted->second.type == "Clue" && matchRoles[playerId] != 0))
    {
        std::cout << "[ITEM DENY] Item map, range, puzzle, or player state invalid. player "
                  << playerId << " item " << itemId << std::endl;
        denyPickup();
        return;
    }

    ItemState& item = items[itemId];
    if (item.itemId == 0)
    {
        item.itemId = itemId;
        item.type = itemType;
    }

    if (item.type == ItemType::Unknown && itemType != ItemType::Unknown)
        item.type = itemType;

    if (item.isPicked)
    {
        std::cout << "[ITEM DENY] already picked itemId " << itemId << std::endl;
        denyPickup("ALREADY_PICKED");
        return;
    }

    if (item.type == ItemType::Unknown ||
        (itemType != ItemType::Unknown && item.type != itemType))
    {
        denyPickup();
        return;
    }

    item.isPicked = true;
    item.pickedByPlayerId = playerId;
    if (item.type != ItemType::Clue && item.type != ItemType::Unknown)
        itemRespawnAt[itemId] = GetTimeSeconds() + ItemRespawnSeconds;

    if (item.type == ItemType::Clue && itemId <= 3)
        clueCount++;

    std::ostringstream oss;
    oss << "S_ITEM_PICKUP|"
        << item.itemId << "|"
        << playerId << "|"
        << ItemTypeToString(item.type) << "|"
        << clueCount;

    BroadcastPacket(clientSocket1, clientSocket2, oss.str());

    if (item.type == ItemType::Clue && itemId <= 3)
    {
        std::ostringstream clueOss;
        clueOss << "S_CLUE_COUNT|" << clueCount << "|" << needClueCount;
        BroadcastPacket(clientSocket1, clientSocket2, clueOss.str());

    }

    std::cout << "[ITEM PICKUP] item " << itemId
        << " type " << ItemTypeToString(item.type)
        << " player " << playerId
        << " clue " << clueCount << "/" << needClueCount
        << std::endl;
}

void ProcessNavigationPacket(const std::vector<std::string>& parts, int senderPlayerId,
                             SOCKET clientSocket1, SOCKET clientSocket2, MonsterState monsters[])
{
    if (parts.size() < 2 || navigation.ready) return;
    int packetPlayerId = 0;
    if (!TryParseInt(parts[1], packetPlayerId) || packetPlayerId != senderPlayerId) return;
    NavigationUpload& upload = navigationUploads[senderPlayerId];

    if (parts[0] == "C_NAV_BEGIN")
    {
        if (parts.size() != 17 && parts.size() != 20 && parts.size() != 29) return;
        int seed = 0, width = 0, height = 0;
        NavigationUpload candidate;
        if (!TryParseInt(parts[2], seed) || !TryParseInt(parts[3], width) ||
            !TryParseInt(parts[4], height) || seed < 1 || width < 2 || height < 2 ||
            width > 200 || height > 200 ||
            !TryParseFloat(parts[5], candidate.originX) ||
            !TryParseFloat(parts[6], candidate.originZ) ||
            !TryParseFloat(parts[7], candidate.step) ||
            !TryParseFloat(parts[8], candidate.gateX) ||
            !TryParseFloat(parts[9], candidate.gateZ) ||
            !TryParseFloat(parts[10], candidate.gateHalfWidth) ||
            candidate.step < 0.5f || candidate.step > 4.0f ||
            candidate.gateHalfWidth < 0.0f || candidate.gateHalfWidth > 50.0f)
            return;
        candidate.monsterCount = static_cast<int>((parts.size() - 11) / 3);
        for (int i = 0; i < candidate.monsterCount; ++i)
        {
            int offset = 11 + i * 3;
            if (!TryParseFloat(parts[offset], candidate.monsterSpawns[i].x) ||
                !TryParseFloat(parts[offset + 1], candidate.monsterSpawns[i].y) ||
                !TryParseFloat(parts[offset + 2], candidate.monsterSpawns[i].z)) return;
        }
        candidate.width = width;
        candidate.height = height;
        candidate.begun = true;
        for (size_t i = 2; i < parts.size(); ++i)
            candidate.header += "|" + parts[i];
        upload = candidate;
        return;
    }

    if (parts[0] == "C_NAV_CHUNK")
    {
        int sequence = -1;
        if (parts.size() != 4 || !upload.begun || upload.complete ||
            !TryParseInt(parts[2], sequence) || sequence != upload.nextSequence ||
            parts[3].empty() || parts[3].size() > 1000 ||
            upload.mask.size() + parts[3].size() >
                static_cast<size_t>(upload.width * upload.height)) return;
        for (char digit : parts[3])
            if ((digit < '0' || digit > '9') && (digit < 'A' || digit > 'F')) return;
        upload.mask += parts[3];
        ++upload.nextSequence;
        return;
    }

    if (parts[0] == "C_NAV_DOOR")
    {
        int doorId = 0;
        Vec3 position;
        int powerDoor = 0;
        if ((parts.size() != 6 && parts.size() != 7) || !upload.begun || upload.complete ||
            !TryParseInt(parts[2], doorId) || doorId <= 0 || doorId > 64 ||
            (parts.size() == 7 && (!TryParseInt(parts[6], powerDoor) ||
                powerDoor < 0 || powerDoor > 4)) ||
            (powerDoor > 0 && powerDoor <= 3 && upload.powerRoomDoorIds[powerDoor - 1] != 0) ||
            (powerDoor == 4 && upload.puzzleRoomDoorId != 0) ||
            !TryParseFloat(parts[3], position.x) ||
            !TryParseFloat(parts[4], position.y) ||
            !TryParseFloat(parts[5], position.z) ||
            !std::isfinite(position.x) || !std::isfinite(position.y) ||
            !std::isfinite(position.z) || upload.doors.count(doorId) != 0 ||
            std::fabs(position.x - upload.originX) > upload.width * upload.step ||
            std::fabs(position.z - upload.originZ) > upload.height * upload.step)
            return;
        upload.doors[doorId] = position;
        if (powerDoor > 0 && powerDoor <= 3) upload.powerRoomDoorIds[powerDoor - 1] = doorId;
        if (powerDoor == 4) upload.puzzleRoomDoorId = doorId;
        return;
    }

    if (parts[0] == "C_NAV_PAD")
    {
        int padId = 0;
        Vec3 position;
        if (parts.size() != 6 || !upload.begun || upload.complete ||
            !TryParseInt(parts[2], padId) || padId < 1 || padId > 2 ||
            upload.hasPad[padId] ||
            !TryParseFloat(parts[3], position.x) ||
            !TryParseFloat(parts[4], position.y) ||
            !TryParseFloat(parts[5], position.z) ||
            !std::isfinite(position.x) || !std::isfinite(position.y) ||
            !std::isfinite(position.z) ||
            std::fabs(position.x - upload.originX) > upload.width * upload.step ||
            std::fabs(position.z - upload.originZ) > upload.height * upload.step)
            return;
        upload.pads[padId] = position;
        upload.hasPad[padId] = true;
        return;
    }

    if (parts[0] == "C_NAV_PROP")
    {
        PropSpawn prop;
        if (parts.size() != 8 || !upload.begun || upload.complete ||
            upload.props.size() >= 512 || !TryParseInt(parts[3], prop.id) ||
            !TryParseInt(parts[4], prop.rewardId) || prop.id < 1 || prop.id > 512 ||
            !TryParseFloat(parts[5], prop.position.x) ||
            !TryParseFloat(parts[6], prop.position.y) ||
            !TryParseFloat(parts[7], prop.position.z) ||
            !std::isfinite(prop.position.x) || !std::isfinite(prop.position.y) ||
            !std::isfinite(prop.position.z) ||
            std::fabs(prop.position.x - upload.originX) > upload.width * upload.step ||
            std::fabs(prop.position.z - upload.originZ) > upload.height * upload.step)
            return;
        prop.kind = parts[2];
        int rewardBase = prop.kind == "Chair" ? 1000 : prop.kind == "Cassette" ? 2000 :
            prop.kind == "Barrel" ? 3000 : prop.kind == "Bed" ? 4000 : prop.kind == "Cabinet" ? 5000 : 0;
        if ((rewardBase == 0 && !(prop.kind == "ExitDoor" && prop.id == 1 && prop.rewardId == 0) &&
            !(prop.kind == "Lever" && prop.id == 1 && prop.rewardId == 0) &&
            !(prop.kind == "EmergencyExit" && prop.id == 1 && prop.rewardId == 0)) || (prop.rewardId != 0 &&
            (prop.rewardId < rewardBase || prop.rewardId >= rewardBase + 1000))) return;
        upload.props.emplace(prop.kind + ":" + std::to_string(prop.id), prop);
        return;
    }

    if (parts[0] == "C_NAV_ITEM")
    {
        int itemId = 0;
        ItemSpawn spawn;
        if (parts.size() != 7 || !upload.begun || upload.complete ||
            !TryParseInt(parts[2], itemId) || itemId < 1 ||
            !(itemId <= 256 || (itemId >= 1000 && itemId < 6000)) ||
            (itemId <= 3 && parts[3] != "Clue") ||
            (itemId > 7 && parts[3] == "Clue") ||
            (StringToItemType(parts[3]) == ItemType::Unknown &&
             !((itemId >= 240 && itemId <= 242 && parts[3] == "PowerFuse") ||
               (itemId >= 243 && itemId <= 245 && parts[3] == "PowerBreaker"))) ||
            upload.items.count(itemId) != 0 ||
            !TryParseFloat(parts[4], spawn.position.x) ||
            !TryParseFloat(parts[5], spawn.position.y) ||
            !TryParseFloat(parts[6], spawn.position.z) ||
            !std::isfinite(spawn.position.x) || !std::isfinite(spawn.position.y) ||
            !std::isfinite(spawn.position.z) ||
            std::fabs(spawn.position.x - upload.originX) > upload.width * upload.step ||
            std::fabs(spawn.position.z - upload.originZ) > upload.height * upload.step)
            return;
        spawn.type = parts[3];
        upload.items[itemId] = spawn;
        return;
    }

    if (parts[0] != "C_NAV_END" || parts.size() != 2 || !upload.begun ||
        upload.mask.size() != static_cast<size_t>(upload.width * upload.height)) return;
    upload.complete = true;
    for (int id = 1; id <= matchPlayerCount; ++id)
        if (!navigationUploads[id].complete) return;

    const NavigationUpload& source = navigationUploads[1];
    bool layoutsMatch = true;
    for (int id = 2; id <= matchPlayerCount; ++id)
    {
        const NavigationUpload& other = navigationUploads[id];
        if (source.header != other.header || source.mask != other.mask ||
            source.puzzleRoomDoorId != other.puzzleRoomDoorId ||
            !std::equal(std::begin(source.powerRoomDoorIds), std::end(source.powerRoomDoorIds),
                std::begin(other.powerRoomDoorIds)) ||
            source.doors.size() != other.doors.size() ||
            source.items.size() != other.items.size() ||
            source.props.size() != other.props.size()) layoutsMatch = false;
        for (const auto& entry : source.doors)
        {
            auto found = other.doors.find(entry.first);
            if (found == other.doors.end() ||
                std::fabs(entry.second.x - found->second.x) > 0.05f ||
                std::fabs(entry.second.y - found->second.y) > 0.05f ||
                std::fabs(entry.second.z - found->second.z) > 0.05f)
                layoutsMatch = false;
        }
        for (int padId = 1; padId <= 2; ++padId)
            if (source.hasPad[padId] != other.hasPad[padId] ||
                (source.hasPad[padId] &&
                 (std::fabs(source.pads[padId].x - other.pads[padId].x) > 0.05f ||
                  std::fabs(source.pads[padId].y - other.pads[padId].y) > 0.05f ||
                  std::fabs(source.pads[padId].z - other.pads[padId].z) > 0.05f)))
                layoutsMatch = false;
        for (const auto& entry : source.items)
        {
            auto found = other.items.find(entry.first);
            if (found == other.items.end() || entry.second.type != found->second.type ||
                std::fabs(entry.second.position.x - found->second.position.x) > 0.05f ||
                std::fabs(entry.second.position.y - found->second.position.y) > 0.05f ||
                std::fabs(entry.second.position.z - found->second.position.z) > 0.05f)
                layoutsMatch = false;
        }
        for (const auto& entry : source.props)
        {
            auto found = other.props.find(entry.first);
            if (found == other.props.end() ||
                entry.second.rewardId != found->second.rewardId ||
                std::fabs(entry.second.position.x - found->second.position.x) > 0.05f ||
                std::fabs(entry.second.position.y - found->second.position.y) > 0.05f ||
                std::fabs(entry.second.position.z - found->second.position.z) > 0.05f)
                layoutsMatch = false;
        }
    }
    const int requiredClues = 3;
    for (int id = 1; id <= matchPlayerCount; ++id)
        if (navigationUploads[id].props.count("ExitDoor:1") == 0)
        {
            navigationFailed = true;
            BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Exit door missing");
            std::cout << "[NAV ERROR] Exit door missing from player " << id << std::endl;
            return;
        }
    for (int clueId = 1; clueId <= requiredClues; ++clueId)
    {
        auto clue = source.items.find(clueId);
        if (clue == source.items.end() || clue->second.type != "Clue")
            layoutsMatch = false;
    }
    std::map<int, int> rewardLinks;
    for (const auto& entry : source.props)
        if (entry.second.rewardId != 0)
        {
            if (++rewardLinks[entry.second.rewardId] != 1 ||
                source.items.count(entry.second.rewardId) == 0 ||
                source.items.at(entry.second.rewardId).type == "Clue") layoutsMatch = false;
        }
    for (const auto& entry : source.items)
        if (entry.first >= 1000 && entry.first < 6000 && rewardLinks[entry.first] != 1)
            layoutsMatch = false;
    if (!layoutsMatch)
    {
        for (int id = 2; id <= matchPlayerCount; ++id)
        {
            const NavigationUpload& other = navigationUploads[id];
            std::cout << "[NAV DIFF] player=" << id
                      << " header=" << (source.header == other.header)
                      << " mask=" << (source.mask == other.mask)
                      << " puzzleDoor=" << source.puzzleRoomDoorId << "/" << other.puzzleRoomDoorId
                      << " doors=" << source.doors.size() << "/" << other.doors.size()
                      << " items=" << source.items.size() << "/" << other.items.size()
                      << " props=" << source.props.size() << "/" << other.props.size() << std::endl;
            if (source.header != other.header)
                std::cout << "[NAV DIFF] header 1=" << source.header
                          << " " << id << "=" << other.header << std::endl;
            if (source.mask != other.mask)
            {
                size_t differences = 0;
                const size_t sharedLength = std::min(source.mask.size(), other.mask.size());
                for (size_t index = 0; index < sharedLength; ++index)
                    if (source.mask[index] != other.mask[index])
                    {
                        if (differences < 12)
                            std::cout << "[NAV DIFF] edge (" << index % source.width << ","
                                      << index / source.width << ")=" << source.mask[index]
                                      << "/" << other.mask[index] << std::endl;
                        ++differences;
                    }
                std::cout << "[NAV DIFF] edge differences=" << differences
                          << " lengths=" << source.mask.size() << "/" << other.mask.size()
                          << std::endl;
            }
            for (const auto& entry : source.items)
            {
                auto found = other.items.find(entry.first);
                if (found == other.items.end() || entry.second.type != found->second.type ||
                    std::fabs(entry.second.position.x - found->second.position.x) > 0.05f ||
                    std::fabs(entry.second.position.y - found->second.position.y) > 0.05f ||
                    std::fabs(entry.second.position.z - found->second.position.z) > 0.05f)
                {
                    std::cout << "[NAV DIFF] first item id=" << entry.first
                              << " p1=" << entry.second.type << "@"
                              << entry.second.position.x << "," << entry.second.position.y << "," << entry.second.position.z;
                    if (found != other.items.end())
                        std::cout << " p" << id << "=" << found->second.type << "@"
                                  << found->second.position.x << "," << found->second.position.y << "," << found->second.position.z;
                    else std::cout << " p" << id << "=missing";
                    std::cout << std::endl;
                    break;
                }
            }
            for (const auto& entry : source.props)
            {
                auto found = other.props.find(entry.first);
                if (found == other.props.end() || entry.second.rewardId != found->second.rewardId ||
                    std::fabs(entry.second.position.x - found->second.position.x) > 0.05f ||
                    std::fabs(entry.second.position.y - found->second.position.y) > 0.05f ||
                    std::fabs(entry.second.position.z - found->second.position.z) > 0.05f)
                {
                    std::cout << "[NAV DIFF] first prop key=" << entry.first
                              << " p1=" << entry.second.rewardId << "@"
                              << entry.second.position.x << "," << entry.second.position.y << "," << entry.second.position.z;
                    if (found != other.props.end())
                        std::cout << " p" << id << "=" << found->second.rewardId << "@"
                                  << found->second.position.x << "," << found->second.position.y << "," << found->second.position.z;
                    else std::cout << " p" << id << "=missing";
                    std::cout << std::endl;
                    break;
                }
            }
        }
        navigationFailed = true;
        BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Map or item layout differs between clients");
        std::cout << "[NAV ERROR] Client maps or items differ" << std::endl;
        return;
    }

    trustedItemSpawns = source.items;
    puzzleRoomDoorId = source.puzzleRoomDoorId;
    trustedPropSpawns = source.props;
    propStates.clear();
    for (const auto& entry : source.props) propStates.emplace(entry.first, PropState{});
    powerQuestEnabled = source.items.count(240) != 0;
    for (int i = 0; i < 3; ++i)
    {
        powerRoomDoorIds[i] = source.powerRoomDoorIds[i];
        if (powerQuestEnabled && (powerRoomDoorIds[i] == 0 || source.doors.count(powerRoomDoorIds[i]) == 0))
        {
            navigationFailed = true;
            BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Power room door missing");
            return;
        }
    }
    if (powerQuestEnabled)
        for (int id = 240; id <= 245; ++id)
            if (source.items.count(id) == 0 || source.items.at(id).type != (id < 243 ? "PowerFuse" : "PowerBreaker"))
            {
                navigationFailed = true;
                BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Incomplete power quest layout");
                return;
            }
    navigation.width = source.width;
    navigation.height = source.height;
    navigation.originX = source.originX;
    navigation.originZ = source.originZ;
    navigation.step = source.step;
    navigation.gateX = source.gateX;
    navigation.gateZ = source.gateZ;
    navigation.gateHalfWidth = source.gateHalfWidth;
    navigation.gateOpen = true; // The puzzle room is locked by its actual door.
    navigation.doors.clear();
    for (const auto& entry : source.doors)
        navigation.doors.push_back({ entry.first, entry.second, false, 1 });
    puzzlePadsReady = source.hasPad[1] && source.hasPad[2];
    for (int padId = 1; padId <= 2; ++padId)
        if (source.hasPad[padId]) puzzlePadPositions[padId] = source.pads[padId];
    navigation.edges.resize(source.mask.size());
    for (size_t i = 0; i < source.mask.size(); ++i)
    {
        char digit = source.mask[i];
        navigation.edges[i] = static_cast<uint8_t>(digit <= '9' ? digit - '0' : digit - 'A' + 10);
    }
    for (int z = 0; z < navigation.height; ++z)
    for (int x = 0; x < navigation.width; ++x)
    {
        int index = navigation.Index(x, z);
        uint8_t edge = navigation.edges[index];
        int right = navigation.Index(x + 1, z);
        int up = navigation.Index(x, z + 1);
        if (((edge & 1) != 0) != (right >= 0 && (navigation.edges[right] & 2) != 0) ||
            ((edge & 4) != 0) != (up >= 0 && (navigation.edges[up] & 8) != 0) ||
            (x == 0 && (edge & 2) != 0) || (z == 0 && (edge & 8) != 0))
        {
            navigationFailed = true;
            BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Invalid navigation edges");
            return;
        }
    }
    navigation.ready = true;
    activeMonsterCount = source.monsterCount;
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        if (navigation.ClosestCell(source.monsterSpawns[i]) < 0)
        {
            navigation.ready = false;
            navigationFailed = true;
            BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_ERROR|Monster spawn is not walkable");
            return;
        }
        monsters[i].position = source.monsterSpawns[i];
        monsters[i].spawnPosition = source.monsterSpawns[i];
        monsters[i].targetPosition = source.monsterSpawns[i];
        monsters[i].lastKnownPosition = source.monsterSpawns[i];
        monsters[i].lastHeardPosition = source.monsterSpawns[i];
        monsters[i].state = MonsterAIState::Idle;
        monsters[i].stateUntil = GetTimeSeconds() + 1.5;
        monsters[i].path.clear();
        monsters[i].pathGoal = -1;
        monsters[i].pathCursor = 0;
    }
    matchStartedAt = GetTimeSeconds();
    BroadcastPacket(clientSocket1, clientSocket2, "S_NAV_READY");
    BroadcastPacket(clientSocket1, clientSocket2, "S_TIME_LEFT|600");
    std::cout << "[NAV READY] " << source.width << "x" << source.height
              << " cells confirmed by both clients; monster roots: 1=("
              << monsters[0].position.x << "," << monsters[0].position.y << ","
              << monsters[0].position.z << "), 2=("
              << monsters[1].position.x << "," << monsters[1].position.y << ","
              << monsters[1].position.z << ")" << std::endl;
}

static void SendRepairChallenge(int playerId, const std::string& result)
{
    auto& repair = repairs[playerId];
    repair.sequence = ++repairSequence;
    repair.started = GetTimeSeconds();
    repair.target = 0.35f + static_cast<float>(std::rand() % 36) / 100.0f;
    SendPacket(matchSockets[playerId], "S_REPAIR|" + std::to_string(repair.objectId) + "|" +
        std::to_string(repair.sequence) + "|" + std::to_string(repair.progress) + "|" +
        std::to_string(repair.target) + "|" + std::to_string(RepairWindow) + "|" +
        std::to_string(RepairDuration) + "|" + result);
}

void ProcessClientPacket(
    int senderPlayerId,
    const std::string& packet,
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    PlayerState players[],
    MonsterState monsters[],
    std::map<int, ItemState>& items,
    int& clueCount,
    int needClueCount)
{
    if (packet.empty())
        return;

    std::vector<std::string> parts = Split(packet, '|');
    if (parts.empty())
        return;

    const std::string& type = parts[0];
    needClueCount = 3;
    if (type == "C_RESTART")
    {
        int playerId = 0;
        if (matchResult == 0 || parts.size() != 2 ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId) return;
        restartVotes[playerId] = true;
        bool allVoted=true;
        for(int id=1; id<=matchPlayerCount; ++id) allVoted=allVoted && (matchSockets[id]==INVALID_SOCKET || restoring[id] || restartVotes[id]);
        if (allVoted)
        {
            BroadcastPacket(clientSocket1, clientSocket2, "S_RESTART");
            restartRequested = true;
        }
        return;
    }
    if (type == "C_PING") {
        int sequence;
        SendPacket(matchSockets[senderPlayerId], parts.size() == 2 && TryParseInt(parts[1], sequence)
            ? "S_PONG|" + std::to_string(sequence) : "S_PONG");
        return;
    }
    if (matchResult != 0) return;
    if (type == "C_TEAM_PING")
    {
        int kind = -1;
        Vec3 requested{};
        const double now = GetTimeSeconds();
        if (parts.size() != 5 || !TryParseInt(parts[1], kind) || kind < 0 || kind > 5 ||
            !TryParseFloat(parts[2], requested.x) || !TryParseFloat(parts[3], requested.y) ||
            !TryParseFloat(parts[4], requested.z) || !std::isfinite(requested.x) ||
            !std::isfinite(requested.y) || !std::isfinite(requested.z) ||
            !navigation.ready || !players[senderPlayerId].hasState || restoring[senderPlayerId]) return;
        const PlayerState& player = players[senderPlayerId];
        if (player.isDead && (kind != 3 || now >= player.downedUntil)) return;
        if (now < nextTeamPingAt[senderPlayerId]) return;
        Vec3 target = player.position;
        if (kind == 1 || kind == 4)
        {
            if (Distance2D(requested, player.position) <= 20.0f &&
                std::fabs(requested.y - player.position.y) <= 3.0f &&
                navigation.ClosestCell(requested) >= 0 &&
                navigation.HasLineOfSight(player.position, requested))
                target = requested;
        }
        else if (kind == 2)
        {
            float nearest = 12.0f;
            bool found = false;
            for (int i = 0; i < 3; ++i)
            {
                if (fuseOwner[i] == senderPlayerId) { found = true; target = player.position; break; }
                auto fuse = trustedItemSpawns.find(240 + i);
                if (fuseOwner[i] != 0 || fuse == trustedItemSpawns.end()) continue;
                float distance = Distance2D(player.position, fuse->second.position);
                if (distance < nearest && navigation.HasLineOfSight(player.position, fuse->second.position))
                { target = fuse->second.position; nearest = distance; found = true; }
            }
            if (!found)
            {
                nextTeamPingAt[senderPlayerId] = now + TeamPingCooldown;
                SendPacket(matchSockets[senderPlayerId], "S_TEAM_PING_DENIED|NO_FUSE");
                return;
            }
        }
        else if (kind == 5 && clueCount >= needClueCount)
        {
            auto exit = trustedPropSpawns.find("ExitDoor:1");
            if (exit != trustedPropSpawns.end()) target = exit->second.position;
        }
        double duration = kind == 3 ? 10.0 : 5.0;
        nextTeamPingAt[senderPlayerId] = now + TeamPingCooldown;
        teamPings[senderPlayerId] = {kind, target, now + duration};
        std::ostringstream message;
        message << "S_TEAM_PING|" << senderPlayerId << "|" << kind << "|" <<
            target.x << "|" << target.y << "|" << target.z << "|" << duration;
        BroadcastPacket(clientSocket1, clientSocket2, message.str());
        return;
    }
    if (type == "C_FUSE_VISION")
    {
        int playerId = 0;
        if (parts.size() != 2 || !TryParseInt(parts[1], playerId) || playerId != senderPlayerId) return;
        double wait = std::max(0.0, matchStartedAt + 120.0 - GetTimeSeconds());
        int result = 0;
        Vec3 target{};
        if (navigation.ready && powerQuestEnabled && matchRoles[playerId] == 1 &&
            players[playerId].hasState && !players[playerId].isDead &&
            fuseVisionUses[playerId] < 1 && wait <= 0.0)
        {
            float nearest = 1000000000.0f;
            for (int fuse = 0; fuse < 3; ++fuse)
            {
                auto found = trustedItemSpawns.find(240 + fuse);
                if (fuseOwner[fuse] != 0 || found == trustedItemSpawns.end()) continue;
                float distance = Distance2D(players[playerId].position, found->second.position);
                if (distance >= nearest) continue;
                nearest = distance;
                target = found->second.position;
                fuseVisionTarget[playerId] = fuse;
                result = 1;
            }
            if (result == 1) ++fuseVisionUses[playerId];
            else result = 2;
        }
        std::ostringstream response;
        response << "S_FUSE_VISION|" << result << "|" << fuseVisionUses[playerId]
                 << "|" << wait << "|" << target.x << "|" << target.y << "|" << target.z;
        SendPacket(matchSockets[playerId], response.str());
        return;
    }
    if (type == "C_RUNNER_TAUNT")
    {
        int playerId = 0;
        if (parts.size() != 2 || !TryParseInt(parts[1], playerId) ||
            playerId != senderPlayerId) return;
        double now = GetTimeSeconds();
        bool accepted = navigation.ready && matchRoles[playerId] == 3 &&
            players[playerId].hasState && !players[playerId].isDead &&
            now >= nextTauntAt[playerId];
        if (accepted)
        {
            accepted = false;
            for (int i = 0; i < activeMonsterCount; ++i)
                if (Distance2D(monsters[i].position, players[playerId].position) <= 12.0f &&
                    navigation.HasLineOfSight(monsters[i].position, players[playerId].position))
                { accepted = true; break; }
        }
        if (accepted)
        {
            tauntUntil[playerId] = now + 5.0;
            nextTauntAt[playerId] = now + 20.0;
        }
        SendPacket(matchSockets[playerId], "S_RUNNER_TAUNT|" +
            std::to_string(accepted ? 1 : 0) + "|" +
            std::to_string(std::max(0.0, nextTauntAt[playerId] - now)) + "|" +
            std::to_string(std::max(0.0, tauntUntil[playerId] - now)));
        return;
    }
    if (type == "C_NAV_FAIL")
    {
        int playerId = 0;
        if (parts.size() != 2 || !TryParseInt(parts[1], playerId) ||
            playerId != senderPlayerId || navigation.ready || navigationFailed) return;
        navigationFailed = true;
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_NAV_ERROR|Map generation failed on Player " + std::to_string(playerId));
        return;
    }
    if (navigationFailed && StartsWith(type, "C_NAV_")) return;
    if (StartsWith(type, "C_NAV_"))
    {
        ProcessNavigationPacket(parts, senderPlayerId, clientSocket1, clientSocket2, monsters);
        return;
    }
    if (type == "C_PROP_USE")
    {
        int playerId = 0, propId = 0;
        if ((parts.size() != 4 && parts.size() != 5 && parts.size() != 6) || !navigation.ready ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId ||
            !TryParseInt(parts[3], propId) || propId < 1 || propId > 512) return;
        const std::string key = parts[2] + ":" + std::to_string(propId);
        auto found = trustedPropSpawns.find(key);
        if (found == trustedPropSpawns.end()) return;
        const PlayerState& player = players[playerId];
        int requested = -1;
        if (parts.size() >= 5 && (!TryParseInt(parts[4], requested) || requested < 0 || requested > 1)) return;
        // EmergencyExit keeps the door as its network anchor for occupancy checks.
        // Its interior lever is farther inside the room, so allow that reach here.
        const float interactionRange = found->second.kind == "Chair" ? 4.8f :
            found->second.kind == "EmergencyExit" ? 6.5f :
            found->second.kind == "ExitDoor" ? 6.5f : 3.5f;
        if (!player.hasState || player.isDead || restoring[playerId] ||
            Distance2D(player.position, found->second.position) >
                interactionRange ||
            std::fabs(player.position.y - found->second.position.y) > 3.5f)
        {
            SendPacket(matchSockets[playerId], "S_PROP_DENIED|RANGE");
            const PropState& latest = propStates.at(key);
            SendPacket(matchSockets[playerId], "S_PROP_STATE|" + found->second.kind + "|" +
                std::to_string(propId) + "|" + std::to_string(latest.active) + "|" +
                std::to_string(latest.revealed));
            return;
        }
        PropState& state = propStates[key];
        if ((found->second.kind == "Lever" || found->second.kind == "EmergencyExit") &&
            !LeverRoomPowerReady())
        {
            SendPacket(matchSockets[playerId], "S_PROP_DENIED|POWER");
            return;
        }
        if (found->second.kind == "EmergencyExit")
        {
            // The room is west of its escape passage; exterior requests cannot open it.
            if (requested != 1 || player.position.x > found->second.position.x + 0.2f)
                return;
            state.active = true;
            state.startedAt = GetTimeSeconds();
        }
        else if (found->second.kind == "Lever")
        {
            if (requested < 0) return;
            if (requested == 1)
            {
                if (state.active && state.holder != 0 && state.holder != playerId) return;
                state.startedAt = GetTimeSeconds();
                state.holder = playerId;
                if (state.active && state.revealed) return;
                state.active = true;
                // For Lever only, the detail bit carries whether F is held.
                state.revealed = true;
            }
            else
            {
                if (!state.active || state.holder != playerId) return;
                state.holder = 0;
                state.revealed = false;
                if (!LiftOccupied(players)) state.active = false;
            }
        }
        else if (found->second.kind == "Barrel" || found->second.kind == "Bed")
        {
            if (state.active) return;
            state.active = true;
            state.revealed = found->second.rewardId != 0;
        }
        else if (found->second.kind == "Chair" || found->second.kind == "Cabinet")
        {
            state.active = requested < 0 ? !state.active : requested != 0;
            if (state.active && found->second.rewardId != 0) state.revealed = true;
            if (found->second.kind == "Cabinet") state.revealed = state.active && found->second.rewardId != 0;
        }
        else if (found->second.kind == "ExitDoor")
        {
            if (clueCount < needClueCount)
            {
                SendPacket(matchSockets[playerId], "S_PROP_DENIED|EXIT_CLUES");
                return;
            }
            const double now = GetTimeSeconds();
            if (requested == 0)
                return;
            else
            {
                if (state.active) return;
                if (state.startedAt > 0.0 && now - state.startedAt < 0.65)
                {
                    SendPacket(matchSockets[playerId], "S_PROP_DENIED|EXIT_WAIT");
                    return;
                }
                if (!state.unlocked)
                {
                    if (now < nextEscapeCodeAttemptAt[playerId])
                    {
                        SendPacket(matchSockets[playerId], "S_PROP_DENIED|CODE_WAIT");
                        return;
                    }
                    const std::string expected = std::to_string(EscapeDigit(1)) +
                        std::to_string(EscapeDigit(2)) + std::to_string(EscapeDigit(3));
                    if (parts.size() != 6 || parts[5] != expected)
                    {
                        nextEscapeCodeAttemptAt[playerId] = now + 10.0;
                        SendPacket(matchSockets[playerId], "S_PROP_DENIED|CODE");
                        return;
                    }
                    state.unlocked = true;
                    state.revealed = true;
                }
                state.active = true;
            }
            state.startedAt = now;
        }
        else if (found->second.kind == "Cassette")
        {
            bool nextActive = requested < 0 ? !state.active : requested != 0;
            if (nextActive != state.active)
                state.startedAt = nextActive ? GetTimeSeconds() : 0.0;
            state.active = nextActive;
        }
        const bool personalFeedback = found->second.kind == "Barrel" ||
            found->second.kind == "Bed" || found->second.kind == "Cabinet";
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PROP_STATE|" + found->second.kind + "|" + std::to_string(propId) + "|" +
            std::to_string(state.active) + "|" + std::to_string(state.revealed) +
            (personalFeedback ? "|" + std::to_string(playerId) : ""));
        return;
    }
    if (type == "C_REPAIR_CANCEL")
    {
        if (repairs[senderPlayerId].objectId == 0) return;
        repairs[senderPlayerId] = {};
        SendPacket(matchSockets[senderPlayerId], "S_REPAIR_END|CANCEL");
        return;
    }
    if (type == "C_REPAIR_HIT")
    {
        int sequence = 0;
        float elapsed = 0;
        auto& repair = repairs[senderPlayerId];
        if (parts.size() != 3 || !TryParseInt(parts[1], sequence) ||
            !TryParseFloat(parts[2], elapsed) || repair.objectId == 0 || sequence != repair.sequence) return;
        const auto& player = players[senderPlayerId];
        const Vec3& position = trustedItemSpawns.at(repair.objectId).position;
        int fuse = 0;
        while (fuse < 3 && fuseOwner[fuse] != senderPlayerId) ++fuse;
        if (!player.hasState || player.isDead || fuse == 3 ||
            Distance2D(player.position, position) > 2.0f ||
            std::fabs(player.position.y - position.y) > 2.5f || breakerRepaired[repair.objectId - 243])
        {
            repair = {};
            SendPacket(matchSockets[senderPlayerId], "S_REPAIR_END|CANCEL");
            return;
        }
        double serverElapsed = GetTimeSeconds() - repair.started;
        bool success = elapsed >= 0 && elapsed <= RepairDuration &&
            serverElapsed >= elapsed - 0.1 && serverElapsed <= elapsed + 0.75 &&
            elapsed / RepairDuration >= repair.target &&
            elapsed / RepairDuration <= repair.target + RepairWindow;
        repair.progress = success ? repair.progress + 1 : std::max(0, repair.progress - 1);
        ProcessMissionNoise(senderPlayerId, success ? 8.0f : 10.0f, players, monsters);
        if (repair.progress < 3) { SendRepairChallenge(senderPlayerId, success ? "OK" : "MISS"); return; }
        breakerRepaired[repair.objectId - 243] = true;
        fuseOwner[fuse] = -1;
        repair = {};
        BroadcastPacket(clientSocket1, clientSocket2, "S_POWER|" + std::to_string(fuseOwner[0]) + "|" +
            std::to_string(fuseOwner[1]) + "|" + std::to_string(fuseOwner[2]) + "|" +
            std::to_string(breakerRepaired[0]) + "|" + std::to_string(breakerRepaired[1]) + "|" + std::to_string(breakerRepaired[2]));
        SendPacket(matchSockets[senderPlayerId], "S_REPAIR_END|DONE");
        return;
    }
    if (type == "C_POWER")
    {
        int playerId = 0, objectId = 0;
        if (parts.size() != 3 || !navigation.ready || !powerQuestEnabled ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId ||
            !TryParseInt(parts[2], objectId) || objectId < 240 || objectId > 245 ||
            !players[playerId].hasState || players[playerId].isDead) return;
        const Vec3& position = trustedItemSpawns.at(objectId).position;
        if (Distance2D(players[playerId].position, position) > 2.0f ||
            std::fabs(players[playerId].position.y - position.y) > 2.5f) return;
        if (objectId < 243)
        {
            int index = objectId - 240;
            if (fuseOwner[index] != 0) return;
            fuseOwner[index] = playerId;
            ProcessMissionNoise(playerId, 8.0f, players, monsters);
        }
        else
        {
            int index = objectId - 243;
            if (breakerRepaired[index]) { SendPacket(matchSockets[playerId], "S_REPAIR_END|DONE"); return; }
            int fuse = 0;
            while (fuse < 3 && fuseOwner[fuse] != playerId) ++fuse;
            if (fuse == 3) { SendPacket(matchSockets[playerId], "S_REPAIR_END|NO_FUSE"); return; }
            if (repairs[playerId].objectId != 0) { SendPacket(matchSockets[playerId], "S_REPAIR_END|BUSY"); return; }
            for (int id = 1; id <= matchPlayerCount; ++id)
                if (repairs[id].objectId == objectId)
                {
                    SendPacket(matchSockets[playerId], "S_REPAIR_END|BUSY");
                    return;
                }
            repairs[playerId].objectId = objectId;
            ProcessMissionNoise(playerId, 9.0f, players, monsters);
            SendRepairChallenge(playerId, "START");
            return;
        }
        for (int id = 1; id <= matchPlayerCount; ++id)
            if (matchSockets[id] != INVALID_SOCKET)
                SendPacket(matchSockets[id], "S_POWER|" + std::to_string(fuseOwner[0]) + "|" +
                    std::to_string(fuseOwner[1]) + "|" + std::to_string(fuseOwner[2]) + "|" +
                    std::to_string(breakerRepaired[0]) + "|" + std::to_string(breakerRepaired[1]) + "|" +
                    std::to_string(breakerRepaired[2]));
        return;
    }
    if (type == "C_DOOR_TOGGLE")
    {
        int playerId = 0, doorId = 0, direction = 0;
        if (parts.size() != 4 || !navigation.ready ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId ||
            !TryParseInt(parts[2], doorId) ||
            !TryParseInt(parts[3], direction) || (direction != -1 && direction != 1) ||
            !players[playerId].hasState || players[playerId].isDead) return;
        for (NavigationDoor& door : navigation.doors)
        {
            if (door.id != doorId) continue;
            if (IsLockedMissionDoor(door.id)) return;
            if (Distance2D(players[playerId].position, door.position) > 4.5f ||
                std::fabs(players[playerId].position.y - door.position.y) > 5.0f) return;
            bool wantOpen = !door.open && door.openingUntil == 0.0;
            door.open = false;
            double now = GetTimeSeconds();
            door.openingUntil = wantOpen ? now + 0.5 : 0.0;
            door.closingUntil = wantOpen ? 0.0 : now + 0.5;
            if (wantOpen) door.direction = direction;
            for (int i = 0; i < activeMonsterCount; ++i)
            {
                monsters[i].path.clear();
                monsters[i].pathGoal = -1;
            }
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_DOOR_STATE|" + std::to_string(door.id) + "|" +
                std::to_string(wantOpen ? 1 : 0) + "|" +
                std::to_string(door.direction) + "|2");
            if (wantOpen && players[playerId].isRunning)
                ProcessMissionNoise(playerId, 9.0f, players, monsters);
            return;
        }
        return;
    }

    // One cooperative color/shape puzzle per match. Only the assigned client may
    // report its pad or submit a choice; the server owns the answer and result.
    constexpr int puzzleRoundCount = 3;
    auto validPadPosition = [&](int id, int padId) {
        return puzzlePadsReady && navigation.ready && players[id].hasState &&
            !players[id].isDead &&
            Distance2D(players[id].position, puzzlePadPositions[padId]) <= 1.2f &&
            std::fabs(players[id].position.y - puzzlePadPositions[padId].y) <= 1.0f;
    };
    // Code = shape * 12 + color * 3 + center mark (4 x 4 x 3).
    auto sendPuzzleRound = [&]() {
        std::random_device random;
        puzzleAnswer = static_cast<int>(random() % 48);
        int shape = puzzleAnswer / 12;
        int color = (puzzleAnswer / 3) % 4;
        int mark = puzzleAnswer % 3;
        puzzleChoices[0] = puzzleAnswer;
        if (puzzleRound == 1)
        {
            // Show all three traits from the first round; every option must
            // also differ visibly when color or center detail is considered.
            for (int i = 1; i < 4; ++i)
                puzzleChoices[i] = ((shape + i) % 4) * 12 + ((color + i) % 4) * 3 + (mark + i) % 3;
        }
        else if (puzzleRound == 2)
        {
            // Two traits may look close, but no option has the same full sigil.
            puzzleChoices[1] = ((shape + 1) % 4) * 12 + color * 3 + (mark + 1) % 3;
            puzzleChoices[2] = shape * 12 + ((color + 1) % 4) * 3 + (mark + 2) % 3;
            puzzleChoices[3] = ((shape + 1) % 4) * 12 + ((color + 1) % 4) * 3 + mark;
        }
        else
        {
            // The last round requires all three details to be communicated.
            puzzleChoices[1] = shape * 12 + color * 3 + (mark + 1) % 3;
            puzzleChoices[2] = shape * 12 + ((color + 1) % 4) * 3 + mark;
            puzzleChoices[3] = ((shape + 1) % 4) * 12 + color * 3 + mark;
        }
        std::shuffle(puzzleChoices, puzzleChoices + 4, std::mt19937(random()));
        SendPacket(matchSockets[puzzlePadOwner[1]], "S_PUZZLE_CLUE|" + std::to_string(puzzleRound) + "|" + std::to_string(puzzleAnswer));
        std::ostringstream options;
        options << "S_PUZZLE_CHOICES|" << puzzleRound;
        for (int choice : puzzleChoices) options << "|" << choice;
        SendPacket(matchSockets[puzzlePadOwner[2]], options.str());
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PUZZLE_PROGRESS|" + std::to_string(puzzleRound) + "|" + std::to_string(puzzleRoundCount));
    };
    if (type == "C_PUZZLE_PAD")
    {
        int id = 0, padId = 0, active = 0;
        if (parts.size() != 4 || !TryParseInt(parts[1], id) ||
            id != senderPlayerId || !TryParseInt(parts[2], padId) || padId < 1 || padId > 2 ||
            !TryParseInt(parts[3], active) || (active != 0 && active != 1) || puzzleSolved)
            return;
        if (active == 1)
        {
            if (!validPadPosition(id, padId) || puzzlePadOwner[padId] != 0 ||
                puzzlePadOwner[3 - padId] == id) return;
            puzzlePadOwner[padId] = id;
        }
        else
        {
            if (puzzlePadOwner[padId] != id) return;
            puzzlePadOwner[padId] = 0;
            puzzleStarted = false;
            puzzleRound = 0;
            puzzleAnswer = -1;
            puzzleRetryAt = 0.0;
            BroadcastPacket(clientSocket1, clientSocket2, "S_PUZZLE_RESET");
        }
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PUZZLE_PADS|" + std::to_string(puzzlePadOwner[1]) + "|" +
            std::to_string(puzzlePadOwner[2]));
        if (puzzlePadOwner[1] != 0 && puzzlePadOwner[2] != 0 && !puzzleStarted)
        {
            puzzleStarted = true;
            puzzleRound = 1;
            sendPuzzleRound();
        }
        return;
    }
    if (type == "C_PUZZLE_CHOOSE")
    {
        int id = 0, index = -1;
        if (parts.size() != 3 || !TryParseInt(parts[1], id) ||
            id != puzzlePadOwner[2] || id != senderPlayerId ||
            !TryParseInt(parts[2], index) || index < 0 || index > 3 ||
            !puzzleStarted || puzzleSolved || puzzlePadOwner[1] == 0 || puzzlePadOwner[2] == 0 ||
            !validPadPosition(puzzlePadOwner[1], 1) || !validPadPosition(puzzlePadOwner[2], 2) ||
            GetTimeSeconds() < puzzleRetryAt) return;
        if (puzzleChoices[index] == puzzleAnswer)
        {
            if (puzzleRound < puzzleRoundCount)
            {
                ++puzzleRound;
                sendPuzzleRound();
            }
            else
            {
                puzzleSolved = true;
                BroadcastPacket(clientSocket1, clientSocket2, "S_PUZZLE_SOLVED");
            }
        }
        else
        {
            puzzleRetryAt = GetTimeSeconds() + 1.5;
            puzzleRound = 1;
            BroadcastPacket(clientSocket1, clientSocket2, "S_PUZZLE_WRONG");
            sendPuzzleRound();
        }
        return;
    }

    if (type == "MOVE")
    {
        if (!ProcessMovePacket(parts, senderPlayerId, players))
            return;

        BroadcastExcept(senderPlayerId, packet);

        return;
    }

    if (type == "C_VIEW_PITCH")
    {
        int id = 0;
        float pitch = 0.0f;
        if (parts.size() != 3 || !TryParseInt(parts[1], id) || id != senderPlayerId ||
            !TryParseFloat(parts[2], pitch) || !std::isfinite(pitch) ||
            pitch < -80.0f || pitch > 80.0f ||
            (players[id].isDead && GetTimeSeconds() >= players[id].downedUntil)) return;
        BroadcastExcept(id, "S_VIEW_PITCH|" + std::to_string(id) + "|" + parts[2]);
        return;
    }

    if (type == "C_MIMIC_STATE")
    {
        int playerId = 0, mimicId = 0, state = -1;
        if (senderPlayerId != authorityPlayer || parts.size() != 4 ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId ||
            !TryParseInt(parts[2], mimicId) || mimicId < 1 || mimicId > 128 ||
            !TryParseInt(parts[3], state) || state < 0 || state > 2) return;
        mimicStates[mimicId] = state;
        BroadcastExcept(senderPlayerId, "S_MIMIC_STATE|" + std::to_string(mimicId) + "|" +
                                  std::to_string(state));
        return;
    }

    if (type == "C_MIMIC_FIRE")
    {
        int playerId = 0, mimicId = 0, shotId = 0, targetId = 0, damage = 0;
        Vec3 start, direction;
        float speed = 0.0f;
        if (senderPlayerId != authorityPlayer || parts.size() != 13 ||
            !TryParseInt(parts[1], playerId) || playerId != senderPlayerId ||
            !TryParseInt(parts[2], mimicId) || mimicId < 1 || mimicId > 128 ||
            !TryParseInt(parts[3], shotId) || shotId < 1 ||
            !TryParseInt(parts[4], targetId) || targetId < 1 || targetId > matchPlayerCount ||
            !TryParseFloat(parts[5], start.x) || !TryParseFloat(parts[6], start.y) ||
            !TryParseFloat(parts[7], start.z) || !TryParseFloat(parts[8], direction.x) ||
            !TryParseFloat(parts[9], direction.y) || !TryParseFloat(parts[10], direction.z) ||
            !TryParseFloat(parts[11], speed) || !TryParseInt(parts[12], damage) ||
            !std::isfinite(start.x) || !std::isfinite(start.y) || !std::isfinite(start.z) ||
            !std::isfinite(direction.x) || !std::isfinite(direction.y) || !std::isfinite(direction.z) ||
            !std::isfinite(speed) || speed < 0.1f || speed > 30.0f ||
            damage < 1 || damage > 30 || players[targetId].isDead ||
            direction.x * direction.x + direction.y * direction.y + direction.z * direction.z < 0.25f)
            return;

        double now = GetTimeSeconds();
        for (auto it = mimicShots.begin(); it != mimicShots.end(); )
            it = it->second.expiresAt < now ? mimicShots.erase(it) : std::next(it);
        if (mimicShots.find(shotId) != mimicShots.end()) return;
        float directionLength = std::sqrt(direction.x * direction.x +
            direction.y * direction.y + direction.z * direction.z);
        direction.x /= directionLength;
        direction.y /= directionLength;
        direction.z /= directionLength;
        mimicShots[shotId] = { mimicId, targetId, damage, start,
            direction, speed, now, now + 6.0 };

        std::ostringstream fire;
        fire << "S_MIMIC_FIRE|" << mimicId << "|" << shotId << "|" << targetId;
        for (size_t i = 5; i <= 12; ++i) fire << "|" << parts[i];
        BroadcastExcept(senderPlayerId, fire.str());
        return;
    }

    if (type == "C_MIMIC_HIT")
    {
        int playerId = 0, shotId = 0;
        if (parts.size() != 3 || !TryParseInt(parts[1], playerId) ||
            playerId != senderPlayerId || !TryParseInt(parts[2], shotId)) return;
        auto it = mimicShots.find(shotId);
        if (it == mimicShots.end() || GetTimeSeconds() > it->second.expiresAt ||
            !players[playerId].hasState || players[playerId].isDead) return;
        MimicShot shot = it->second;
        // A teammate may intercept a shot intended for the other player. Check
        // the reporting player's current position against the shot trajectory.
        Vec3 offset = {
            players[playerId].position.x - shot.start.x,
            players[playerId].position.y + 1.0f - shot.start.y,
            players[playerId].position.z - shot.start.z
        };
        float along = offset.x * shot.direction.x + offset.y * shot.direction.y +
            offset.z * shot.direction.z;
        float distanceSquared = offset.x * offset.x + offset.y * offset.y +
            offset.z * offset.z - along * along;
        float maxTravel = shot.speed * static_cast<float>(GetTimeSeconds() - shot.firedAt + 0.75);
        if (along < -0.5f || along > maxTravel || distanceSquared > 2.25f)
            return;
        for (int otherId = 1; otherId <= matchPlayerCount; ++otherId)
        {
            if (otherId == playerId || !players[otherId].hasState || players[otherId].isDead)
                continue;
            Vec3 otherOffset = {
                players[otherId].position.x - shot.start.x,
                players[otherId].position.y + 1.0f - shot.start.y,
                players[otherId].position.z - shot.start.z
            };
            float otherAlong = otherOffset.x * shot.direction.x +
                otherOffset.y * shot.direction.y + otherOffset.z * shot.direction.z;
            float otherDistanceSquared = otherOffset.x * otherOffset.x +
                otherOffset.y * otherOffset.y + otherOffset.z * otherOffset.z - otherAlong * otherAlong;
            if (otherAlong >= 0.0f && otherAlong + 0.5f < along &&
                otherDistanceSquared <= 1.0f)
                return;
        }
        mimicShots.erase(it);
        players[playerId].hp = std::max(0, players[playerId].hp - shot.damage);
        if (players[playerId].hp == 0)
        {
            players[playerId].isDead = true;
            players[playerId].downedUntil = GetTimeSeconds() + DownedDurationSeconds;
        }
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PLAYER_DAMAGE|" + std::to_string(playerId) + "|" +
            std::to_string(shot.damage) + "|" + std::to_string(shot.mimicId));
        BroadcastPacket(clientSocket1, clientSocket2,
            "S_PLAYER_HP|" + std::to_string(playerId) + "|" +
            std::to_string(players[playerId].hp));
        if (players[playerId].hp == 0)
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_PLAYER_DOWNED|" + std::to_string(playerId) + "|" +
                std::to_string(DownedDurationSeconds));
        return;
    }

    if (type == "C_NOISE")
    {
        ProcessNoisePacket(parts, senderPlayerId, players, monsters);
        return;
    }

    if (type == "C_ITEM_PICKUP" || type == "ITEM_PICKUP")
    {
        int requestedId = 0;
        if (type == "C_ITEM_PICKUP" && parts.size() >= 4 && TryParseInt(parts[2], requestedId))
        {
            bool reportsClue = parts[3] == "Clue";
            if (reportsClue != (requestedId >= 1 && requestedId <= 3 ||
                (requestedId == 4 && powerQuestEnabled) ||
                ((requestedId >= 5 && requestedId <= 7) &&
                    trustedItemSpawns.count(requestedId) != 0 &&
                    trustedItemSpawns.at(requestedId).type == "Clue")) ||
                (requestedId >= 1 && requestedId <= 3 && powerQuestEnabled && !breakerRepaired[requestedId - 1]) ||
                (requestedId == 4 && powerQuestEnabled && !puzzleSolved)) {
                SendPacket(GetSocketByPlayerId(senderPlayerId, clientSocket1, clientSocket2),
                    "S_ITEM_PICKUP_DENIED|" + std::to_string(requestedId));
                return;
            }
        }
        ProcessItemPickupPacket(parts, senderPlayerId, clientSocket1, clientSocket2,
            players, items, clueCount, needClueCount, puzzleSolved);
        return;
    }

    if (type == "PLAYER_DAMAGE")
    {
        // 서버 권한 구조에서는 클라이언트가 데미지를 확정하지 않는다.
        std::cout << "[IGNORED CLIENT DAMAGE] " << packet << std::endl;
        return;
    }

    if (type == "C_ITEM_USE")
    {
        int playerId = 0, itemId = 0, targetId = 0;
        Vec3 destination;
        if (parts.size() != 8 || !TryParseInt(parts[1], playerId) ||
            playerId != senderPlayerId || !TryParseInt(parts[2], itemId) || itemId <= 0 ||
            !TryParseInt(parts[4], targetId) ||
            !TryParseFloat(parts[5], destination.x) ||
            !TryParseFloat(parts[6], destination.y) ||
            !TryParseFloat(parts[7], destination.z) ||
            !std::isfinite(destination.x) || !std::isfinite(destination.y) ||
            !std::isfinite(destination.z)) return;
        auto deny = [&]() {
            SendPacket(GetSocketByPlayerId(playerId, clientSocket1, clientSocket2),
                "S_ITEM_USE_DENIED|" + std::to_string(itemId));
        };
        auto item = items.find(itemId);
        ItemType requestedType = StringToItemType(parts[3]);
        if (item == items.end() || !item->second.isPicked || item->second.isConsumed ||
            item->second.pickedByPlayerId != playerId ||
            item->second.type != requestedType || !players[playerId].hasState ||
            players[playerId].isDead)
        {
            deny();
            return;
        }
        if (requestedType == ItemType::Heal)
        {
            if (players[playerId].hp >= players[playerId].maxHp) { deny(); return; }
            players[playerId].hp = players[playerId].maxHp;
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_PLAYER_HP|" + std::to_string(playerId) + "|" +
                std::to_string(players[playerId].hp));
        }
        else if (requestedType == ItemType::Stealth)
        {
            players[playerId].isStealth = true;
            players[playerId].stealthEndTime = GetTimeSeconds() + 5.0;
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_PLAYER_STEALTH|" + std::to_string(playerId) + "|1");
        }
        else if (requestedType == ItemType::Resurrection)
        {
            if (targetId < 1 || targetId > matchPlayerCount || targetId == playerId || !players[targetId].hasState ||
                !players[targetId].isDead ||
                Distance2D(players[playerId].position, players[targetId].position) > 5.0f ||
                std::fabs(players[playerId].position.y - players[targetId].position.y) > 2.0f)
            { deny(); return; }
            players[targetId].hp = players[targetId].maxHp;
            players[targetId].isDead = false;
            players[targetId].downedUntil = 0.0;
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_PLAYER_REVIVE|" + std::to_string(targetId));
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_PLAYER_HP|" + std::to_string(targetId) + "|" +
                std::to_string(players[targetId].hp));
        }
        else if (requestedType == ItemType::Teleport)
        {
            if (targetId < 1 || targetId > matchPlayerCount || targetId == playerId || !players[targetId].hasState ||
                !navigation.ready ||
                Distance2D(destination, players[targetId].position) > 2.5f ||
                std::fabs(destination.y - players[targetId].position.y) > 2.0f ||
                navigation.ClosestCell(destination) < 0 ||
                !navigation.HasLineOfSight(players[targetId].position, destination))
            { deny(); return; }
            players[playerId].position = destination;
        }
        else if (requestedType == ItemType::Decoy)
        {
            if (targetId != 0 || !navigation.ready ||
                Distance2D(destination, players[playerId].position) > 10.0f ||
                std::fabs(destination.y - players[playerId].position.y) > 2.0f ||
                navigation.ClosestCell(destination) < 0 ||
                !navigation.HasLineOfSight(players[playerId].position, destination))
            { deny(); return; }
            decoySignals.push_back({destination, GetTimeSeconds() + DecoyDurationSeconds});
        }
        else { deny(); return; }

        item->second.isConsumed = true;
        std::ostringstream used;
        used << "S_ITEM_USED|" << playerId << "|" << itemId << "|"
             << ItemTypeToString(requestedType) << "|" << targetId << "|"
             << destination.x << "|" << destination.y << "|" << destination.z;
        BroadcastPacket(clientSocket1, clientSocket2, used.str());
        return;
    }

    if (type == "C_PLAYER_HEAL")
    {
        if (parts.size() != 2) return;
        int reqPlayerId = 0;
        if (!TryParseInt(parts[1], reqPlayerId) || reqPlayerId != senderPlayerId)
            return;
        double now = GetTimeSeconds();
        bool validCast = matchResult == 0 && matchRoles[reqPlayerId] == 2 &&
            players[reqPlayerId].hasState && !players[reqPlayerId].isDead &&
            now >= nextHealAt[reqPlayerId];
        int healedCount = 0;
        if (validCast)
        {
            for (int targetId = 1; targetId <= matchPlayerCount; ++targetId)
            {
                PlayerState& target = players[targetId];
                if (targetId == reqPlayerId || !target.hasState || target.isDead || target.hp >= target.maxHp ||
                    Distance2D(players[reqPlayerId].position, target.position) > 5.0f ||
                    std::fabs(players[reqPlayerId].position.y - target.position.y) > 2.0f)
                    continue;
                target.hp = std::min(target.maxHp, target.hp + 30);
                ++healedCount;
                BroadcastPacket(clientSocket1, clientSocket2,
                    "S_PLAYER_HP|" + std::to_string(targetId) + "|" + std::to_string(target.hp));
            }
        }
        if (healedCount > 0) nextHealAt[reqPlayerId] = now + 60.0;
        SendPacket(GetSocketByPlayerId(reqPlayerId, clientSocket1, clientSocket2),
            "S_PLAYER_HEAL_RESULT|" + std::to_string(reqPlayerId) +
            "|" + std::to_string(healedCount > 0 ? 1 : 0));
        return;
    }

    if (type == "C_PLAYER_REVIVE")
    {
        return;
    }
    // Relay remaining presentation packets that have no server-owned mutation.
    BroadcastExcept(senderPlayerId, packet);
}

void ProcessReceiveBuffer(
    int playerId,
    std::string& receiveBuffer,
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    PlayerState players[],
    MonsterState monsters[],
    std::map<int, ItemState>& items,
    int& clueCount,
    int needClueCount)
{
    constexpr size_t maxPacketLength = 4096;
    while (true)
    {
        size_t newlineIndex = receiveBuffer.find('\n');

        if (newlineIndex == std::string::npos)
        {
            if (receiveBuffer.size() > maxPacketLength)
            {
                std::cout << "[PACKET DROPPED] line too long" << std::endl;
                receiveBuffer.clear();
            }
            break;
        }

        if (newlineIndex > maxPacketLength)
        {
            std::cout << "[PACKET DROPPED] line too long" << std::endl;
            receiveBuffer.erase(0, newlineIndex + 1);
            continue;
        }

        std::string packet = receiveBuffer.substr(0, newlineIndex);
        receiveBuffer.erase(0, newlineIndex + 1);

        if (!packet.empty() && packet.back() == '\r')
            packet.pop_back();

        if (packet.empty())
            continue;

        ProcessClientPacket(playerId, packet, clientSocket1, clientSocket2, players, monsters, items, clueCount, needClueCount);
    }
}

void InitializeMonsters(MonsterState monsters[])
{
    // TODO:
    // 아래 초기 좌표는 서버 권한 구조 테스트용 기본값이다.
    // Unity 씬의 실제 몬스터 시작 위치에 맞게 수정해야 한다.

    monsters[0].monsterId = 1;
    monsters[0].type = MonsterType::Vision;
    monsters[0].state = MonsterAIState::Idle;
    monsters[0].position = { 0.0f, 0.0f, 8.0f };
    monsters[0].spawnPosition = monsters[0].position;
    monsters[0].targetPosition = monsters[0].position;
    monsters[0].lastKnownPosition = monsters[0].position;
    monsters[0].rotY = 180.0f;
    monsters[0].moveSpeed = 1.5f;
    monsters[0].patrolSpeed = 1.5f;
    monsters[0].chaseSpeed = 4.8f;
    monsters[0].attackMoveSpeed = 3.6f;
    monsters[0].searchSpeed = 2.3f;
    monsters[0].patrolRadius = 14.0f;
    monsters[0].searchDuration = 12.0;
    monsters[0].loseSightDelay = 5.0;
    monsters[0].sightRange = 20.0f;
    monsters[0].sightAngle = 220.0f;
    monsters[0].closeAwarenessRange = 8.0f;
    monsters[0].attackRange = 2.0f;
    monsters[0].attackCooldown = 1.5;
    monsters[0].damage = 10;

    monsters[1].monsterId = 2;
    monsters[1].type = MonsterType::Sound;
    monsters[1].state = MonsterAIState::Idle;
    monsters[1].position = { 8.0f, 0.0f, 0.0f };
    monsters[1].spawnPosition = monsters[1].position;
    monsters[1].targetPosition = monsters[1].position;
    monsters[1].lastHeardPosition = monsters[1].position;
    monsters[1].rotY = 270.0f;
    monsters[1].moveSpeed = 1.3f;
    monsters[1].patrolSpeed = 1.3f;
    monsters[1].chaseSpeed = 3.5f;
    monsters[1].searchSpeed = 2.0f;
    monsters[1].patrolRadius = 12.0f;
    monsters[1].searchDuration = 10.0;
    monsters[1].loseSightDelay = 3.0;
    monsters[1].sightRange = 16.0f;
    monsters[1].sightAngle = 90.0f;
    monsters[1].hearingRange = 0.0f;
    // Monster 2/5/8/11 cast only at visible players within this range.
    monsters[1].attackRange = 7.0f;
    monsters[1].attackStartRange = 7.0f;
    monsters[1].attackWindup = 0.55;
    monsters[1].attackRecovery = 0.80;
    monsters[1].closeAwarenessRange = 5.4f;
    monsters[1].attackCooldown = 1.5;
    monsters[1].damage = 10;
    monsters[2] = monsters[0];
    monsters[2].monsterId = 3;
    monsters[2].chaseSpeed = 5.0f;
    monsters[2].lunges = true;
    monsters[2].attackStartRange = 3.2f;
    monsters[2].attackMoveSpeed = 8.2f;
    monsters[2].attackWindup = 0.30;
    monsters[2].attackRecovery = 0.55;
    monsters[2].attackCooldown = 2.1;
    monsters[3] = monsters[0];
    monsters[3].monsterId = 4;
    monsters[4] = monsters[1];
    monsters[4].monsterId = 5;
    monsters[5] = monsters[2];
    monsters[5].monsterId = 6;
    for (int i = 6; i < 12; ++i)
    {
        monsters[i] = monsters[i % 3];
        monsters[i].monsterId = i + 1;
    }
}

bool SpawnReinforcement(MonsterState monsters[], PlayerState players[], double now)
{
    if (activeMonsterCount >= 12) return false;
    int start = -1;
    for (int id = 1; id <= matchPlayerCount; ++id)
        if (matchSockets[id] != INVALID_SOCKET && players[id].hasState && !players[id].isDead)
        { start = navigation.ClosestCell(players[id].position); if (start >= 0) break; }
    if (start < 0) return false;

    std::vector<bool> visited(navigation.edges.size(), false);
    std::vector<int> queue{start};
    visited[start] = true;
    int best = -1;
    float bestDistance = 0.0f;
    for (size_t cursor = 0; cursor < queue.size(); ++cursor)
    {
        int cell = queue[cursor], x = cell % navigation.width, z = cell / navigation.width;
        const int neighbors[] = { navigation.Index(x + 1, z), navigation.Index(x - 1, z),
                                  navigation.Index(x, z + 1), navigation.Index(x, z - 1) };
        for (int next : neighbors)
            if (next >= 0 && !visited[next] && navigation.CanStep(cell, next))
            { visited[next] = true; queue.push_back(next); }
        Vec3 point = navigation.Center(cell);
        float nearest = std::numeric_limits<float>::infinity();
        bool safe = true;
        for (int id = 1; id <= matchPlayerCount; ++id)
        {
            if (matchSockets[id] == INVALID_SOCKET || !players[id].hasState || players[id].isDead) continue;
            float distance = Distance2D(point, players[id].position);
            nearest = std::min(nearest, distance);
            if (distance < 25.0f || (distance < 40.0f && navigation.HasLineOfSight(point, players[id].position)))
            { safe = false; break; }
        }
        if (!safe || nearest <= bestDistance) continue;
        for (int i = 0; i < activeMonsterCount; ++i)
            if (Distance2D(point, monsters[i].position) < 12.0f) { safe = false; break; }
        if (safe) { best = cell; bestDistance = nearest; }
    }
    if (best < 0) return false;
    MonsterState& monster = monsters[activeMonsterCount++];
    monster.position = navigation.Center(best);
    monster.position.y = monsters[0].spawnPosition.y;
    monster.spawnPosition = monster.targetPosition = monster.lastKnownPosition = monster.lastHeardPosition = monster.position;
    monster.state = MonsterAIState::Idle;
    monster.stateUntil = now + 1.5;
    return true;
}

void UpdateMonsters(
    MonsterState monsters[],
    PlayerState players[],
    SOCKET clientSocket1,
    SOCKET clientSocket2,
    float deltaTime,
    double now)
{
    decoySignals.erase(std::remove_if(decoySignals.begin(), decoySignals.end(),
        [now](const DecoySignal& signal) { return now >= signal.expiresAt; }), decoySignals.end());
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        MonsterState& monster = monsters[i];
        monster.pendingDoorId = 0;
        const bool crowdedChase = (monster.state == MonsterAIState::Chase || monster.state == MonsterAIState::Attack) &&
            PursuitCrowded(monster, monsters, players, monster.targetPlayerId);
        if (!crowdedChase) monster.crowdedPursuitSince = 0.0;
        else if (monster.crowdedPursuitSince == 0.0) monster.crowdedPursuitSince = now;
        if (!decoySignals.empty() && now >= monster.nextDecoyCheck)
        {
            // Recheck periodically as mission doors and the monster's cell change.
            // Ordinary closed doors are openable by monsters; locked mission doors are not.
            monster.nextDecoyCheck = now + 0.25;
            monster.decoyExpiresAt = 0.0;
            float nearestDistance = DecoyRadius;
            const int start = navigation.ClosestCell(monster.position);
            for (const DecoySignal& signal : decoySignals)
            {
                float distance = Distance2D(monster.position, signal.position);
                if (distance >= nearestDistance) continue;
                int goal = navigation.ClosestCell(signal.position);
                auto route = navigation.FindPath(start, goal, true, IsLockedMissionDoor);
                if (route.empty()) continue;
                nearestDistance = distance;
                monster.decoyPosition = signal.position;
                monster.decoyExpiresAt = signal.expiresAt;
                monster.path = std::move(route);
                monster.pathGoal = goal;
                monster.pathCursor = 1;
            }
        }
        if (monster.decoyExpiresAt > now && !decoySignals.empty() &&
            Distance2D(monster.position, monster.decoyPosition) < DecoyRadius)
        {
            monster.followingDecoy = true;
            monster.isAttack = false;
            monster.attackPending = false;
            monster.targetPlayerId = 0;
            monster.lostSightAt = 0.0;
            monster.state = MonsterAIState::Investigate;
            monster.moveSpeed = monster.searchSpeed;
            if (Distance2D(monster.position, monster.decoyPosition) > 0.6f)
            {
                MoveToward(monster, monster.decoyPosition, deltaTime, IsLockedMissionDoor);
                if (monster.path.empty())
                    monster.decoyExpiresAt = 0.0;
            }
            else
            {
                monster.isWalk = false;
                monster.currentSpeed = 0.0f;
                FaceTarget(monster, monster.decoyPosition);
            }
            if (monster.decoyExpiresAt > now) continue;
        }
        if (monster.followingDecoy)
        {
            // The decoy expired or became unreachable. Resume ordinary detection
            // and patrol with no stale destination or pending attack.
            monster.followingDecoy = false;
            monster.state = MonsterAIState::Idle;
            monster.stateUntil = 0.0;
            monster.targetPosition = monster.position;
            monster.path.clear();
            monster.pathGoal = -1;
        }
        if (monsters[i].type == MonsterType::Vision)
        {
            UpdateVisionMonster(monsters[i], monsters, players, clientSocket1, clientSocket2, deltaTime, now);
        }
        else if (monsters[i].type == MonsterType::Sound)
        {
            UpdateSoundMonster(monsters[i], monsters, players, clientSocket1, clientSocket2, deltaTime, now);
        }
    }
}

void UpdateMonsterDoorOpenings(MonsterState monsters[], SOCKET clientSocket1,
                               SOCKET clientSocket2, double now)
{
    constexpr double MonsterDoorOpenSeconds = 2.0;
    for (NavigationDoor& door : navigation.doors)
    {
        if (door.open || door.openingUntil <= 0.0) continue;
        if (now >= door.openingUntil)
        {
            door.open = true;
            door.openingUntil = 0.0;
            for (int i = 0; i < activeMonsterCount; ++i)
            {
                monsters[i].path.clear();
                monsters[i].pathGoal = -1;
            }
        }
    }
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        for (NavigationDoor& door : navigation.doors)
        {
            if (door.id != monsters[i].pendingDoorId || door.open ||
                IsLockedMissionDoor(door.id) ||
                door.openingUntil > 0.0 || now < door.closingUntil) continue;
            door.openingUntil = now + MonsterDoorOpenSeconds;
            door.direction = 1;
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_DOOR_STATE|" + std::to_string(door.id) + "|1|" +
                std::to_string(door.direction) + "|0.5");
            break;
        }
    }
}

void BroadcastAllMonsterStates(SOCKET clientSocket1, SOCKET clientSocket2, MonsterState monsters[])
{
    for (int i = 0; i < activeMonsterCount; ++i)
    {
        BroadcastMonsterState(clientSocket1, clientSocket2, monsters[i]);
    }
}

int main()
{
    WSADATA wsaData;
    SOCKET listenSocket = INVALID_SOCKET;
    SOCKET clientSocket1 = INVALID_SOCKET;
    SOCKET clientSocket2 = INVALID_SOCKET;

    int result = WSAStartup(MAKEWORD(2, 2), &wsaData);
    if (result != 0)
    {
        std::cout << "WSAStartup failed: " << result << std::endl;
        return 1;
    }

    listenSocket = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (listenSocket == INVALID_SOCKET)
    {
        std::cout << "socket failed: " << WSAGetLastError() << std::endl;
        WSACleanup();
        return 1;
    }

    sockaddr_in serverAddr;
    serverAddr.sin_family = AF_INET;
    int serverPort = 7777;
    char portSetting[16] = {};
    DWORD portLength = GetEnvironmentVariableA("NOA_SERVER_PORT", portSetting, sizeof(portSetting));
    if (portLength > 0 && (portLength >= sizeof(portSetting) ||
        !TryParseInt(portSetting, serverPort) || serverPort < 1 || serverPort > 65535))
    { std::cout << "Invalid NOA_SERVER_PORT" << std::endl; ClosePeer(listenSocket); WSACleanup(); return 1; }
    char loopbackSetting[8] = {};
    GetEnvironmentVariableA("NOA_BIND_LOOPBACK", loopbackSetting, sizeof(loopbackSetting));
    serverAddr.sin_port = htons(static_cast<u_short>(serverPort));
    serverAddr.sin_addr.s_addr = htonl(std::string(loopbackSetting) == "1" ? INADDR_LOOPBACK : INADDR_ANY);

    BOOL exclusiveAddress = TRUE;
    if (setsockopt(listenSocket, SOL_SOCKET, SO_EXCLUSIVEADDRUSE,
        reinterpret_cast<const char*>(&exclusiveAddress), sizeof(exclusiveAddress)) == SOCKET_ERROR)
    {
        std::cout << "Exclusive socket configuration failed: " << WSAGetLastError() << std::endl;
        ClosePeer(listenSocket);
        WSACleanup();
        return 1;
    }
    result = bind(listenSocket, (sockaddr*)&serverAddr, sizeof(serverAddr));
    if (result == SOCKET_ERROR)
    {
        std::cout << "bind failed: " << WSAGetLastError() << std::endl;
        ClosePeer(listenSocket);
        WSACleanup();
        return 1;
    }

    result = listen(listenSocket, SOMAXCONN);
    if (result == SOCKET_ERROR)
    {
        std::cout << "listen failed: " << WSAGetLastError() << std::endl;
        ClosePeer(listenSocket);
        WSACleanup();
        return 1;
    }

    std::cout << "Server Start" << std::endl;
    std::cout << "Listen Port : " << serverPort << std::endl;
    std::cout << "Server Model : two-to-four-client TCP server" << std::endl;
    char configuredCode[65] = {};
    DWORD codeLength = GetEnvironmentVariableA("NOA_JOIN_CODE", configuredCode, sizeof(configuredCode));
    if (codeLength > 0 && codeLength < sizeof(configuredCode))
        joinCode.assign(configuredCode, codeLength);
    else
    {
        std::random_device random;
        joinCode = std::to_string(100000 + random() % 900000);
    }
    if (joinCode.find_first_not_of("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz") != std::string::npos)
    {
        std::cout << "Invalid NOA_JOIN_CODE: use only letters and digits." << std::endl;
        ClosePeer(listenSocket);
        WSACleanup();
        return 1;
    }
    std::cout << "Lobby join code: " << joinCode << " (protocol " << ProtocolVersion << ")" << std::endl;


    while (true) {
    ResetSession();
    std::cout << "Waiting for next session on port " << serverPort << "." << std::endl;
    SOCKET slots[MaxPlayers + 1] = {INVALID_SOCKET, INVALID_SOCKET, INVALID_SOCKET, INVALID_SOCKET, INVALID_SOCKET};
    int roles[MaxPlayers + 1] = {-1, -1, -1, -1, -1};
    bool ready[MaxPlayers + 1] = {};
    std::string pending[MaxPlayers + 1];
    std::string nicknames[MaxPlayers + 1];
    double lobbyActivity[MaxPlayers + 1] = {};
    std::vector<PendingConnection> handshakes;
    int host = 0;
    bool started = false;
    auto publish = [&]() {
        std::ostringstream out;
        out << "LOBBY|" << host;
        for (int i=1; i<=MaxPlayers; ++i) out << "|" << (slots[i]!=INVALID_SOCKET) << "|" << roles[i] << "|" << ready[i];
        for (int i=1; i<=MaxPlayers; ++i) if (slots[i]!=INVALID_SOCKET) SendPacket(slots[i],out.str());
    };
    // 대기실 참가자 닉네임 방송(간이 로그인). LOBBY 패킷은 바꾸지 않고 별도 패킷으로 보내
    // 기존 버전 호환·재접속 로직에 영향을 주지 않는다.
    auto publishNames = [&]() {
        std::ostringstream out;
        out << "S_NAMES";
        for (int i=1; i<=MaxPlayers; ++i) out << "|" << (slots[i]!=INVALID_SOCKET ? nicknames[i] : std::string());
        for (int i=1; i<=MaxPlayers; ++i) if (slots[i]!=INVALID_SOCKET) SendPacket(slots[i],out.str());
    };
    auto removeLobbyPlayer = [&](int i) {
        ++disconnectsTotal;
        ClosePeer(slots[i]); slots[i]=INVALID_SOCKET; pending[i].clear();
        roles[i]=-1; ready[i]=false; nicknames[i].clear();
        if (host == i) {
            host=0;
            for(int candidate=1; candidate<=MaxPlayers; ++candidate)
                if(slots[candidate]!=INVALID_SOCKET) { host=candidate; break; }
        }
        publish(); publishNames();
    };
    while (!started) {
        FlushOutgoing();
        fd_set reads; FD_ZERO(&reads); FD_SET(listenSocket,&reads);
        for (int i=1;i<=MaxPlayers;++i) if(slots[i]!=INVALID_SOCKET) FD_SET(slots[i],&reads);
        for (const auto& handshake : handshakes) FD_SET(handshake.socket, &reads);
        timeval wait = {0,50000};
        if(select(0,&reads,nullptr,nullptr,&wait)==SOCKET_ERROR) return 1;
        double tickStarted = GetTimeSeconds();
        if(FD_ISSET(listenSocket,&reads)) {
            SOCKET incoming=accept(listenSocket,nullptr,nullptr);
            if(incoming!=INVALID_SOCKET) {
                if (handshakes.size() >= 8 || !ConfigurePeer(incoming)) ClosePeer(incoming);
                else {
                    SendPacket(incoming, "S_HELLO_REQUIRED|" + std::to_string(ProtocolVersion));
                    handshakes.push_back({incoming, "", GetTimeSeconds() + HandshakeSeconds});
                }
            }
        }
        for (auto it = handshakes.begin(); it != handshakes.end();) {
            bool finished = GetTimeSeconds() >= it->deadline;
            if (!finished && FD_ISSET(it->socket, &reads)) {
                char data[512]; int n = ReceivePeer(it->socket, data, sizeof(data), 0);
                if (n == SOCKET_ERROR && WSAGetLastError() == WSAEWOULDBLOCK) { ++it; continue; }
                if (n <= 0) finished = true;
                else it->buffer.append(data, n);
                if (it->buffer.size() > 512) finished = true;
                size_t newline = it->buffer.find('\n');
                if (!finished && newline != std::string::npos) {
                    auto parts = Split(it->buffer.substr(0, newline), '|');
                    int version = 0;
                    if (parts.size() != 3 || parts[0] != "C_HELLO" ||
                        !TryParseInt(parts[1], version) || version != ProtocolVersion)
                        SendPacket(it->socket, "ERROR|Protocol version mismatch");
                    else if (parts[2] != joinCode) SendPacket(it->socket, "ERROR|Invalid join code");
                    else {
                        int id = 0;
                        for (int candidate=1; candidate<=MaxPlayers; ++candidate)
                            if (slots[candidate]==INVALID_SOCKET) { id=candidate; break; }
                        if (!id) SendPacket(it->socket, "ERROR|Lobby full");
                        else {
                            slots[id]=it->socket; lobbyActivity[id]=GetTimeSeconds();
                            it->socket=INVALID_SOCKET;
                            if(!host) host=id;
                            SendPacket(slots[id], "ID|"+std::to_string(id)); publish(); publishNames();
                        }
                    }
                    finished = true;
                }
            }
            if (finished) {
                if (it->socket != INVALID_SOCKET) ClosePeer(it->socket);
                it = handshakes.erase(it);
            } else ++it;
        }
        for(int i=1;i<=MaxPlayers;++i) {
            if(slots[i]==INVALID_SOCKET) continue;
            if(GetTimeSeconds()-lobbyActivity[i]>LobbyIdleSeconds) { removeLobbyPlayer(i); continue; }
            if(!FD_ISSET(slots[i],&reads)) continue;
            char data[1024]; int n=ReceivePeer(slots[i],data,sizeof(data),0);
            if(n==SOCKET_ERROR && WSAGetLastError()==WSAEWOULDBLOCK) continue;
            if(n<=0) {
                removeLobbyPlayer(i); continue;
            }
            lobbyActivity[i] = GetTimeSeconds();
            pending[i].append(data,n); size_t end;
            while((end=pending[i].find('\n'))!=std::string::npos) {
                auto parts=Split(pending[i].substr(0,end),'|'); pending[i].erase(0,end+1);
                if(parts.empty()) continue;
                int value;
                if(parts[0]=="C_PING") {
                    SendPacket(slots[i], parts.size()==2 && TryParseInt(parts[1],value)
                        ? "S_PONG|"+std::to_string(value) : "S_PONG");
                }
                else if(parts[0]=="C_ROLE" && parts.size()==2 && TryParseInt(parts[1],value) && value>=0 && value<=3) {
                    bool taken=false;
                    for(int other=1; other<=MaxPlayers; ++other)
                        if(other!=i && slots[other]!=INVALID_SOCKET && roles[other]==value) taken=true;
                    if(taken)
                        SendPacket(slots[i], "ERROR|Role taken");
                    else { roles[i]=value; ready[i]=false; publish(); }
                }
                else if(parts[0]=="C_READY" && parts.size()==2 && TryParseInt(parts[1],value) && (value==0||value==1) && roles[i]>=0) { ready[i]=value==1; publish(); }
                else if(parts[0]=="C_NAME" && parts.size()>=2) {
                    std::string nm;
                    const std::string& input = parts[1];
                    for (size_t pos = 0, count = 0; pos < input.size() && count < 16; ++count) {
                        unsigned char first = static_cast<unsigned char>(input[pos]);
                        size_t length = first < 0x80 ? 1 : first >= 0xC2 && first <= 0xDF ? 2 :
                            first >= 0xE0 && first <= 0xEF ? 3 : first >= 0xF0 && first <= 0xF4 ? 4 : 0;
                        if (length == 0 || pos + length > input.size()) break;
                        bool valid = true;
                        for (size_t offset = 1; offset < length; ++offset)
                            if ((static_cast<unsigned char>(input[pos + offset]) & 0xC0) != 0x80) valid = false;
                        if (!valid) break;
                        if (first != '\r' && first != '\n') nm.append(input, pos, length);
                        pos += length;
                    }
                    nicknames[i]=nm; publishNames();
                }
                else if(parts[0]=="C_START" && i==host) {
                    int count=0; bool allReady=true;
                    for(int id=1; id<=MaxPlayers; ++id) if(slots[id]!=INVALID_SOCKET) {
                        ++count; if(!ready[id] || roles[id]<0) allReady=false;
                    }
                    if(count>=2 && allReady) { started=true; break; }
                }
            }
            if(pending[i].size()>4096) pending[i].clear();
        }
        ReportNetworkStats(slots, MaxPlayers, (GetTimeSeconds() - tickStarted) * 1000.0);
    }
    for (const auto& handshake : handshakes) ClosePeer(handshake.socket);
    // Compact participant IDs at match start so every two-player combination
    // still has puzzle owners 1 and 2.
    for(int id=1; id<=MaxPlayers; ++id) if(slots[id]!=INVALID_SOCKET) {
        int newId=++matchPlayerCount;
        matchSockets[newId]=slots[id];
        matchRoles[newId]=roles[id];
        SendPacket(slots[id],"ID|"+std::to_string(newId));
    }
    clientSocket1=matchSockets[1]; clientSocket2=matchSockets[2];
    std::random_device rd;
    int mapSeed=1+rd()%999999;
    escapeCodeSeed = mapSeed;
    int nextEscapeCode = EscapeDigit(1) * 100 + EscapeDigit(2) * 10 + EscapeDigit(3);
    while (nextEscapeCode == previousEscapeCode)
    {
        mapSeed = 1 + rd() % 999999;
        escapeCodeSeed = mapSeed;
        nextEscapeCode = EscapeDigit(1) * 100 + EscapeDigit(2) * 10 + EscapeDigit(3);
    }
    previousEscapeCode = nextEscapeCode;
    std::string start="START|"+std::to_string(mapSeed)+"|"+std::to_string(matchPlayerCount);
    for(int id=1; id<=matchPlayerCount; ++id) start+="|"+std::to_string(matchRoles[id]);
    for (int id=1; id<=matchPlayerCount; ++id) {
        std::ostringstream token;
        for (int part=0; part<8; ++part) token << std::hex << std::setw(8) << std::setfill('0') << rd();
        resumeTokens[id] = token.str();
        lastReceivedAt[id] = GetTimeSeconds();
        SendPacket(matchSockets[id], "S_SESSION|" + resumeTokens[id]);
    }
    BroadcastPacket(clientSocket1,clientSocket2,start);

    PlayerState players[MaxPlayers + 1];
    // Apply each lobby selection to server health.
    for (int i=1;i<=matchPlayerCount;++i) {
        players[i].playerId=i;
        players[i].hp = players[i].maxHp = matchRoles[i]==3 ? 80 : 100;
    }

    MonsterState monsters[12];
    InitializeMonsters(monsters);

    std::map<int, ItemState> items;
    int clueCount = 0;
    int needClueCount = 3;

    std::string receiveBuffers[MaxPlayers + 1];

    std::cout << "Start Server Authority Monster Loop." << std::endl;

    double lastUpdateTime = GetTimeSeconds();
    int lastTimeLeftBroadcast = 600;
    double lastMonsterBroadcastTime = GetTimeSeconds();
    // Match the preparation heartbeat allowance so a slower map rebuild can complete.
    double navigationDeadline = GetTimeSeconds() + 60.0;
    double nextReinforcementAttempt = 0.0;
    bool navigationTimeoutReported = false;

    struct ResumeConnection { SOCKET socket; std::string buffer; double deadline; };
    std::vector<ResumeConnection> resumes;
    auto publishAuthority = [&]() {
        int next = 0;
        for (int id=1; id<=matchPlayerCount; ++id)
            if (matchSockets[id]!=INVALID_SOCKET && !restoring[id]) { next=id; break; }
        if (authorityPlayer != next) {
            authorityPlayer = next;
            ++authorityEpoch;
            mimicShots.clear();
            mimicStates.clear();
            BroadcastPacket(clientSocket1, clientSocket2, "S_AUTHORITY|" + std::to_string(next) + "|" + std::to_string(authorityEpoch));
        }
    };
    auto disconnectPlayer = [&](int id) {
        ++disconnectsTotal;
        std::cout << "[DISCONNECT] player " << id << std::endl;
        repairs[id] = {};
        ClosePeer(matchSockets[id]);
        matchSockets[id] = INVALID_SOCKET;
        if (reconnectUntil[id] == 0.0) reconnectUntil[id] = GetTimeSeconds() + ReconnectSeconds;
        if (!restoring[id]) savedPosition[id] = players[id].hasState;
        restoring[id] = snapshotSent[id] = false;
        players[id].hasState = false;
        receiveBuffers[id].clear();
        restartVotes[id] = false;
        BroadcastExcept(id, "S_CONNECTION|" + std::to_string(id) + "|0");
        publishAuthority();
    };
    auto snapshot = [&](int recipient) {
        SOCKET socket = matchSockets[recipient];
        SendPacket(socket, "S_SNAPSHOT_BEGIN");
        SendPacket(socket, "S_AUTHORITY|" + std::to_string(authorityPlayer) + "|" + std::to_string(authorityEpoch));
        for (const auto& state : mimicStates)
            SendPacket(socket, "S_MIMIC_STATE|" + std::to_string(state.first) + "|" + std::to_string(state.second));
        for (int id=1; id<=matchPlayerCount; ++id) {
            const auto& player = players[id];
            std::ostringstream state;
            state << "S_SNAPSHOT_PLAYER|" << id << "|" << player.position.x << "|" << player.position.y
                  << "|" << player.position.z << "|" << player.rotY << "|" << player.hp
                  << "|" << std::max(0.0, player.stealthEndTime - GetTimeSeconds())
                  << "|" << std::max(0.0, nextHealAt[id] - GetTimeSeconds())
                  << "|" << (players[id].hasState || savedPosition[id])
                  << "|" << std::max(0.0, player.downedUntil - GetTimeSeconds());
            SendPacket(socket, state.str());
            SendPacket(socket, "S_CONNECTION|" + std::to_string(id) + "|" +
                std::to_string(matchSockets[id]!=INVALID_SOCKET && (!restoring[id] || id==recipient)));
        }
        for (const auto& respawn : itemRespawns)
            SendPacket(socket, "S_ITEM_RESPAWN|" + std::to_string(respawn.previousId) + "|" +
                std::to_string(respawn.newId) + "|" + respawn.type);
        for (const auto& entry : trustedPropSpawns) {
            const PropState& state = propStates.at(entry.first);
            if (state.active || state.revealed)
                SendPacket(socket, "S_PROP_STATE|" + entry.second.kind + "|" +
                    std::to_string(entry.second.id) + "|" +
                    std::to_string(state.active) + "|" + std::to_string(state.revealed) + "|" +
                    std::to_string(state.active ? std::max(0.0, GetTimeSeconds() - state.startedAt) : 0.0));
        }
        for (const auto& entry : items) {
            const auto& item = entry.second;
            if (item.isPicked) SendPacket(socket, "S_SNAPSHOT_ITEM|" + std::to_string(item.itemId) + "|" +
                std::to_string(item.isConsumed ? 0 : item.pickedByPlayerId) + "|" + ItemTypeToString(item.type));
        }
        for (const DecoySignal& signal : decoySignals)
        {
            double remaining = signal.expiresAt - GetTimeSeconds();
            if (remaining <= 0.0) continue;
            std::ostringstream active;
            active << "S_DECOY_ACTIVE|" << signal.position.x << "|" << signal.position.y
                   << "|" << signal.position.z << "|" << remaining;
            SendPacket(socket, active.str());
        }
        for (const auto& door : navigation.doors)
            SendPacket(socket, "S_DOOR_STATE|" + std::to_string(door.id) + "|" +
                std::to_string(door.open || door.openingUntil > 0.0) + "|" + std::to_string(door.direction));
        SendPacket(socket, "S_CLUE_COUNT|" + std::to_string(clueCount) + "|" +
            std::to_string(needClueCount));
        if (powerQuestEnabled) SendPacket(socket, "S_POWER|" + std::to_string(fuseOwner[0]) + "|" +
            std::to_string(fuseOwner[1]) + "|" + std::to_string(fuseOwner[2]) + "|" +
            std::to_string(breakerRepaired[0]) + "|" + std::to_string(breakerRepaired[1]) + "|" +
            std::to_string(breakerRepaired[2]));
        if (puzzleSolved) SendPacket(socket, "S_PUZZLE_SOLVED");
        SendPacket(socket, "S_PUZZLE_PADS|" + std::to_string(puzzlePadOwner[1]) + "|" + std::to_string(puzzlePadOwner[2]));
        SendPacket(socket, "S_PUZZLE_PROGRESS|" + std::to_string(puzzleRound) + "|3");
        if (matchStartedAt > 0.0) SendPacket(socket, "S_TIME_LEFT|" + std::to_string(lastTimeLeftBroadcast));
        if (matchRoles[recipient] == 1)
        {
            SendPacket(socket, "S_FUSE_VISION_STATE|" + std::to_string(fuseVisionUses[recipient]));
            int fuse = fuseVisionTarget[recipient];
            if (fuse >= 0 && fuse < 3 && fuseOwner[fuse] == 0)
            {
                auto found = trustedItemSpawns.find(240 + fuse);
                if (found != trustedItemSpawns.end())
                {
                    const Vec3& position = found->second.position;
                    std::ostringstream vision;
                    vision << "S_FUSE_VISION|3|" << fuseVisionUses[recipient]
                           << "|0|" << position.x << "|" << position.y << "|" << position.z;
                    SendPacket(socket, vision.str());
                }
            }
        }
        if (matchRoles[recipient] == 3)
            SendPacket(socket, "S_RUNNER_TAUNT|2|" +
                std::to_string(std::max(0.0, nextTauntAt[recipient] - GetTimeSeconds())) + "|" +
                std::to_string(std::max(0.0, tauntUntil[recipient] - GetTimeSeconds())));
        if (navigation.ready) SendPacket(socket, "S_NAV_READY");
        if (matchResult==1) SendPacket(socket, "S_GAME_CLEAR");
        if (matchResult==2) SendPacket(socket, "S_GAME_OVER|" + matchEndReason);
        if (navigation.ready) BroadcastAllMonsterStates(clientSocket1, clientSocket2, monsters);
        snapshotSent[recipient] = true;
        for (int id = 1; id <= matchPlayerCount; ++id)
        {
            const auto& ping = teamPings[id];
            double remaining = ping.expiresAt - GetTimeSeconds();
            if (ping.kind < 0 || remaining <= 0.0) continue;
            std::ostringstream message;
            message << "S_TEAM_PING|" << id << "|" << ping.kind << "|" << ping.position.x <<
                "|" << ping.position.y << "|" << ping.position.z << "|" << remaining;
            SendPacket(socket, message.str());
        }
        SendPacket(socket, "S_SNAPSHOT_END");
    };
    char buffer[1024];

    while (true)
    {
        fd_set readSet;
        FlushOutgoing();
        FD_ZERO(&readSet);
        FD_SET(listenSocket, &readSet);
        for (int id=1; id<=matchPlayerCount; ++id)
            if (matchSockets[id]!=INVALID_SOCKET) FD_SET(matchSockets[id], &readSet);
        for (const auto& pendingResume : resumes) FD_SET(pendingResume.socket, &readSet);

        timeval timeout;
        timeout.tv_sec = 0;
        timeout.tv_usec = 50000; // 0.05초마다 서버 몬스터 루프 갱신

        int selectResult = select(0, &readSet, nullptr, nullptr, &timeout);
        double tickStarted = GetTimeSeconds();
        if (selectResult == SOCKET_ERROR)
        {
            std::cout << "select failed: " << WSAGetLastError() << std::endl;
            break;
        }

        if (FD_ISSET(listenSocket, &readSet)) {
            SOCKET incoming = accept(listenSocket, nullptr, nullptr);
            if (incoming != INVALID_SOCKET) {
                if (resumes.size() >= 8 || !ConfigurePeer(incoming)) ClosePeer(incoming);
                else {
                    SendPacket(incoming, "S_RESUME_REQUIRED|" + std::to_string(ProtocolVersion));
                    resumes.push_back({incoming, "", GetTimeSeconds()+5.0});
                }
            }
        }
        for (auto it=resumes.begin(); it!=resumes.end();) {
            bool finished = GetTimeSeconds() >= it->deadline;
            if (!finished && FD_ISSET(it->socket, &readSet)) {
                int length = ReceivePeer(it->socket, buffer, sizeof(buffer), 0);
                if (length == SOCKET_ERROR && WSAGetLastError() == WSAEWOULDBLOCK) { ++it; continue; }
                if (length<=0) finished=true;
                else it->buffer.append(buffer, length);
                if (it->buffer.size()>512) finished=true;
                size_t newline = it->buffer.find('\n');
                if (!finished && newline!=std::string::npos) {
                    auto parts = Split(it->buffer.substr(0,newline), '|');
                    int owner=0;
                    bool busy=false;
                    int version = 0;
                    if (parts.size()==3 && parts[0]=="C_RESUME" &&
                        TryParseInt(parts[2], version) && version == ProtocolVersion)
                        for (int id=1; id<=matchPlayerCount; ++id)
                            if (!resumeTokens[id].empty() && parts[1]==resumeTokens[id]) {
                                busy=matchSockets[id]!=INVALID_SOCKET;
                                if (!busy && reconnectUntil[id]>GetTimeSeconds()) owner=id;
                            }
                    if (owner) {
                        matchSockets[owner]=it->socket;
                        restoring[owner]=true;
                        ++reconnectsTotal;
                        std::cout << "[RECONNECT] player " << owner << std::endl;
                        lastReceivedAt[owner]=GetTimeSeconds();
                        SendPacket(it->socket, "ID|"+std::to_string(owner));
                        SendPacket(it->socket, "S_RESUME_ACCEPTED");
                        SendPacket(it->socket, start);
                        it->socket=INVALID_SOCKET;
                    } else SendPacket(it->socket, busy ? "S_RESUME_RETRY" : "S_RESUME_REJECTED");
                    finished=true;
                }
            }
            if (finished) {
                if (it->socket!=INVALID_SOCKET) ClosePeer(it->socket);
                it=resumes.erase(it);
            } else ++it;
        }

        // Check the deadline before reading pickups, so a late third clue cannot win.
        if (matchResult == 0 && navigation.ready && matchStartedAt > 0.0)
        {
            for (auto it = itemRespawnAt.begin(); it != itemRespawnAt.end(); )
            {
                if (GetTimeSeconds() < it->second) { ++it; continue; }
                int previousId = it->first;
                it = itemRespawnAt.erase(it);
                auto old = trustedItemSpawns.find(previousId);
                if (old == trustedItemSpawns.end()) continue;
                // Use the ordinary prefab catalogue, even if a type was absent in the initial random drops.
                const std::vector<std::string> types = {"Teleport", "Stealth", "Heal", "Resurrection", "Decoy"};
                static std::mt19937 respawnRandom(std::random_device{}());
                std::string type = types[std::uniform_int_distribution<size_t>(0, types.size()-1)(respawnRandom)];
                int newId = nextRespawnItemId++;
                trustedItemSpawns[newId] = {type, old->second.position};
                for (auto& prop : trustedPropSpawns)
                    if (prop.second.rewardId == previousId) {
                        prop.second.rewardId = newId;
                        propStates[prop.first] = PropState{};
                    }
                itemRespawns.push_back({previousId, newId, type});
                BroadcastPacket(clientSocket1, clientSocket2, "S_ITEM_RESPAWN|" +
                    std::to_string(previousId) + "|" + std::to_string(newId) + "|" + type);
            }

            for (const auto& entry : trustedPropSpawns)
            {
                PropState& state = propStates[entry.first];
                if (entry.second.kind == "EmergencyExit" && state.active &&
                    GetTimeSeconds() - state.startedAt >= 10.0)
                {
                    if (!OccupiesGate(players, entry.second.position, false))
                    {
                        state.active = false;
                        BroadcastPacket(clientSocket1, clientSocket2,
                            "S_PROP_STATE|EmergencyExit|" + std::to_string(entry.second.id) + "|0|0");
                    }
                }
                if (entry.second.kind == "Lever" && state.active &&
                    (state.holder == 0 || GetTimeSeconds() - state.startedAt > 1.2 ||
                     !players[state.holder].hasState || players[state.holder].isDead ||
                     matchSockets[state.holder] == INVALID_SOCKET))
                {
                    const bool wasPressed = state.revealed;
                    state.holder = 0;
                    state.revealed = false;
                    const bool stillOccupied = LiftOccupied(players);
                    if (!stillOccupied) state.active = false;
                    if (wasPressed || !stillOccupied)
                        BroadcastPacket(clientSocket1, clientSocket2,
                            "S_PROP_STATE|Lever|" + std::to_string(entry.second.id) + "|" +
                            std::to_string(state.active) + "|0");
                }
                if (entry.second.kind == "ExitDoor" && state.unlocked && state.active &&
                    state.startedAt > 0.0 && GetTimeSeconds() - state.startedAt >= 0.65)
                {
                    if (!AllPlayersInsideExit(players, entry.second.position)) continue;
                    bool inTime = GetTimeSeconds() < matchStartedAt + MatchDurationSeconds;
                    matchResult = inTime ? 1 : 2;
                    if (!inTime) matchEndReason = "TIME";
                    BroadcastPacket(clientSocket1, clientSocket2, inTime ? "S_GAME_CLEAR" : "S_GAME_OVER|TIME");
                    break;
                }
                if (entry.second.kind != "Cassette" || !state.active || state.revealed ||
                    entry.second.rewardId == 0 || GetTimeSeconds() - state.startedAt < 3.0) continue;
                state.revealed = true;
                BroadcastPacket(clientSocket1, clientSocket2,
                    "S_PROP_STATE|Cassette|" + std::to_string(entry.second.id) + "|1|1");
            }
            int secondsLeft = std::max(0, static_cast<int>(std::ceil(
                MatchDurationSeconds - (GetTimeSeconds() - matchStartedAt))));
            if (secondsLeft != lastTimeLeftBroadcast)
            {
                lastTimeLeftBroadcast = secondsLeft;
                BroadcastPacket(clientSocket1, clientSocket2,
                    "S_TIME_LEFT|" + std::to_string(secondsLeft));
            }
        }
        if (matchResult == 0 && navigation.ready && matchStartedAt > 0.0 &&
            GetTimeSeconds() - matchStartedAt >= MatchDurationSeconds)
        {
            matchResult = 2;
            matchEndReason = "TIME";
            BroadcastPacket(clientSocket1, clientSocket2, "S_GAME_OVER|TIME");
        }

        bool anyRetained=false;
        for (int id=1; id<=matchPlayerCount; ++id)
        {
            if (matchSockets[id]==INVALID_SOCKET) continue;
            if (GetTimeSeconds()-lastReceivedAt[id]>(restoring[id] || !navigation.ready ? 60.0 : 15.0) ||
                (restoring[id] && GetTimeSeconds()>=reconnectUntil[id])) { disconnectPlayer(id); continue; }
            if (!FD_ISSET(matchSockets[id], &readSet)) continue;
            int recvLength = ReceivePeer(matchSockets[id], buffer, sizeof(buffer) - 1, 0);
            if (recvLength == SOCKET_ERROR && WSAGetLastError() == WSAEWOULDBLOCK) continue;
            if (recvLength <= 0)
            {
                std::cout << "Client " << id << " disconnected or recv failed." << std::endl;
                disconnectPlayer(id);
                continue;
            }
            lastReceivedAt[id] = GetTimeSeconds();
            buffer[recvLength] = '\0';
            receiveBuffers[id].append(buffer, recvLength);
            if (restoring[id]) {
                size_t newline;
                while ((newline=receiveBuffers[id].find('\n'))!=std::string::npos) {
                    std::string packet=receiveBuffers[id].substr(0,newline);
                    receiveBuffers[id].erase(0,newline+1);
                    if (packet=="C_RESUME_READY" && !snapshotSent[id]) snapshot(id);
                    else if (packet.rfind("C_NAV_",0)==0 && !navigation.ready)
                        ProcessClientPacket(id, packet, clientSocket1, clientSocket2,
                            players, monsters, items, clueCount, needClueCount);
                    else if (packet=="C_RESUME_ACK" && snapshotSent[id]) {
                        restoring[id]=false;
                        reconnectUntil[id]=0.0;
                        players[id].hasState=savedPosition[id];
                        BroadcastExcept(id, "S_CONNECTION|"+std::to_string(id)+"|1");
                        publishAuthority();
                        SendPacket(matchSockets[id], "S_AUTHORITY|"+std::to_string(authorityPlayer)+"|"+std::to_string(authorityEpoch));
                        SendPacket(matchSockets[id], "S_RESUME_COMPLETE");
                    } else if (packet=="C_PING" || packet.rfind("C_PING|",0)==0)
                        ProcessClientPacket(id, packet, clientSocket1, clientSocket2, players, monsters, items, clueCount, needClueCount);
                }
                if (receiveBuffers[id].size()>4096) disconnectPlayer(id);
                continue;
            }
            ProcessReceiveBuffer(id, receiveBuffers[id], clientSocket1, clientSocket2,
                players, monsters, items, clueCount, needClueCount);
            if (restartRequested) break;
        }
        bool returnedFuse = false;
        for (int id = 1; id <= matchPlayerCount; ++id)
        {
            auto& repair = repairs[id];
            if (repair.objectId == 0) continue;
            const Vec3& position = trustedItemSpawns.at(repair.objectId).position;
            if (matchResult != 0 || players[id].isDead || !players[id].hasState ||
                Distance2D(players[id].position, position) > 2.0f ||
                std::fabs(players[id].position.y - position.y) > 2.5f ||
                GetTimeSeconds() - repair.started > 8.0)
            {
                repair = {};
                if (matchSockets[id] != INVALID_SOCKET) SendPacket(matchSockets[id], "S_REPAIR_END|CANCEL");
            }
        }
        for (int id=1; id<=matchPlayerCount; ++id)
        {
            anyRetained = anyRetained || matchSockets[id]!=INVALID_SOCKET || reconnectUntil[id]>GetTimeSeconds();
            if (players[id].isDead || (matchSockets[id] == INVALID_SOCKET &&
                reconnectUntil[id] > 0.0 && reconnectUntil[id] <= GetTimeSeconds()))
                for (int& owner : fuseOwner)
                    if (owner == id) { owner = 0; returnedFuse = true; }
        }
        if (returnedFuse)
            BroadcastPacket(clientSocket1, clientSocket2, "S_POWER|" + std::to_string(fuseOwner[0]) + "|" +
                std::to_string(fuseOwner[1]) + "|" + std::to_string(fuseOwner[2]) + "|" +
                std::to_string(breakerRepaired[0]) + "|" + std::to_string(breakerRepaired[1]) + "|" +
                std::to_string(breakerRepaired[2]));
        if (matchResult == 0 && anyRetained)
        {
            for (int id = 1; id <= matchPlayerCount; ++id)
                if (matchSockets[id] == INVALID_SOCKET && reconnectUntil[id] > 0.0 &&
                    reconnectUntil[id] <= GetTimeSeconds()) {
                    matchResult = 2;
                    matchEndReason = "TEAM_LEFT";
                    BroadcastPacket(clientSocket1, clientSocket2, "S_GAME_OVER|TEAM_LEFT");
                    break;
                }
        }
        bool connectedVoters=false, allConnectedVoted=true;
        for (int id=1; id<=matchPlayerCount; ++id)
            if (matchSockets[id]!=INVALID_SOCKET && !restoring[id]) {
                connectedVoters=true;
                allConnectedVoted=allConnectedVoted && restartVotes[id];
            }
        if (matchResult!=0 && connectedVoters && allConnectedVoted && !restartRequested) {
            BroadcastPacket(clientSocket1, clientSocket2, "S_RESTART");
            restartRequested=true;
        }
        if (!anyRetained || restartRequested) break;

        double now = GetTimeSeconds();
        if (matchResult == 0 && navigation.ready && activeMonsterCount >= 6 && activeMonsterCount < 12 &&
            now >= nextReinforcementAttempt &&
            now - matchStartedAt >= (activeMonsterCount < 9 ? 180.0 : 360.0))
            if (!SpawnReinforcement(monsters, players, now)) nextReinforcementAttempt = now + 2.0;
        if (!navigation.ready && !navigationFailed && !navigationTimeoutReported && now >= navigationDeadline &&
            std::none_of(reconnectUntil + 1, reconnectUntil + matchPlayerCount + 1,
                [now](double deadline) { return deadline > now; }))
        {
            BroadcastPacket(clientSocket1, clientSocket2,
                "S_NAV_ERROR|Timed out waiting for matching navigation maps");
            navigationTimeoutReported = true;
        }
        if (navigationFailed || navigationTimeoutReported)
        {
            BroadcastPacket(clientSocket1, clientSocket2, "S_SESSION_END|MAP_FAILED");
            break;
        }
        float deltaTime = static_cast<float>(now - lastUpdateTime);
        lastUpdateTime = now;

        if (deltaTime > 0.2f)
            deltaTime = 0.2f;

        // ========================================================
        // [추가] 은신(Stealth) 지속 시간 체크 및 만료 시 자동 해제
        // ========================================================
        for (int i = 1; i <= matchPlayerCount; ++i)
        {
            if (players[i].isStealth && now >= players[i].stealthEndTime)
            {
                players[i].isStealth = false;

                // 양쪽 클라이언트에 은신 종료 알림 방송 (S_PLAYER_STEALTH|playerId|0)
                std::ostringstream oss;
                oss << "S_PLAYER_STEALTH|" << i << "|0";
                BroadcastPacket(clientSocket1, clientSocket2, oss.str());

                std::cout << "[STEALTH END] Player " << i << " Stealth Expired." << std::endl;
            }
        }

        // 몬스터 AI 판단 및 이동 (은신 여부가 반영된 상태로 시야 판정 진행)
        if (navigation.ready && matchResult == 0)
        {
            UpdateMonsters(monsters, players, clientSocket1, clientSocket2, deltaTime, now);
            UpdateMonsterDoorOpenings(monsters, clientSocket1, clientSocket2, now);
        }

        if (matchResult == 0 && puzzlePadsReady && !puzzleSolved)
        {
            bool released = false;
            for (int padId = 1; padId <= 2; ++padId)
            {
                int owner = puzzlePadOwner[padId];
                if (owner != 0 &&
                    (!players[owner].hasState || players[owner].isDead ||
                     Distance2D(players[owner].position, puzzlePadPositions[padId]) > 1.2f ||
                     std::fabs(players[owner].position.y - puzzlePadPositions[padId].y) > 1.0f))
                {
                    puzzlePadOwner[padId] = 0;
                    released = true;
                }
            }
            if (released)
            {
                puzzleStarted = false;
                puzzleRound = 0;
                puzzleAnswer = -1;
                puzzleRetryAt = 0.0;
                BroadcastPacket(clientSocket1, clientSocket2, "S_PUZZLE_RESET");
                BroadcastPacket(clientSocket1, clientSocket2,
                    "S_PUZZLE_PADS|" + std::to_string(puzzlePadOwner[1]) + "|" +
                    std::to_string(puzzlePadOwner[2]));
            }
        }

        for (int id=1; id<=matchPlayerCount; ++id)
        {
            if (players[id].isDead && players[id].downedUntil > 0.0 &&
                now >= players[id].downedUntil)
            {
                players[id].downedUntil = 0.0;
                BroadcastPacket(clientSocket1, clientSocket2,
                    "S_PLAYER_DEAD|" + std::to_string(id));
            }
        }

        bool allDown=matchResult==0;
        bool anyConnected=false;
        for(int id=1; id<=matchPlayerCount; ++id)
        {
            if (matchSockets[id]!=INVALID_SOCKET && !restoring[id]) {
                anyConnected=true;
                allDown=allDown && players[id].hasState && players[id].isDead;
            } else if (reconnectUntil[id]>GetTimeSeconds() &&
                !players[id].isDead) allDown=false;
        }
        if (allDown && anyConnected)
        {
            matchResult = 2;
            matchEndReason = "ALL_DOWN";
            BroadcastPacket(clientSocket1, clientSocket2, "S_GAME_OVER|ALL_DOWN");
        }

        if (navigation.ready && now - lastMonsterBroadcastTime >= 0.1)
        {
            BroadcastAllMonsterStates(clientSocket1, clientSocket2, monsters);
            lastMonsterBroadcastTime = now;
        }
        ReportNetworkStats(matchSockets, matchPlayerCount, (GetTimeSeconds() - tickStarted) * 1000.0);
    }

    for (const auto& pendingResume : resumes) ClosePeer(pendingResume.socket);
    for(int id=1; id<=matchPlayerCount; ++id) if(matchSockets[id]!=INVALID_SOCKET) ClosePeer(matchSockets[id]);
    } // Keep the listener alive for the next lobby.
    ClosePeer(listenSocket);
    WSACleanup();

    std::cout << "Server Closed." << std::endl;
    std::cout << "Press Enter to quit." << std::endl;


    return 0;
}
