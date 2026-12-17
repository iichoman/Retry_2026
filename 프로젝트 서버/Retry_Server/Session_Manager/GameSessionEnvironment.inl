
#include <chrono>
static long long EnvironmentNow(){return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();}
void GameSession::EnvironmentInit(){
 dust={};dust.wait=22.f+float(Env::Hash(mapSeed,27,5)%12);
 environmentTraps.clear();dungeon.environmentChests.clear();dungeon.environmentFurniture=Env::Furniture(dungeon,mapSeed);int id=0;
 for(auto& p:Env::Layout(dungeon,mapSeed)){
  ++id;
  if(p.kind==0||p.kind==3){loot.SpawnEnvironmentChest(*this,(p.kind==3?Env::RewardChestSource:Env::ChestSource)-id,p.position,p.kind==3,mapSeed);dungeon.environmentChests.push_back(p.position);continue;}
  Env::Trap trap;auto& s=trap.view;s.id=id;s.kind=p.kind;s.x=p.position.x;s.y=p.position.y;s.z=p.position.z;s.dx=p.dx;s.dz=p.dz;s.length=p.length;
  s.width=p.kind==2?.8f:p.length;
  environmentTraps.push_back(trap);
 }
}
void GameSession::EnvironmentSync(int cid){
 auto p=GetPlayer(cid);if(!p||!p->conn)return;
 if(dungeon.desert&&dust.path.state&&dust.path.deadline>EnvironmentNow())
    p->conn->SendPacket(Env::Packet,&dust.path,sizeof(dust.path));
 for(auto& trap:environmentTraps)p->conn->SendPacket(Env::Packet,&trap.view,sizeof(Env::State));
 for(auto& s:dungeon.breakables)if(s.hits){
    // Recreate partial chips in their original order. Open sites need only the final record.
    for(int h=s.Open()?s.hits:1;h<=s.hits;h++){
       if(h<s.hits&&!s.blows[h-1].actor)continue;
       Terrain::State state{2,mapSeed,s.kind,s.x,s.z,h,1,s.blows[h-1]};
       p->conn->SendPacket(Terrain::Packet,&state,sizeof(state));
    }
 }
}

// Sample the exposed face, not the inaccessible centre of a wall. The ordinary
// melee/skill predicates still decide direction, reach, height and occlusion.
void GameSession::StrikeTerrain(const Vec3& origin,int power,const std::function<bool(const Vec3&)>& hit,
                               int actor,int style,Vec3 aim,int combo){
 for(auto& s:dungeon.breakables){
    if(s.Open())continue;
    auto p=s.Center(dungeon.worldOffset);
    if(p.DistanceSqXZ(origin)>24*24)continue;
    float x=origin.x-p.x,z=origin.z-p.z;
    float ax=s.HalfX(),az=s.HalfZ();
    if(std::abs(x)<ax && std::abs(z)<az)continue;
    Vec3 contact;
    auto sample=[&](bool faceX){
        float along=faceX?z:x,normal=faceX?x:z;
        float length=(faceX?az:ax)-.08f,depth=faceX?ax:az;
        if(std::abs(normal)<depth)return false;
        float side=std::copysign(depth+.035f,normal);
        float speed=faceX?aim.x:aim.z;
        float at=along;
        if(style!=Terrain::Spin&&style!=Terrain::Drop&&std::abs(speed)>.001f&&normal*speed<0)
            at+=(side-normal)/speed*(faceX?aim.z:aim.x);
        for(float d:{std::clamp(at,-length,length),std::clamp(along,-length,length),0.f,-length,length}){
            contact=p+Vec3(faceX?side:d,0,faceX?d:side);
            if(hit(contact))return true;
        }
        return false;
    };
    if(!sample(true)&&!sample(false))continue;
    // Only validated geometry determines the strike. Never use a client-provided contact position.
    Vec3 direction=style==Terrain::Spin?contact-origin:aim;
    direction.y=0;
    if(direction.LengthSq()<.00001f)direction={-x,0,-z};
    direction=direction*(1.f/std::sqrt(direction.LengthSq()));
    if(style==Terrain::Drop)direction={0,-1,0};
    contact.y+=style==Terrain::Drop?2.55f:combo==2?1.42f:combo==3?.91f:1.16f;
    DamageTerrain(s,power,{actor,style,contact,direction});
 }
}

void GameSession::DamageTerrain(Terrain::Site& s,int power,Terrain::Impact impact){
 if(!gameStarted.load()||s.Open()||power<=0)return;
 s.hits=(std::min)(s.hits+power,s.Strength());
 s.blows[s.hits-1]=impact;
 if(s.Open())dungeon.OpenTerrain(s);
 Terrain::State state{2,mapSeed,s.kind,s.x,s.z,s.hits,0,impact};
 Broadcast(Terrain::Packet,&state,sizeof(state));
 if(s.Open()&&s.kind==Terrain::Seal){
    auto center=dungeon.TileToFloorTop(s.Cell(6,0));
    dungeon.environmentChests.push_back(center);
    int source=Env::RewardChestSource-10000-int(&s-dungeon.breakables.data());
    loot.SpawnEnvironmentChest(*this,source,center,true,mapSeed,true);
 }
}

