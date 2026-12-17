#pragma once
#include "RoomBlueprint.h"
#include <vector>
#include <algorithm>

// Authoritative tile rules. Match CaveLayout.cs exactly, with fixed-point
// gradient noise and no consumption of the BSP or placement random streams.
namespace CaveLayout
{
    const int Unit = 256;
    inline int Fade(int t) { return t*t*(3*Unit-2*t)/(Unit*Unit); }
    inline int Mix(int a, int b, int t) { return a+(b-a)*t/Unit; }

    inline int Gradient(int seed, int x, int z, int u, int v)
    {
        unsigned hash = Blueprints::Hash(seed,x,z);
        if ((hash&1)!=0) u=-u;
        if ((hash&2)!=0) v=-v;
        return (hash&4)!=0 ? u+v/2 : v+u/2;
    }

    inline int Noise(int seed, int x, int z, int period)
    {
        int i=x/period, j=z/period, u=x%period*Unit/period, v=z%period*Unit/period;
        int lo=Mix(Gradient(seed,i,j,u,v),Gradient(seed,i+1,j,u-Unit,v),Fade(u));
        int hi=Mix(Gradient(seed,i,j+1,u,v-Unit),Gradient(seed,i+1,j+1,u-Unit,v-Unit),Fade(u));
        return Mix(lo,hi,Fade(v));
    }

    // Keep the reference axis inside the winding tunnel for navigation signs.
    inline void Tunnel(std::unordered_set<IntVec3>& tiles, int seed, IntVec3 from, IntVec3 bend, IntVec3 to, int width)
    {
        auto Leg = [&](IntVec3 a, IntVec3 b)
        {
            int length=std::abs(a.x-b.x)+std::abs(a.z-b.z);
            int dx=(b.x>a.x)-(b.x<a.x), dz=(b.z>a.z)-(b.z<a.z);
            for(int i=0;i<=length;i++)
            {
                int x=a.x+dx*i,z=a.z+dz*i;
                int span=Noise(seed^0x1753,x,z,9);
                int radius=(std::max)(2,width/2+(span>46?1:span< -48?-1:0));
                int limit=(std::min)(radius-1,(std::min)(i,length-i)/2);
                int shift=std::clamp(Noise(seed^0x3e52,x,z,17)/32,-limit,limit);
                for(int j=shift-radius;j<=shift+radius;j++)
                    tiles.insert(IntVec3(x+(dx==0?j:0),0,z+(dx!=0?j:0)));
            }
        };
        Leg(from,bend);
        Leg(bend,to);
    }

    inline bool Chamber(Room& room,int seed)
    {
        const auto& b=room.bounds;
        int w=b.size.x,h=b.size.z,cx=b.xMin()+w/2,cz=b.zMin()+h/2;
        if((std::min)(w,h)<12)return false;
        std::vector<unsigned char> cells(w*h);
        unsigned variant=Blueprints::Hash(seed^0x5321,b.xMin(),b.zMin());
        bool start=room.type==ROOM_TYPE_START;
        bool island=room.volcanic==VolcanicRoom::Cave && !start && (std::min)(w,h)>=21 && variant%3!=0;
        for(int j=0;j<h;j++)for(int i=0;i<w;i++)
        {
            int x=i+b.xMin(),z=j+b.zMin();
            int u=(2*i+1-w)*128/w,v=(2*j+1-h)*128/h;
            int warp=Noise(seed^0x2374,x,z,12)+Noise(seed^0x7193,x,z,5)/2;
            int radius=std::clamp(113+warp/4,93,136);
            if(start)radius=std::clamp(94+warp/5,78,116);
            // Off-centre rock spines create two ways around the room.
            int p=u-((variant&4)==0?-12:12), q=v+((variant&8)==0?9:-9);
            int spine=(variant&16)==0?p*p*3+q*q:p*p+q*q*3;
            if(room.volcanic==VolcanicRoom::Canyon){
                int across=w>=h?v:u,along=w>=h?u:v;
                int bend=Noise(seed^0x1558,w>=h?x:cx,w>=h?cz:z,15)/4;
                cells[j*w+i]=std::abs(across-bend)<std::clamp(77+warp/4,59,101) && std::abs(along)<124;
            }else{
                if(room.volcanic!=VolcanicRoom::Cave)radius=std::clamp(123+warp/6,109,132);
                cells[j*w+i]=u*u+v*v<=radius*radius && (!island||spine>1764+warp*6);
            }
        }
        // Join each doorway to the open annulus, leaving the island intact.
        for(auto d : room.doorwayFloorTiles)
        {
            int dx=cx-d.x,dz=cz-d.z,steps=(std::max)(1,(std::max)(std::abs(dx),std::abs(dz)));
            int end=room.volcanic==VolcanicRoom::Cave?(steps+1)/2:steps;
            for(int i=0;i<=end;i++)
            {
                int x=d.x+dx*i/steps-b.xMin(),z=d.z+dz*i/steps-b.zMin();
                for(int j=(std::max)(0,z-2);j<=(std::min)(h-1,z+2);j++)
                    for(int k=(std::max)(0,x-2);k<=(std::min)(w-1,x+2);k++)cells[j*w+k]=true;
            }
        }
        // Keep one four-connected component. Revert a chamber to its ordinary
        // blueprint if any doorway would land in a detached pocket.
        int anchor=h/2*w+(room.volcanic==VolcanicRoom::Cave?w*3/4:w/2);
        if(!cells[anchor])return false;
        std::vector<int> queue(w*h);
        int head=0,tail=0;
        auto Visit = [&](int id){if(cells[id]){cells[id]=false;queue[tail++]=id;}};
        Visit(anchor);
        room.floorTiles.clear(); room.blockedTiles.clear();
        room.layoutType=LAYOUT_OPEN;
        while(head<tail)
        {
            int id=queue[head++],x=id%w,z=id/w;
            room.floorTiles.insert(IntVec3(b.xMin()+x,0,b.zMin()+z));
            if(x>0)Visit(id-1);
            if(x+1<w)Visit(id+1);
            if(z>0)Visit(id-w);
            if(z+1<h)Visit(id+w);
        }
        for(auto d : room.doorwayFloorTiles)
            if(!room.floorTiles.count(d))return false;
        for(int z=b.zMin();z<b.zMax();z++)for(int x=b.xMin();x<b.xMax();x++)
        {
            auto t=IntVec3(x,0,z);
            if(!room.floorTiles.count(t))room.blockedTiles.insert(t);
        }
        return true;
    }
}
