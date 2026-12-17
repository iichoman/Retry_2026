using UnityEngine;
using UnityEngine.Rendering;
using Unity.AI.Navigation;

// Local sky dome / directional key. The preview does not edit the active scene's render settings.
public sealed class DesertDaylight : MonoBehaviour
{
    public static readonly Vector3 Sun=new Vector3(-.465f,.345f,.815f).normalized;
    Light previousSun,day;
    public static Material Create(Transform parent,DungeonMasonryResources owner)
    {
        var node=new GameObject("Desert sun and horizon");
        node.transform.SetParent(parent,false);
        var lighting=node.AddComponent<DesertDaylight>();
        if(Application.isPlaying)lighting.previousSun=RenderSettings.sun;
        var key=node.AddComponent<Light>();
        lighting.day=key;
        key.type=LightType.Directional;key.color=new Color(1,.884f,.711f);key.intensity=2.65f;
        key.shadows=LightShadows.Soft;key.shadowStrength=1;key.shadowBias=.35f;key.shadowNormalBias=.32f;
        key.transform.rotation=Quaternion.LookRotation(-Sun);
        if(Application.isPlaying)RenderSettings.sun=key;
        var detail=MakeDetail();owner.Own(detail);
        Material CreateMaterial(string name){
            var shader=Resources.Load<Shader>(name);
            if(shader==null)throw new System.InvalidOperationException("Missing "+name);
            var m=new Material(shader){name=name};
            owner.Own(m);m.SetVector("_DesertSun",Sun);m.SetTexture("_Grain",detail);
            return m;
        }
        var sky=CreateMaterial("DesertSky");
        var shell=new GameObject("Open desert sky");
        shell.transform.SetParent(parent,false);
        var draw=new DesertDrawing();
        for(int i=0;i<6;i++){
            Vector3 n=(i%3==0?Vector3.right:i%3==1?Vector3.forward:Vector3.up)*(i<3?1:-1);
            Vector3 u=i%3==2?Vector3.right:Vector3.up,v=Vector3.Cross(u,n);
            draw.Quad(n-u-v,n+u-v,n+u+v,n-u+v,Color.white);
        }
        var mesh=draw.Finish("Horizon");
        mesh.bounds=new Bounds(Vector3.zero,Vector3.one*2400);
        owner.Own(mesh);
        shell.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=shell.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        renderer.sharedMaterial=sky;
        shell.AddComponent<NavMeshModifier>().ignoreFromBuild=true;
        return CreateMaterial("DesertSurface");
    }
    void OnDisable()
    {
        if(Application.isPlaying && RenderSettings.sun==day)RenderSettings.sun=previousSun;
    }
    void OnEnable()
    {
        if(Application.isPlaying && day!=null){previousSun=RenderSettings.sun;RenderSettings.sun=day;}
    }

    // Periodic multi-scale noise packed into one texture, sampled in world space.
    static Texture2D MakeDetail()
    {
        const int size=256;
        var tex=new Texture2D(size,size,TextureFormat.RGBA32,true,true){
            wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4,name="Wind and stone grain"};
        Color32[] pixels=new Color32[size*size];
        byte Noise(int x,int z,int period)
        {
            int n=size/period,mask=n-1;
            float Roll(int a,int b)=>(DungeonSetDressing.Hash(0x3973+period,a&mask,b&mask)&255);
            int i=x/period,j=z/period;
            float u=(x%period)/(float)period,v=(z%period)/(float)period;
            u=u*u*(3-2*u);v=v*v*(3-2*v);
            return (byte)Mathf.Lerp(Mathf.Lerp(Roll(i,j),Roll(i+1,j),u),Mathf.Lerp(Roll(i,j+1),Roll(i+1,j+1),u),v);
        }
        for(int j=0;j<size;j++)for(int i=0;i<size;i++)
            pixels[j*size+i]=new Color32(Noise(i,j,8),Noise(i,j,32),Noise(i,j,2),Noise(i,j,1));
        tex.SetPixels32(pixels);tex.Apply(true,true);return tex;
    }
}
