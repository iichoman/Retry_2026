using System.Collections.Generic;
using Unity.AI.Navigation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

// One global scalar field for all rooms, bends and junctions. A chunk owns
// geometry, never the samples on its boundaries. Mesh coordinates are tile-local.
internal sealed partial class CaveMesher
{
    const int ChunkSize = 24;
    const int Pad = 5;
    readonly DungeonGenerator_ChunkMesh generator;
    readonly Transform floorRoot, wallRoot, ceilingRoot;
    readonly DungeonMasonryResources resources;
    readonly DungeonCameraGeometry cameraGeometry;
    readonly Material surface;
    readonly CaveTheme theme;
    readonly int size, stride, seed;
    readonly float roof, amount;
    readonly Vector3 offset, jitter;
    readonly bool[] ground;
    readonly int[] distance;
    readonly float[] heights;
    readonly Color32[] irradiance;
    readonly Drawing floor = new(), shell = new(), deposits = new();
    readonly Vector3[] a = new Vector3[10], b = new Vector3[10], mid = new Vector3[10];

    public static void Build(DungeonGenerator_ChunkMesh g, Transform floorRoot, Transform wallRoot,
        Transform ceilingRoot, HashSet<Vector3Int> tiles, Vector3Int offset)
    {
        var cave = new CaveMesher(g,floorRoot,wallRoot,ceilingRoot,tiles,offset);
        cave.Emit();
        if(!g.IsVolcano)g.SnowProps=new SnowPropKit(cave.resources,cave.heights,cave.stride,Pad,offset);
    }

    CaveMesher(DungeonGenerator_ChunkMesh g,Transform floors,Transform sides,Transform ceilings,
        HashSet<Vector3Int> tiles,Vector3Int worldOffset)
    {
        generator=g; floorRoot=floors; wallRoot=sides; ceilingRoot=ceilings;
        offset=worldOffset; size=g.mapSize; stride=size+2*Pad+1; seed=g.seed;
        roof=Mathf.Max(2,g.RoofHeight); amount=Mathf.Clamp01(g.caveRoughness);
        resources=sides.gameObject.AddComponent<DungeonMasonryResources>();
        cameraGeometry=sides.GetComponent<DungeonCameraGeometry>();
        theme=g.caveTheme!=null?g.caveTheme:Resources.Load<CaveTheme>("SnowCave");
        surface=theme.CreateSurface(resources);
        generator.CaveSurface=surface;
        if(g.IsVolcano)InitBasalt();
        irradiance=new Color32[stride*stride];
        jitter=new Vector3((seed&1023)*.13f,((seed>>10)&1023)*.31f,((seed>>20)&1023)*.17f);
        ground=new bool[stride*stride];
        distance=new int[ground.Length];
        heights=new float[ground.Length];
        foreach(var t in tiles)ground[Index(t.x,t.z)]=true;
        // Prebuild the room behind the solid barrier, including the camera shell.
        foreach(var site in g.Breakables.sites)foreach(var t in site.Cells())ground[Index(t.x,t.z)]=true;
        // Corner distance to exposed wall, shared by overhead arches and snow shading.
        for(int z=0;z<=size;z++)for(int x=0;x<=size;x++)
        {
            int k=Index(x,z);
            if(ground[k]&&ground[k-1]&&ground[k-stride]&&ground[k-1-stride])
                distance[k]=Mathf.Min(5,1+Mathf.Min(distance[k-1],distance[k-stride]));
        }
        for(int z=size;z>=0;z--)for(int x=size;x>=0;x--)
        {
            int k=Index(x,z);
            distance[k]=Mathf.Min(distance[k],1+Mathf.Min(distance[k+1],distance[k+stride]));
            if(!ground[k]&&!ground[k-1]&&!ground[k-stride]&&!ground[k-stride-1])continue;
            float d=distance[k];
            var p=new Vector3(x,roof,z);
            float fall=1.97f/(1+d*.93f)+.51f;
            float h=roof-fall+amount*(1.38f*Noise(p,.29f)+.64f*Noise(p,.87f));
            heights[k]=Mathf.Clamp(h,Mathf.Min(roof,4.35f),roof);
        }
        if(melt)PrepareCrags();
    }

