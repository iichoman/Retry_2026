using UnityEngine;
using UnityEngine.Rendering;

// The server sends one complete path per storm, including to late joiners.
// Keep this sampler in step with Env::Dust. Never resolve online damage here.
public sealed class SandstormView : MonoBehaviour
{
    public const int Kind=6, Lifetime=22000;
    EnvironmentState path;
    MeshRenderer dust, veil;
    NetworkBootstrap session;
    Player_State solo;
    System.Random rng;
    float wait, search;
    long pulse;
    bool online;

    public static SandstormView Install(Transform parent,int seed)
    {
        var root=new GameObject("Sirocco");
        root.transform.SetParent(parent,false);
        var storm=root.AddComponent<SandstormView>();
        storm.online=NetworkRuntime.IsOnline;
        storm.rng=new System.Random(seed ^ 0x5317);
        storm.wait=storm.rng.Next(22,34);
        var owner=root.AddComponent<DungeonMasonryResources>();
        var detail=CaveTheme.MakeDetail();owner.Own(detail);
        MeshRenderer Layer(string label,Mesh mesh,bool screen)
        {
            var go=new GameObject(label);go.transform.SetParent(root.transform,false);
            var mat=new Material(Resources.Load<Shader>("Sandstorm"));
            mat.SetTexture("_Detail",detail);
            mat.SetFloat("_Screen",screen?1:0);
            mat.SetInt("_Depth",(int)(screen?CompareFunction.Always:CompareFunction.LessEqual));
            mat.renderQueue=screen?3150:3010;
            owner.Own(mat);owner.Own(mesh);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;
            r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;r.enabled=false;
            return r;
        }
        storm.dust=Layer("Drifting sand",Plumes(),false);
        var quad=new Mesh{name="Wind veil",vertices=new[]{Vector3.zero,Vector3.right,Vector3.one,Vector3.up},
            triangles=new[]{0,1,2,0,2,3},bounds=new Bounds(Vector3.zero,Vector3.one*200)};
        storm.veil=Layer("Blowing sand",quad,true);
        return storm;
    }

    static Mesh Plumes()
    {
        const int sides=64,rows=8,layers=3;
        var v=new Vector3[layers*(sides+1)*(rows+1)];var uv=new Vector2[v.Length];
        var indices=new int[sides*rows*layers*6];int k=0,j=0;
        for(int l=0;l<layers;l++)for(int y=0;y<=rows;y++)for(int x=0;x<=sides;x++){
            float u=x/(float)sides,h=y/(float)rows,a=u*2*Mathf.PI+l;
            float wave=Mathf.Sin(a*5+3*h)+.55f*Mathf.Cos(a*9-4*h);
            float radius=(1-.24f*l)*(1-.22f*h+.064f*h*wave);
            v[k]=new Vector3(Mathf.Cos(a)*radius,h*(.94f+.19f*wave+.09f*l)-.03f,Mathf.Sin(a)*radius);
            uv[k]=new Vector2(u*3+l*.33f,h);
            if(x<sides && y<rows){
                indices[j++]=k;indices[j++]=k+1;indices[j++]=k+sides+1;
                indices[j++]=k+1;indices[j++]=k+sides+2;indices[j++]=k+sides+1;
            }
            k++;
        }
        return new Mesh{name="Three dust fronts",vertices=v,uv=uv,triangles=indices};
    }

    public static bool Sample(EnvironmentState s,long now,out Vector3 center,out float radius)
    {
        center=default;radius=0;
        long age=now-(s.deadline-Lifetime);
        if(s.state!=1||age<0||age>=Lifetime)return false;
        float d=s.length*age/Lifetime;
        center=new Vector3(s.x+d*s.dx,s.y,s.z+d*s.dz);
        radius=Mathf.SmoothStep(2,s.width,age/14500f)*Mathf.SmoothStep(0,1,age/1700f)
            *Mathf.SmoothStep(0,1,(Lifetime-age)/3000f);
        return true;
    }

    public void Apply(EnvironmentState s,NetworkBootstrap source)
    {
        if(s.version!=1||s.kind!=Kind||s.state!=1||s.serial<=path.serial||s.deadline<=0||
           !float.IsFinite(s.x+s.y+s.z+s.dx+s.dz+s.width+s.length)||
           Mathf.Abs(s.dx*s.dx+s.dz*s.dz-1)>.001f||s.width<2||s.width>20||s.length<1||s.length>64)return;
        online=true;session=source;path=s;
    }
    public void Clear(){path=default;Hide();}
    void Hide(){dust.enabled=veil.enabled=false;}
    public bool RenderAt(long now,Vector3? player)
    {
        if(!Sample(path,now,out var center,out float radius)||radius<.01f){
            Hide();return false;
        }
        var t=dust.transform;
        t.position=center;t.localScale=new Vector3(radius,Mathf.Min(17,radius*1.6f),radius);
        t.rotation=Quaternion.Euler(0,(now-path.deadline)*.009f,0);
        dust.enabled=true;
        dust.sharedMaterial.SetFloat("_Amount",Mathf.Min(1,radius*.48f));
        Vector3 delta=player.GetValueOrDefault()-center;delta.y=0;
        float inside=radius-delta.magnitude;
        veil.enabled=player.HasValue && inside>=0;
        if(!veil.enabled)return false;
        veil.transform.position=player.Value;
        veil.sharedMaterial.SetFloat("_Amount",Mathf.SmoothStep(.35f,1,inside/3)*Mathf.Min(1,radius*.6f));
        return true;
    }

    void LateUpdate()
    {
        if(online||NetworkRuntime.IsOnline){
            online=true;
            if(!session||!session.LocalPlayer){Hide();return;}
            var local=session.LocalPlayer;
            RenderAt(ServerClock.NowMs,local.TryGetComponent<Player_State>(out var state)&&state.IsDead?
                (Vector3?)null:local.transform.position);
            return;
        }
        if(!solo && (search-=Time.deltaTime)<=0){solo=FindFirstObjectByType<Player_State>();search=1;}
        if(!solo||solo.IsDead){Hide();return;}
        long ms=(long)(Time.timeAsDouble*1000);
        if(path.state==0 && (wait-=Time.deltaTime)<=0){
            var dir=Quaternion.Euler(0,rng.Next(8)*45,0)*Vector3.forward;
            var start=solo.transform.position-dir*24;
            path=new EnvironmentState{state=1,deadline=ms+Lifetime,x=start.x,y=1,z=start.z,
                dx=dir.x,dz=dir.z,width=rng.Next(12,16),length=48};
            pulse=ms+2000;
        }
        bool hit=RenderAt(ms,solo.transform.position);
        if(path.state==0)return;
        if(ms>=path.deadline){path.state=0;wait=rng.Next(32,59);return;}
        if(ms>=pulse){pulse=ms+1000;if(hit)solo.TakeOfflineDamage(5,null,false);}
    }
}
