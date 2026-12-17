#pragma once
#include "DungeonTypes.h"

// Keep integer footprints in sync with BreakableLayout.cs. The anchor for a cave
// is the last accessible cell before the seal. Ruins use the column base corner.
namespace Terrain {
constexpr int Packet=207, Seal=1, Column=2, Relief=3;
enum Strike { Light, Wave, Arc, Spin, Drop, Heavy };
struct Impact {
    int actor=0, style=Light;
    Vec3 point{}, direction{};
};
struct Site {
    int kind, x,z, dx,dz, owner=-1, hits=0;
    Impact blows[4]{};
    int Strength() const { return kind==Relief ? 4 : 3; }
    bool Open() const { return hits>=Strength(); }
    bool Contains(const IntVec3& t) const {
        if(kind!=Seal)return t.x>=x-dx&&t.x<x+dx&&t.z>=z-dz&&t.z<z+dz;
        int depth=(t.x-x)*dx+(t.z-z)*dz;
        return depth>=1&&depth<=2&&std::abs((t.x-x)*dz-(t.z-z)*dx)<=1;
    }
    IntVec3 Cell(int depth,int side) const {return {x+dx*depth-dz*side,0,z+dz*depth+dx*side};}
    Vec3 Center(const IntVec3& offset) const {
        return {float(x+offset.x)+(kind==Seal?.5f+1.5f*dx:0.f),1,
                float(z+offset.z)+(kind==Seal?.5f+1.5f*dz:0.f)};
    }
    float HalfX() const {return kind==Seal ? (dx ? 1.f:1.5f) : float(dx);}
    float HalfZ() const {return kind==Seal ? (dz ? 1.f:1.5f) : float(dz);}
    template<class F> void Cells(F fn) const {
        if(kind!=Seal){
            for(int i=x-dx;i<x+dx;i++)for(int j=z-dz;j<z+dz;j++)fn(IntVec3(i,0,j));
            return;
        }
        constexpr int widths[]={0,1,1,2,3,3,3,3,2,1};
        for(int i=1;i<=9;i++)for(int j=-widths[i];j<=widths[i];j++)fn(Cell(i,j));
    }
};
struct State { int version, seed, kind, x,z, hits, snapshot; Impact blow; };
static_assert(sizeof(State)==60);
}
