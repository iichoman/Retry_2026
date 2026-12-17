using System;
using System.Collections.Generic;
using UnityEngine;

// Keep integer generation, traversal order and triangle diagonal identical to Dungeon/VolcanicFloor.h.
// Depth is in centimetres at grid vertices. Ground remains traversable even below the melt.
public sealed class LavaField
{
    public const float Bottom=.54f, Surface=.7799f;
    readonly int stride;
    readonly byte[] depth;
    readonly byte[] openings;
    readonly Vector3 offset;
    public VolcanicRoom Opening(int x,int z)=>x<0||z<0||x>=stride-3||z>=stride-3
        ?VolcanicRoom.Cave:(VolcanicRoom)openings[Index(x,z)];
    int Index(int x,int z)=>(z+1)*stride+x+1;
    public int Centimetres(int x,int z)=>depth[Index(x,z)];
    public float Height(int x,int z)=>1f-Centimetres(x,z)*.01f;
    bool Wet(int k)=>depth[k]>22||depth[k+1]>22||depth[k+stride]>22||depth[k+stride+1]>22;
    public bool Hazard(Vector3Int t)=>Wet(Index(t.x,t.z));
    public bool Uneven(Vector3Int t,int radius=0)
    {
        for(int z=t.z-radius;z<=t.z+radius+1;z++)for(int x=t.x-radius;x<=t.x+radius+1;x++)
            if(depth[Index(x,z)]!=0)return true;
        return false;
    }
    public float Ground(Vector3 world)
    {
        Vector3 p=world-offset;
        int x=Mathf.FloorToInt(p.x),z=Mathf.FloorToInt(p.z);
        if(x<0||z<0||x>=stride-3||z>=stride-3)return 1;
        float u=p.x-x,v=p.z-z;
        int i=Index(x,z);
        return 1f-.01f*(depth[i]*(1-Mathf.Max(u,v))+depth[i+stride+1]*Mathf.Min(u,v)
            +Mathf.Abs(u-v)*depth[i+(u>v?1:stride)]);
    }
    #if UNITY_EDITOR
    public uint Signature(){
        uint h=2166136261u;
        foreach(byte b in depth)h=unchecked((h^b)*16777619u);
        return h;
    }
#endif
    public bool Touching(Vector3 feet)=>feet.y<=Surface+.12f && Ground(feet)<Surface;

