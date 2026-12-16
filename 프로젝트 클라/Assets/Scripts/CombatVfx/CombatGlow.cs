using UnityEngine;
using UnityEngine.Rendering;

// Share the seven brush materials across actors and pooled hits. All colour
// and lifecycle changes belong to individual particle systems or vertex data.
[ExecuteAlways]
public sealed class CombatGlow : MonoBehaviour
{
    public enum Brush { Slash, Blade, Ember, Shard, Star, Bubble, Flash, Wisp }
    const int BrushCount=(int)Brush.Wisp+1;
    static readonly Material[] shared=new Material[BrushCount];
    static readonly int[] users=new int[BrushCount];
    int owned;

    static Material Paint(Renderer renderer,Brush style)
    {
        var holder=renderer.GetComponent<CombatGlow>() ?? renderer.gameObject.AddComponent<CombatGlow>();
        int i=(int)style;
        if((holder.owned & 1<<i)==0){holder.owned|=1<<i;users[i]++;}
        if(!shared[i]){
            var mat=new Material(Resources.Load<Shader>("CombatGlow")){name="Combat "+style,hideFlags=HideFlags.DontSave};
            mat.SetFloat("_Mode",i);shared[i]=mat;
        }
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        renderer.sharedMaterial=shared[i];
        return shared[i];
    }
    void OnDestroy()
    {
        for(int i=0;i<shared.Length;i++){
            if((owned & 1<<i)==0||--users[i]>0||!shared[i])continue;
            if(Application.isPlaying)Destroy(shared[i]);else DestroyImmediate(shared[i]);
            shared[i]=null;
        }
        owned=0;
    }

    public static Material Slash(MeshRenderer renderer)=>Paint(renderer,Brush.Slash);

