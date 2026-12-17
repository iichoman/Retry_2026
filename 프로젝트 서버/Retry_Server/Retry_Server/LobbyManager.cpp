#include "LobbyManager.h"
#include "ClientConnection.h"
#include "RoomData.h"
#include "SessionDispatcher.h"
#include "../Common/PacketProtocol.h"
#include "../Common/Logger.h"
#include "../Common/EconomyStore.h"
#include "../Common/NetworkPrimitives.h"

#include <WS2tcpip.h>   // inet_ntop

#include <chrono>
#include <cstdio>
#include <algorithm>
#include <cstdlib>
#include <climits>
#include <cstring>
#include <map>
#include <random>
#include <string>
#include <vector>

namespace
{
    // Only old clients that send just a name use the old launcher's override.
    RoomMap LegacyRoomMap()
    {
        char value[32]{};
        size_t length = 0;
        if (getenv_s(&length, value, sizeof(value), "RETRY_DUNGEON") != 0) return RoomMap::Random;
        if (_stricmp(value, "stone") == 0) return RoomMap::Stone;
        if (_stricmp(value, "snow") == 0) return RoomMap::SnowCave;
        if (_stricmp(value, "desert") == 0) return RoomMap::Desert;
        if (_stricmp(value, "volcano") == 0) return RoomMap::Volcano;
        if (_stricmp(value, "castle") == 0) return RoomMap::Castle;
        return RoomMap::Random;
    }
}

LobbyManager::LobbyManager(SessionDispatcher* d)
    : nextClientId(1)
    , nextRoomId(1)
    , nextSessionId(1)
    , nextPendingId(-1)
    , dispatcher(d)
{
    // 빠른 매칭 스레드: 1초마다 대기열을 묶어 출격시킨다 (대기열이 비면 바로 쉰다)
    matchRunning.store(true);
    matchThread = std::thread([this] { MatchLoop(); });
}

LobbyManager::~LobbyManager()
{
    StopMatchmaker();
    db.Stop();      // 남은 DB 작업(상점·보관함 포함)을 멤버가 사라지기 전에 끝낸다
    Shutdown();
}

// ============================================================================
//  등록 / 종료
// ============================================================================

void LobbyManager::RegisterClient(std::unique_ptr<ClientConnection> conn)
{
    std::lock_guard<std::mutex> lk(mtx);
    int tempId = nextPendingId--;             // 음수로 임시 ID
    conn->clientId = 0;                        // 인증 전엔 0
    pendingClients[tempId] = std::move(conn);
}

void LobbyManager::OnClientDisconnected(ClientConnection* conn)
{
    std::lock_guard<std::mutex> lk(mtx);

    // 주의: 여기서 ClientConnection 객체를 erase하지 않는다.
    // 이유: IOCP 워커들이 그 객체에 대한 outstanding I/O completion을
    //       아직 받지 않았을 수 있어, 즉시 erase하면 use-after-free 위험.
    // 따라서 socket만 닫고 active=false 처리하여 불필요한 추가 작업을 막고,
    // 실제 메모리 정리는 Shutdown()에서 일괄 처리.

    int cid = conn->clientId;
    if (cid > 0)
    {
        Log::Info("클라 연결 종료: id=%d", cid);
        LeaveMatchQueue(cid);
        RemoveClientFromRoom(cid);
    }
    // active는 이미 conn->Disconnect()에서 false. 추가 작업 불필요.
}

void LobbyManager::Shutdown()
{
    StopMatchmaker();   // 매칭 스레드가 로비 락을 잡으므로 락 밖에서 먼저 멈춘다
    std::lock_guard<std::mutex> lk(mtx);
    for (auto& kv : authenticatedClients) kv.second->Disconnect();
    for (auto& kv : pendingClients)       kv.second->Disconnect();
    authenticatedClients.clear();
    pendingClients.clear();
    rooms.clear();
}

// ============================================================================
//  패킷 디스패치
// ============================================================================

void LobbyManager::HandlePacket(ClientConnection* conn, int packetType,
    const char* body, int bodySize)
{
    std::lock_guard<std::mutex> lk(mtx);

    if(packetType==Economy::CommandPacket){
        if(conn->state<ClientConnection::ST_AUTHENTICATED||conn->state==ClientConnection::ST_STARTING||bodySize!=sizeof(Economy::Command))return;
        Economy::Command command;std::memcpy(&command,body,sizeof(command));if(command.version!=1||command.sequence<=0)return;
        // 저장(DB/파일)은 DB 스레드에서 한다. 여기선 요청만 넣고 바로 돌아간다.
        // 같은 번호를 다시 보내면 조회만 하고 지난 결과를 돌려준다 (재전송 중복 방지).
        const bool replay=command.sequence<=conn->economySequence;
        const int sequence=replay?conn->economySequence:command.sequence;
        if(replay)command=Economy::Command{};else conn->economySequence=command.sequence;
        const int cid=conn->clientId;
        economy.Request({cid,conn->dbPlayerId,conn->playerName},command,
            [this,cid,sequence,replay](Economy::Result status,const Economy::Account& account){
                std::lock_guard<std::mutex> lk(mtx);          // DB 스레드 → 로비 상태 접근
                ClientConnection* c=GetClient(cid);if(!c)return;
                if(!replay)c->economyResult=status;
                auto snapshot=Economy::View(account,sequence,replay&&status==Economy::Ok?(Economy::Result)c->economyResult:status);
                c->SendPacket(Economy::StatePacket,&snapshot,sizeof(snapshot));
            });
        return;
    }
    PacketType type = static_cast<PacketType>(packetType);
    switch (type)
    {
    case PacketType::LOGIN_REQUEST:
        HandleLogin(conn, body, bodySize);
        break;
    case PacketType::ROOM_CREATE_REQUEST:
        HandleRoomCreate(conn, body, bodySize);
        break;
    case PacketType::ROOM_JOIN_REQUEST:
        HandleRoomJoin(conn, body, bodySize);
        break;
    case PacketType::ROOM_LIST_REQUEST:
        HandleRoomList(conn);
        break;
    case PacketType::GAME_START_REQUEST:
        HandleGameStart(conn);
        break;
    case PacketType::ROOM_LEAVE_REQUEST:
        HandleRoomLeave(conn);
        break;
    case PacketType::ROOM_SELECT_TEAM_REQUEST:
        HandleSelectTeam(conn, body, bodySize);
        break;
    case PacketType::CHAT_SEND:
        HandleChat(conn, body, bodySize);
        break;
    case PacketType::ROOM_READY_REQUEST:
        HandleRoomReady(conn);
        break;
    case PacketType::REGISTER_REQUEST:
        HandleRegister(conn, body, bodySize);
        break;
    case PacketType::RESET_PW_REQUEST:
        HandleResetPassword(conn, body, bodySize);
        break;
    case PacketType::PLAYER_STATS_REQUEST:
        HandlePlayerStats(conn);
        break;
    case PacketType::QUICK_MATCH_REQUEST:
        HandleQuickMatch(conn);
        break;
    case PacketType::QUICK_MATCH_CANCEL:
        HandleQuickMatchCancel(conn);
        break;
    default:
        Log::Warn("로비에서 알 수 없는 패킷 type=%d from clientId=%d",
            packetType, conn->clientId);
        break;
    }
}

// ============================================================================
//  핸들러: LOGIN
// ============================================================================

