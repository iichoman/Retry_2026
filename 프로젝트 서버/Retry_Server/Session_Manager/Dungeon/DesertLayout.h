#pragma once
#include "RoomBlueprint.h"
#include "BreakableTerrain.h"
#include <algorithm>

// Integer XZ rules shared with DesertLayout.cs. Skylines and sand relief are visual only.
namespace DesertLayout
{
    constexpr int Rooms=27, Leaf=58, Size=46, Width=10;
    inline void OpenLinks(const std::vector<Room>& rooms, std::vector<Corridor>& corridors)
    {
        for (auto& c : corridors)
        {
            if(c.connectedRoomIds.size()!=2) continue;
            const Room *a=nullptr, *b=nullptr;
            for(auto& r:rooms) if(r.type==ROOM_TYPE_NORMAL) {
                if(r.id==c.connectedRoomIds[0]) a=&r;
                if(r.id==c.connectedRoomIds[1]) b=&r;
            }
            if(!a || !b) continue;
            auto x=a->bounds, y=b->bounds;
            // Open only an existing connection. Preserve room IDs and the portal graph.
            int x0=(std::max)(x.xMin(),y.xMin()), x1=(std::min)(x.xMax(),y.xMax());
            int z0=(std::max)(x.zMin(),y.zMin()), z1=(std::min)(x.zMax(),y.zMax());
            if(x0>=x1 && x0-x1<=26 && z1-z0>=19) {std::swap(x0,x1); z0+=2; z1-=2;}
            else if(z0>=z1 && z0-z1<=26 && x1-x0>=19) {std::swap(z0,z1); x0+=2; x1-=2;}
            else continue;
            for(int i=x0;i<x1;i++)for(int j=z0;j<z1;j++) c.floorTiles.insert(IntVec3(i,0,j));
        }
    }
    inline void Court(Room& r,int seed,const std::vector<Corridor>& corridors,
                      std::vector<Terrain::Site>* sites=nullptr)
    {
        auto b=r.bounds;
        r.floorTiles.clear(); r.blockedTiles.clear(); r.layoutType=LAYOUT_OPEN;
        for(int x=b.xMin();x<b.xMax();x++)for(int z=b.zMin();z<b.zMax();z++)
            r.floorTiles.insert(IntVec3(x,0,z));
        auto h=Blueprints::Hash(seed^0x54555251,b.xMin(),b.zMin());
        bool turn=b.size.x>b.size.z || (b.size.x==b.size.z && (h&1));
        int halfW=(turn?b.size.z:b.size.x)/2, halfD=(turn?b.size.x:b.size.z)/2;
        bool special=r.type!=ROOM_TYPE_NORMAL && r.type!=ROOM_TYPE_START;
        int lane=special ? halfW-5 : 6+int((h>>1)%3);
        unsigned selected=0;
        auto place=[&](int u,int v,int w,int d) {
            if(std::abs(u)+w>halfW-2 || std::abs(v)+d>halfD-2) return;
            int cx=b.xMin()+b.size.x/2+(turn?v:u), cz=b.zMin()+b.size.z/2+(turn?u:v);
            int dx=turn?d:w, dz=turn?w:d;
            for(int x=cx-dx;x<cx+dx;x++)for(int z=cz-dz;z<cz+dz;z++){
                IntVec3 t(x,0,z);
                if(!r.floorTiles.count(t))return;
                for(auto& c:corridors)if(c.floorTiles.count(t)) return;
            }
            for(int x=cx-dx;x<cx+dx;x++)for(int z=cz-dz;z<cz+dz;z++){
                IntVec3 t(x,0,z);r.floorTiles.erase(t); r.blockedTiles.insert(t);
            }
            unsigned bit=w+d>2 ? 4u : (u<0?1u:2u);
            if(sites && !special && !(selected&bit)) {
                sites->push_back({bit==4?Terrain::Relief:Terrain::Column,cx,cz,dx,dz});
                selected|=bit;
            }
        };
        if(lane<5)return;
        for(int side:{-1,1}){
            for(int v=4;v<=halfD-3;v+=8)for(int sign:{-1,1})place(side*lane,v*sign,1,1);
            if(!special){
                int s=(h&16)?side:-side;
                place(side*4,s*8,3,1);
                place(side*(halfW-4),-s*5,1,3);
                if(halfW>=20) for(int v:{-12,12})place(side*(halfW-5),v,1,1);
            }
        }
    }
}