    static void Particles(ParticleSystem ps,Brush style,Color tint,float size,float lifetime)
    {
        ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
        var renderer=ps.GetComponent<ParticleSystemRenderer>();
        Paint(renderer,style);renderer.renderMode=ParticleSystemRenderMode.Billboard;
        var main=ps.main;
        main.startColor=tint;
        main.startSize=new ParticleSystem.MinMaxCurve(size*.52f,size*1.22f);
        main.startLifetime=new ParticleSystem.MinMaxCurve(lifetime*.58f,lifetime);
        main.startRotation=new ParticleSystem.MinMaxCurve(-.47f,.47f);
        var fade=ps.colorOverLifetime;
        var gradient=new Gradient();
        gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.Lerp(Color.white,tint,.55f),1)},
            new[]{new GradientAlphaKey(.06f,0),new GradientAlphaKey(1,.12f),new GradientAlphaKey(.82f,.47f),new GradientAlphaKey(0,1)});
        fade.enabled=true;fade.color=gradient;
        var scale=ps.sizeOverLifetime;
        scale.enabled=true;scale.size=new ParticleSystem.MinMaxCurve(1,
            AnimationCurve.EaseInOut(0,style==Brush.Bubble?.35f:1,1,style==Brush.Bubble?1:.15f));
    }

    // Element affinities are deliberately lower on the body and fainter than
    // a current debuff. In particular, a shock knight never looks stunned.
    public static void Status(GameObject visual,int index,bool affinity)
    {
        if(!visual.TryGetComponent<ParticleSystem>(out var ps))return;
        bool stun=index==2 && !affinity;
        Color tint=index switch {
            0=>new Color(1,.28f,.042f),1=>new Color(.31f,.82f,1),
            2=>new Color(1,.79f,.19f),_=>new Color(.49f,1,.18f)
        };
        if(affinity)tint.a=.55f;
        var brush=index==0?Brush.Ember:index==1?Brush.Shard:index==2?Brush.Star:Brush.Bubble;
        float size=index==0?.31f:stun?.25f:index==3?.18f:.214f;
        Particles(ps,brush,tint,affinity?size*.72f:size,stun?1.18f:.84f);
        float height=affinity?.48f:stun?1.98f:index==1?1.12f:.32f;
        visual.transform.localPosition=Vector3.up*height;
        visual.transform.localRotation=Quaternion.identity;
        var main=ps.main;main.loop=true;main.maxParticles=42;
        main.simulationSpace=ParticleSystemSimulationSpace.Local;
        main.startSpeed=stun?0:.15f;main.gravityModifier=0;
        var shape=ps.shape;shape.enabled=true;
        shape.shapeType=ParticleSystemShapeType.Circle;shape.rotation=new Vector3(90,0,0);
        shape.radius=stun?.33f:.39f;shape.radiusThickness=stun?.03f:.51f;
        shape.arcMode=stun?ParticleSystemShapeMultiModeValue.Loop:ParticleSystemShapeMultiModeValue.Random;
        shape.arcSpeed=1;
        var emission=ps.emission;emission.enabled=true;
        emission.rateOverTime=affinity?9:stun?6:index==0?42:index==1?36:24;
        var velocity=ps.velocityOverLifetime;velocity.enabled=true;
        velocity.space=ParticleSystemSimulationSpace.Local;
        velocity.y=stun?0:index==1?-.81f:index==0?1.63f:1.15f;
        velocity.orbitalY=stun?0:index==1?-2.4f:1.2f;
        if(index!=0)StatusWisp(visual,index,affinity,height,tint);
        if(ps.gameObject.activeInHierarchy)ps.Play(false);
    }

    static void StatusWisp(GameObject fx,int index,bool affinity,float height,Color tint)
    {
        var ribbon=fx.transform.Find("Status orbit");
        if(affinity){if(ribbon)ribbon.gameObject.SetActive(false);return;}
        if(ribbon){ribbon.gameObject.SetActive(true);return;}
        var go=new GameObject("Status orbit");
        go.transform.SetParent(fx.transform,false);
        var line=go.AddComponent<LineRenderer>();Paint(line,Brush.Wisp);
        bool stun=index==2, frost=index==1;
        line.useWorldSpace=false;line.positionCount=41;
        line.widthMultiplier=stun?.046f:frost?.122f:.081f;
        tint.a=stun?.82f:frost?.66f:.45f;
        line.startColor=line.endColor=tint;
        for(int i=0;i<=40;i++){
            float u=i/40f,a=u*Mathf.PI*(stun?2:3);
            float radius=stun?.34f:frost?.45f-u*.105f:.42f;
            float y=stun?height+Mathf.Sin(a)*.045f:frost?.09f+.51f*u:.21f+.90f*u;
            line.SetPosition(i,new Vector3(radius*Mathf.Cos(a),y-height,radius*Mathf.Sin(a)));
        }
    }

    public static void Blade(GameObject fx,int element,Color tint)
    {
        var line=fx.GetComponent<LineRenderer>();
        if(line){
            Paint(line,Brush.Blade);line.positionCount=2;
            line.useWorldSpace=true;line.textureMode=LineTextureMode.Stretch;
            line.widthMultiplier=element==3?.24f:.32f;
            line.widthCurve=new AnimationCurve(new Keyframe(0,.27f),new Keyframe(.23f,1),new Keyframe(.85f,.8f),new Keyframe(1,.08f));
            line.startColor=new Color(tint.r,tint.g,tint.b,.55f);
            line.endColor=Color.Lerp(tint,Color.white,.22f);
        }
        if(!fx.TryGetComponent<ParticleSystem>(out var ps))return;
        Particles(ps,element==1?Brush.Ember:element==2?Brush.Shard:Brush.Star,tint,element==1?.17f:.083f,.46f);
        var main=ps.main;main.simulationSpace=ParticleSystemSimulationSpace.World;
        main.maxParticles=36;main.startSpeed=.16f;main.gravityModifier=0;
        var emission=ps.emission;emission.enabled=true;emission.rateOverTime=element==1?44:25;
        var velocity=ps.velocityOverLifetime;velocity.enabled=true;velocity.space=ParticleSystemSimulationSpace.World;
        velocity.y=element==1?.87f:element==2?-.37f:.12f;
        ps.Play(false);
    }

    // Called once per new pool entry, before Play emits the authored bursts.
    public static void Impact(PooledCombatEffect fx)
    {
        if(fx.Particles==null)return;
        foreach(var ps in fx.Particles){
            if(!ps)continue;
            if(ps.name=="Contact flash"){
                Particles(ps,Brush.Flash,new Color(1,.83f,.53f),1.38f,.151f);
                var main=ps.main;main.startSpeed=0;
            }else if(ps.name=="Short gold sparks"){
                Particles(ps,Brush.Shard,new Color(1,.49f,.115f),.107f,.32f);
                var main=ps.main;main.startSpeed=new ParticleSystem.MinMaxCurve(1.9f,5.7f);
                main.gravityModifier=.68f;
                var r=ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode=ParticleSystemRenderMode.Stretch;r.lengthScale=1.48f;r.velocityScale=.046f;
            }
        }
    }
}
