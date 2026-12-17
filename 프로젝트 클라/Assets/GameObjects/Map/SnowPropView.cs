using UnityEngine;
using UnityEngine.Rendering;

// Presentation shared by packet-driven sessions, the offline scene and the editor preview.
public sealed class SnowPropView
{
    public const int Icicle=4, Snowman=5;
    public const int WarningMs=700, FallMs=350;
    const int BurstMs=1320;
    static readonly int Age=Shader.PropertyToID("_Age");
    readonly SnowPropKit kit;
    readonly Transform root, model;
    readonly float restY;
    TrapOutline danger;
    MeshRenderer debris;
    MaterialPropertyBlock properties;
    EnvironmentState current;
    long brokenAt;

    public SnowPropView(SnowPropKit kit, Transform parent, EnvironmentState state)
    {
        this.kit=kit;
        root=parent;
        if(state.kind==Snowman)
        {
            model=Draw(kit.snowman).transform;
            model.localRotation=Quaternion.LookRotation(new(state.dx,0,state.dz));
        }
        else
        {
            model=Draw(kit.icicle).transform;
            float ceiling=kit.RoofY(parent.position)-parent.position.y;
            float length=Mathf.Clamp(ceiling-2.23f,.75f,2.36f);
            restY=ceiling+.22f-length;
            model.localScale=new(1,length,1);
            model.localPosition=Vector3.up*restY;
            model.localRotation=Quaternion.Euler(0,(state.id%13)*27.5f,0);
        }
    }

    MeshRenderer Draw(Mesh mesh)
    {
        var part=new GameObject(mesh.name);
        part.transform.SetParent(root,false);
        part.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=part.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=kit.material;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        return renderer;
    }

    public void Apply(EnvironmentState state,bool wasPresent,long now)
    {
        current=state;
        if(state.state==3)
        {
            model.gameObject.SetActive(false);
            danger?.Hide();
            // Never replay destruction on a late join, reconnect or far-away player.
            if(wasPresent&&root.gameObject.activeInHierarchy){
                debris=Draw(state.kind==Snowman?kit.powder:kit.shards);
                brokenAt=now;
                properties=new MaterialPropertyBlock();
            }
        }
        else if(state.kind==Icicle && state.state!=0 && danger==null)
        {
            danger=new TrapOutline(root,state);
        }
        Render(now);
    }

    public bool Render(long now)
    {
        if(current.state==3)
        {
            if(debris==null)return false;
            float elapsed=Mathf.Max(0,now-brokenAt);
            if(elapsed>=BurstMs){debris.gameObject.SetActive(false);return false;}
            properties.SetFloat(Age,elapsed*.001f);
            debris.SetPropertyBlock(properties);
            return true;
        }
        if(current.state==0||current.kind!=Icicle)return false;
        float left=current.deadline-now;
        float fall=current.state==2?Mathf.Clamp01(1-left/FallMs):0;
        float countdown=Mathf.Clamp01((left+(current.state==1?FallMs:0))/(WarningMs+FallMs));
        // Leave the outline on the server's impact radius throughout the fall.
        danger.Show(1-countdown);
        float shake=current.state==1?.047f*(1-countdown+.25f):0;
        float phase=(now%1000)*.057f;
        model.localPosition=new Vector3(shake*Mathf.Sin(phase),restY*(1-fall*fall),shake*Mathf.Cos(phase));
        return true;
    }
}
