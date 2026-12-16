using UnityEngine;

// Per-renderer material instances preserve the imported shader and original material properties.
public sealed class MonsterHitFlash : MonoBehaviour
{
    private struct Surface { public Material material; public string property; public Color color; }
    private Surface[] surfaces;
    private Material[] owned;
    private float until;
    private bool flashing;
    private void Awake()
    {
        var list=new System.Collections.Generic.List<Surface>();
        var materials=new System.Collections.Generic.List<Material>();
        foreach(var renderer in GetComponentsInChildren<Renderer>(true))
        {
            if(!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))continue;
            if(renderer.GetComponent<CombatGlow>())continue;
            foreach(var material in renderer.materials)
            {
                materials.Add(material);
                string property=material.HasProperty("_BaseColor")?"_BaseColor":material.HasProperty("_Color")?"_Color":null;
                if(property!=null)list.Add(new Surface{material=material,property=property,color=material.GetColor(property)});
            }
        }
        surfaces=list.ToArray();owned=materials.ToArray();
    }
    public static void Play(GameObject actor)
    {
        var view=actor.GetComponent<MonsterHitFlash>() ?? actor.AddComponent<MonsterHitFlash>();
        view.until=Time.unscaledTime+.14f;view.flashing=true;
        view.Tint(1);
    }
    private void Tint(float strength)
    {
        foreach(var s in surfaces)if(s.material){
            Color bloom=Color.Lerp(new Color(1.5f,.30f,.09f,s.color.a),new Color(2.3f,2.05f,1.63f,s.color.a),strength);
            s.material.SetColor(s.property,Color.Lerp(s.color,bloom,strength));
        }
    }
    private void Update(){
        if(!flashing)return;
        if(Time.unscaledTime>=until)Restore();
        else Tint(Mathf.SmoothStep(0,1,(until-Time.unscaledTime)/.14f));
    }
    private void Restore(){if(surfaces!=null)foreach(var s in surfaces)if(s.material!=null)s.material.SetColor(s.property,s.color);flashing=false;}
    private void OnDisable()=>Restore();
    private void OnDestroy(){if(owned!=null)foreach(var m in owned)if(m!=null)Destroy(m);}
}