    int Index(int x,int z) => (z+Pad)*stride+x+Pad;
    float Noise(Vector3 p,float f) => noise.cnoise((float3)(p*f+jitter));
    float Roll(int x,int z,int salt) => (DungeonSetDressing.Hash(seed^salt,x,z)&65535)/65535f;
    Vector3 Roof(int x,int z) => new(x,heights[Index(x,z)],z);
    float Shade(int k) => .19f+.22f*Mathf.Min(4,distance[k]);

    void Emit()
    {
        var collision=new GridCollision(ChunkSize,(x,z)=>ground[Index(x,z)],resources,offset);
        var lid=melt && generator.createCeilingCollider
            ?new GridCollision(ChunkSize,(x,z)=>ground[Index(x,z)]&&!Open(x,z),resources,offset)
            :collision;
        foreach(var site in generator.Breakables.sites)
        {
            var treasure=site.Cell(6,0);
            Illuminate(treasure.x,treasure.z,true);
            BreakableStructure.Seal(generator,site,wallRoot,resources,surface,roof);
        }
        for(int cz=0;cz<=size;cz+=ChunkSize)for(int cx=0;cx<=size;cx+=ChunkSize)
        {
            for(int z=cz;z<Mathf.Min(size+1,cz+ChunkSize);z++)
            for(int x=cx;x<Mathf.Min(size+1,cx+ChunkSize);x++)
            {
                int k=Index(x,z);
                if(ground[k])Tile(x,z,k);
                int mask=(ground[k-1-stride]?1:0)|(ground[k-stride]?2:0)|
                         (ground[k]?4:0)|(ground[k-1]?8:0);
                if(mask!=0&&mask!=15)Contour(x,z,mask);
            }
            string suffix=$"_{cx}_{cz}";
            Publish(floorRoot,(melt?"BasaltFloor":"SnowFloor")+suffix,floor,true,false,false);
            if(melt)PublishLava(suffix);
            collision.Chunk(cx,cz,size);
            if(generator.createFloorCollider)collision.Plane(floorRoot,(melt?"BasaltGround":"SnowGround")+suffix,1,false,generator.Lava);
            if(generator.createWallCollider)collision.Walls(wallRoot,"CaveCollision"+suffix,roof,melt?.34f:1);
            if(generator.createCeilingCollider){
                if(lid!=collision)lid.Chunk(cx,cz,size);
                lid.Plane(ceilingRoot,"CaveLid"+suffix,roof,true);
            }
            Publish(wallRoot,"CaveShell"+suffix,shell,true,false,true);
            Publish(wallRoot,"CaveFormations"+suffix,deposits,true,false,true,true);
        }
        var lightMap=new Texture2D(stride,stride,TextureFormat.RGBA32,false,true)
            {name="Cave irradiance",wrapMode=TextureWrapMode.Clamp};
        lightMap.SetPixels32(irradiance);
        lightMap.Apply(false,true);
        resources.Own(lightMap);
        surface.SetTexture("_Irradiance",lightMap);
        surface.SetVector("_LightUV",new Vector4(.5f+Pad-offset.x,.5f+Pad-offset.z,1f/stride,0));
    }

