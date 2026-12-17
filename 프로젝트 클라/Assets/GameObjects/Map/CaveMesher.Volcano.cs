using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Rendering;

// Snow and magma share the base contour and hidden chambers. Open rooms have a separate rim.
// Only the lava bed is solid. The animated skin and cascades never obstruct a camera or an attack.
internal sealed partial class CaveMesher
{
    Material melt;
    Drawing streams,submerged;
    readonly Vector3[] clipped=new Vector3[4];

    void InitBasalt()
    {
        surface.SetFloat("_Volcanic",1);
        surface.SetFloat("_Dust",0);
        surface.SetFloat("_Glow",.08f);
        surface.SetColor("_Ground",new Color(.391f,.42f,.52f));
        surface.SetColor("_Rock",new Color(.324f,.335f,.399f));
        surface.SetColor("_Crystal",new Color(.58f,.66f,.89f));
        surface.SetColor("_Haze",new Color(.27f,.235f,.32f));
        surface.SetFloat("_Scale",.147f);
        surface.name="Basalt and ash";
        var cracks=BasaltPlates();
        resources.Own(cracks);
        surface.SetTexture("_GroundTex",cracks);
        melt=new Material(Resources.Load<Shader>("MoltenRiver")){name="Magma currents"};
        resources.Own(melt);
        melt.SetTexture("_Crust",cracks);
        melt.SetTexture("_Flow",surface.GetTexture("_Detail"));
        streams=new Drawing();
        ash=new Material(Resources.Load<Shader>("VolcanoHorizon")){name="Caldera horizon"};
        resources.Own(ash);
        ash.SetTexture("_Noise",surface.GetTexture("_Detail"));
        ash.SetFloat("_Phase",(seed&1023)*.0041f);
        skyline=new Drawing();
        if(!NetworkRuntime.IsOnline)submerged=new Drawing();
    }

