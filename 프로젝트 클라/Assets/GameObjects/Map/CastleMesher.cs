using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Rendering;
using Brush = CaveMesher.Drawing;

// The lancets are real openings in the render mesh. The walkable outline
// (including its full-height colliders) stays identical to the server's.
internal sealed class CastleMesher
{
    const int Chunk=32;
    const float Flagstone=.05f,Stone=.15f,Iron=.25f,Silver=.35f,Sky=.45f,Glass=.55f,
        Vault=.65f,Wax=.75f,Flame=.85f,Inlay=.95f;
    static readonly Vector3 Up=Vector3.up;
    static readonly Vector3Int[] normals={Vector3Int.right,Vector3Int.left,Vector3Int.forward,Vector3Int.back};
    readonly DungeonGenerator_ChunkMesh g;
    readonly Transform floors,walls,ceiling;
    readonly DungeonMasonryResources owner;
    readonly Material surface,light;
    readonly Brush pavement=new(),m=new(),rays=new();
    readonly int n,stride;
    readonly bool[] walk,piers;
    readonly Color32[] irradiance;
    readonly Vector3 offset;
    readonly int roof;

    public static void Build(DungeonGenerator_ChunkMesh dungeon,Transform a,Transform b,Transform c)
        =>new CastleMesher(dungeon,a,b,c).Emit();

    CastleMesher(DungeonGenerator_ChunkMesh dungeon,Transform a,Transform b,Transform c)
    {
        g=dungeon;floors=a;walls=b;ceiling=c;offset=g.WorldOffset;n=g.mapSize;roof=g.RoofHeight;
        owner=b.gameObject.AddComponent<DungeonMasonryResources>();
        surface=new Material(Resources.Load<Shader>("HighChapel")){name="Silver and limestone"};
        light=new Material(Resources.Load<Shader>("ChapelShaft")){name="Clerestory light"};
        owner.Own(surface);owner.Own(light);
        var detail=CaveTheme.MakeDetail();owner.Own(detail);surface.SetTexture("_Detail",detail);
        light.SetTexture("_Detail",detail);
        walk=new bool[n*n];piers=new bool[n*n];
        foreach(var p in g.FloorTiles)walk[p.z*n+p.x]=true;
        stride=2*n;irradiance=new Color32[stride*stride];
        // Replace each isolated two-square masonry core by a compound pier.
        // Keep its existing, identical four grid collision faces.
        foreach(var r in g.Rooms)if(r.type==RoomType.Normal)foreach(var tile in r.blockedTiles){
            int x=tile.x,z=tile.z;
            if(Floor(x,z)||Floor(x+1,z)||Floor(x,z+1)||Floor(x+1,z+1))continue;
            bool standalone=true;
            for(int j=-1;j<=2;j++)
                if(!Floor(x-1,z+j)||!Floor(x+2,z+j)||!Floor(x+j,z-1)||!Floor(x+j,z+2))standalone=false;
            if(!standalone)continue;
            int k=x+n*z;piers[k]=piers[k+1]=piers[k+n]=piers[k+n+1]=true;
        }
    }
    bool Floor(int x,int z)=>x>=0&&z>=0&&x<n&&z<n&&walk[z*n+x];
    void Emit()
    {
        var coll=new GridCollision(Chunk,Floor,owner,offset);
        for(int z0=0;z0<n;z0+=Chunk)for(int x0=0;x0<n;x0+=Chunk){
            string key="_"+x0+"_"+z0;
            for(int z=z0;z<Mathf.Min(n,z0+Chunk);z++)for(int x=x0;x<Mathf.Min(n,x0+Chunk);x++){
                if(!Floor(x,z))continue;
                var p=new Vector3(x,1,z);
                bool edge=false;
                foreach(var dir in normals){
                    if(Floor(x-dir.x,z-dir.z))continue;
                    edge=true;
                    LightField(p+new Vector3(.5f,0,.5f)-(Vector3)dir*.5f,2.62f,false);
                    int k=x-dir.x+(z-dir.z)*n;
                    if(k>=0 && k<piers.Length && piers[k])continue;
                    int dx=dir.z,dz=-dir.x;
                    bool Boundary(int i)=>Floor(x+i*dx,z+i*dz)&&!Floor(x+i*dx-dir.x,z+i*dz-dir.z);
                    if(Boundary(-1))continue;
                    int length=1;
                    while(Boundary(length))length++;
                    var tangent=new Vector3(dx,0,dz);
                    Vector3 from=new Vector3(x+.5f,0,z+.5f)-((Vector3)dir+tangent)*.5f;
                    Wall(from,tangent,dir,length);
                }
                float shade=edge?.68f:1;
                pavement.Quad(p,p+Vector3.forward,p+Vector3.one-Up,p+Vector3.right,Up,Flagstone,shade,shade,shade,shade);
                p.y=roof;
                m.Quad(p,p+Vector3.forward,p+Vector3.one-Up,p+Vector3.right,-Up,Vault);
            }
            coll.Chunk(x0,z0,n);
            if(g.createFloorCollider)coll.Plane(floors,"NaveGround"+key,1);
            if(g.createWallCollider)coll.Walls(walls,"ChapelWall"+key,roof);
            if(g.createCeilingCollider)coll.Plane(ceiling,"VaultLid"+key,roof,true);
            Publish(floors,pavement,"Pavement"+key,surface,false);
            Publish(walls,m,"Clerestory"+key,surface,true);
            Publish(walls,rays,"Daylight"+key,light,true);
        }
        foreach(var r in g.Rooms)Hall(r);
        CloudSea();
        var map=new Texture2D(stride,stride,TextureFormat.RGBA32,false,true){name="Window projections",wrapMode=TextureWrapMode.Clamp};
        map.SetPixels32(irradiance);map.Apply(false,true);owner.Own(map);
        surface.SetTexture("_Irradiance",map);
        surface.SetVector("_LightUV",new Vector4(-offset.x,-offset.z,1f/n,0));
    }