    // Bake static pools of amber and glacial light into one shared map.
    // This avoids a live Unity Light per lantern or deposit.
    void Illuminate(int x,int z,bool warm)
    {
        int r=warm?7:5;
        for(int j=Mathf.Max(-Pad,z-r);j<=Mathf.Min(size+Pad,z+r);j++)
        for(int i=Mathf.Max(-Pad,x-r);i<=Mathf.Min(size+Pad,x+r);i++)
        {
            int k=Index(i,j);
            float d=(x-i)*(x-i)+(z-j)*(z-j);
            float intensity=Mathf.Max(0,1-d/(r*r))/(1+d*(warm?.19f:.4f));
            byte lum=(byte)(intensity*255);
            if(warm){if(irradiance[k].r<lum)irradiance[k].r=lum;}
            else if(irradiance[k].g<lum)irradiance[k].g=lum;
        }
    }

    void Publish(Transform parent,string label,Drawing drawing,bool visible,bool collider,bool detail,bool cull=false,bool lavaBed=false)
    {
        if(drawing.positions.Count==0)return;
        if(!visible&&!collider){drawing.Clear();return;}
        Mesh mesh=drawing.Build(label,visible);
        resources.Own(mesh);
        var go=new GameObject(label){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);
        go.transform.localPosition=offset;
        if(collider)go.AddComponent<MeshCollider>().sharedMesh=mesh;
        if(!visible)return;
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=surface;
        if(lavaBed){
            var modifier=go.AddComponent<NavMeshModifier>();
            modifier.overrideArea=true;
            modifier.area=UnityEngine.AI.NavMesh.GetAreaFromName("Lava");
        }
        if(detail)
        {
            if(cameraGeometry!=null)cameraGeometry.AddSurface(mesh);
            go.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
            if(Application.isPlaying)mesh.UploadMeshData(true);
        }
        if(cull)
        {
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            var lod=go.AddComponent<LODGroup>();
            lod.SetLODs(new[]{new LOD(.18f,new Renderer[]{renderer})});
            lod.RecalculateBounds();
        }
    }

    void Tile(int x,int z,int k)
    {
        Vector3 p=new(x,1,z),q=p+Vector3.forward,r=q+Vector3.right,s=p+Vector3.right;
        if(melt)LavaTile(x,z,k);
        else floor.Quad(p,q,r,s,Vector3.up,0,Shade(k),Shade(k+stride),Shade(k+stride+1),Shade(k+1));
        var nw=Roof(x,z+1);var ne=Roof(x+1,z+1);var sw=Roof(x,z);var se=Roof(x+1,z);
        if(melt&&Open(x,z)){
            OpenRoof(x,z,sw,nw,ne,se);
            return;
        }
        float shade=.64f+distance[k]*.04f;
        shell.Quad(sw,nw,ne,se,Vector3.down,.5f,shade,shade,shade,shade);
        if(melt)return;
        if(amount<.01f||roof<5||distance[k]>2||Roll(x,z,718)>.15f*theme.formations)return;
        int count=1+(int)(Roll(x,z,51)*4);
        for(int j=0;j<count;j++)
        {
            float width=.045f+.19f*Roll(x,z,62+j);
            // Interpolate the exact SW-NE ceiling triangle even on steep arches.
            float u=.15f+Roll(x,z,123+j)*.7f,v=.15f+Roll(x,z,93+j)*.7f;
            var anchor=sw+(ne-sw)*Mathf.Min(u,v)+(v>u?(nw-sw)*(v-u):(se-sw)*(u-v))+Vector3.up*.18f;
            float length=Mathf.Min(anchor.y-3.72f,.41f+amount*(.7f+5f*width)*Roll(x,z,84+j));
            Spire(anchor,new Vector3(.09f*Roll(x,z,36+j),-length,0),width,true);
        }
    }