void LobbyManager::HandleLogin(ClientConnection* conn, const char* body, int bodySize)
{
    if (bodySize < (int)sizeof(LoginRequest))
    {
        Log::Warn("LOGIN_REQUEST 크기 부족: %d", bodySize);
        return;
    }
    if (conn->state != ClientConnection::ST_CONNECTED)
    {
        Log::Warn("이미 인증된 클라가 LOGIN 재요청 cid=%d", conn->clientId);
        return;
    }

    const LoginRequest* req = reinterpret_cast<const LoginRequest*>(body);

    char nick[MAX_PLAYER_NAME];
    std::strncpy(nick, req->playerName, sizeof(nick) - 1);
    nick[sizeof(nick) - 1] = '\0';

    auto fail = [&](const char* why)
    {
        LoginResult res{};
        res.success = 0;
        res.clientId = 0;
        std::strncpy(res.failReason, why, sizeof(res.failReason) - 1);
        conn->SendPacket((int)PacketType::LOGIN_RESULT, &res, sizeof(res));
        Log::Info("로그인 거부: name=%s (%s)", nick, why);
    };

    if (nick[0] == '\0') { fail("닉네임을 입력하세요."); return; }

    // 같은 닉네임으로 이미 접속해 있으면 거부. (DB의 UNIQUE는 계정 중복을 막고,
    //  이 검사는 같은 계정으로 동시 접속하는 것을 막는다)
    if (IsNicknameTaken(nick, req->reconnectClientId))
    {
        fail("이미 접속 중인 닉네임입니다."); return;
    }

    // pendingClients의 키를 찾아 둔다. DB 응답이 돌아왔을 때 이 키로 다시 찾는다.
    // 포인터를 들고 있으면 그 사이 연결이 끊겨 삭제됐을 때 위험하다.
    int pendingId = 0;
    for (auto& kv : pendingClients)
    {
        if (kv.second.get() == conn) { pendingId = kv.first; break; }
    }
    if (pendingId == 0)
    {
        Log::Error("LOGIN: pending에서 클라 못 찾음");
        return;
    }

    // DB 조회는 수 ms가 걸린다. IOCP 스레드를 잡아두면 안 되므로 큐에 넘기고
    // 즉시 반환한다. 응답은 FinishLogin이 보낸다.
    char pw[MAX_PASSWORD];
    std::strncpy(pw, req->password, sizeof(pw) - 1);
    pw[sizeof(pw) - 1] = '\0';

    std::string nickStr(nick);
    std::string pwStr(pw);
    int reconnectCid = req->reconnectClientId;

    db.RequestLogin(nickStr, pwStr,
        [this, pendingId, nickStr, reconnectCid](int result, int playerId)
        {
            if (result == 1) { SendAccountResult(pendingId, false,
                "존재하지 않는 닉네임입니다.", (int)PacketType::LOGIN_RESULT); return; }
            if (result == 2) { SendAccountResult(pendingId, false,
                "비밀번호가 올바르지 않습니다.", (int)PacketType::LOGIN_RESULT); return; }
            // result 0 = 성공, -1 = DB 없음(그냥 통과)
            FinishLogin(pendingId, nickStr, playerId, reconnectCid);
        });
}

// DB 조회 완료 후 로그인 마무리. DB 워커 스레드에서 호출된다.
void LobbyManager::FinishLogin(int pendingId, const std::string& nickname,
    int dbPlayerId, int reconnectClientId)
{
    std::lock_guard<std::mutex> lk(mtx);

    auto it = pendingClients.find(pendingId);
    if (it == pendingClients.end()) return;          // 그 사이 접속이 끊겼다

    ClientConnection* conn = it->second.get();
    if (!conn || !conn->active.load()) return;
    if (conn->state != ClientConnection::ST_CONNECTED) return;

    // DB를 기다리는 동안 같은 닉네임이 먼저 들어왔을 수 있다.
    if (IsNicknameTaken(nickname.c_str(), reconnectClientId))
    {
        LoginResult res{};
        res.success = 0;
        std::strncpy(res.failReason, "이미 접속 중인 닉네임입니다.",
            sizeof(res.failReason) - 1);
        conn->SendPacket((int)PacketType::LOGIN_RESULT, &res, sizeof(res));
        return;
    }

    // 주인이 돌아온 경우: 예전 커넥션의 잠금을 먼저 푼다.
    if (reconnectClientId != 0)
    {
        auto old = authenticatedClients.find(reconnectClientId);
        if (old != authenticatedClients.end() && old->second &&
            !old->second->active.load() &&
            std::strcmp(old->second->playerName, nickname.c_str()) == 0)
        {
            old->second->state = ClientConnection::ST_CONNECTED;
            old->second->startingAtMs = 0;
        }
    }

    int newId = nextClientId++;
    std::strncpy(conn->playerName, nickname.c_str(), sizeof(conn->playerName) - 1);
    conn->playerName[sizeof(conn->playerName) - 1] = '\0';
    conn->clientId = newId;
    conn->dbPlayerId = dbPlayerId;
    conn->state = ClientConnection::ST_AUTHENTICATED;

    std::unique_ptr<ClientConnection> moved = std::move(it->second);
    pendingClients.erase(it);
    authenticatedClients[newId] = std::move(moved);

    LoginResult res{};
    res.success = 1;
    res.clientId = newId;
    conn->SendPacket((int)PacketType::LOGIN_RESULT, &res, sizeof(res));

    Log::Info("로그인: id=%d name=%s dbPlayerId=%d", newId, conn->playerName, dbPlayerId);
}

// 닉네임 잠금 유효 시간. 세션 종료 보고가 유실돼도 이 시간이 지나면 풀린다.
static constexpr long long NAME_LOCK_TIMEOUT_MS = 30 * 60 * 1000;   // 30분

static long long NowMs()
{
    using namespace std::chrono;
    return duration_cast<milliseconds>(system_clock::now().time_since_epoch()).count();
}

bool LobbyManager::IsNicknameTaken(const char* nickname, int reconnectClientId) const
{
    if (!nickname || !*nickname) return false;

    const long long now = NowMs();

    for (const auto& kv : authenticatedClients)
    {
        const ClientConnection* c = kv.second.get();
        if (!c) continue;
        if (std::strcmp(c->playerName, nickname) != 0) continue;

        // (1) 로비에 붙어 있다 → 확실히 사용 중
        if (c->active.load()) return true;

        // (2) 인게임에 들어가느라 로비 연결만 끊은 상태.
        //     연결은 죽었지만 객체는 남아 있어서 이름을 잠가 둘 수 있다.
        if (c->state == ClientConnection::ST_STARTING)
        {
            if (kv.first == reconnectClientId) return false;   // 주인이 돌아왔다
            if (c->startingAtMs > 0 &&
                now - c->startingAtMs > NAME_LOCK_TIMEOUT_MS)
                return false;                                   // 잠금 만료
            return true;
        }
        // (3) 그냥 나간 연결 → 잠글 이유 없음
    }
    return false;
}

void LobbyManager::ReleaseNameLocks(const std::vector<int>& memberIds)
{
    for (int cid : memberIds)
    {
        auto it = authenticatedClients.find(cid);
        if (it == authenticatedClients.end()) continue;

        ClientConnection* c = it->second.get();
        if (!c || c->active.load()) continue;          // 살아있으면 건드리지 않는다

        if (c->state == ClientConnection::ST_STARTING)
        {
            // 객체를 erase하면 IOCP의 지연 완료와 겹쳐 위험하다.
            // 상태만 되돌려 잠금을 푼다. 실제 정리는 Shutdown에서.
            c->state = ClientConnection::ST_CONNECTED;
            c->startingAtMs = 0;
        }
    }
}

bool LobbyManager::StartDb(bool connect)
{
    return db.Start(connect);
}

void LobbyManager::StopDb()
{
    db.Stop();
}

// ============================================================================
//  핸들러: 계정 (회원가입 / 비밀번호 재설정 / 전적)
// ============================================================================

// 결과 패킷을 보낸다. connKey가 음수면 pendingClients(인증 전), 양수면 authenticated.
// DB 스레드에서 호출되므로 그 사이 끊겼을 수 있어 매번 다시 찾는다.
void LobbyManager::SendAccountResult(int connKey, bool success,
    const char* reason, int packetType)
{
    std::lock_guard<std::mutex> lk(mtx);
    SendAccountResultLocked(connKey, success, reason, packetType);
}

void LobbyManager::SendAccountResultLocked(int connKey, bool success,
    const char* reason, int packetType)
{
    ClientConnection* conn = nullptr;
    if (connKey < 0)
    {
        auto it = pendingClients.find(connKey);
        if (it != pendingClients.end()) conn = it->second.get();
    }
    else
    {
        auto it = authenticatedClients.find(connKey);
        if (it != authenticatedClients.end()) conn = it->second.get();
    }
    if (!conn || !conn->active.load()) return;

    if (packetType == (int)PacketType::LOGIN_RESULT)
    {
        LoginResult res{};
        res.success = success ? 1 : 0;
        res.clientId = 0;
        if (reason) std::strncpy(res.failReason, reason, sizeof(res.failReason) - 1);
        conn->SendPacket(packetType, &res, sizeof(res));
    }
    else
    {
        AccountResult res{};
        res.success = success ? 1 : 0;
        if (reason) std::strncpy(res.failReason, reason, sizeof(res.failReason) - 1);
        conn->SendPacket(packetType, &res, sizeof(res));
    }
}