void GameSession::VisitTerrain(int cid){
 auto& p=*GetPlayer(cid);
 auto& sites=dungeon.breakables;
 for(size_t i=0;i<sites.size();++i){
    auto& s=sites[p.ab.terrainCursor++%sites.size()];
    if(s.Open())continue;
    auto center=s.Center(dungeon.worldOffset);
    auto land=[&](int dx,int dz){
        auto target=center-Vec3(dx*(s.HalfX()+1.45f),0,dz*(s.HalfZ()+1.45f));
        target.y=DungeonGenerator::STAND_Y;
        if(!PositionValidator::IsFloorPosition(dungeon,target))return false;
        p.rotY=dx?90.f*dx:(dz>0?0.f:180.f);
        DebugTeleportTo(cid,target,"breakable terrain");
        p.ab.view.result=0;
        return true;
    };
    if(s.kind==Terrain::Seal?land(s.dx,s.dz):(land(0,1)||land(1,0)||land(0,-1)||land(-1,0)))return;
 }
}
// Periodic ground damage never adds hit stun. Only the authoritative session
// changes health, interrupts extraction, awards drops and broadcasts deaths.
void GameSession::LavaTick(float dt){
 if(!dungeon.volcano)return;
 lavaPulse+=dt;
 if(lavaPulse<.5f)return;
 lavaPulse-=.5f;
 constexpr int damage=8;
 for(auto& kv:players){
    auto& p=*kv.second;
    if(!p.IsActiveInWorld()||!dungeon.LavaContact(p.position))continue;
    p.ApplyPeriodicDamage(damage,false);
    p.ab.idle=0;
    Storm::Damage hit;hit.victimId=p.clientId;hit.hp=p.hp;
    Broadcast(Storm::DamagePacket,&hit,sizeof(hit));ABSync(p.clientId);
    if(!p.hp){
        PlayerDied dead{};dead.victimId=p.clientId;
        Broadcast((int)PacketType::PLAYER_DIED,&dead,sizeof(dead));
    }
 }
 for(auto& kv:worldSim.GetMonsters()){
    auto& m=*kv.second;
    if(m.hp<=0||!dungeon.LavaContact(m.position))continue;
    int before=m.hp;
    bool killed=worldSim.ApplyDamageToMonster(m.id,damage);
    CombatEvent hit{};hit.targetId=-m.id;hit.damage=before-m.hp;hit.targetHpAfter=m.hp;
    Broadcast((int)PacketType::COMBAT_EVENT,&hit,sizeof(hit));
    if(killed){
        MonsterDied dead{};dead.monsterId=m.id;
        Broadcast((int)PacketType::MONSTER_DIED,&dead,sizeof(dead));
        OnMonsterKilled(m.id,0);
    }
 }
}

void GameSession::DustTick(float dt,long long now){
 if(!dungeon.desert)return;
 auto& path=dust.path;
 if(!path.state){
    dust.wait-=dt;
    if(dust.wait>0)return;
    // Pick an active vicinity once. Wind then moves in a straight line and
    // never tracks a player. Prefer paths that cross actual floor tiles.
    PlayerEntity* anchor=nullptr;
    unsigned best=0;
    for(auto& kv:players){
        auto& p=*kv.second;
        if(!p.IsActiveInWorld())continue;
        auto score=Env::Hash(mapSeed^0x5168,path.serial,p.clientId);
        if(!anchor||score>best||(score==best&&p.clientId<anchor->clientId)){anchor=&p;best=score;}
    }
    if(!anchor){dust.wait=1;return;}
    static const Vec3 winds[]={{1,0,0},{.8f,0,.6f},{0,0,1},{-.6f,0,.8f},{-1,0,0},{-.8f,0,-.6f},{0,0,-1},{.6f,0,-.8f}};
    Vec3 dir;int most=-1;
    for(int j=0;j<8;j++){
        auto v=winds[(best+j)%8];int count=0;
        for(int d=-24;d<=24;d+=3){
            auto t=dungeon.WorldToTile(anchor->position+v*float(d));t.y=0;
            if(dungeon.IsFloorTile(t))++count;
        }
        if(count>most){most=count;dir=v;}
    }
    path.kind=Env::Sandstorm;path.id=1;path.state=1;++path.serial;
    path.x=anchor->position.x-dir.x*24;path.z=anchor->position.z-dir.z*24;
    path.dx=dir.x;path.dz=dir.z;path.length=48;path.width=12+float(best%4);
    path.deadline=now+Env::Dust::Lifetime;
    dust.nextPulse=now+2000;
    Broadcast(Env::Packet,&path,sizeof(path));
 }
 Vec3 center;float radius=0;
 if(!dust.Sample(now,center,radius)){
    if(now>=path.deadline){
        path.state=0;
        dust.wait=32.f+float(Env::Hash(mapSeed,351,path.serial)%27);
    }
    return;
 }
 if(now<dust.nextPulse)return;
 dust.nextPulse=now+1000;
 for(auto& kv:players){
    auto& p=*kv.second;
    if(!p.IsActiveInWorld()||center.DistanceSqXZ(p.position)>radius*radius)continue;
    p.ApplyPeriodicDamage(Env::Dust::Damage,false);
    p.ab.idle=0;
    Storm::Damage hit;hit.victimId=p.clientId;hit.hp=p.hp;
    Broadcast(Storm::DamagePacket,&hit,sizeof(hit));ABSync(p.clientId);
    if(!p.hp){
        FinishEconomy(p.clientId,false);PlayerDied dead{};dead.victimId=p.clientId;
        Broadcast((int)PacketType::PLAYER_DIED,&dead,sizeof(dead));
    }
 }
}

