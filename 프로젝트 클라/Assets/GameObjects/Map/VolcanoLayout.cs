using System.Collections.Generic;
using UnityEngine;

// Keep the ordinal values, integer arithmetic and tie-breaks in sync with VolcanicFloor.h.
public enum VolcanicRoom : byte { Cave, Caldera, Canyon, Island }

internal static class VolcanoLayout
{
    // Allocate from the seed, without consuming any BSP or loot RNG. Reserve wider
    // rooms for the lake and favour long rooms when cutting the ravine.
    internal static void Assign(IReadOnlyList<Room> rooms,int seed)
    {
        var pool=new List<Room>();
        foreach(var r in rooms)if(r.type==RoomType.Normal)pool.Add(r);
        int n=pool.Count;
        int Rank(Room r,VolcanicRoom kind){
            var b=r.bounds;
            int w=b.size.x,h=b.size.z;
            int jitter=(int)(DungeonSetDressing.Hash(seed^((int)kind*0x319d),b.xMin,b.zMin)%31);
            return jitter+(kind==VolcanicRoom.Canyon?Mathf.Abs(w-h):Mathf.Min(w,h));
        }
        void Take(VolcanicRoom kind,int count){
            pool.Sort((a,b)=>{
                int key=Rank(b,kind).CompareTo(Rank(a,kind));
                return key!=0?key:a.id.CompareTo(b.id);
            });
            for(int i=0;i<count;i++)pool[i].volcanic=kind;
            pool.RemoveRange(0,count);
        }
        Take(VolcanicRoom.Island,(n+5)/10);
        Take(VolcanicRoom.Canyon,(n+2)/5);
        Take(VolcanicRoom.Caldera,(n+2)/4);
    }

    // Vertex coordinates, in units of 1/128 of the room half-width. Slopes
    // use centimetres so one edge definition drives the mesh and damage test.
    internal static int Depth(Room room,int seed,int x,int z)
    {
        var b=room.bounds;
        int w=b.size.x,h=b.size.z;
        int u=(2*(x-b.xMin)-w)*128/w,v=(2*(z-b.zMin)-h)*128/h;
        int rough=CaveLayout.Noise(seed^0x6423,x,z,9)/6+CaveLayout.Noise(seed^0x229,x,z,4)/10;
        switch(room.volcanic){
            case VolcanicRoom.Island:
                return (u*u+v*v-2850)/115+rough;
            case VolcanicRoom.Canyon:
                int bend=CaveLayout.Noise(seed^0x1558,w>=h?x:b.xMin+w/2,w>=h?b.zMin+h/2:z,15)/4;
                return (Mathf.Abs((w>=h?v:u)-bend)-31)*2+rough;
            default:
                int side=(int)(DungeonSetDressing.Hash(seed^0x31a2,b.xMin,b.zMin)&3);
                int across=side<2?u:v,along=side<2?v:u;
                return (side%2==0?across:-across)-29-along*along/310+rough;
        }
    }
}