// 인증 전 커넥션의 임시 키를 찾는다. (mtx 잠긴 상태에서 호출)
static int FindPendingKey(
    const std::unordered_map<int, std::unique_ptr<ClientConnection>>& pending,
    const ClientConnection* conn)
{
    for (const auto& kv : pending)
        if (kv.second.get() == conn) return kv.first;
    return 0;
}

void LobbyManager::HandleRegister(ClientConnection* conn, const char* body, int bodySize)
{
    if (bodySize < (int)sizeof(AccountRequest)) return;
    const AccountRequest* req = reinterpret_cast<const AccountRequest*>(body);

    char nick[MAX_PLAYER_NAME], pw[MAX_PASSWORD];
    std::strncpy(nick, req->playerName, sizeof(nick) - 1); nick[sizeof(nick) - 1] = '\0';
    std::strncpy(pw, req->password, sizeof(pw) - 1);       pw[sizeof(pw) - 1] = '\0';

    int key = (conn->clientId > 0) ? conn->clientId
        : FindPendingKey(pendingClients, conn);
    if (key == 0) return;

    if (nick[0] == '\0' || pw[0] == '\0')
    {
        SendAccountResultLocked(key, false, "닉네임과 비밀번호를 입력하세요.",
            (int)PacketType::REGISTER_RESULT);
        return;
    }

    db.RequestRegister(std::string(nick), std::string(pw),
        [this, key](int result)
        {
            if (result == 0)
                SendAccountResult(key, true, "", (int)PacketType::REGISTER_RESULT);
            else if (result == 1)
                SendAccountResult(key, false, "이미 존재하는 닉네임입니다.",
                    (int)PacketType::REGISTER_RESULT);
            else
                SendAccountResult(key, false, "서버 DB에 연결할 수 없습니다.",
                    (int)PacketType::REGISTER_RESULT);
        });
}

void LobbyManager::HandleResetPassword(ClientConnection* conn, const char* body, int bodySize)
{
    if (bodySize < (int)sizeof(AccountRequest)) return;
    const AccountRequest* req = reinterpret_cast<const AccountRequest*>(body);

    char nick[MAX_PLAYER_NAME], pw[MAX_PASSWORD];
    std::strncpy(nick, req->playerName, sizeof(nick) - 1); nick[sizeof(nick) - 1] = '\0';
    std::strncpy(pw, req->password, sizeof(pw) - 1);       pw[sizeof(pw) - 1] = '\0';

    int key = (conn->clientId > 0) ? conn->clientId
        : FindPendingKey(pendingClients, conn);
    if (key == 0) return;

    if (nick[0] == '\0' || pw[0] == '\0')
    {
        SendAccountResultLocked(key, false, "닉네임과 새 비밀번호를 입력하세요.",
            (int)PacketType::RESET_PW_RESULT);
        return;
    }

    // 지금 그 계정으로 접속해 있으면 바꾸지 못하게 막는다.
    if (IsNicknameTaken(nick, 0))
    {
        SendAccountResultLocked(key, false, "접속 중인 계정은 변경할 수 없습니다.",
            (int)PacketType::RESET_PW_RESULT);
        return;
    }

    db.RequestResetPassword(std::string(nick), std::string(pw),
        [this, key](int result)
        {
            if (result == 0)
                SendAccountResult(key, true, "", (int)PacketType::RESET_PW_RESULT);
            else if (result == 1)
                SendAccountResult(key, false, "존재하지 않는 닉네임입니다.",
                    (int)PacketType::RESET_PW_RESULT);
            else
                SendAccountResult(key, false, "서버 DB에 연결할 수 없습니다.",
                    (int)PacketType::RESET_PW_RESULT);
        });
}

void LobbyManager::HandlePlayerStats(ClientConnection* conn)
{
    if (conn->state == ClientConnection::ST_CONNECTED) return;   // 인증 후에만
    int cid = conn->clientId;
    if (cid <= 0) return;

    // 전적 + MMR·티어·전투력을 DB 스레드에서 함께 읽는다
    economy.QueryRating({ cid, conn->dbPlayerId, conn->playerName },
        [this, cid](const EconomyService::Rating& r)
        {
            std::lock_guard<std::mutex> lk(mtx);
            auto it = authenticatedClients.find(cid);
            if (it == authenticatedClients.end()) return;
            ClientConnection* c = it->second.get();
            if (!c || !c->active.load()) return;

            PlayerStatsResult res{};
            res.success = r.hasStats ? 1 : 0;
            res.totalRuns = r.runs;
            res.totalExtractions = r.extractions;
            res.monsterKills = r.monsterKills;
            res.playerKills = r.playerKills;
            res.bestSeconds = r.bestSeconds;
            res.mmr = r.mmr;
            res.tier = r.tier;
            res.power = r.power;
            c->SendPacket((int)PacketType::PLAYER_STATS_RESULT, &res, sizeof(res));
        });
}

// ============================================================================
//  빠른 매칭 (배그식 대기열)
//  - 혼자: 메인에서 누르면 혼자 한 팀으로 대기열에 들어간다.
//  - 파티: 대기실 방장이 누르면 파티가 통째로 같은 판에 들어간다. 팀은 대기실에서
//          같은 팀을 고른 파티원끼리만 같은 팀, 팀 미선택은 누구와도 같은 팀이 아니다.
//  - 팀 번호는 출격할 때 묶음마다 새로 준다. 10팀이 다 차면 팀 1부터 돌아가며 자리 있는 팀에 넣는다.
//  매칭 스레드가 1초마다 점수(MMR + 전투력, 파티는 평균)가 비슷한 단위끼리 묶는다.
//  허용 점수 차이는 오래 기다릴수록 넓어지고, QM_FILL_SEC가 지나면 점수 범위를 풀어 가까운 순서로 채운다.
//  QM_MATCH_SIZE명이 차면 바로, 2명 이상이면 QM_FILL_SEC 뒤, 혼자면 QM_SOLO_SEC 뒤 출격
//  (몬스터가 있어 혼자도 PvE 판).
// ============================================================================

static constexpr int QM_MATCH_SIZE = MAX_SESSION_PLAYERS;   // 한 판 최대 인원 30 = 10팀 x 3명 (차면 바로 출격)
static constexpr int QM_FILL_SEC = 10;        // 2명 이상 모였으면 이만큼 기다린 뒤 출격
static constexpr int QM_SOLO_SEC = 20;        // 혼자면 이만큼 기다린 뒤 혼자 출격
static constexpr int QM_WINDOW_BASE = 150;    // 처음 허용 점수 차이
static constexpr int QM_WINDOW_GROW = 50;     // QM_GROW_SEC마다 넓어지는 양
static constexpr int QM_GROW_SEC = 5;
static constexpr int QM_WINDOW_MAX = 600;

static int MatchWindow(int waitSec)
{
    return (std::min)(QM_WINDOW_MAX, QM_WINDOW_BASE + waitSec / QM_GROW_SEC * QM_WINDOW_GROW);
}

static void SendMatchStatus(ClientConnection* c, int state, int waitSec, int players, int roomId,
    int score, int mmr, int power, int tier, int avgScore, int unitSize, int reason = 0)
{
    QuickMatchStatus st{};
    st.state = state;
    st.waitSec = waitSec;
    st.players = players;
    st.partySize = QM_MATCH_SIZE;
    st.roomId = roomId;
    st.score = score;
    st.mmr = mmr;
    st.power = power;
    st.tier = tier;
    st.avgScore = avgScore;
    st.unitSize = unitSize;
    st.reason = reason;
    c->SendPacket((int)PacketType::QUICK_MATCH_RESULT, &st, sizeof(st));
}

static void SendMatchFail(ClientConnection* c, int reason)
{
    SendMatchStatus(c, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, reason);
}