void GameSession::EnvironmentTick(float dt){
 LavaTick(dt);
 auto now=EnvironmentNow();
 DustTick(dt,now);
 for(auto& trap:environmentTraps){auto& s=trap.view;
  const bool ice=s.kind==Env::Icicle;
  if(s.kind==Env::Snowman||(ice&&s.state==3))continue;
  trap.timer-=dt;
  if(s.state==0){bool trigger=false;for(auto& kv:players){auto& p=*kv.second;if(p.hp>0&&!p.extracted&&Env::OnPlate(s,p.position))trigger=true;}
   // A patrol cannot spend a one-shot trap before players arrive.
   if(!ice)for(auto& kv:worldSim.GetMonsters()){auto& m=*kv.second;if(m.hp>0&&Env::OnPlate(s,m.position))trigger=true;}
   if(!trigger)continue;
   int warningMs=ice?Env::IceWarningMs:(s.kind==1?1000:250);
   s.state=1;trap.timer=warningMs*.001f;s.deadline=now+warningMs;++s.serial;trap.hit.clear();Broadcast(Env::Packet,&s,sizeof(s));continue;}
  if(s.state==1&&trap.timer<=.00001f){s.state=2;trap.timer=Env::ActiveDuration(s);s.deadline=now+(ice?Env::IceFallMs:(long long)(trap.timer*1000));++s.serial;Broadcast(Env::Packet,&s,sizeof(s));}
  if(s.state==2){
   if(ice&&trap.timer>.00001f)continue;
   const int baseDamage=ice?Env::IceDamage:(s.kind==1?18:12);
   auto inShot=[&](const Vec3& pos){if(!Env::Inside(s,pos))return false;if(s.kind!=2)return true;float along=(pos.x-s.x)*s.dx+(pos.z-s.z)*s.dz;float front=s.length+.4f-(Env::ActiveDuration(s)-trap.timer)*Env::ArrowSpeed;return along>=front-.5f&&along<=front+dt*Env::ArrowSpeed+.5f;};
   for(auto& kv:players){auto& p=*kv.second;if(p.hp<=0||p.extracted||!inShot(p.position)||!trap.hit.insert(p.clientId).second)continue;
    int damage=baseDamage;if(p.ab.shield>0)damage=(int)(damage*(1-p.ab.shieldReduction));p.InterruptExtractionOnDamage(damage);p.hp=(std::max)(0,p.hp-damage);p.ab.idle=0;ABSync(p.clientId);
    MonsterAttackEvent hit{};hit.monsterId=0;hit.victimClientId=p.clientId;hit.damage=damage;hit.victimHpAfter=p.hp;Broadcast((int)PacketType::MONSTER_ATTACK_EVENT,&hit,sizeof(hit));
    if(p.hp==0){PlayerDied death{};death.victimId=p.clientId;death.killerId=0;Broadcast((int)PacketType::PLAYER_DIED,&death,sizeof(death));}
   }
   for(auto& kv:worldSim.GetMonsters()){
    auto& m=*kv.second;
    if(m.hp<=0||!inShot(m.position)||!trap.hit.insert(-m.id).second)continue;
    int before=m.hp;
    bool killed=worldSim.ApplyDamageToMonster(m.id,baseDamage);
    // Monster movement snapshots do not carry HP. Send the same hit and death updates as combat.
    if(m.hp<before){
     CombatEvent hit{};hit.targetId=-m.id;hit.damage=before-m.hp;hit.targetHpAfter=m.hp;
     Broadcast((int)PacketType::COMBAT_EVENT,&hit,sizeof(hit));
    }
    if(killed){
     MonsterDied death{};death.monsterId=m.id;
     Broadcast((int)PacketType::MONSTER_DIED,&death,sizeof(death));
     OnMonsterKilled(m.id,0);
    }
   }
   if(ice||trap.timer<=0){
    s.state=3;
    trap.timer=ice?0.f:4.f;
    s.deadline=ice?0:now+4000;
    ++s.serial;
    Broadcast(Env::Packet,&s,sizeof(s));
   }
  }else if(s.state==3&&trap.timer<=0){s.state=0;s.deadline=0;++s.serial;Broadcast(Env::Packet,&s,sizeof(s));}
 }
}