    void LightField(Vector3 center,float radius,bool warm)
    {
        int cx=(int)(center.x*2),cz=(int)(center.z*2),range=Mathf.CeilToInt(radius*2);
        for(int z=Mathf.Max(0,cz-range);z<Mathf.Min(stride,cz+range);z++)
            for(int x=Mathf.Max(0,cx-range);x<Mathf.Min(stride,cx+range);x++){
                int key=z*stride+x;
                float a=x+.5f-cx,b=z+.5f-cz;
                float weight=Mathf.Max(0,1-Mathf.Sqrt(a*a+b*b)/(radius*2));
                byte level=(byte)(255*weight*weight);
                if(warm)irradiance[key].b=(byte)Mathf.Max(irradiance[key].b,level);
                else irradiance[key].g=(byte)Mathf.Max(irradiance[key].g,level);
            }
    }

    void Publish(Transform parent,Brush brush,string label,Material mat,bool detail)
    {
        if(brush.positions.Count==0)return;
        var mesh=brush.Build(label,true);
        owner.Own(mesh);
        var go=new GameObject(label){layer=parent.gameObject.layer};
        go.transform.SetParent(parent,false);go.transform.localPosition=offset;
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var mr=go.AddComponent<MeshRenderer>();mr.sharedMaterial=mat;mr.shadowCastingMode=ShadowCastingMode.Off;
        if(detail)go.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
        if(Application.isPlaying&&detail)mesh.UploadMeshData(true);
    }