void LobbyManager::HandleQuickMatch(ClientConnection* conn)
{
    if (conn->quickMatching) return;   // 이미 대기 중

    PendingUnit pending;
    if (conn->state == ClientConnection::ST_AUTHENTICATED && conn->currentRoomId == 0)
    {
        pending.clientIds.push_back(conn->clientId);            // 혼자
        pending.roomTeams.push_back(-1);
    }
    else if (conn->state == ClientConnection::ST_IN_ROOM)
    {
        RoomData* room = GetRoom(conn->currentRoomId);         // 파티 통째로
        if (!room || room->isStarting || room->matchQueued || room->quickMatch) { SendMatchFail(conn, 4); return; }
        if (room->hostClientId != conn->clientId) { SendMatchFail(conn, 3); return; }
        if (!room->AllMembersReady())
        {
            SendSystemTo(conn, "아직 준비되지 않은 파티원이 있습니다.");
            SendMatchFail(conn, 1);
            return;
        }
        room->matchQueued = true;   // 대기 중엔 참가·시작·팀 변경을 막는다
        pending.roomId = room->roomId;
        pending.clientIds = room->memberIds;
        for (int id : room->memberIds) pending.roomTeams.push_back(room->GetTeam(id));
        SendSystemToRoom(room, "파티 빠른 매칭 시작: 같은 팀을 고른 파티원끼리만 같은 팀입니다. (팀 미선택은 각자 다른 팀)");
    }
    else
    {
        SendMatchFail(conn, 4);
        return;
    }

    // 점수(전적 MMR + 장비 전투력)를 멤버마다 DB 스레드에서 읽고, 다 모이면 대기열에 넣는다
    auto shared = std::make_shared<PendingUnit>(pending);
    shared->ratings.resize(shared->clientIds.size());
    shared->left = (int)shared->clientIds.size();
    for (size_t i = 0; i < shared->clientIds.size(); ++i)
    {
        ClientConnection* c = GetClient(shared->clientIds[i]);
        if (!c)
        {
            if (--shared->left == 0) EnqueueUnit(*shared);   // EnqueueUnit이 단위 전체를 취소한다
            continue;
        }
        c->quickMatching = true;
        economy.QueryRating({ c->clientId, c->dbPlayerId, c->playerName },
            [this, shared, i](const EconomyService::Rating& r)
            {
                std::lock_guard<std::mutex> lk(mtx);
                shared->ratings[i] = r;
                if (--shared->left == 0) EnqueueUnit(*shared);
            });
    }
}

void LobbyManager::HandleQuickMatchCancel(ClientConnection* conn)
{
    if (!conn->quickMatching) return;
    Log::Info("빠른 매칭 취소: cid=%d", conn->clientId);
    LeaveMatchQueue(conn->clientId);
}

// 단위 전체를 취소한다 (파티면 방의 대기 표시도 푼다)
void LobbyManager::CancelUnitMembers(int roomId, const std::vector<int>& clientIds, int reason)
{
    for (int id : clientIds)
    {
        ClientConnection* c = GetClient(id);
        if (!c || !c->quickMatching) continue;
        c->quickMatching = false;
        SendMatchFail(c, reason);
    }
    if (roomId != 0)
    {
        if (RoomData* room = GetRoom(roomId))
        {
            if (room->matchQueued) SendSystemToRoom(room, "빠른 매칭이 취소되었습니다.");
            room->matchQueued = false;
        }
    }
}

void LobbyManager::EnqueueUnit(const PendingUnit& pending)
{
    // 점수 계산 사이에 누가 취소·이탈했거나 방이 바뀌었으면 단위 전체를 취소한다
    bool valid = true;
    for (int id : pending.clientIds)
    {
        ClientConnection* c = GetClient(id);
        if (!c || !c->active.load() || !c->quickMatching) { valid = false; break; }
        if (pending.roomId == 0 ? (c->state != ClientConnection::ST_AUTHENTICATED || c->currentRoomId != 0)
                                : c->currentRoomId != pending.roomId) { valid = false; break; }
    }
    if (pending.roomId != 0)
    {
        RoomData* room = GetRoom(pending.roomId);
        if (!room || !room->matchQueued || room->CurrentPlayers() != (int)pending.clientIds.size()) valid = false;
    }
    if (!valid)
    {
        CancelUnitMembers(pending.roomId, pending.clientIds, 0);
        return;
    }

    MatchUnit unit;
    unit.roomId = pending.roomId;
    unit.joinedMs = NowMs();
    long long sum = 0;
    for (size_t i = 0; i < pending.clientIds.size(); ++i)
    {
        const EconomyService::Rating& r = pending.ratings[i];
        unit.members.push_back({ pending.clientIds[i], r.score, r.mmr, r.power, r.tier, pending.roomTeams[i] });
        if (ClientConnection* c = GetClient(pending.clientIds[i])) c->matchScore = r.score;
        sum += r.score;
    }
    const int n = (int)unit.members.size();
    unit.score = (int)(sum / n);
    matchQueue.push_back(unit);

    for (const MatchMember& m : unit.members)
        if (ClientConnection* c = GetClient(m.clientId))
            SendMatchStatus(c, 1, 0, n, 0, m.score, m.mmr, m.power, m.tier, unit.score, n);
    Log::Info("빠른 매칭 대기: %s %d명 점수=%d 대기열 %d단위",
        unit.roomId ? "파티" : "혼자", n, unit.score, (int)matchQueue.size());
}

void LobbyManager::LeaveMatchQueue(int clientId)
{
    for (size_t i = 0; i < matchQueue.size(); ++i)
    {
        const MatchUnit& u = matchQueue[i];
        for (const MatchMember& m : u.members)
        {
            if (m.clientId != clientId) continue;
            std::vector<int> ids;
            for (const MatchMember& x : u.members) ids.push_back(x.clientId);
            const int roomId = u.roomId;
            matchQueue.erase(matchQueue.begin() + i);
            CancelUnitMembers(roomId, ids, 0);
            return;
        }
    }
    // 아직 점수 계산 중이면 표시만 내린다 (EnqueueUnit이 단위 전체를 취소한다)
    if (ClientConnection* c = GetClient(clientId))
    {
        if (c->quickMatching) { c->quickMatching = false; SendMatchFail(c, 0); }
        if (RoomData* room = GetRoom(c->currentRoomId)) room->matchQueued = false;
    }
}

void LobbyManager::MatchLoop()
{
    while (matchRunning.load())
    {
        for (int i = 0; i < 5 && matchRunning.load(); ++i)
            std::this_thread::sleep_for(std::chrono::milliseconds(200));
        if (!matchRunning.load()) break;
        std::lock_guard<std::mutex> lk(mtx);
        MatchmakeTick();
    }
}

void LobbyManager::StopMatchmaker()
{
    matchRunning.store(false);
    if (matchThread.joinable() && matchThread.get_id() != std::this_thread::get_id())
        matchThread.join();
}

void LobbyManager::MatchmakeTick()
{
    // 끊겼거나 취소했거나 방이 바뀐 단위는 통째로 뺀다
    for (size_t i = 0; i < matchQueue.size(); )
    {
        const MatchUnit& u = matchQueue[i];
        bool ok = true;
        for (const MatchMember& m : u.members)
        {
            ClientConnection* c = GetClient(m.clientId);
            if (!c || !c->active.load() || !c->quickMatching || c->currentRoomId != u.roomId) { ok = false; break; }
        }
        if (ok) { ++i; continue; }
        std::vector<int> ids;
        for (const MatchMember& m : u.members) ids.push_back(m.clientId);
        const int roomId = u.roomId;
        matchQueue.erase(matchQueue.begin() + i);
        CancelUnitMembers(roomId, ids, 0);
    }
    if (matchQueue.empty()) return;

    // 오래 기다린 단위부터 묶음의 기준이 된다
    std::sort(matchQueue.begin(), matchQueue.end(),
        [](const MatchUnit& a, const MatchUnit& b) { return a.joinedMs < b.joinedMs; });

    const long long now = NowMs();
    auto waitOf = [now](const MatchUnit& u) { return (int)((now - u.joinedMs) / 1000); };
    std::vector<bool> used(matchQueue.size(), false);
    std::vector<std::pair<std::vector<MatchUnit>, int>> launches;   // (묶음, 평균 점수)

    for (size_t i = 0; i < matchQueue.size(); ++i)
    {
        if (used[i]) continue;
        const MatchUnit& a = matchQueue[i];

        // 점수가 가까운 단위부터, 묶음 평균과의 차이가 허용 범위 안이고 인원이 넘치지 않으면 넣는다
        std::vector<size_t> cand;
        for (size_t j = 0; j < matchQueue.size(); ++j)
            if (j != i && !used[j]) cand.push_back(j);
        std::sort(cand.begin(), cand.end(), [&](size_t x, size_t y)
            { return std::abs(matchQueue[x].score - a.score) < std::abs(matchQueue[y].score - a.score); });

        std::vector<size_t> group{ i };
        int players = (int)a.members.size();
        long long sum = (long long)a.score * players;
        for (size_t j : cand)
        {
            const MatchUnit& b = matchQueue[j];
            const int size = (int)b.members.size();
            if (players + size > QM_MATCH_SIZE) continue;
            // 기준 단위가 QM_FILL_SEC 넘게 기다렸으면 점수 범위를 따지지 않고 가까운 순서로 채운다
            // (사람이 적을 때 점수 차이 때문에 각자 혼자 출격하지 않게)
            const int window = (std::max)(MatchWindow(waitOf(a)), MatchWindow(waitOf(b)));
            if (waitOf(a) < QM_FILL_SEC && std::abs(b.score - (int)(sum / players)) > window) continue;
            group.push_back(j);
            players += size;
            sum += (long long)b.score * size;
        }
        for (size_t g : group) used[g] = true;

        const int avg = (int)(sum / players);
        const int waited = waitOf(a);
        if (players >= QM_MATCH_SIZE || (players >= 2 && waited >= QM_FILL_SEC) || waited >= QM_SOLO_SEC)
        {
            std::vector<MatchUnit> units;
            for (size_t g : group) units.push_back(matchQueue[g]);
            launches.push_back({ units, avg });
            continue;
        }

        // 아직 모으는 중: 1초마다 상태 알림 (타이머·인원 표시용)
        for (size_t g : group)
        {
            const MatchUnit& u = matchQueue[g];
            for (const MatchMember& m : u.members)
                if (ClientConnection* c = GetClient(m.clientId))
                    SendMatchStatus(c, 1, waitOf(u), players, 0, m.score, m.mmr, m.power, m.tier,
                        avg, (int)u.members.size());
        }
    }

    for (auto& launch : launches)
    {
        for (const MatchUnit& u : launch.first)
        {
            for (size_t i = 0; i < matchQueue.size(); ++i)
                if (matchQueue[i].joinedMs == u.joinedMs && matchQueue[i].members[0].clientId == u.members[0].clientId)
                { matchQueue.erase(matchQueue.begin() + i); break; }
        }
        StartQuickMatch(launch.first, launch.second);
    }
}

