using System.Collections.Generic;
using UnityEngine;

// Match Dungeon/DesertLayout.h. A site removes full floor cells, so level geometry,
// monster routing, server movement and the scene preview use the same footprint.
internal sealed class DesertLayout
{
    public const int RoomCount=27, Leaf=58, Size=46, Width=10;
    public enum Kind { Column, Relief, Obelisk }
    public struct Site
    {
        public int x,z,dx,dz,side;
        public Kind kind;
        public bool turn,breakable;
        public Room room;
    }
    public readonly List<Site> sites=new();
    public int openings;
    public Vector3Int? obelisk;

    public void OpenLinks(IReadOnlyList<Room> rooms,IReadOnlyList<Corridor> corridors)
    {
        foreach(var c in corridors)
        {
            if(c.connectedRoomIds.Count!=2)continue;
            Room a=null,b=null;
            foreach(var r in rooms)if(r.type==RoomType.Normal){
                if(r.id==c.connectedRoomIds[0])a=r;
                if(r.id==c.connectedRoomIds[1])b=r;
            }
            if(a==null||b==null)continue;
            var x=a.bounds;var y=b.bounds;
            int x0=Mathf.Max(x.xMin,y.xMin),x1=Mathf.Min(x.xMax,y.xMax);
            int z0=Mathf.Max(x.zMin,y.zMin),z1=Mathf.Min(x.zMax,y.zMax);
            if(x0>=x1 && x0-x1<=26 && z1-z0>=19){(x0,x1)=(x1,x0);z0+=2;z1-=2;}
            else if(z0>=z1 && z0-z1<=26 && x1-x0>=19){(z0,z1)=(z1,z0);x0+=2;x1-=2;}
            else continue;
            openings++;
            for(int i=x0;i<x1;i++)for(int j=z0;j<z1;j++)c.floorTiles.Add(new Vector3Int(i,0,j));
        }
    }

    public void Court(Room r,int seed,IReadOnlyList<Corridor> corridors)
    {
        var b=r.bounds;
        r.floorTiles.Clear();r.blockedTiles.Clear();r.layoutType=RoomLayoutType.Open;
        for(int x=b.xMin;x<b.xMax;x++)for(int z=b.zMin;z<b.zMax;z++)r.floorTiles.Add(new Vector3Int(x,0,z));
        uint h=DungeonSetDressing.Hash(seed^0x54555251,b.xMin,b.zMin);
        bool turn=b.size.x>b.size.z || (b.size.x==b.size.z && (h&1)!=0);
        int halfW=(turn?b.size.z:b.size.x)/2,halfD=(turn?b.size.x:b.size.z)/2;
        bool special=r.type!=RoomType.Normal && r.type!=RoomType.Start;
        int lane=special?halfW-5:6+(int)((h>>1)%3);
        bool landmark=false;
        int selected=0;
        void Place(int u,int v,int w,int d)
        {
            if(Mathf.Abs(u)+w>halfW-2 || Mathf.Abs(v)+d>halfD-2)return;
            int cx=b.xMin+b.size.x/2+(turn?v:u),cz=b.zMin+b.size.z/2+(turn?u:v);
            int dx=turn?d:w,dz=turn?w:d;
            for(int x=cx-dx;x<cx+dx;x++)for(int z=cz-dz;z<cz+dz;z++){
                var t=new Vector3Int(x,0,z);
                if(!r.floorTiles.Contains(t))return;
                for(int i=0;i<corridors.Count;i++)if(corridors[i].floorTiles.Contains(t))return;
            }
            for(int x=cx-dx;x<cx+dx;x++)for(int z=cz-dz;z<cz+dz;z++){
                var t=new Vector3Int(x,0,z);r.floorTiles.Remove(t);r.blockedTiles.Add(t);
            }
            var kind=w+d>2?Kind.Relief:Kind.Column;
            if(!landmark&&r.type==RoomType.Exit){
                kind=Kind.Obelisk;landmark=true;obelisk=new Vector3Int(cx,0,cz);
            }
            int bit=w+d>2 ? 4 : u<0?1:2;
            bool destructible=!special&&(selected&bit)==0;
            selected|=bit;
            sites.Add(new Site{x=cx,z=cz,dx=dx,dz=dz,kind=kind,turn=turn,side=u<0?-1:1,room=r,breakable=destructible});
        }
        if(lane<5)return;
        for(int side=-1;side<=1;side+=2){
            for(int v=4;v<=halfD-3;v+=8){Place(side*lane,-v,1,1);Place(side*lane,v,1,1);}
            if(!special){
                int s=(h&16)!=0?side:-side;
                Place(side*4,s*8,3,1);
                Place(side*(halfW-4),-s*5,1,3);
                if(halfW>=20){Place(side*(halfW-5),-12,1,1);Place(side*(halfW-5),12,1,1);}
            }
        }
    }
}