    internal LavaField(DungeonGenerator_ChunkMesh g)
    {
        int n=g.mapSize;
        stride=n+3;offset=g.WorldOffset;
        depth=new byte[stride*stride];
        openings=new byte[depth.Length];
        var floor=new bool[depth.Length];
        var edges=new byte[depth.Length];
        var allowed=new bool[depth.Length];
        foreach(var t in g.FloorTiles)floor[Index(t.x,t.z)]=true;
        foreach(var r in g.Rooms)if(r.type==RoomType.Normal)
            foreach(var t in r.floorTiles){
                int i=Index(t.x,t.z);
                allowed[i]=allowed[i+1]=allowed[i+stride]=allowed[i+stride+1]=true;
            }
        for(int z=0;z<=n;z++)for(int x=0;x<=n;x++){
            int i=Index(x,z);
            if(floor[i]&&floor[i-1]&&floor[i-stride]&&floor[i-stride-1])
                edges[i]=(byte)Math.Min(8,1+Math.Min(edges[i-1],edges[i-stride]));
        }
        for(int z=n;z>=0;z--)for(int x=n;x>=0;x--){
            int i=Index(x,z);
            int d=edges[i]= (byte)Math.Min(edges[i],1+Math.Min(edges[i+1],edges[i+stride]));
            if(!allowed[i]||d>6)continue;
            int ridge=CaveLayout.Noise(g.seed^0x54fa,x,z,14)+CaveLayout.Noise(g.seed^0x31b,x,z,5)/3;
            depth[i]=(byte)Mathf.Clamp(44+ridge/2-d*16,0,46);
        }
        void Clear(int i,int r){
            for(int z=-r;z<=1+r;z++)for(int x=-r;x<=1+r;x++)depth[i+z*stride+x]=0;
        }
        foreach(var r in g.Rooms)if(r.volcanic!=VolcanicRoom.Cave){
            var b=r.bounds;
            foreach(var t in r.floorTiles)openings[Index(t.x,t.z)]=(byte)r.volcanic;
            for(int z=b.zMin;z<=b.zMax;z++)for(int x=b.xMin;x<=b.xMax;x++){
                int i=Index(x,z);
                if(!allowed[i])continue;
                int bank=VolcanoLayout.Depth(r,g.seed,x,z);
                depth[i]=(byte)Mathf.Clamp(Mathf.Max(bank,depth[i]),0,46);
            }
            // Keep a roof over the mouths of tunnels. Give the central island
            // a dry stone causeway to each entrance even when the lake is deep.
            foreach(var t in r.doorwayFloorTiles){
                for(int j=-2;j<=2;j++)for(int i=-2;i<=2;i++)openings[Index(t.x+i,t.z+j)]=0;
                if(r.volcanic!=VolcanicRoom.Island)continue;
                int dx=b.xMin+b.size.x/2-t.x,dz=b.zMin+b.size.z/2-t.z;
                int len=Math.Max(1,Math.Max(Math.Abs(dx),Math.Abs(dz)));
                for(int j=0;j<=len;j++)Clear(Index(t.x+dx*j/len,t.z+dz*j/len),2);
            }
        }
        foreach(var c in g.Corridors)foreach(var t in c.floorTiles)Clear(Index(t.x,t.z),0);
        foreach(var r in g.Rooms){
            if(r.type!=RoomType.Normal)foreach(var t in r.floorTiles)Clear(Index(t.x,t.z),0);
            foreach(var t in r.doorwayFloorTiles)Clear(Index(t.x,t.z),2);
        }
        foreach(var s in g.Breakables.sites)for(int d=-4;d<=0;d++){
            var t=s.Cell(d,0);Clear(Index(t.x,t.z),2);
            if(d>=-1)for(int j=-2;j<=2;j++)for(int i=-2;i<=2;i++)openings[Index(t.x+i,t.z+j)]=0;
        }
        // Build a parent tree on the original floor, then flood dry cells. Where a pool
        // split the route, reopen a three-tile causeway back to the connected component.
        int[] dirs={1,-1,stride,-stride};
        var parent=new int[depth.Length];
        var seen=new bool[depth.Length];
        var q=new Queue<int>();
        int start=Array.IndexOf(floor,true);
        if(start<0)return;
        parent[start]=start;q.Enqueue(start);
        while(q.Count>0){
            int i=q.Dequeue();
            foreach(int delta in dirs)if(floor[i+delta]&&parent[i+delta]==0){parent[i+delta]=i;q.Enqueue(i+delta);}
        }
        void Visit(int i){if(floor[i]&&!seen[i]&&!Wet(i)){seen[i]=true;q.Enqueue(i);}}
        if(Wet(start))Clear(start,0);
        Visit(start);
        for(int t=0;t<floor.Length;t++){
            while(q.Count>0){int i=q.Dequeue();foreach(int delta in dirs)Visit(i+delta);}
            if(!floor[t]||seen[t]||parent[t]==0||Wet(t))continue;
            for(int i=t;!seen[i];i=parent[i]){
                if(Wet(i))Clear(i,1);
                Visit(i);
            }
            t=-1; // A newly dry cell across a wall may precede this one in raster order.
        }
    }
}

internal static class CastleLayout
{
    // A nave, two side aisles and clipped corners. Keep the same sockets and doors as the BSP.
    internal static void Hall(Room r)
    {
        var b=r.bounds;
        int w=b.size.x,h=b.size.z;
        bool alongZ=h>=w;
        int length=Math.Max(w,h),width=Math.Min(w,h);
        int cut=Math.Min(6,width/5),bays=Math.Max(1,(length-6)/8);
        r.layoutType=RoomLayoutType.Open;r.floorTiles.Clear();r.blockedTiles.Clear();
        for(int j=0;j<h;j++)for(int i=0;i<w;i++){
            int u=alongZ?i:j,v=alongZ?j:i;
            int side=Math.Min(u,width-u-1);
            bool solid=side+Math.Min(v,length-v-1)<cut;
            if(width>=18&&side>=width/4&&side<width/4+2)
                for(int k=1;k<=bays;k++)if(Math.Abs(2*v+1-2*(k*length/(bays+1)))<2)solid=true;
            var t=new Vector3Int(b.xMin+i,0,b.zMin+j);
            if(solid)foreach(var door in r.doorwayFloorTiles)
                if(Math.Abs(t.x-door.x)+Math.Abs(t.z-door.z)<cut+3){solid=false;break;}
            if(solid)r.blockedTiles.Add(t);else r.floorTiles.Add(t);
        }
    }
}