void LobbyManager::StartQuickMatch(const std::vector<MatchUnit>& units, int avgScore)
{
    // 목록에 안 보이는 출격 방을 만들고, 단위마다 팀을 하나씩 준다 (파티 = 같은 팀)
    const int roomId = nextRoomId++;
    const int hostId = units[0].members[0].clientId;
    auto owned = std::make_unique<RoomData>(roomId, "빠른 매칭", hostId,
        MAX_SESSION_PLAYERS, RoomMap::Random);
    RoomData* room = owned.get();
    room->quickMatch = true;
    room->createdMs = NowMs();
    rooms[roomId] = std::move(owned);

    int players = 0;
    for (const MatchUnit& u : units) players += (int)u.members.size();

    // 1) 같은 팀 묶음: 파티 안에서 같은 팀을 고른 사람끼리, 나머지(혼자·미선택)는 한 명씩.
    //    다른 파티가 같은 번호를 골랐어도 섞이지 않게 번호는 여기서 새로 준다.
    std::vector<std::vector<const MatchMember*>> groups;
    for (const MatchUnit& u : units)
    {
        std::map<int, size_t> byTeam;   // 대기실 팀 → groups 위치
        for (const MatchMember& m : u.members)
        {
            if (u.roomId != 0 && m.roomTeam >= 0)
            {
                auto it = byTeam.find(m.roomTeam);
                if (it != byTeam.end()) { groups[it->second].push_back(&m); continue; }
                byTeam[m.roomTeam] = groups.size();
            }
            groups.push_back({ &m });
        }
    }

    // 2) 묶음마다 빈 팀을 하나씩 준다. 10팀이 다 차면 팀 1부터 돌아가며
    //    묶음이 통째로 들어갈 자리가 있는 팀에 넣고, 그런 팀이 없으면 한 명씩 나눠 넣는다.
    std::vector<int> teamCount(MAX_TEAMS, 0);
    int cursor = 0;
    auto place = [&](const MatchMember& m, int team)
    {
        ClientConnection* c = GetClient(m.clientId);
        if (!c) return;
        if (m.clientId != hostId) room->AddMember(m.clientId);
        room->SetReady(m.clientId, true);
        room->SetTeam(m.clientId, team);
        ++teamCount[team];
        c->currentRoomId = roomId;
        c->state = ClientConnection::ST_IN_ROOM;
        c->quickMatching = false;
    };
    for (size_t g = 0; g < groups.size(); ++g)
    {
        const auto& group = groups[g];
        int team = -1;
        for (int k = 0; k < MAX_TEAMS && team < 0; ++k)
        {
            const int t = (cursor + k) % MAX_TEAMS;
            const bool empty = teamCount[t] == 0;
            const bool overflow = g >= (size_t)MAX_TEAMS;   // 10팀이 이미 다 찼다
            if ((empty || overflow) && teamCount[t] + (int)group.size() <= TEAM_CAPACITY) team = t;
        }
        if (team >= 0)
        {
            for (const MatchMember* m : group) place(*m, team);
            cursor = (team + 1) % MAX_TEAMS;
            continue;
        }
        for (const MatchMember* m : group)   // 통째로 못 들어가면 한 명씩
        {
            for (int k = 0; k < MAX_TEAMS; ++k)
            {
                const int t = (cursor + k) % MAX_TEAMS;
                if (teamCount[t] < TEAM_CAPACITY) { place(*m, t); cursor = (t + 1) % MAX_TEAMS; break; }
            }
        }
    }

    int teams = 0;
    for (int n : teamCount) if (n > 0) ++teams;
    for (const MatchUnit& u : units)
    {
        for (const MatchMember& m : u.members)
            if (ClientConnection* c = GetClient(m.clientId))
                SendMatchStatus(c, 2, 0, players, roomId, m.score, m.mmr, m.power, m.tier,
                    avgScore, (int)u.members.size());
        if (u.roomId != 0) rooms.erase(u.roomId);   // 원래 파티 방은 출격 방으로 옮겨졌다
    }
    Log::Info("빠른 매칭 출격: roomId=%d 인원=%d 팀=%d 평균 점수=%d", roomId, players, teams, avgScore);
    LaunchRoom(room);
}

// ============================================================================
//  핸들러: ROOM_CREATE
// ============================================================================

void LobbyManager::HandleRoomCreate(ClientConnection* conn, const char* body, int bodySize)
{
    if (conn->state != ClientConnection::ST_AUTHENTICATED)
    {
        Log::Warn("인증 안 된 클라가 ROOM_CREATE");
        return;
    }
    if (conn->currentRoomId != 0)
    {
        Log::Warn("이미 방에 있는 클라가 ROOM_CREATE: cid=%d", conn->clientId);
        return;
    }
    if (conn->quickMatching) LeaveMatchQueue(conn->clientId);   // 매칭 대기 중이었으면 빠진다
    RoomCreateWithMap req{};
    const bool legacy = bodySize == sizeof(RoomCreateRequest);
    if (!legacy && bodySize != sizeof(req))
    {
        const RoomCreateResult failed{};
        conn->SendPacket((int)PacketType::ROOM_CREATE_RESULT, &failed, sizeof(failed));
        return;
    }
    std::memcpy(&req, body, bodySize);
    req.base.roomName[MAX_ROOM_NAME - 1] = '\0';
    if (legacy) req.map = LegacyRoomMap();
    if (req.map < RoomMap::Random || req.map > RoomMap::Castle)
    {
        const RoomCreateResult failed{};
        conn->SendPacket((int)PacketType::ROOM_CREATE_RESULT, &failed, sizeof(failed));
        return;
    }

    int newRoomId = nextRoomId++;
    auto room = std::make_unique<RoomData>(newRoomId, req.base.roomName,
        conn->clientId, MAX_SESSION_PLAYERS, req.map);
    rooms[newRoomId] = std::move(room);

    conn->currentRoomId = newRoomId;
    conn->state = ClientConnection::ST_IN_ROOM;

    RoomCreateResult res{};
    res.success = 1;
    res.roomId = newRoomId;
    conn->SendPacket((int)PacketType::ROOM_CREATE_RESULT, &res, sizeof(res));

    BroadcastRoomState(GetRoom(newRoomId));   // 본인에게 초기 방 현황(ROOM_STATE)

    Log::Info("방 생성: roomId=%d host=%d name=\"%s\" mapChoice=%d",
        newRoomId, conn->clientId, req.base.roomName, static_cast<int>(req.map));
}

// ============================================================================
//  핸들러: ROOM_JOIN
// ============================================================================