    // Marching squares on the four floor samples surrounding a grid corner.
    // Cases 5 and 10 leave diagonally touching walkable cells disconnected.
    enum Edge { South,East,North,West }
    void Contour(int x,int z,int mask)
    {
        switch(mask)
        {
            case 1:case 14: Segment(x,z,mask,Edge.West,Edge.South);break;
            case 2:case 13: Segment(x,z,mask,Edge.South,Edge.East);break;
            case 3:case 12: Segment(x,z,mask,Edge.West,Edge.East);break;
            case 4:case 11: Segment(x,z,mask,Edge.East,Edge.North);break;
            case 6:case 9: Segment(x,z,mask,Edge.South,Edge.North);break;
            case 7:case 8: Segment(x,z,mask,Edge.North,Edge.West);break;
            case 5:
                Segment(x,z,mask,Edge.West,Edge.South);
                Segment(x,z,mask,Edge.East,Edge.North);break;
            case 10:
                Segment(x,z,mask,Edge.South,Edge.East);
                Segment(x,z,mask,Edge.North,Edge.West);break;
        }
    }

    void EdgeProfile(Vector3 corner,int mask,Edge edge,Vector3[] points,out Vector3 inward)
    {
        Vector3 step;
        switch(edge)
        {
            case Edge.South:step=Vector3.back;inward=(mask&1)!=0?Vector3.left:Vector3.right;break;
            case Edge.East:step=Vector3.right;inward=(mask&2)!=0?Vector3.back:Vector3.forward;break;
            case Edge.North:step=Vector3.forward;inward=(mask&4)!=0?Vector3.right:Vector3.left;break;
            default:step=Vector3.left;inward=(mask&8)!=0?Vector3.forward:Vector3.back;break;
        }
        var neighbour=Roof((int)corner.x+(int)step.x,(int)corner.z+(int)step.z);
        Profile(points,(corner+neighbour)*.5f,inward,Vector3.zero);
    }

