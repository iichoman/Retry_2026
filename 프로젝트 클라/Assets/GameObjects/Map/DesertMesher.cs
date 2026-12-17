using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Rendering;
using static DesertDrawing;

// Chunk borders sample the same global corner data. Only the walking surface and
// simple vertical silhouettes participate in physics. No per-brick scene objects.
internal sealed class DesertMesher
{
    const int Chunk=32;
    readonly DungeonGenerator_ChunkMesh g;
    readonly Transform floors,walls;
    readonly DungeonMasonryResources owned;
    readonly Material material;
    readonly int size,stride;
    readonly float jitter;
    readonly byte[] cells;
    readonly float[] exposure,ground,ridge,outside,barrier;
    readonly DesertDrawing floor=new(),terrain=new(),sides=new(),props=new(),collision=new();
    readonly Dictionary<int,float> capitals=new();

    public static void Build(DungeonGenerator_ChunkMesh g,Transform floors,Transform walls)
    {
        var mesh=new DesertMesher(g,floors,walls);
        mesh.Emit();
    }

    DesertMesher(DungeonGenerator_ChunkMesh generator,Transform f,Transform w)
    {
        g=generator;floors=f;walls=w;
        size=g.mapSize;stride=size+4;jitter=(g.seed&4095)*.2721f;
        owned=w.gameObject.AddComponent<DungeonMasonryResources>();
        material=DesertDaylight.Create(w,owned);
        cells=new byte[stride*stride];
        exposure=new float[cells.Length];ground=new float[cells.Length];ridge=new float[cells.Length];
        outside=new float[cells.Length];barrier=new float[cells.Length];
        foreach(var t in g.FloorTiles)cells[I(t.x,t.z)]=1;
        foreach(var s in g.Desert.sites){
            float h=Height(s);
            if(!s.breakable&&s.kind==DesertLayout.Kind.Column&&h>5.8f)capitals.Add(I(s.x,s.z),h);
            for(int z=s.z-s.dz;z<s.z+s.dz;z++)for(int x=s.x-s.dx;x<s.x+s.dx;x++){
                int k=I(x,z);cells[k]=(byte)(s.breakable?1:2);barrier[k]=h;
            }
        }
        for(int z=0;z<=size;z++)for(int x=0;x<=size;x++){
            int k=I(x,z);
            if(cells[k]==1&&cells[k-1]==1&&cells[k-stride]==1&&cells[k-stride-1]==1)
                exposure[k]=1+Mathf.Min(exposure[k-1],exposure[k-stride]);
        }
        for(int z=size;z>=0;z--)for(int x=size;x>=0;x--){
            int k=I(x,z);
            float d=Mathf.Min(exposure[k],1+Mathf.Min(exposure[k+1],exposure[k+stride]));
            exposure[k]=Mathf.Min(1,d*.26f);
            float drift=Noise(x,z,.135f), macro=Noise(x,z,.038f);
            float e=1-exposure[k];
            // Keep floor warnings and dropped loot visible. Only perimeter vertices bank up.
            ground[k]=.98f+.028f*drift+e*e*e*e*e*(.038f+.118f*drift);
            float rock=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.43f,.73f,macro));
            float crown=.86f+drift*1.31f+rock*(1.61f+drift*3.15f);
            ridge[k]=rock;
            outside[k]=1+crown;
        }
    }
    int I(int x,int z)=>(z+1)*stride+x+1;
    float Noise(float x,float z,float scale)=>Mathf.PerlinNoise(413+jitter+x*scale,247+jitter+z*scale);
    uint Hash(int x,int z)=>DungeonSetDressing.Hash(g.seed^0x51ae23,x,z);
    float Height(DesertLayout.Site s)
    {
        var h=Hash(s.x,s.z);
        if(s.kind==DesertLayout.Kind.Obelisk)return 21;
        if(s.kind==DesertLayout.Kind.Relief)return 3.1f+(h%4)*.22f;
        if(s.room.type==RoomType.Boss)return 9.6f;
        if(s.room.type==RoomType.Reward)return 7.9f;
        if(s.side<0 && s.room.type==RoomType.Normal && h%4!=1)return 7.25f;
        return h%10<2?1.42f+(h%3)*.26f:h%10<4?3.2f+(h%5)*.45f:7.25f;
    }
    void Publish(Transform parent,string label,DesertDrawing d,bool visible,bool collides,bool detail,bool shadows)
    {
        if(d.Count==0)return;
        var mesh=d.Finish(label,visible);
        owned.Own(mesh);
        var go=new GameObject(label){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);
        go.transform.localPosition=g.WorldOffset;
        if(collides)go.AddComponent<MeshCollider>().sharedMesh=mesh;
        if(!visible)return;
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=material;
        renderer.shadowCastingMode=shadows?ShadowCastingMode.TwoSided:ShadowCastingMode.Off;
        if(detail){
            go.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
            if(Application.isPlaying)mesh.UploadMeshData(true);
        }
    }

    void Emit()
    {
        var planes=new GridCollision(Chunk,(x,z)=>cells[I(x,z)]==1,owned,g.WorldOffset);
        for(int cz=0;cz<size;cz+=Chunk)for(int cx=0;cx<size;cx+=Chunk){
            int xMax=Mathf.Min(cx+Chunk,size),zMax=Mathf.Min(cz+Chunk,size);
            int row=xMax-cx+1;
            for(int z=cz;z<=zMax;z++)for(int x=cx;x<=xMax;x++){
                int k=I(x,z);
                // Compact indexed grids, including a continuous sand field behind every ruin.
                var n=new Vector3(ground[k-1]-ground[k+1],2,ground[k-stride]-ground[k+stride]).normalized;
                floor.Vertex(new Vector3(x,ground[k],z),n,Ivory,Floor,exposure[k]);
                Vector3 p=Rim(x,z,k);
                terrain.Vertex(p,new Vector3(outside[k-1]-outside[k+1],2,outside[k-stride]-outside[k+stride]).normalized,
                    Limestone,Sand,ridge[k]);
            }
            bool anyFloor=false,anyTerrain=false;
            for(int z=cz;z<zMax;z++)for(int x=cx;x<xMax;x++){
                int i=(z-cz)*row+x-cx,k=I(x,z);
                if(cells[k]==0){terrain.Indices(i,i+row,i+row+1,i+1);anyTerrain=true;continue;}
                if(cells[k]==2){
                    props.Quad(new Vector3(x,.985f,z),new Vector3(x,.985f,z+1),new Vector3(x+1,.985f,z+1),new Vector3(x+1,.985f,z),Honey,Sand,0);
                    continue;
                }
                floor.Indices(i,i+row,i+row+1,i+1);anyFloor=true;
                if(cells[k-1]!=1)Edge(x,z,x,z+1,k-1);
                if(cells[k+1]!=1)Edge(x+1,z+1,x+1,z,k+1);
                if(cells[k-stride]!=1)Edge(x+1,z,x,z,k-stride);
                if(cells[k+stride]!=1)Edge(x,z+1,x+1,z+1,k+stride);
            }
            foreach(var s in g.Desert.sites)
                if(s.x>=cx && s.x<xMax && s.z>=cz && s.z<zMax)Site(s);
            string suffix=$"_{cx}_{cz}";
            if(anyFloor){
                Publish(floors,"DesertFloor"+suffix,floor,true,false,false,false);
                if(g.createFloorCollider){
                    planes.Chunk(cx,cz,size);
                    planes.Plane(floors,"DesertGround"+suffix,1);
                }
            }
            else floor.Clear();
            if(anyTerrain)Publish(walls,"Dunes"+suffix,terrain,true,false,true,false);
            else terrain.Clear();
            Publish(walls,"Sandstone"+suffix,sides,true,false,true,true);
            Publish(walls,"Temple"+suffix,props,true,false,true,true);
            Publish(walls,"DesertCollision"+suffix,collision,false,true,false,false);
        }
    }
    Vector3 Rim(int x,int z,int k)
    {
        // Keep a common rim across chunk edges. Sand banks roll away from the path.
        int a=cells[k-1-stride],b=cells[k-stride],c=cells[k-1],d=cells[k];
        float retreat=.34f-.19f*ridge[k];
        float shift=.31f+.34f*ridge[k];
        return new Vector3(x+retreat*(a+c-b-d)+shift*(Noise(x,z,.33f)-.5f),outside[k],
            z+retreat*(a+b-c-d)+shift*(Noise(z,x,.25f)-.5f));
    }
    Vector3 Stratum(Vector3 p,Vector3 r,int k,float t)
    {
        var v=Vector3.Lerp(p,r,t);
        float w=(.9f+ridge[k])*.4f;
        v.x+=w*(Noise(p.x+14*t,p.z,.23f)-.5f);
        v.z+=w*(Noise(p.x,p.z+19*t,.21f)-.5f);
        return v;
    }
    void Edge(int x,int z,int x2,int z2,int neighbour)
    {
        int i=I(x,z),j=I(x2,z2);
        Vector3 a=new(x,ground[i]-.06f,z),b=new(x2,ground[j]-.06f,z2);
        Vector3 u=Rim(x,z,i),v=Rim(x2,z2,j);
        bool site=cells[neighbour]==2;
        if(g.createWallCollider){
            Vector3 c=a,d=b;c.y=site?1+barrier[neighbour]:u.y;d.y=site?c.y:v.y;
            collision.Quad(a,c,d,b,default);
        }
        if(site)return;
        uint h=Hash(x,z);
        Vector3 m=Stratum(a,u,i,.28f),n=Stratum(b,v,j,.28f);
        Vector3 o=Stratum(a,u,i,.71f),p=Stratum(b,v,j,.71f);
        float rock=(ridge[i]+ridge[j])*.5f;
        sides.Quad(a,m,n,b,Honey,Cliff,rock);
        sides.Quad(m,o,p,n,Limestone,Cliff,rock);
        sides.Quad(o,u,v,p,Honey,Cliff,rock);
        var f=new Vector3(z2-z,0,x-x2);
        var basePoint=(a+b)*.5f;
        if(h%6==0){
            float radius=.2f+(h%37)*.01f;
            props.Block(basePoint+f*.14f+Vector3.up*radius*.35f,new Vector3(radius*1.5f,radius,radius*1.4f),Honey,radius*.28f,h%20,.26f);
        }
        if(h%10==0)Grass(basePoint+f*.46f,h);
        if(h%4==0){
            Vector3 along=new Vector3(f.z,0,-f.x);
            var point=basePoint-f*1.92f;
            bool free=true;
            for(int t=-2;t<=2;t++)for(int l=-1;l<=1;l++){
                var test=point+along*t+f*l;
                if(test.x<0||test.z<0||test.x>=size||test.z>=size||cells[I((int)test.x,(int)test.z)]!=0)free=false;
            }
            if(free){
                float height=Mathf.Max(u.y,v.y)-basePoint.y+.36f+(h%31)*.067f;
                DesertRuins.Outcrop(sides,point,along*2.34f,f*1.94f,height,h);
                DesertRuins.Outcrop(sides,point+along*1.14f+f*.86f,along*1.09f,f*1.18f,height*.64f,h>>3);
            }
        }
    }
    void Grass(Vector3 p,uint h)
    {
        for(int i=0;i<11;i++){
            float a=i*2.41f;
            var right=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            var pos=p+right*(i*.018f);
            props.Tri(pos-right*.037f,pos+right*.037f,pos+Vector3.Cross(right,Vector3.up)*.27f
                +Vector3.up*(.26f+(h%7)*.032f+i*.025f),i%2==0?Ivory:Gold,Straw);
        }
    }

    void Site(DesertLayout.Site s)
    {
        var p=new Vector3(s.x,1,s.z);
        var hash=Hash(s.x,s.z);
        float h=Height(s);
        if(s.breakable){
            BreakableStructure.Ruin(g,g.Breakables.Find(s.x,s.z),walls,owned,material,h,hash);
            return;
        }
        if(s.kind==DesertLayout.Kind.Column){
            DesertRuins.Column(props,p,h,hash);
            var along=s.turn?Vector3Int.right:Vector3Int.forward;
            int other=I(s.x+along.x*8,s.z+along.z*8);
            if(h>5.8f && hash%4!=0 && capitals.TryGetValue(other,out float next) && next==h)
                DesertRuins.Lintel(props,p+Vector3.up*h,p+Vector3.up*h+(Vector3)along*8);
        }else if(s.kind==DesertLayout.Kind.Relief){
            DesertRuins.Relief(props,p,s.dz>s.dx,hash);
        }else DesertRuins.Obelisk(props,p);
        // Wind-blown sand skirts taper to the floor at the edge of the footing.
        for(int i=0;i<12;i++){
            Vector3 Foot(int t,float r){
                float a=t*Mathf.PI/6;
                float ca=Mathf.Cos(a),sa=Mathf.Sin(a);
                float q=1/Mathf.Max(Mathf.Abs(ca),Mathf.Abs(sa));
                float spread=r>1?(.38f+.22f*ca+.08f*sa):0;
                return new Vector3((s.dx*r+spread)*ca*q,r>1?-.04f:.44f+.27f*ca+.1f*sa,(s.dz*r+spread)*sa*q);
            }
            props.Quad(p+Foot(i,.78f),p+Foot(i,1.29f),p+Foot(i+1,1.29f),p+Foot(i+1,.78f),Ivory,Sand,0);
        }
        if(hash%3==0||h<5)Grass(p+new Vector3(s.dx+.27f,.15f,-s.dz*.86f),hash);
        if(h<5 || hash%2==0){
            for(int i=0;i<(h<5?7:3);i++){
                uint t=Hash(s.x+i*31,s.z+i*59);
                float a=t%100*.06283f;
                float r=(i==0&&h<5)?.53f:.11f+(t%19)*.012f;
                var v=p+new Vector3(Mathf.Cos(a)*(s.dx+.57f),.09f,Mathf.Sin(a)*(s.dz+.59f));
                DesertRuins.Outcrop(props,v,Vector3.right*r,Vector3.forward*r*.85f,r*1.07f,t);
            }
        }
    }
}
