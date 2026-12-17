using System.Collections.Generic;
using UnityEngine;

// Integer footprints shared with Dungeon/BreakableTerrain.h. No random stream or
// floating point noise affects the identity or location of a destructible.
internal sealed class BreakableLayout
{
    internal enum Kind { Seal = 1, Column, Relief }
    internal sealed class Site
    {
        internal readonly Kind kind;
        internal readonly int x, z, dx, dz;
        internal int hits;
        internal BreakableStructure view;
        internal Site(Kind kind, int x, int z, int dx, int dz)
        {
            this.kind=kind; this.x=x; this.z=z; this.dx=dx; this.dz=dz;
        }
        internal int Strength => kind==Kind.Relief ? 4 : 3;
        internal Vector3 Center => kind==Kind.Seal
            ? new Vector3(x+.5f+dx*1.5f,1,z+.5f+dz*1.5f) : new Vector3(x,1,z);
        internal Vector3Int Cell(int depth,int side) => new(x+dx*depth-dz*side,0,z+dz*depth+dx*side);
        static readonly int[] widths = {0,1,1,2,3,3,3,3,2,1};
        internal IEnumerable<Vector3Int> Cells()
        {
            if(kind!=Kind.Seal)
            {
                for(int i=x-dx;i<x+dx;i++)for(int j=z-dz;j<z+dz;j++)yield return new Vector3Int(i,0,j);
                yield break;
            }
            for(int i=1;i<=9;i++)for(int j=-widths[i];j<=widths[i];j++)yield return Cell(i,j);
        }
    }

    internal readonly List<Site> sites=new();
    internal bool ReservedApproach(Vector3Int t)
    {
        foreach(var s in sites)if(s.kind==Kind.Seal)
        {
            int depth=(t.x-s.x)*s.dx+(t.z-s.z)*s.dz;
            if(depth>=-4&&depth<=0&&Mathf.Abs((t.x-s.x)*s.dz-(t.z-s.z)*s.dx)<=2)return true;
        }
        return false;
    }
    internal Material fissureMaterial;
    internal Mesh fragments;
    internal readonly Dictionary<(int type,int height,int variant,bool turn),CollapseGeometry.Piece[]> patterns=new();
    internal CollapseEffects effects;
    readonly Dictionary<Vector2Int,Site> lookup=new();
    internal Site Find(int x,int z)=>lookup.TryGetValue(new Vector2Int(x,z),out var s)?s:null;
    void Add(Site s)
    {
        sites.Add(s);
        lookup.Add(new Vector2Int(s.x,s.z),s);
    }
    internal BreakableLayout(DungeonGenerator_ChunkMesh g)
    {
        if(g.IsDesert)
        {
            foreach(var p in g.Desert.sites)if(p.breakable)
                Add(new Site(p.kind==DesertLayout.Kind.Column ? Kind.Column : Kind.Relief,p.x,p.z,p.dx,p.dz));
        }
        else if(g.IsCave)PlanSecrets(g);
    }

    // Mirror PlanSecretRooms. Only connected normal rooms, never a mandatory
    // passage. One spare tile around the pocket prevents alternative entrances.
    void PlanSecrets(DungeonGenerator_ChunkMesh g)
    {
        var rooms=new List<Room>();
        foreach(var r in g.Rooms)if(r.type==RoomType.Normal)rooms.Add(r);
        uint Rank(Room r)=>DungeonSetDressing.Hash(g.seed^0x71bb,r.bounds.xMin,r.bounds.zMin);
        rooms.Sort((a,b)=>Rank(a)!=Rank(b)?Rank(a).CompareTo(Rank(b)):a.id.CompareTo(b.id));
        var reserved=new HashSet<Vector3Int>();
        foreach(var room in rooms)
        {
            if(sites.Count>=6)break;
            var b=room.bounds;
            bool found=false;
            for(int j=0;j<4&&!found;j++)
            {
                int k=(j+(int)(Rank(room)&3))%4;
                int dx=k==0?1:k==1?-1:0,dz=k==2?1:k==3?-1:0;
                int across=dx!=0?b.size.z:b.size.x,depth=dx!=0?b.size.x:b.size.z;
                for(int u=0;u<across-4&&!found;u++)
                {
                    int side=2+(u+across/2-2)%(across-4);
                    for(int v=0;v<depth/2&&!found;v++)
                    {
                        int x=dx>0?b.xMax-1-v:b.xMin+(dx!=0?v:side);
                        int z=dz>0?b.zMax-1-v:b.zMin+(dz!=0?v:side);
                        if(!room.floorTiles.Contains(new Vector3Int(x,0,z))||g.IsFloorTile(new Vector3Int(x+dx,0,z+dz)))continue;
                        var s=new Site(Kind.Seal,x,z,dx,dz);
                        bool ok=true;
                        for(int i=-3;i<=0&&ok;i++)for(int w=-1;w<=1;w++)
                            if(!room.floorTiles.Contains(s.Cell(i,w))){ok=false;break;}
                        for(int i=1;i<=10&&ok;i++)
                        {
                            int radius=i<3?2:4;
                            for(int w=-radius;w<=radius;w++)
                            {
                                var t=s.Cell(i,w);
                                if(t.x<1||t.z<1||t.x>=g.mapSize-1||t.z>=g.mapSize-1||
                                   g.IsFloorTile(t)||reserved.Contains(t)){ok=false;break;}
                            }
                        }
                        if(!ok)continue;
                        var center=s.Cell(5,0);
                        foreach(var other in g.Rooms)if(other!=room)
                        {
                            var a=other.bounds;
                            if(center.x>=a.xMin-4&&center.x<a.xMax+4&&center.z>=a.zMin-4&&center.z<a.zMax+4)
                            {ok=false;break;}
                        }
                        if(!ok)continue;
                        Add(s);
                        reserved.UnionWith(s.Cells());
                        found=true;
                    }
                }
            }
        }
    }
}