    // A narrow prism with a bevel of light on its edge. Used for the vault ribs,
    // tracery and horizontal string courses, all sharing the same chunk material.
    void Beam(Vector3 a,Vector3 b,Vector3 normal,float width,float type)
    {
        var t=Vector3.Cross(normal,b-a).normalized*width;
        var d=normal*width*.68f;
        m.Quad(a-t,b-t,b+d,a+d,normal-t.normalized,type,.72f,.72f,1,1);
        m.Quad(a+d,b+d,b+t,a+t,normal+t.normalized,type,1,1,.72f,.72f);
    }
    void Column(Vector3 p,float y0,float y1,float radius,float type,int sides=8)
    {
        Vector3 Radial(int i){
            float t=i*2*Mathf.PI/sides;
            return radius*new Vector3(Mathf.Cos(t),0,Mathf.Sin(t));
        }
        for(int i=0;i<sides;i++){
            var u=Radial(i);var v=Radial(i+1);
            var a=p+Up*y0;var b=p+Up*y1;
            m.Quad(a+u,a+v,b+v,b+u,u+v,type,.64f,.64f,1,1);
            m.Tri(b+u,b+v,b,Up,type,0);
        }
    }
    void Pier(Vector3 p,float h,float r,bool candles)
    {
        Column(p,1,h,r,Stone);
        Column(p,1,1.32f,r*1.32f,Iron);
        Column(p,1.32f,2.16f,r*1.17f,Stone);
        Column(p,2.16f,2.26f,r*1.28f,Silver);
        Column(p,h-.28f,h,r*1.3f,Iron);
        Column(p,h-.12f,h+.04f,r*1.4f,Silver);
        if(candles){
            LightField(p,1.35f,true);
            for(int i=0;i<3;i++){
                var t=p+new Vector3((i-1)*.13f,0,.26f);
                float top=1.51f+.18f*(i%2)+.05f*i;
                Column(t,1.31f,top,.05f,Wax,5);
                Column(t,top,top+.107f,.027f,Flame,4);
            }
        }
    }
    void Ring(Vector3 center,Vector3 u,Vector3 v,float radius,float width,float type,int count=32)
    {
        Vector3 D(int j){
            float a=j*2*Mathf.PI/count;
            return (u*Mathf.Cos(a)+v*Mathf.Sin(a));
        }
        var n=Vector3.Cross(u,v);
        for(int j=0;j<count;j++){
            var a=D(j);var b=D(j+1);
            m.Quad(center+a*(radius-width),center+b*(radius-width),center+b*radius,center+a*radius,n,type);
        }
    }
    void Sun(Vector3 center,Vector3 u,Vector3 v,float radius,float type)
    {
        var n=Vector3.Cross(u,v);
        Ring(center,u,v,radius,radius*.045f,Iron,48);
        Ring(center+n*.009f,u,v,radius*.95f,radius*.014f,type,48);
        Ring(center,u,v,radius*.32f,radius*.082f,type);
        for(int i=0;i<8;i++){
            float t=i*Mathf.PI/4;
            var axis=u*Mathf.Cos(t)+v*Mathf.Sin(t);var wing=Vector3.Cross(n,axis);
            var tip=center+axis*radius*(i%2==0?.91f:.74f);
            var foot=center+axis*radius*.318f;
            m.Tri(foot,foot+wing*.092f*radius,tip,n,type,0);
            m.Tri(foot,tip,foot-wing*.092f*radius,n,Iron,0);
        }
    }
    void CloudSea()
    {
        // Render after opaque depth. The shader recentres this box on the viewer.
        var sky=new Material(surface){name="Cloud sea",renderQueue=2501};owner.Own(sky);
        var center=new Vector3(n*.5f,0,n*.5f);
        foreach(var axis in new[]{Vector3.right,Up,Vector3.forward}){
            Vector3 a=(axis==Up?Vector3.forward:Up)*n,b=Vector3.Cross(axis,a);
            for(int sign=-1;sign<=1;sign+=2){
                var c=center+axis*(sign*n);
                m.Quad(c-a-b,c+a-b,c+a+b,c-a+b,-sign*axis,Sky);
            }
        }
        sky.SetVector("_SkyCenter",center+offset);
        Publish(walls,m,"Cloud sea",sky,true);
    }

    void Arch(Vector3 center,Vector3 dir,Vector3 n,float radius,float rise,float width,float type,bool opening=false)
    {
        // Two circular arcs meet at a point, their tangents vertical at the springers.
        for(int sign=-1;sign<=1;sign+=2){
            Vector3 prev=center+dir*sign*radius;
            for(int i=1;i<=9;i++){
                float t=i*(1.18f/9);
                var p=center+dir*(sign*radius*(Mathf.Cos(t)-.380925f)/.619075f)+Up*(rise*Mathf.Sin(t)/.924606f);
                if(opening){
                    // Fill only the spandrel above this segment of the arch.
                    var a=prev-n*.044f;var b=p-n*.044f;
                    m.Quad(a,b,b+Up*(roof-b.y),a+Up*(roof-a.y),n,Stone,.78f,.78f,.82f,.82f);
                }
                Beam(prev+n*.035f,p+n*.035f,n,width,type);prev=p;
            }
        }
    }