void LobbyManager::HandleRoomJoin(ClientConnection* conn, const char* body, int bodySize)
{
    if (conn->state != ClientConnection::ST_AUTHENTICATED) return;
    if (conn->currentRoomId != 0) return;
    if (bodySize < (int)sizeof(RoomJoinRequest)) return;
    if (conn->quickMatching) LeaveMatchQueue(conn->clientId);   // 매칭 대기 중이었으면 빠진다

    const RoomJoinRequest* req = reinterpret_cast<const RoomJoinRequest*>(body);

    RoomJoinResult res{};
    res.roomId = req->roomId;

    RoomData* room = GetRoom(req->roomId);
    if (!room)
    {
        res.success = 0;
        std::strncpy(res.failReason, "방이 존재하지 않습니다", sizeof(res.failReason) - 1);
    }
    else if (room->IsFull())
    {
        res.success = 0;
        std::strncpy(res.failReason, "방이 가득 찼습니다", sizeof(res.failReason) - 1);
    }
    else if (room->quickMatch || room->matchQueued)
    {
        res.success = 0;
        std::strncpy(res.failReason, "빠른 매칭 중인 파티입니다", sizeof(res.failReason) - 1);
    }
    else if (room->isStarting)
    {
        res.success = 0;
        std::strncpy(res.failReason, "이미 시작 중인 방입니다", sizeof(res.failReason) - 1);
    }
    else
    {
        room->AddMember(conn->clientId);
        conn->currentRoomId = req->roomId;
        conn->state = ClientConnection::ST_IN_ROOM;

        res.success = 1;
        res.hostClientId = room->hostClientId;
        res.currentPlayers = room->CurrentPlayers();
        res.maxPlayers = room->maxPlayers;

        Log::Info("방 참가: cid=%d roomId=%d (now %d/%d)",
            conn->clientId, req->roomId,
            room->CurrentPlayers(), room->maxPlayers);
    }

    conn->SendPacket((int)PacketType::ROOM_JOIN_RESULT, &res, sizeof(res));

    if (res.success)
    {
        RoomData* joined = GetRoom(req->roomId);
        BroadcastRoomState(joined);                 // 새 멤버 포함 전원에게 현황 push

        char line[MAX_CHAT_TEXT];
        std::snprintf(line, sizeof(line), "%s님이 파티에 입장하였습니다.", conn->playerName);
        SendSystemToRoom(joined, line);
    }
}

// ============================================================================
//  핸들러: ROOM_LIST
// ============================================================================

void LobbyManager::HandleRoomList(ClientConnection* conn)
{
    RoomListWithMaps packet{};
    RoomListResult& res = packet.base;
    int idx = 0;
    for (auto& kv : rooms)
    {
        if (idx >= MAX_ROOM_LIST) break;
        if (kv.second->isStarting) continue;       // 시작 중인 방은 안 보임
        if (kv.second->quickMatch || kv.second->matchQueued) continue;   // 빠른 매칭 중인 방은 목록에 없다

        packet.maps[idx] = kv.second->mapChoice;
        RoomListEntry& e = res.rooms[idx++];
        e.roomId = kv.second->roomId;
        e.hostClientId = kv.second->hostClientId;
        e.currentPlayers = kv.second->CurrentPlayers();
        e.maxPlayers = kv.second->maxPlayers;
        std::strncpy(e.roomName, kv.second->roomName.c_str(), sizeof(e.roomName) - 1);
    }
    res.count = idx;
    conn->SendPacket((int)PacketType::ROOM_LIST_RESULT, &packet, sizeof(packet));
}

// ============================================================================
//  핸들러: GAME_START
// ============================================================================

void LobbyManager::HandleGameStart(ClientConnection* conn)
{
    if (conn->state != ClientConnection::ST_IN_ROOM) return;
    if (conn->currentRoomId == 0) return;

    RoomData* room = GetRoom(conn->currentRoomId);
    if (!room) return;
    if (room->hostClientId != conn->clientId)
    {
        Log::Warn("호스트 아닌 클라가 GAME_START 시도: cid=%d roomId=%d",
            conn->clientId, room->roomId);
        return;
    }
    if (room->isStarting || room->matchQueued) return;   // 출격·빠른 매칭 중

    // 준비 확인. 방장을 뺀 전원이 준비돼야 시작한다.
    if (!room->AllMembersReady())
    {
        SendSystemTo(conn, "아직 준비되지 않은 파티원이 있습니다.");
        Log::Info("시작 거부(준비 미완료): roomId=%d host=%d", room->roomId, conn->clientId);
        return;
    }

    LaunchRoom(room);
}

void LobbyManager::LaunchRoom(RoomData* room)
{
    room->isStarting = true;

    int sessionId = nextSessionId++;
    // One draw per party. The IPC and every SESSION_ASSIGN share the same biome and seed.
    static thread_local std::mt19937 rng{std::random_device{}()};
    const RoomMap map = room->mapChoice == RoomMap::Random
        ? static_cast<RoomMap>(std::uniform_int_distribution<int>(0, static_cast<int>(RoomMap::Castle))(rng))
        : room->mapChoice;
    const int biome = static_cast<int>(map);
    int mapSeed = std::uniform_int_distribution<int>(1, INT_MAX)(rng);
    if (map == RoomMap::SnowCave) mapSeed |= INT_MIN;

    room->AutoAssignUnassignedTeams();           // 미배정 멤버를 빈 팀 슬롯에 자동 배정
    std::vector<int> playerIds = room->memberIds;
    std::vector<int> playerTeams = room->memberTeams;

    // 세션에서 채팅 발신자 이름을 표시하려면 로비가 이름을 넘겨줘야 한다.
    std::vector<std::string> playerNames;
    std::vector<int> dbPlayerIds;
    std::vector<EconomyService::Member> members;
    playerNames.reserve(playerIds.size());
    for (int memberId : playerIds)
    {
        ClientConnection* mc = GetClient(memberId);
        playerNames.push_back(mc ? std::string(mc->playerName) : std::string());
        dbPlayerIds.push_back(mc ? mc->dbPlayerId : 0);
        members.push_back({ memberId, dbPlayerIds.back(), playerNames.back() });
    }

    // 장비 예약(DB/파일) + 세션 생성(IPC)은 DB 스레드에서 한다.
    // 로비 락을 쥔 채 DB·IPC를 기다리면 그동안 로비 전체가 멈춘다.
    const int roomId = room->roomId;
    const int hostId = room->hostClientId;
    economy.BeginRun(sessionId, std::move(members),
        [this, sessionId, hostId, mapSeed, biome, playerIds, playerTeams, playerNames, dbPlayerIds]
        (const std::string& token, const std::vector<Economy::Grant>& grants)
        {
            return dispatcher->RequestSessionCreate(sessionId, hostId, mapSeed,
                playerIds, playerTeams, playerNames, dbPlayerIds, token, grants, biome);
        },
        [this, sessionId, roomId, mapSeed, biome, playerIds](bool ok)
        {
            std::lock_guard<std::mutex> lk(mtx);
            FinishGameStart(sessionId, roomId, mapSeed, biome, playerIds, ok);
        });
}

