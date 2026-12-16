#pragma once
#include "Dungeon/DungeonGenerator.h"
#include "../Common/EconomyStore.h"
#include "WorldSimulation.h"
#include "InterestManagement.h"
#include "CombatResolver.h"
#include "ProjectileSystem.h"
#include "LootSystem.h"
#include "EnvironmentSystem.h"
#include "SkillSystem.h"

#include <atomic>
#include <memory>
#include <mutex>
#include <thread>
#include <functional>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

class PlayerEntity;
class SessionClientConnection;
class LobbyReporter;

// ============================================================================
//  GameSession
//
//  단일 매치 1개를 관리. 30명까지의 플레이어가 1개의 던전에서 게임.
//
//  3단계 (현재): 골격
//   - IPC로 전달받은 멤버 명단(allowedPlayerIds) 보관
//   - 클라가 인증 시도하면 명단에 있는지 확인 (AuthClient에서)
//   - AttachClient: 인증된 클라가 PlayerEntity로 합류
//   - 50ms 틱 루프 (TickLoop)
//   - PLAYER_INPUT 받으면 PlayerEntity.position 갱신
//   - 매 틱 모든 플레이어에게 PLAYER_MOVE 브로드캐스트 (시야 처리 없이)
//
//  5단계 이후: 던전, 시야, 전투, 몬스터 추가
// ============================================================================

class GameSession
{
    // InterestManagement/CombatResolver가 private 멤버 직접 access 필요
    friend class InterestManagement;
    friend class CombatResolver;
    friend class ProjectileSystem;
    friend class LootSystem;
    friend struct ABIntegrationTests;

public:
    int                         sessionId;
    int                         hostClientId;
    int                         mapSeed;

    GameSession(int sid, int hid, int seed,
        const std::vector<int>& allowedPlayerIds,
        const std::vector<int>& playerTeams,
        const std::vector<std::string>& playerNames,
        LobbyReporter* reporter = nullptr, const std::vector<int>& dbPlayerIds = {},
        const std::filesystem::path& economyRoot = {}, int biome = 0);
    ~GameSession();

    void ABCommand(int clientId,const char* body,int size);
    void ABSync(int clientId, bool inventoryChanged = false);
    void ABTick(float dt);
    void ABOnHit(int source,int target,int actualDamage,bool elemental = true,const AB::HitTraits* traits = nullptr);
    bool Start();
    void Stop();

    bool IsAllowedPlayer(int clientId) const;

    // 세션이 끝났는지 (SESSION_ENDED 송신 완료). SessionRegistry 회수 스레드가 확인.
    bool IsFinished() const { return sessionEndSignaled.load(); }

    // LootSystem이 플레이어를 조회할 때 사용 (mtx 잠긴 상태에서만 호출).
    PlayerEntity* GetPlayerForLoot(int clientId) { return GetPlayer(clientId); }

    // 피아식별. 같은 팀이면 true → 공격이 통하지 않는다.
    // 둘 중 하나라도 팀 미배정(-1)이면 적으로 취급해 공격을 허용한다.
    bool IsSameTeam(int clientA, int clientB) const
    {
        if (clientA == clientB) return true;
        auto a = playerTeamMap.find(clientA);
        auto b = playerTeamMap.find(clientB);
        if (a == playerTeamMap.end() || b == playerTeamMap.end()) return false;
        if (a->second < 0 || b->second < 0) return false;
        return a->second == b->second;
    }

    // 몬스터 사망 시 전리품 생성 (CombatResolver/ProjectileSystem이 호출).
    void OnMonsterKilled(int monsterId, int killerClientId);
    // 플레이어 처치 집계. CombatResolver/ProjectileSystem이 PLAYER_DIED와 함께 호출.
    void AddPlayerKill(int killerClientId, int victimClientId);
    void AttachClient(int clientId, SessionClientConnection* conn);
    void DetachClient(int clientId);
    void HandlePacket(int clientId, int packetType, const char* body, int bodySize);