    void Wall(Vector3 start,Vector3 u,Vector3 normal,int length)
    {
        var end=start+u*length;
        void Panel(Vector3 a,Vector3 b,float low,float high){
            m.Quad(a+Up*low,b+Up*low,b+Up*high,a+Up*high,normal,Stone,.56f,.56f,.88f,.88f);
        }
        // A continuous foundation even under the bridges between halls.
        Panel(start,end,-14,1);
        bool window=length>=5&&(length>=9||normal.x!=0);
        if(!window)Panel(start,end,1,roof);
        else Panel(start,end,1,2.21f);
        Beam(start-normal*.08f+Up*1.05f,end-normal*.08f+Up*1.05f,-normal,.18f,Iron);
        Beam(start-normal*.08f+Up*roof,end-normal*.08f+Up*roof,-normal,.22f,Silver);
        void Band(float y,float r,float type){
            var a=start+Up*y+normal*.034f;Beam(a,a+u*length,normal,r,type);
        }
        Band(1.25f,.22f,Iron);Band(2.12f,.085f,Silver);Band(11.65f,.25f,Iron);Band(11.96f,.057f,Silver);
        if(length<4)return;
        // Broad walls receive a central rose. Narrow bays frame the cloud sea.
        bool rose=length>=11 && (normal.z<0||normal.x>0);
        int count=rose?1+2*Mathf.Max(0,Mathf.RoundToInt((length-8)/12f)):Mathf.Max(1,Mathf.RoundToInt(length/5.8f));
        float span=length/(float)count;
        for(int i=0;i<=count;i++){
            var p=start+u*(i*span)+normal*.044f;
            Pier(p,8.33f,.284f,false);
            if(length>=9){
                var post=p-normal*.29f;
                Column(post,-10,roof+.35f,.35f,Stone,6);
                Column(post,roof-.18f,roof+.18f,.44f,Iron,6);
                Column(post,roof+.35f,roof+1.12f,.225f,Silver,6);
            }
            if(i==count)break;
            var mid=p+u*(span*.5f);
            if(rose&&i==count/2){
                if(window)Panel(start+u*(span*i),start+u*(span*(i+1)),2.21f,roof);
                Rose(mid,normal,u,Mathf.Min(3.32f,span*.43f));
                continue;
            }
            float r=span*.5f-.36f;
            var top=mid+Up*8.32f;
            Arch(top,u,normal,r,3.02f,.18f,Iron,window);
            Arch(top+normal*.058f,u,normal,r+.155f,3.28f,.05f,Silver);
            foreach(float sign in new[]{-1f,1f})
                Beam(mid+u*sign*r+Up*2.18f,top+u*sign*r,normal,.105f,Iron);
            if(!window)continue;
            Vector3 sill=mid+Up*2.21f;
            var axis=mid-normal*.044f;
            Panel(start+u*(i*span),axis-u*r,2.21f,roof);
            Panel(axis+u*r,start+u*((i+1)*span),2.21f,roof);
            Beam(axis-u*r+Up*2.21f,axis+u*r+Up*2.21f,-normal,.13f,Silver);
            Beam(sill-u*r,sill+u*r,normal,.115f,Iron);
            // Quatrefoil and two miniature lancets.
            for(int sign=-1;sign<=1;sign+=2)
                Arch(top+normal*.081f+u*sign*r*.5f,u,normal,r*.5f,1.03f,.058f,Silver);
            Ring(top+Up*1.47f+normal*.10f,u,Up,Mathf.Min(.58f,r*.29f),.073f,Iron,18);
            for(int j=1;j<8;j++){
                var a=sill+u*r*(j*.25f-1)+normal*.066f;
                Beam(a,a+Up*.51f,normal,.046f,Stone);
            }
            Beam(sill-u*r+Up*.52f,sill+u*r+Up*.52f,normal,.072f,Silver);
            if(normal.x<0||normal.z>0)Shaft(mid,normal,u,r);
        }
    }
    void Rose(Vector3 p,Vector3 n,Vector3 u,float r)
    {
        Vector3 c=p+n*.043f+Up*7.53f;
        for(int i=0;i<48;i++){
            Vector3 D(int j)=>u*Mathf.Cos(j*Mathf.PI/24)+Up*Mathf.Sin(j*Mathf.PI/24);
            m.Tri(c,c+D(i)*r,c+D(i+1)*r,n,Glass,0);
        }
        Ring(c+n*.016f,u,Up,r+.24f,.26f,Stone,48);
        Ring(c+n*.023f,u,Up,r+.09f,.115f,Silver,48);
        for(int i=0;i<12;i++){
            float t=(i+.5f)*Mathf.PI/6;
            var d=u*Mathf.Cos(t)+Up*Mathf.Sin(t);
            Ring(c+d*r*.746f+n*.028f,u,Up,r*.203f,.035f,Iron,16);
        }
        Sun(c+n*.052f,u,Up,r,Silver);
        Arch(c+Up*.16f,u,n,r+.36f,r+.93f,.15f,Stone);
        for(int sign=-1;sign<=1;sign+=2){
            Pier(p+u*sign*(r+.364f),7.72f,.31f,false);
            var candle=p+u*sign*r*.68f+n*.195f;
            LightField(candle,2.7f,true);
            for(int i=0;i<4;i++){
                var t0=candle+u*i*.117f;
                float h=1.53f+(i%3)*.14f;
                Column(t0,1,h,.049f,Wax,5);Column(t0,h,h+.104f,.029f,Flame,4);
            }
        }
        for(int j=-1;j<=1;j++){
            var q=p+u*(j*1.08f)+n*.056f+Up*3.27f;
            m.Quad(q-u*.49f-Up*1.9f,q+u*.49f-Up*1.9f,q+u*.49f,q-u*.49f,n,Iron);
            Arch(q,u,n,.49f,.74f,.065f,Silver);
        }
    }
    void Shaft(Vector3 mid,Vector3 nrm,Vector3 u,float r)
    {
        var along=nrm-u*.41f;
        for(int j=0;j<24;j++)for(int i=-Mathf.CeilToInt(r*2);i<=Mathf.CeilToInt(r*2);i++){
            float d=j*.5f+.25f,side=i*.5f;
            Vector3 q=mid+along*d+u*side;
            int x=Mathf.FloorToInt(q.x*2),z=Mathf.FloorToInt(q.z*2);
            if(x<0||x>=stride||z<0||z>=stride||!Floor(x/2,z/2))continue;
            float mask=Mathf.Clamp01((r-Mathf.Abs(side))*3)*Mathf.Clamp01((d-1)*2)*
                Mathf.Clamp01((10.8f-d-2.56f*(side*side)/(r*r))*2);
            if(d>6.8f && (Mathf.Abs(side)<.29f||Mathf.Abs(d-8.4f+side*side*.35f)<.29f))mask*=.1f;
            if(Mathf.Abs(d-1.8f)<.22f)mask*=.23f;
            int k=z*stride+x;
            irradiance[k].r=(byte)Mathf.Max(irradiance[k].r,mask*245);
        }
        // Soft light extends inward from the actual aperture, not from a world-space particle system.
        for(int j=0;j<2;j++){
            var c=mid+Up*(8.1f-j*2.12f)+nrm*.14f;
            var end=c+along*(c.y-1.02f)-Up*(c.y-1.02f);
            rays.Quad(c-u*r,c+u*r,end+u*r*1.1f,end-u*r*1.1f,Up,0,0,1,1,0);
        }
    }
    void Bundle(Vector3 p)
    {
        // Close the square footprint around the rounded shaft at both ends.
        void Cap(float y,Vector3 normal,float material){
            var o=p+Up*y;
            m.Quad(o-Vector3.right-Vector3.forward,o-Vector3.right+Vector3.forward,
                o+Vector3.right+Vector3.forward,o+Vector3.right-Vector3.forward,normal,material);
        }
        Cap(1,Up,Flagstone);Cap(roof,-Up,Vault);
        Column(p,1,roof-.015f,1.024f,Stone,12);
        Column(p,roof-.32f,roof-.01f,1.22f,Iron,12);
        Column(p,1,1.25f,1.16f,Iron,12);
        Column(p,1.25f,1.38f,1.137f,Silver,12);
        Column(p,1.38f,2.52f,1.093f,Stone,12);
        Column(p,2.52f,2.68f,1.14f,Iron,12);
        Column(p,2.68f,2.78f,1.13f,Silver,12);
        Column(p,7.86f,8.17f,1.144f,Iron,12);
        Column(p,8.17f,8.26f,1.24f,Silver,12);
        Column(p,8.26f,8.49f,1.29f,Stone,12);
        foreach(var axis in normals){
            Vector3 v=axis;
            Vector3 u=Vector3.Cross(Up,v);
            Column(p+v*.916f,2.78f,8.1f,.174f,Stone,6);
            Column(p+v*.916f,7.81f,8.06f,.231f,Silver,6);
            Vector3 c=p+v*1.078f+Up*2.12f;
            m.Quad(c-u*.22f-Up*.715f,c+u*.22f-Up*.715f,c+u*.22f,c-u*.22f,v,Iron);
            Arch(c,u,v,.22f,.33f,.036f,Silver);
        }
    }
    void Roofline(Vector3 center,Vector3 u,Vector3 v,int width,int length,int id)
    {
        if(width<10)return;
        // Halls can have clipped corners. Inset the roof until its four
        // edges sit on the vault instead of cantilevering over open sky.
        var a=center+Up*roof;
        float half=width*.5f-.15f,depth=length*.5f-.15f;
        bool Supported(float edge,float end){
            var p=center+edge*u+end*v;
            return Floor(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.z));
        }
        while(half>3 && depth>3 &&
            !(Supported(half,depth)&&Supported(-half,depth)&&Supported(half,-depth)&&Supported(-half,-depth))){
            half-=.5f;depth-=.5f;
        }
        if(half<=3)return;
        var x=u*half;var z=v*depth;
        var peak=a+Up*Mathf.Min(7,width*.27f);
        for(int sign=-1;sign<=1;sign+=2){
            var edge=a+x*sign;
            m.Quad(edge-z,edge+z,peak+z,peak-z,Up+u*sign,Vault);
            m.Tri(a+x+z*sign,a-x+z*sign,peak+z*sign,v*sign,Stone,0);
            var foot=center+(u*(half-1.45f)+v*(depth-1.45f))*sign;
            float top=roof+3+Mathf.Abs((id+sign*3)%5);
            Column(foot,roof,top,1.48f,Stone);
            Column(foot,top-.75f,top-.55f,1.53f,Iron);
            Column(foot,top-.15f,top+.14f,1.67f,Silver);
            var tip=foot+Up*(top+6.7f);
            for(int k=0;k<8;k++){
                Vector3 Edge(int i)=>Quaternion.Euler(0,i*45,0)*Vector3.right*1.68f;
                var basePoint=foot+Up*(top+.14f);
                m.Tri(basePoint+Edge(k),basePoint+Edge(k+1),tip,Edge(k)+Edge(k+1),Iron,0);
            }
            Column(foot,tip.y-.65f,tip.y+1.25f,.10f,Silver,6);
        }
    }

    void Hall(Room room)
    {
        var b=room.bounds;
        bool alongZ=b.size.z>=b.size.x;
        int width=Mathf.Min(b.size.x,b.size.z),length=Mathf.Max(b.size.x,b.size.z);
        Vector3 u=alongZ?Vector3.right:Vector3.forward,v=alongZ?Vector3.forward:Vector3.right;
        var mid=new Vector3(b.xMin+b.size.x*.5f,0,b.zMin+b.size.z*.5f);
        Roofline(mid,u,v,width,length,room.id);
        if(width>12&&Floor((int)mid.x,(int)mid.z)){
            float radius=Mathf.Min(4.8f,width*.157f);
            Sun(mid+Up*1.017f,Vector3.right,Vector3.back,radius,Inlay);
            Ring(mid+Up*1.016f,Vector3.right,Vector3.back,radius+.19f,.041f,Silver,64);
        }
        if(width>=18&&room.type==RoomType.Normal){
            int count=Mathf.Max(1,(length-6)/8);
            float span=width*.5f-(width/4+1);
            Vector3 prev=default;
            bool previousPair=false;
            for(int k=1;k<=count;k++){
                var c=mid+v*(k*length/(count+1)-length*.5f);
                var spring=c+Up*8.3f;
                bool pair=true;
                for(int sign=-1;sign<=1;sign+=2){
                    var center=c+u*span*sign;
                    var core=(int)center.x+n*(int)center.z;
                    if(piers[core])Bundle(center);
                    else if(Floor((int)center.x,(int)center.z))pair=false;
                }
                if(!pair){previousPair=false;continue;}
                Arch(spring,u,v,span,5.49f,.22f,Stone);
                Arch(spring-v*.02f,u,-v,span,5.49f,.22f,Stone);
                Arch(spring+v*.03f,u,v,span-.16f,5.28f,.067f,Silver);
                for(int sign=-1;sign<=1;sign+=2){
                    var foot=c+u*span*sign;
                    if(!piers[(int)foot.x+n*(int)foot.z]&&!Floor((int)foot.x,(int)foot.z)){
                        Pier(foot-u*sign*.86f,8.31f,.29f,false);
                        Pier(foot+v*.89f,8.31f,.27f,true);
                    }
                    if(!previousPair)continue;
                    var axis=(spring-prev)*.5f;
                    var center=prev+axis;
                    Arch(center+u*span*sign,v,-u*sign,axis.magnitude,4.6f,.15f,Silver);
                    var diag=axis+u*span*sign;
                    Arch(center,diag.normalized,Up,diag.magnitude,5.5f,.12f,Stone);
                }
                if(previousPair){
                    var boss=(spring+prev)*.5f;
                    Column(new Vector3(boss.x,0,boss.z),13.44f,roof,.41f,Silver,12);
                }
                prev=spring;previousPair=true;
            }
        }
        Publish(walls,m,"VaultRibs_"+room.id,surface,true);
    }
}
