#pragma once
#include "CaveLayout.h"
#include <queue>

// Mirrored by LavaField.cs. Shared vertices, fixed-point gradient noise and one
// SW/NE triangle diagonal keep the client collider and server contact test aligned.
namespace VolcanicFloor {
// Mirror VolcanoLayout.cs without consuming random numbers from BSP generation.
inline void Assign(std::vector<Room>& rooms,int seed) {
    std::vector<Room*> pool;
    for(auto& r:rooms)if(r.type==ROOM_TYPE_NORMAL)pool.push_back(&r);
    int n=int(pool.size());
    auto rank=[&](const Room* r,VolcanicRoom kind){
        auto b=r->bounds;int w=b.size.x,h=b.size.z;
        int jitter=Blueprints::Hash(seed^(int(kind)*0x319d),b.xMin(),b.zMin())%31;
        return jitter+(kind==VolcanicRoom::Canyon?std::abs(w-h):std::min(w,h));
    };
    auto take=[&](VolcanicRoom kind,int count){
        std::sort(pool.begin(),pool.end(),[&](const Room* a,const Room* b){
            int x=rank(a,kind),y=rank(b,kind);
            return x!=y ? x>y : a->id<b->id;
        });
        for(int j=0;j<count;j++)pool[j]->volcanic=kind;
        pool.erase(pool.begin(),pool.begin()+count);
    };
    take(VolcanicRoom::Island,(n+5)/10);
    take(VolcanicRoom::Canyon,(n+2)/5);
    take(VolcanicRoom::Caldera,(n+2)/4);
}

inline int Depth(const Room& r,int seed,int x,int z) {
    auto b=r.bounds;int w=b.size.x,h=b.size.z;
    int u=(2*(x-b.xMin())-w)*128/w,v=(2*(z-b.zMin())-h)*128/h;
    int rough=CaveLayout::Noise(seed^0x6423,x,z,9)/6+CaveLayout::Noise(seed^0x229,x,z,4)/10;
    if(r.volcanic==VolcanicRoom::Island)return (u*u+v*v-2850)/115+rough;
    if(r.volcanic==VolcanicRoom::Canyon){
        int bend=CaveLayout::Noise(seed^0x1558,w>=h?x:b.xMin()+w/2,w>=h?b.zMin()+h/2:z,15)/4;
        return (std::abs((w>=h?v:u)-bend)-31)*2+rough;
    }
    int side=Blueprints::Hash(seed^0x31a2,b.xMin(),b.zMin())&3;
    int across=side<2?u:v,along=side<2?v:u;
    return (side%2==0?across:-across)-29-along*along/310+rough;
}

inline void Generate(DungeonGenerator& g,int seed) {
    int n=g.mapSize,s=n+3;
    auto index=[s](int x,int z){return (z+1)*s+x+1;};
    auto& depth=g.meltDepth;
    depth.assign(s*s,0);
    std::vector<unsigned char> floor(s*s),edges(s*s),allowed(s*s);
    for(int z=0;z<n;z++)for(int x=0;x<n;x++)floor[index(x,z)]=g.IsFloorTile({x,0,z});
    for(const auto& r:g.rooms)if(r.type==ROOM_TYPE_NORMAL)
        for(auto t:r.floorTiles){
            int i=index(t.x,t.z);
            allowed[i]=allowed[i+1]=allowed[i+s]=allowed[i+s+1]=1;
        }
    for(int z=0;z<=n;z++)for(int x=0;x<=n;x++){
        int i=index(x,z);
        if(floor[i]&&floor[i-1]&&floor[i-s]&&floor[i-s-1])
            edges[i]=(unsigned char)std::min(8,1+std::min(edges[i-1],edges[i-s]));
    }
    for(int z=n;z>=0;z--)for(int x=n;x>=0;x--){
        int i=index(x,z);
        int d=edges[i]=(unsigned char)std::min(int(edges[i]),1+std::min(edges[i+1],edges[i+s]));
        if(!allowed[i]||d>6)continue;
        int ridge=CaveLayout::Noise(seed^0x54fa,x,z,14)+CaveLayout::Noise(seed^0x31b,x,z,5)/3;
        depth[i]=(unsigned char)std::clamp(44+ridge/2-d*16,0,46);
    }
    auto clear=[&](int i,int r){
        for(int z=-r;z<=1+r;z++)for(int x=-r;x<=1+r;x++)depth[i+z*s+x]=0;
    };
    // The bitmaps already contain a complete ceiling. Cut just the sky above
    // the new courts, keeping tunnel mouths and the breakable seals covered.
    for(const auto& r:g.rooms)if(r.volcanic!=VolcanicRoom::Cave){
        auto b=r.bounds;
        for(auto t:r.floorTiles)g.ceilingTiles.Erase({t.x,g.mapHeight,t.z});
        for(int z=b.zMin();z<=b.zMax();z++)for(int x=b.xMin();x<=b.xMax();x++){
            int i=index(x,z);
            if(!allowed[i])continue;
            depth[i]=(unsigned char)std::clamp(std::max(Depth(r,seed,x,z),int(depth[i])),0,46);
        }
        for(auto t:r.doorwayFloorTiles){
            if(r.volcanic!=VolcanicRoom::Island)continue;
            int dx=b.xMin()+b.size.x/2-t.x,dz=b.zMin()+b.size.z/2-t.z;
            int len=std::max(1,std::max(std::abs(dx),std::abs(dz)));
            for(int j=0;j<=len;j++)clear(index(t.x+dx*j/len,t.z+dz*j/len),2);
        }
    }
    auto cover=[&](IntVec3 t){
        for(int j=-2;j<=2;j++)for(int i=-2;i<=2;i++)
            if(g.IsFloorTile({t.x+i,0,t.z+j}))g.ceilingTiles.Insert({t.x+i,g.mapHeight,t.z+j});
    };
    for(const auto& r:g.rooms)if(r.volcanic!=VolcanicRoom::Cave)
        for(auto t:r.doorwayFloorTiles)cover(t);
    for(const auto& c:g.corridors)for(auto t:c.floorTiles)clear(index(t.x,t.z),0);
    for(const auto& r:g.rooms){
        if(r.type!=ROOM_TYPE_NORMAL)for(auto t:r.floorTiles)clear(index(t.x,t.z),0);
        for(auto t:r.doorwayFloorTiles)clear(index(t.x,t.z),2);
    }
    for(auto& site:g.breakables)for(int d=-4;d<=0;d++){
        auto t=site.Cell(d,0);clear(index(t.x,t.z),2);
        if(d>=-1)cover(t);
    }
    const int dirs[]={1,-1,s,-s};
    std::vector<int> parent(s*s);
    std::vector<unsigned char> seen(s*s);
    std::queue<int> q;
    int start=int(std::find(floor.begin(),floor.end(),1)-floor.begin());
    if(start==s*s)return;
    parent[start]=start;q.push(start);
    while(!q.empty()){
        int i=q.front();q.pop();
        for(auto delta:dirs)if(floor[i+delta]&&!parent[i+delta]){parent[i+delta]=i;q.push(i+delta);}
    }
    auto wet=[&](int i){return depth[i]>22||depth[i+1]>22||depth[i+s]>22||depth[i+s+1]>22;};
    auto visit=[&](int i){if(floor[i]&&!seen[i]&&!wet(i)){seen[i]=1;q.push(i);}};
    if(wet(start))clear(start,0);
    visit(start);
    for(int t=0;t<s*s;t++){
        while(!q.empty()){int i=q.front();q.pop();for(int delta:dirs)visit(i+delta);}
        if(!floor[t]||seen[t]||!parent[t]||wet(t))continue;
        for(int i=t;!seen[i];i=parent[i]){
            if(wet(i))clear(i,1);
            visit(i);
        }
        // Clearing a shoreline can expose a dry cell across a thin wall earlier in raster order.
        t=-1;
    }
}
}


namespace CastleLayout {
inline void Hall(Room& r){
    auto b=r.bounds;
    int w=b.size.x,h=b.size.z;
    bool alongZ=h>=w;
    int length=std::max(w,h),width=std::min(w,h);
    int cut=std::min(6,width/5),bays=std::max(1,(length-6)/8);
    r.layoutType=LAYOUT_OPEN;r.floorTiles.clear();r.blockedTiles.clear();
    for(int j=0;j<h;j++)for(int i=0;i<w;i++){
        int u=alongZ?i:j,v=alongZ?j:i;
        int side=std::min(u,width-u-1);
        bool solid=side+std::min(v,length-v-1)<cut;
        if(width>=18&&side>=width/4&&side<width/4+2)
            for(int k=1;k<=bays;k++)if(std::abs(2*v+1-2*(k*length/(bays+1)))<2)solid=true;
        IntVec3 t(b.xMin()+i,0,b.zMin()+j);
        if(solid)for(auto door:r.doorwayFloorTiles)
            if(std::abs(t.x-door.x)+std::abs(t.z-door.z)<cut+3){solid=false;break;}
        if(solid)r.blockedTiles.insert(t);else r.floorTiles.insert(t);
    }
}
}