    // Periodic Voronoi field. Store distance to a fracture and the colour of
    // each slab once instead of searching neighbouring cells for every pixel.
    static Texture2D BasaltPlates()
    {
        const int n=256,repeat=6;
        var pixels=new Color32[n*n];
        for(int j=0;j<n;j++)for(int i=0;i<n;i++){
            float x=i*(float)repeat/n,z=j*(float)repeat/n;
            float first=100,second=100,tint=1;
            for(int v=(int)z-1;v<=(int)z+1;v++)for(int u=(int)x-1;u<=(int)x+1;u++){
                uint hash=DungeonSetDressing.Hash(4163,(u+repeat)%repeat,(v+repeat)%repeat);
                float dx=u+.12f+.76f*(hash&255)/255f-x,dz=v+.12f+.76f*((hash>>8)&255)/255f-z;
                float d=dx*dx+dz*dz;
                if(d<first){second=first;first=d;tint=.76f+.23f*((hash>>16)&255)/255f;}
                else if(d<second)second=d;
            }
            float rim=Mathf.Sqrt(second)-Mathf.Sqrt(first);
            float val=tint*(.41f+.59f*Mathf.SmoothStep(0,1,rim*19));
            pixels[i+j*n]=new Color(val,val,val,Mathf.Clamp01(rim*2));
        }
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,true){name="Basalt plates",filterMode=FilterMode.Trilinear};
        tex.SetPixels32(pixels);tex.Apply(true,true);return tex;
    }

    void LavaTile(int x,int z,int k)
    {
        var field=generator.Lava;
        Vector3 V(int u,int v)=>new(u,field.Height(u,v),v);
        var a=V(x,z);var b=V(x,z+1);var c=V(x+1,z+1);var d=V(x+1,z);
        bool wet=field.Hazard(new Vector3Int(x,0,z));
        var bed=wet && submerged!=null?submerged:floor;
        bed.Quad(a,b,c,d,Vector3.up,0,.61f+.37f*Shade(k),.61f+.37f*Shade(k+stride),
            .61f+.37f*Shade(k+stride+1),.61f+.37f*Shade(k+1));
        if(!wet)return;
        ClipMelt(a,b,c);ClipMelt(a,c,d);
        int radius=5;
        for(int j=-radius;j<=radius;j++)for(int i=-radius;i<=radius;i++){
            int near=k+i+stride*j;
            int strength=Mathf.RoundToInt(244f/(1+.8f*(i*i+j*j)));
            if(strength>irradiance[near].r)irradiance[near].r=(byte)strength;
        }
    }

    // Intersect each terrain triangle with the melt plane, reusing exactly
    // the saddle diagonal sampled by the C++ session. No z-fighting over dry ground.
    void ClipMelt(Vector3 a,Vector3 b,Vector3 c)
    {
        const float y=LavaField.Surface;
        int count=0;
        void EdgePoint(Vector3 p,Vector3 q)
        {
            bool wet=p.y<y;
            if(wet)clipped[count++]=new Vector3(p.x,y,p.z);
            if(wet!=(q.y<y))clipped[count++]=Vector3.LerpUnclamped(p,q,(y-p.y)/(q.y-p.y));
        }
        EdgePoint(a,b);EdgePoint(b,c);EdgePoint(c,a);
        if(count==4)streams.Quad(clipped[0],clipped[1],clipped[2],clipped[3],Vector3.up);
        else if(count==3)streams.Tri(clipped[0],clipped[1],clipped[2],Vector3.up,0,0);
    }

    void BasaltEdge(int x,int z,Vector3 n,Vector3 side,Vector3 chord)
    {
        if(generator.Breakables.ReservedApproach(new Vector3Int(x,0,z)))return;
        var foot=mid[0];foot.y=.37f;
        if(crag[Index(x,z)]!=0){Rim(x,z,n,side,foot);return;}
        bool bank=generator.Lava.Centimetres(x,z)>24;
        float h=Mathf.Clamp01(.47f+.6f*Noise(foot,.145f)+.26f*Noise(foot,.32f));
        float roll=Roll(x,z,356);
        if(bank && roll<.096f && chord.sqrMagnitude<.01f &&
            generator.Lava.Ground(foot+offset+n*1.23f)<.71f){
            Cascade(foot,n,side,Mathf.Min(mid[8].y-.65f,4.4f+2.3f*h),.25f+Roll(x,z,27)*.36f);
            return;
        }
        if(!bank && roll<.034f && chord.sqrMagnitude<.01f){
            Lantern(foot+Vector3.up*2.09f,n);Illuminate(x,z,true);return;
        }
        if(roll>.36f+.53f*h)return;
        float lean=Noise(foot,.13f)*.88f;
        float height=Mathf.Min(mid[8].y-.4f,1.4f+h*5.8f+Roll(x,z,197)*1.56f);
        float radius=.37f+Roll(x,z,61)*.25f;
        var basePoint=foot-n*(radius*.61f);
        Basalt(basePoint,Vector3.up*height+side*lean+n*(.15f+.52f*h),radius,x,z);
        if(bank||h>.52f)Basalt(foot+n*(bank?.31f:.01f)+side*.18f,
            Vector3.up*height*(.28f+Roll(x,z,712)*.31f)+side*lean*.52f+n*.13f,radius*.72f,x+1,z);
    }

    void Basalt(Vector3 p,Vector3 axis,float radius,int x,int z,Drawing target=null)
    {
        target??=deposits;
        float phase=Roll(x,z,3546)*1.3f;
        int sides=5+Mathf.FloorToInt(Roll(x,z,77)*2.99f);
        var end=p+axis;
        Vector3 Ring(int j){
            float a=phase+(j%sides)*(Mathf.PI*2/sides);
            return new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*radius*(.91f+.14f*Roll(x,z,432+j%sides));
        }
        Vector3 Crown(Vector3 d)=>end+d*.91f+Vector3.up*(d.x*.29f+d.z*.14f);
        for(int i=0;i<sides;i++){
            var a=Ring(i);var b=Ring(i+1);
            var u=Crown(a);var v=Crown(b);var low=Vector3.down*.085f;
            target.Quad(p+a,p+b,v+low,u+low,a+b,.5f,.52f,.52f,.95f,.95f);
            target.Quad(u+low,v+low,v-b*.16f,u-a*.16f,a+b+Vector3.up,.5f);
            target.Tri(u-a*.16f,v-b*.16f,end,Vector3.up,.5f,0);
        }
    }
    void Cascade(Vector3 foot,Vector3 n,Vector3 side,float height,float radius)
    {
        Vector3 Point(int k,int j){
            float t=k/12f;
            // foot is above zero. Interpolate in world height all the way through the surface.
            var p=foot;
            p.y=Mathf.Lerp(foot.y+height,LavaField.Surface-.12f,t);
            float width=radius*(.97f-.28f*t+.5f*Mathf.Pow(t,7));
            return p+n*(.025f+1.21f*Mathf.Sqrt(t)-.35f*j*j*width)+side*j*width;
        }
        for(int k=0;k<12;k++)for(int j=-1;j<=0;j++)
            streams.Quad(Point(k,j),Point(k,j+1),Point(k+1,j+1),Point(k+1,j),n,1);
        // A low, broken crown where the stream runs into the pool.
        var impact=Point(12,0)+Vector3.up*.125f;
        Vector3 Ripple(int i,float d,float height){
            float t=(i%12)*Mathf.PI/6;
            return impact+radius*d*(side*Mathf.Cos(t)+n*Mathf.Sin(t)*.78f)+Vector3.up*height;
        }
        for(int i=0;i<12;i++){
            var a=Ripple(i,1.05f,.053f+.05f*Mathf.Sin(i*2.4f));
            var b=Ripple(i+1,1.05f,.053f+.05f*Mathf.Sin(((i+1)%12)*2.4f));
            streams.Quad(a,b,Ripple(i+1,1.67f,-.045f),Ripple(i,1.67f,-.045f),Vector3.up,.65f);
        }
        var lip=Point(0,0);
        Basalt(lip-Vector3.up*height-n*.28f,Vector3.up*(height-.09f),radius+.36f,(int)foot.x,(int)foot.z);
        streams.Quad(lip-n*1.8f-side*radius,lip-n*1.8f+side*radius,Point(0,1),Point(0,-1),Vector3.up,1);
    }

    void PublishLava(string suffix)
    {
        // Give the bed the same high traversal cost as server A*. Stranded agents can still exit.
        if(submerged!=null)Publish(floorRoot,"MeltBed"+suffix,submerged,true,false,false,false,true);
        PublishScenery(streams,"Lava"+suffix,melt);
        PublishScenery(skyline,"CalderaSky"+suffix,ash);
    }
    void PublishScenery(Drawing data,string label,Material material)
    {
        if(data.positions.Count==0)return;
        var mesh=data.Build(label,true);
        resources.Own(mesh);
        var node=new GameObject(label);
        node.transform.SetParent(wallRoot,false);node.transform.localPosition=offset;
        node.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
        node.AddComponent<MeshFilter>().sharedMesh=mesh;
        var r=node.AddComponent<MeshRenderer>();r.sharedMaterial=material;
        r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
        if(Application.isPlaying)mesh.UploadMeshData(true);
    }
}