void LobbyManager::FinishGameStart(int sessionId, int roomId, int mapSeed, int biome,
    const std::vector<int>& playerIds, bool ok)
{
    RoomData* room = GetRoom(roomId);
    if (!ok)
    {
        Log::Error("세션 생성 실패 sessionId=%d", sessionId);
        if (!room) return;
        room->isStarting = false;
        if (room->quickMatch)
        {
            // 빠른 매칭 방은 대기실이 없으니 풀어서 메인으로 돌려보낸다
            for (int memberId : room->memberIds)
            {
                ClientConnection* mc = GetClient(memberId);
                if (!mc || mc->currentRoomId != roomId) continue;
                mc->currentRoomId = 0;
                mc->state = ClientConnection::ST_AUTHENTICATED;
                SendMatchFail(mc, 4);
                SendSystemTo(mc, "출격 준비 실패. 빠른 매칭을 다시 눌러 주세요.");
            }
            rooms.erase(roomId);
            return;
        }
        if (ClientConnection* host = GetClient(room->hostClientId))
            SendSystemTo(host, "출격 준비 실패. 보관함의 이전 출격 상태와 서버 연결을 확인하세요.");
        return;
    }

    // 준비하는 사이 방을 나간 사람은 뺀다 (그 사람 장비는 세션이 끝날 때 돌려준다)
    std::vector<ClientConnection*> joiners;
    for (int memberId : playerIds)
    {
        ClientConnection* mc = GetClient(memberId);
        if (mc && mc->currentRoomId == roomId) joiners.push_back(mc);
    }

    // Only enter the client loading screen after inventory reservation and world creation succeed.
    for (ClientConnection* mc : joiners)
        mc->SendPacket((int)PacketType::GAME_START_NOTICE, nullptr, 0);

    // 모든 멤버에게 SESSION_ASSIGN 송신.
    // 세션 서버 주소는 "그 클라가 실제로 접속해 들어온 서버 IP"를 그대로 돌려준다.
    // 127.0.0.1로 고정하면 다른 PC에서 접속한 클라가 자기 자신에게 붙으려다 실패한다.
    // (같은 PC면 getsockname이 127.0.0.1을 주므로 기존 동작과 동일하다)
    for (ClientConnection* mc : joiners)
    {
        TaggedSessionAssign packet{ {}, biome };   // 사막·화산·성이면 biome까지 보낸다
        SessionAssignData& assign = packet.base;
        assign.sessionId = sessionId;
        assign.mapSeed = mapSeed;
        assign.sessionServerPort = sessionGamePort;
        if (Net::IsLoopbackHost(sessionHost.c_str()))
            ResolveSessionServerIP(mc, assign.sessionServerIP, sizeof(assign.sessionServerIP));
        else
            std::strncpy(assign.sessionServerIP, sessionHost.c_str(), sizeof(assign.sessionServerIP) - 1);

        mc->SendPacket((int)PacketType::SESSION_ASSIGN, &packet, TaggedDungeon(biome) ? sizeof(packet) : sizeof(assign));
        mc->state = ClientConnection::ST_STARTING;
        mc->startingAtMs = NowMs();      // 여기서부터 닉네임이 잠긴다
    }

    // 세션 종료 보고(IPC_SESSION_ENDED)를 받았을 때 어느 방인지 찾기 위해 기록.
    if (room) sessionToRoom[sessionId] = roomId;

    Log::Info("게임 시작: sessionId=%d map=%s seed=%d 인원=%d (배정 %d)",
        sessionId, DungeonName(biome, mapSeed), mapSeed & INT_MAX, (int)playerIds.size(), (int)joiners.size());

    // 방은 곧 비워질 거라 정리는 클라들이 disconnect 할 때 자연스럽게 됨.
    // 여기선 명시적으로 안 지움 (멤버들이 떠나면서 자동 정리).
}

// ============================================================================
//  [시스템] 알림
//
//  채팅과 같은 패킷을 쓰되 채널을 CHAT_SYSTEM으로 보낸다.
//  클라는 이 채널을 발신자 없이 노란색 [시스템] 줄로 그린다.
// ============================================================================

// 이 클라가 접속해 들어온 쪽의 서버 IP를 문자열로 채운다.
// 로컬이면 127.0.0.1, LAN이면 192.168.x.x 가 그대로 나온다.
void LobbyManager::ResolveSessionServerIP(ClientConnection* conn, char* out, int outSize)
{
    if (!out || outSize <= 0) return;
    out[0] = '\0';

    sockaddr_in local{};
    int len = (int)sizeof(local);
    if (conn && conn->socket != INVALID_SOCKET &&
        getsockname(conn->socket, (sockaddr*)&local, &len) == 0)
    {
        char buf[INET_ADDRSTRLEN] = {};
        if (inet_ntop(AF_INET, &local.sin_addr, buf, sizeof(buf)) != nullptr &&
            buf[0] != '\0' && std::strcmp(buf, "0.0.0.0") != 0)
        {
            std::strncpy(out, buf, outSize - 1);
            out[outSize - 1] = '\0';
            return;
        }
    }
    std::strncpy(out, "127.0.0.1", outSize - 1);   // 못 구하면 기존 동작
    out[outSize - 1] = '\0';
}

void LobbyManager::SendSystemToRoom(RoomData* room, const char* text)
{
    if (!room || !text) return;

    ChatMessageData msg{};
    msg.channel = CHAT_SYSTEM;
    msg.senderId = 0;
    msg.senderTeam = TEAM_UNASSIGNED;
    std::strncpy(msg.text, text, sizeof(msg.text) - 1);

    for (int cid : room->memberIds)
    {
        ClientConnection* mc = GetClient(cid);
        if (mc) mc->SendPacket((int)PacketType::CHAT_MESSAGE, &msg, sizeof(msg));
    }
}

void LobbyManager::SendSystemTo(ClientConnection* conn, const char* text)
{
    if (!conn || !text) return;

    ChatMessageData msg{};
    msg.channel = CHAT_SYSTEM;
    msg.senderId = 0;
    msg.senderTeam = TEAM_UNASSIGNED;
    std::strncpy(msg.text, text, sizeof(msg.text) - 1);
    conn->SendPacket((int)PacketType::CHAT_MESSAGE, &msg, sizeof(msg));
}

// ============================================================================
//  핸들러: 준비 토글
//
//  방장은 준비 대상이 아니다(시작 버튼을 가짐).
//  상태가 바뀌면 방 전원에게 ROOM_STATE를 다시 보내 버튼 표시를 맞춘다.
// ============================================================================

void LobbyManager::HandleRoomReady(ClientConnection* conn)
{
    if (conn->currentRoomId == 0) return;
    RoomData* room = GetRoom(conn->currentRoomId);
    if (!room) return;
    if (conn->clientId == room->hostClientId) return;   // 방장은 준비 없음

    bool now = !room->IsReady(conn->clientId);
    room->SetReady(conn->clientId, now);

    char line[MAX_CHAT_TEXT];
    std::snprintf(line, sizeof(line), "%s님이 %s",
        conn->playerName, now ? "준비를 완료했습니다." : "준비를 해제했습니다.");
    SendSystemToRoom(room, line);

    BroadcastRoomState(room);
}

// ============================================================================
//  핸들러: 채팅
//
//  채널
//   CHAT_ALL   : 로비에 로그인한 전원 (방 안이든 밖이든)
//   CHAT_PARTY : 같은 방 멤버만. 방이 없으면 전체로 강등한다.
//
//  이름과 팀은 서버가 채운다. 클라가 보낸 값은 쓰지 않는다(위조 방지).
// ============================================================================

void LobbyManager::HandleChat(ClientConnection* conn, const char* body, int bodySize)
{
    if (bodySize < (int)sizeof(ChatSendRequest)) return;
    if (conn->state == ClientConnection::ST_CONNECTED) return;   // 로그인 전엔 차단

    const ChatSendRequest* req = reinterpret_cast<const ChatSendRequest*>(body);

    // 본문 정리: 널 보장 + 빈 문자열 거부
    char text[MAX_CHAT_TEXT];
    std::memcpy(text, req->text, MAX_CHAT_TEXT);
    text[MAX_CHAT_TEXT - 1] = '\0';
    if (text[0] == '\0') return;

    int channel = req->channel;
    RoomData* room = (conn->currentRoomId != 0) ? GetRoom(conn->currentRoomId) : nullptr;

    // 로비에 팀 채널은 없다. 방이 없으면 파티도 성립하지 않는다.
    if (channel == CHAT_TEAM) channel = CHAT_PARTY;
    if (channel == CHAT_PARTY && room == nullptr) channel = CHAT_ALL;
    if (channel != CHAT_ALL && channel != CHAT_PARTY) channel = CHAT_ALL;

    ChatMessageData msg{};
    msg.channel = channel;
    msg.senderId = conn->clientId;
    msg.senderTeam = room ? room->GetTeam(conn->clientId) : TEAM_UNASSIGNED;
    std::strncpy(msg.senderName, conn->playerName, sizeof(msg.senderName) - 1);
    std::strncpy(msg.text, text, sizeof(msg.text) - 1);

    if (channel == CHAT_PARTY)
    {
        for (int memberId : room->memberIds)
        {
            ClientConnection* mc = GetClient(memberId);
            if (mc) mc->SendPacket((int)PacketType::CHAT_MESSAGE, &msg, sizeof(msg));
        }
        Log::Info("[채팅/파티] room=%d %s: %s", room->roomId, msg.senderName, msg.text);
    }
    else
    {
        for (auto& kv : authenticatedClients)
        {
            if (!kv.second->active) continue;
            kv.second->SendPacket((int)PacketType::CHAT_MESSAGE, &msg, sizeof(msg));
        }
        Log::Info("[채팅/전체] %s: %s", msg.senderName, msg.text);
    }
}

