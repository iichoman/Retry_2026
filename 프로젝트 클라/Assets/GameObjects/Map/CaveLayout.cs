using System.Collections.Generic;
using UnityEngine;

// Authoritative tile rules. Match CaveLayout.h exactly, with fixed-point
// gradient noise and no consumption of the BSP or placement random streams.
public static class CaveLayout
{
    const int Unit = 256;
    static int Fade(int t) => t*t*(3*Unit-2*t)/(Unit*Unit);
    static int Mix(int a, int b, int t) => a+(b-a)*t/Unit;

    static int Gradient(int seed, int x, int z, int u, int v)
    {
        uint hash = DungeonSetDressing.Hash(seed,x,z);
        if ((hash&1)!=0) u=-u;
        if ((hash&2)!=0) v=-v;
        return (hash&4)!=0 ? u+v/2 : v+u/2;
    }

    internal static int Noise(int seed, int x, int z, int period)
    {
        int i=x/period, j=z/period, u=x%period*Unit/period, v=z%period*Unit/period;
        int lo=Mix(Gradient(seed,i,j,u,v),Gradient(seed,i+1,j,u-Unit,v),Fade(u));
        int hi=Mix(Gradient(seed,i,j+1,u,v-Unit),Gradient(seed,i+1,j+1,u-Unit,v-Unit),Fade(u));
        return Mix(lo,hi,Fade(v));
    }

    // Keep the reference axis inside the winding tunnel for navigation signs.
    public static void Tunnel(HashSet<Vector3Int> tiles, int seed, Vector3Int from, Vector3Int bend, Vector3Int to, int width)
    {
        void Leg(Vector3Int a, Vector3Int b)
        {
            int length=Mathf.Abs(a.x-b.x)+Mathf.Abs(a.z-b.z);
            int dx=b.x.CompareTo(a.x), dz=b.z.CompareTo(a.z);
            for(int i=0;i<=length;i++)
            {
                int x=a.x+dx*i,z=a.z+dz*i;
                int span=Noise(seed^0x1753,x,z,9);
                int radius=Mathf.Max(2,width/2+(span>46?1:span< -48?-1:0));
                int limit=Mathf.Min(radius-1,Mathf.Min(i,length-i)/2);
                int shift=Mathf.Clamp(Noise(seed^0x3e52,x,z,17)/32,-limit,limit);
                for(int j=shift-radius;j<=shift+radius;j++)
                    tiles.Add(new Vector3Int(x+(dx==0?j:0),0,z+(dx!=0?j:0)));
            }
        }
        Leg(from,bend);
        Leg(bend,to);
    }

    public static bool Chamber(Room room,int seed)
    {
        var b=room.bounds;
        int w=b.size.x,h=b.size.z,cx=b.xMin+w/2,cz=b.zMin+h/2;
        if(Mathf.Min(w,h)<12)return false;
        var cells=new bool[w*h];
        uint variant=DungeonSetDressing.Hash(seed^0x5321,b.xMin,b.zMin);
        bool start=room.type==RoomType.Start;
        bool island=room.volcanic==VolcanicRoom.Cave && !start && Mathf.Min(w,h)>=21 && variant%3!=0;
        for(int j=0;j<h;j++)for(int i=0;i<w;i++)
        {
            int x=i+b.xMin,z=j+b.zMin;
            int u=(2*i+1-w)*128/w,v=(2*j+1-h)*128/h;
            int warp=Noise(seed^0x2374,x,z,12)+Noise(seed^0x7193,x,z,5)/2;
            int radius=Mathf.Clamp(113+warp/4,93,136);
            if(start)radius=Mathf.Clamp(94+warp/5,78,116);
            // Off-centre rock spines create two ways around the room.
            int p=u-((variant&4)==0?-12:12), q=v+((variant&8)==0?9:-9);
            int spine=(variant&16)==0?p*p*3+q*q:p*p+q*q*3;
            if(room.volcanic==VolcanicRoom.Canyon){
                int across=w>=h?v:u,along=w>=h?u:v;
                int bend=Noise(seed^0x1558,w>=h?x:cx,w>=h?cz:z,15)/4;
                cells[j*w+i]=Mathf.Abs(across-bend)<Mathf.Clamp(77+warp/4,59,101) && Mathf.Abs(along)<124;
            }else{
                if(room.volcanic!=VolcanicRoom.Cave)radius=Mathf.Clamp(123+warp/6,109,132);
                cells[j*w+i]=u*u+v*v<=radius*radius && (!island||spine>1764+warp*6);
            }
        }
        // Join each doorway to the open annulus, leaving the island intact.
        foreach(var d in room.doorwayFloorTiles)
        {
            int dx=cx-d.x,dz=cz-d.z,steps=Mathf.Max(1,Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz)));
            int end=room.volcanic==VolcanicRoom.Cave?(steps+1)/2:steps;
            for(int i=0;i<=end;i++)
            {
                int x=d.x+dx*i/steps-b.xMin,z=d.z+dz*i/steps-b.zMin;
                for(int j=Mathf.Max(0,z-2);j<=Mathf.Min(h-1,z+2);j++)
                    for(int k=Mathf.Max(0,x-2);k<=Mathf.Min(w-1,x+2);k++)cells[j*w+k]=true;
            }
        }
        // Keep one four-connected component. Revert a chamber to its ordinary
        // blueprint if any doorway would land in a detached pocket.
        int anchor=h/2*w+(room.volcanic==VolcanicRoom.Cave?w*3/4:w/2);
        if(!cells[anchor])return false;
        var queue=new int[w*h];
        int head=0,tail=0;
        void Visit(int id){if(cells[id]){cells[id]=false;queue[tail++]=id;}}
        Visit(anchor);
        room.floorTiles.Clear(); room.blockedTiles.Clear();
        room.layoutType=RoomLayoutType.Open;
        while(head<tail)
        {
            int id=queue[head++],x=id%w,z=id/w;
            room.floorTiles.Add(new Vector3Int(b.xMin+x,0,b.zMin+z));
            if(x>0)Visit(id-1);
            if(x+1<w)Visit(id+1);
            if(z>0)Visit(id-w);
            if(z+1<h)Visit(id+w);
        }
        foreach(var d in room.doorwayFloorTiles)
            if(!room.floorTiles.Contains(d))return false;
        for(int z=b.zMin;z<b.zMax;z++)for(int x=b.xMin;x<b.xMax;x++)
        {
            var t=new Vector3Int(x,0,z);
            if(!room.floorTiles.Contains(t))room.blockedTiles.Add(t);
        }
        return true;
    }
}