    void Profile(Vector3[] points,Vector3 top,Vector3 inward,Vector3 chord)
    {
        points[0]=new Vector3(top.x,melt?.32f:.89f,top.z);
        points[9]=top;
        for(int i=1;i<9;i++)
        {
            float t=i/9f;
            var p=new Vector3(top.x,Mathf.Lerp(1,top.y,t),top.z);
            float arch=Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.56f,4.02f,p.y));
            float envelope=Mathf.Min(1,(top.y-p.y)*1.88f);
            float n=Noise(p,.35f)+.46f*Noise(p,.94f)+.19f*Noise(p,2.07f);
            float small=Mathf.Clamp(n*.49f-.075f,-.285f,.146f);
            float high=Mathf.Clamp(.72f+1.6f*n,-.28f,1.32f);
            float displacement=amount*Mathf.Lerp(small,high,arch)*envelope;
            if(melt && falls[Index(Mathf.RoundToInt(top.x),Mathf.RoundToInt(top.z))] is Shoulder or Spout)
                displacement*=.21f;
            p.y+=amount*.124f*n;
            points[i]=p+inward*displacement+chord*((.88f+.32f*arch)*envelope);
        }
    }

    void Segment(int x,int z,int mask,Edge from,Edge to)
    {
        Vector3 corner=Roof(x,z);
        EdgeProfile(corner,mask,from,a,out var n1);
        EdgeProfile(corner,mask,to,b,out var n2);
        Vector3 n=(n1+n2).normalized;
        Vector3 chord=(a[9]+b[9])*.5f-corner; chord.y=0;
        Profile(mid,corner,n,chord);
        for(int i=0;i<9;i++)
        {
            float lo=i==0?.52f:1f,hi=i==8?.64f:1f;
            shell.Quad(a[i],a[i+1],mid[i+1],mid[i],n1,.5f,lo,hi,hi,lo);
            shell.Quad(mid[i],mid[i+1],b[i+1],b[i],n2,.5f,lo,hi,hi,lo);
        }
        var side=Vector3.Cross(n,Vector3.up);
        if(melt){BasaltEdge(x,z,n,side,chord);return;}
        // Vary the snow banks without putting colliders on small, decorative ridges.
        var basePoint=mid[0]+n*.045f;
        Vector3 Drift(Vector3 p,Vector3 normal)
        {
            float size=Mathf.Clamp01(.4f+.74f*Noise(p,.41f));
            return p+normal*(.22f+size*.57f)+Vector3.up*.105f;
        }
        var da=Drift(a[0],n1);var db=Drift(b[0],n2);var dm=Drift(mid[0],n);
        Vector3 Bank(Vector3 p, Vector3 foot)
        {
            float h=Mathf.Clamp01(.34f+Noise(p,.53f));
            return Vector3.Lerp(p,foot,.22f+h*.68f);
        }
        var ba=Bank(a[0],a[1]);var bm=Bank(mid[0],mid[1]);var bb=Bank(b[0],b[1]);
        shell.Quad(da,dm,bm,ba,Vector3.up,0,.42f,.46f,.54f,.55f);
        shell.Quad(dm,db,bb,bm,Vector3.up,0,.46f,.42f,.55f,.54f);
        if(Roll(x,z,0x2C84)<.078f && irradiance[Index(x,z)].r<18 && chord.sqrMagnitude<.01f)
        {
            Lantern(basePoint+Vector3.up*1.76f,n);
            Illuminate(x,z,true);
            return;
        }
        if(amount<.01f || Roll(x,z,0x7673)>.74f*theme.formations)return;
        bool ice=Roll(x,z,867)<.33f;
        if(ice)Illuminate(x,z,false);
        for(int j=0;j<(ice?5:3);j++)
        {
            float scale=.23f+.77f*Roll(x,z,74+j);
            var anchor=basePoint+side*(Roll(x,z,530+j)-.5f)*.84f;
            var axis=Vector3.up*(ice?2.05f:1.1f)*scale*amount+side*(Roll(x,z,910+j)-.5f)*.65f+n*.18f;
            Spire(anchor,axis,(ice?.206f:.43f)*scale,ice);
        }
    }

    void Spire(Vector3 anchor,Vector3 axis,float radius,bool ice)
    {
        var tip=anchor+axis;
        float type=ice?1f:.5f;
        for(int i=0;i<5;i++)
        {
            Vector3 EdgeAt(int n) => radius*new Vector3(Mathf.Sin(n*1.256637f),0,Mathf.Cos(n*1.256637f));
            var v=EdgeAt(i);var w=EdgeAt((i+1)%5);
            var shoulder=anchor+axis*(ice?(axis.y<0?.32f:.64f):.65f);
            var c=shoulder+v*.72f;var d=shoulder+w*.72f;
            deposits.Quad(anchor+v,anchor+w,d,c,v+w,type,.63f,.63f,1,1,ice?.15f:0);
            deposits.Tri(c,d,tip,v+w,type,ice?.51f:0);
        }
    }

    void Lantern(Vector3 wall,Vector3 inward)
    {
        var p=wall+inward*.42f;
        void Tube(Vector3 start,Vector3 end,float r0,float r1,float type,int sides=8)
        {
            Vector3 axis=(end-start).normalized;
            Vector3 u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.9f?Vector3.right:Vector3.up).normalized;
            Vector3 v=Vector3.Cross(axis,u);
            Vector3 Radial(int j)=>u*Mathf.Cos(j*Mathf.PI*2/sides)+v*Mathf.Sin(j*Mathf.PI*2/sides);
            for(int j=0;j<sides;j++)
            {
                var a=Radial(j);var b=Radial((j+1)%sides);
                shell.Quad(start+a*r0,start+b*r0,end+b*r1,end+a*r1,a+b,type);
            }
        }
        const float iron=.65f, flame=.76f;
        Vector3 up=Vector3.up;
        Tube(wall-inward*.36f+up*.59f,p+inward*.11f+up*.59f,.038f,.032f,iron);
        Tube(p+up*.29f,p+up*.59f,.024f,.024f,iron);
        Tube(p-up*.27f,p-up*.22f,.01f,.19f,iron);
        Tube(p-up*.22f,p-up*.18f,.19f,.145f,iron);
        Tube(p-up*.18f,p+up*.16f,.128f,.14f,flame);
        Tube(p+up*.16f,p+up*.19f,.206f,.206f,iron);
        Tube(p+up*.19f,p+up*.32f,.206f,.034f,iron);
        for(int j=0;j<5;j++)
        {
            var bar=p+.143f*new Vector3(Mathf.Sin(j*1.256637f),0,Mathf.Cos(j*1.256637f));
            Tube(bar-up*.2f,bar+up*.18f,.013f,.013f,iron,4);
        }
    }

    // Reuse the same server-authoritative size and transform as a prop socket.
    public static GameObject CreateOutcrop(DungeonGenerator_ChunkMesh g,Transform parent,Vector3 center,float yaw,int variant)
    {
        var go=new GameObject(g.IsVolcano?"Basalt outcrop":"Glacial outcrop");
        go.transform.SetParent(parent,false);
        go.transform.SetPositionAndRotation(center,Quaternion.Euler(0,yaw,0));
        var drawing=new Drawing();
        Vector3 Ring(int i,int level)
        {
            i%=8;
            float angle=(i+.5f)*Mathf.PI/4;
            float t=(DungeonSetDressing.Hash(g.seed^variant,i,level)&255)/255f;
            float scale=level==0?.535f:level==1?.48f+.055f*t:.33f+.097f*t;
            float y=level==0?-.501f:level==1?.09f+.13f*t:.33f+.16f*t;
            return new Vector3(Mathf.Sin(angle)*scale,y,Mathf.Cos(angle)*scale);
        }
        for(int i=0;i<8;i++)
        {
            for(int j=0;j<2;j++)
                drawing.Quad(Ring(i,j),Ring(i+1,j),Ring(i+1,j+1),Ring(i,j+1),
                    Ring(i,1)+Ring(i+1,1),.5f,j==0?.31f:1,j==0?.31f:1);
            drawing.Tri(Ring(i,2),Ring(i+1,2),Vector3.up*.5f,Vector3.up,.5f,0);
        }
        var mesh=drawing.Build("Glacial outcrop",true);
        go.AddComponent<DungeonMasonryResources>().Own(mesh);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial=g.CaveSurface;
        return go;
    }

    internal sealed class Drawing
    {
        public readonly List<Vector3> positions=new();
        readonly List<int> triangles=new();
        readonly List<Color32> colors=new();
        void Point(Vector3 p,float type,float shade,float glow)
        {
            positions.Add(p);
            colors.Add(new Color(type,shade,glow,1));
        }
        void Face(int a,int b,int c,Vector3 inward)
        {
            var normal=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            if(Vector3.Dot(normal,inward)<0)(b,c)=(c,b);
            triangles.Add(a);triangles.Add(b);triangles.Add(c);
        }
        public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 inward,float type=0,
            float sa=1,float sb=1,float sc=1,float sd=1,float glow=0)
        {
            int i=positions.Count;
            Point(a,type,sa,glow);Point(b,type,sb,glow);
            Point(c,type,sc,glow);Point(d,type,sd,glow);
            Face(i,i+1,i+2,inward);Face(i,i+2,i+3,inward);
        }
        public void Tri(Vector3 a,Vector3 b,Vector3 c,Vector3 inward,float type,float glow)
        {
            int i=positions.Count;
            Point(a,type,1,glow);Point(b,type,1,glow);Point(c,type,1,glow);
            Face(i,i+1,i+2,inward);
        }
        public Mesh Build(string name,bool visible)
        {
            var mesh=new Mesh{name=name,indexFormat=positions.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(positions);
            mesh.SetTriangles(triangles,0);
            if(visible){mesh.SetColors(colors);mesh.RecalculateNormals();}
            Clear();
            return mesh;
        }
        public void Clear(){positions.Clear();triangles.Clear();colors.Clear();}
    }
}