// ============================================================================
//  세션 종료 보고 처리 (Session_Manager → SessionEventReceiver → 여기)
//
//  세션이 끝나면 해당 방은 더 이상 의미가 없다.
//   - 아직 로비에 붙어 있는 멤버는 ST_AUTHENTICATED(로비)로 되돌린다.
//   - 방 자체를 제거한다 (게임 중 방을 유지할 이유가 없음).
//  이미 접속을 끊고 나간 클라는 GetClient가 nullptr을 주므로 자연히 건너뛴다.
// ============================================================================

void LobbyManager::OnSessionEnded(int sessionId, int reason,
    int totalPlayers, int survivors,
    const IpcPlayerResult* results, int resultCount)
{
    std::lock_guard<std::mutex> lk(mtx);

    Log::Info("세션 종료 보고 수신: sid=%d reason=%d 생존=%d/%d",
        sessionId, reason, totalPlayers, survivors);

    // 정산 보고가 안 온 인원을 정리한다 (DB 스레드). 정산 보고는 항상 이 보고보다 먼저 온다.
    economy.EndRun(sessionId);

    // 전적 저장. DB 스레드에 넘기고 즉시 넘어간다(여기서 기다리면 로비가 멈춘다).
    for (int i = 0; i < resultCount; ++i)
    {
        const IpcPlayerResult& r = results[i];
        if (r.playerName[0] == '\0') continue;
        db.RequestPlayRecord(std::string(r.playerName), sessionId,
            r.extracted != 0, r.playSeconds, r.monsterKills, r.playerKills);
    }
    if (resultCount > 0)
        Log::Info("[DB] 전적 %d건 기록 요청 (대기 %zu건)", resultCount, db.PendingCount());

    auto sit = sessionToRoom.find(sessionId);
    if (sit == sessionToRoom.end())
    {
        Log::Warn("알 수 없는 sessionId=%d (이미 정리됨)", sessionId);
        return;
    }

    int roomId = sit->second;
    sessionToRoom.erase(sit);

    RoomData* room = GetRoom(roomId);
    if (!room) return;

    // 인게임 동안 잠가 둔 닉네임을 푼다.
    std::vector<int> endingMembers;
    for (int memberId : room->memberIds) {
        auto member = authenticatedClients.find(memberId);
        if (member != authenticatedClients.end() && member->second->currentRoomId == roomId)
            endingMembers.push_back(memberId);
    }
    ReleaseNameLocks(endingMembers);

    // 멤버 상태 복귀 (남아있는 연결만).
    std::vector<int> members = room->memberIds;
    for (int memberId : members)
    {
        ClientConnection* mc = GetClient(memberId);
        if (!mc || mc->currentRoomId != roomId) continue;
        mc->currentRoomId = 0;
        mc->state = ClientConnection::ST_AUTHENTICATED;
    }

    rooms.erase(roomId);
    Log::Info("방 정리 완료: roomId=%d (세션 %d 종료)", roomId, sessionId);
}

// ============================================================================
//  내부 헬퍼
// ============================================================================

void LobbyManager::OnEconomyFinish(const IpcEconomyFinish& msg)
{
    char token[sizeof(msg.runToken) + 1] = {};
    std::memcpy(token, msg.runToken, sizeof(msg.runToken));

    // 세션이 보낸 값도 검사한다: 없는 아이템·이상한 개수는 버린다
    std::map<int, int> items;
    int n = msg.itemCount < 0 ? 0 : (msg.itemCount > IPC_ECONOMY_ITEMS ? IPC_ECONOMY_ITEMS : msg.itemCount);
    for (int i = 0; i < n; ++i)
    {
        const IpcEconomyItem& it = msg.items[i];
        if (AB::Value(it.hash) > 0 && it.count > 0 && it.count <= 999999)
            items[it.hash] += it.count;
    }
    economy.FinishRun(msg.sessionId, token, msg.clientId, msg.refund != 0, std::move(items));
}

ClientConnection* LobbyManager::GetClient(int clientId)
{
    auto it = authenticatedClients.find(clientId);
    if (it == authenticatedClients.end()) return nullptr;
    if (!it->second->active) return nullptr;       // 끊긴 클라 제외
    return it->second.get();
}

RoomData* LobbyManager::GetRoom(int roomId)
{
    auto it = rooms.find(roomId);
    if (it == rooms.end()) return nullptr;
    return it->second.get();
}

void LobbyManager::RemoveClientFromRoom(int clientId)
{
    ClientConnection* conn = GetClient(clientId);
    if (!conn) return;
    int rid = conn->currentRoomId;
    if (rid == 0) return;

    RoomData* room = GetRoom(rid);
    if (!room) return;
    if (conn->quickMatching) LeaveMatchQueue(clientId);   // 파티 빠른 매칭 중이면 파티 전체 취소

    // 알림 문구는 멤버를 지우기 전에 만들어 둔다.
    char leaveLine[MAX_CHAT_TEXT];
    std::snprintf(leaveLine, sizeof(leaveLine), "%s님이 파티에서 나갔습니다.", conn->playerName);

    room->RemoveMember(clientId);
    conn->currentRoomId = 0;

    if (room->IsEmpty())
    {
        Log::Info("빈 방 삭제: roomId=%d", rid);
        rooms.erase(rid);
    }
    else
    {
        SendSystemToRoom(room, leaveLine);

        if (room->hostClientId == clientId)
        {
            room->PromoteNewHostIfNeeded();
            Log::Info("호스트 변경: roomId=%d → 새 host=%d", rid, room->hostClientId);

            ClientConnection* nh = GetClient(room->hostClientId);
            if (nh)
            {
                char hostLine[MAX_CHAT_TEXT];
                std::snprintf(hostLine, sizeof(hostLine), "%s님이 새 파티장이 되었습니다.", nh->playerName);
                SendSystemToRoom(room, hostLine);
            }
        }
        BroadcastRoomState(room);     // 남은 멤버들에게 갱신된 현황 push
    }
}

// ============================================================================
//  핸들러: ROOM_LEAVE / SELECT_TEAM  +  방 현황 broadcast
// ============================================================================

void LobbyManager::HandleRoomLeave(ClientConnection* conn)
{
    if (conn->currentRoomId == 0) return;

    RemoveClientFromRoom(conn->clientId);                 // 제거 + 남은 멤버에게 ROOM_STATE
    conn->state = ClientConnection::ST_AUTHENTICATED;     // 다시 로비 상태로

    RoomLeaveResult res{};
    res.success = 1;
    conn->SendPacket((int)PacketType::ROOM_LEAVE_RESULT, &res, sizeof(res));
    Log::Info("방 나가기: cid=%d", conn->clientId);
}

void LobbyManager::HandleSelectTeam(ClientConnection* conn, const char* body, int bodySize)
{
    if (conn->currentRoomId == 0) return;
    if (bodySize < (int)sizeof(RoomSelectTeamRequest)) return;
    const RoomSelectTeamRequest* req = reinterpret_cast<const RoomSelectTeamRequest*>(body);

    RoomData* room = GetRoom(conn->currentRoomId);
    if (!room || room->isStarting || room->matchQueued) return;   // 빠른 매칭 대기 중엔 팀 고정

    bool ok = room->SetTeam(conn->clientId, req->teamId);
    if (ok)
        BroadcastRoomState(room);   // 전원에게 갱신된 팀 현황
    // 실패(정원 초과 등)는 무시 → 클라는 다음 ROOM_STATE로 정정됨
}

void LobbyManager::BroadcastRoomState(RoomData* room)
{
    if (!room) return;

    RoomStateWithMap packet{};
    packet.map = room->mapChoice;
    auto& st = packet.base;
    st.roomId = room->roomId;
    st.hostClientId = room->hostClientId;

    int n = 0;
    for (size_t i = 0; i < room->memberIds.size() && n < MAX_SESSION_PLAYERS; ++i)
    {
        int cid = room->memberIds[i];
        RoomMemberEntry& m = st.members[n++];
        m.clientId = cid;
        m.teamId = (i < room->memberTeams.size()) ? room->memberTeams[i] : TEAM_UNASSIGNED;
        m.isHost = (cid == room->hostClientId) ? 1 : 0;
        m.isReady = room->IsReady(cid) ? 1 : 0;
        ClientConnection* mc = GetClient(cid);
        if (mc) std::strncpy(m.playerName, mc->playerName, sizeof(m.playerName) - 1);
    }
    st.memberCount = n;

    for (int cid : room->memberIds)
    {
        ClientConnection* mc = GetClient(cid);
        if (mc) mc->SendPacket((int)PacketType::ROOM_STATE, &packet, sizeof(packet));
    }
}