    // 시야 무관 broadcast (전체 attached 클라). MONSTER_ATTACK_EVENT, PLAYER_DIED 등에 사용.
    void Broadcast(int packetType, const void* body, int size, int exceptClientId = 0);

private:
    std::vector<Skills::Wave> skillWaves;
    void SkillCommand(int cid,const char* body,int size);
    void SkillTick(float dt);
    void SkillSync(int cid);
    void SkillEvent(PlayerEntity& player,int phase);
    bool SkillDamage(int source,int target,const Skills::Payload& payload,bool parry);
    float stormElapsed=0,stormPulse=1,stormRadius=0,stormX=0,stormZ=0;
    void StormInit();
    void StormTick(float dt);
    std::vector<Env::Trap> environmentTraps;
    void EnvironmentInit();
    float lavaPulse=0;
    Env::Dust dust;
    void DustTick(float dt,long long now);
    void LavaTick(float dt);
    void EnvironmentTick(float dt);
    void EnvironmentSync(int clientId);
    void StrikeTerrain(const Vec3& origin,int power,const std::function<bool(const Vec3&)>& hit,
                       int actor,int style,Vec3 aim,int combo=1);
    void DamageTerrain(Terrain::Site& site,int power,Terrain::Impact impact={});
    void VisitTerrain(int cid);
    // Run only at a validated attack impact. Decorations never award XP or trigger on-hit effects.
    template<class Hit> void BreakSnowmen(Hit hit) {
        if (!dungeon.snowCave) return;
        for (auto& item : environmentTraps) {
            auto& s=item.view;
            if (s.kind!=Env::Snowman || s.state!=0 || !hit(Vec3(s.x,s.y,s.z))) continue;
            s.state=3;
            ++s.serial;
            Broadcast(Env::Packet,&s,sizeof(s));
        }
    }
    std::unordered_map<int, std::unique_ptr<PlayerEntity>> disconnectedPlayers;
    std::unordered_set<int> abInitialGrants, abRewardedMonsters, rewardedPlayerDeaths;
    std::unordered_set<int>                                    allowedPlayers;
    std::unordered_map<int,std::string> economyKeys;
    const std::filesystem::path economyRoot;
    std::unordered_map<int,Economy::Grant> economyGrants;
    std::unordered_set<int> economyFinished;
    std::string economyRun;
    bool FinishEconomy(int clientId,bool extracted);
    std::unordered_map<int, int>                               playerTeamMap;   // clientId → 로비 선택 팀(0..MAX_TEAMS-1)
    std::unordered_map<int, std::string>                       playerNameMap;   // clientId → 표시 이름(채팅/시야)
    mutable std::recursive_mutex                               mtx;
    std::unordered_map<int, std::unique_ptr<PlayerEntity>>     players;

    DungeonGenerator                                           dungeon;
    WorldSimulation                                            worldSim;

    // 6단계 신규: 시야 처리 (ViewList Phase 1).
    InterestManagement                                         im;

    // 7단계 신규: 플레이어 공격 처리.
    CombatResolver                                             cr;

    // 전투 신규: 원거리 투사체(활/총) 관리.
    ProjectileSystem                                          projSystem;

    // 아이템 신규: 서버 권위 전리품 + 인벤토리.
    LootSystem                                                loot;

    std::atomic_bool                                           running;
    std::thread                                                tickThread;

    // ── 동시 입장 배리어 ──────────────────────────────────────
    // 클라마다 던전 생성 시간이 달라서 먼저 들어온 사람만 시간이 흐르고
    // 몬스터에게 먼저 맞는다. 전원이 붙을 때까지 시뮬레이션을 멈추고,
    // 다 모이면 SESSION_START_GAME을 한꺼번에 보내 같이 시작한다.
    std::atomic_bool                                           gameStarted{ false };
    double                                                     preStartElapsed{ 0.0 };
    static constexpr double                                    START_TIMEOUT_SEC = 20.0;

    // mtx 잠긴 상태에서 호출. 전원 입장(또는 타임아웃)이면 시작 신호를 보낸다.
    void TryStartGame(bool force = false);

    void TickLoop();
    void TickStep(float dt);

    std::atomic_bool                                           sessionEndSignaled{ false };
    LobbyReporter* reporter;

    void HandlePlayerInput(int clientId, const char* body, int bodySize, float dt);
    void HandlePlayerAttack(int clientId, const char* body, int bodySize);
    void HandleExtraction(int clientId, const char* body, int bodySize);
    void HandleItemPickup(int clientId, const char* body, int bodySize);
    // 채팅. PARTY=세션 전원, TEAM=같은 팀.
    void HandleChat(int clientId, const char* body, int bodySize);

    // [디버그 치트] 탈출 방 근처로 이동. 배포 시 이 선언과 구현 삭제.
    void HandleDebugTeleportExit(int clientId);
    void HandleDebugTeleportBoss(int clientId);
    bool RoomCenterStandPos(int roomId, Vec3& out) const;
    void DebugTeleportTo(int clientId, const Vec3& dest, const char* label);
    PlayerEntity* GetPlayer(int clientId);

    // 매 틱: 탈출 방 안 체류 시간 누적 (방 밖이면 0 리셋). mtx 잠긴 상태에서 호출.
    void UpdateExtractionHold(float dt);
    // 월드에 남은 인원(생존+미탈출)이 0이면 SESSION_ENDED broadcast. 1회만 발생.
    void CheckSessionEnd();
};
