using UnityEngine;
using Unity.Mathematics;

public enum DungeonBiome { Stone, SnowCave, Desert, Volcano, Castle }

[CreateAssetMenu(menuName = "Retry/Cave Theme")]
public sealed class CaveTheme : ScriptableObject
{
    [Header("Tileable texture overrides (white uses procedural detail)")]
    public Texture2D ground, rock, crystal;
    [Min(.1f)] public float textureMeters = 4f;
    [Header("Surface and atmosphere")]
    public Color groundTint = new(.72f,.85f,.95f);
    public Color rockTint = new(.25f,.39f,.54f);
    public Color crystalTint = new(.34f,.86f,1f);
    public Color haze = new(.22f,.41f,.58f);
    [Range(0,2)] public float glow = .72f;
    [Range(0,1)] public float dusting = .85f;
    [Range(0,1)] public float formations = .7f;

    internal Material CreateSurface(DungeonMasonryResources owner)
    {
        var shader = Resources.Load<Shader>("CaveSurface");
        var material = new Material(shader) { name = name + " cave surfaces" };
        owner.Own(material);
        if (ground) material.SetTexture("_GroundTex",ground);
        if (rock) material.SetTexture("_RockTex",rock);
        if (crystal) material.SetTexture("_CrystalTex",crystal);
        material.SetFloat("_Scale",1f/Mathf.Max(.1f,textureMeters));
        material.SetColor("_Ground",groundTint);
        material.SetColor("_Rock",rockTint);
        material.SetColor("_Crystal",crystalTint);
        material.SetColor("_Haze",haze);
        material.SetFloat("_Glow",glow);
        material.SetFloat("_Dust",dusting);
        var detail=MakeDetail();
        owner.Own(detail);
        material.SetTexture("_Detail",detail);
        return material;
    }

    // A shared, seamless noise tile. Its channels describe strata, roughness and fissures.
    internal static Texture2D MakeDetail()
    {
        const int side=256;
        var pixels=new Color32[side*side];
        for(int i=0;i<pixels.Length;i++)
        {
            float2 xy=new float2(i%side,i/side)/side;
            float N(int size) => noise.pnoise(xy*size,new float2(size));
            float a=N(4),b=N(11),c=N(31),d=N(97);
            pixels[i]=new Color(.5f+.46f*a+.21f*b+.13f*c,.5f+.36f*c+.36f*d,
                math.saturate(1-math.abs(a+.34f*b+.12f*c)*12),1);
        }
        var texture=new Texture2D(side,side,TextureFormat.RGBA32,true,true)
            {name="Cave detail",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
        texture.SetPixels32(pixels);
        texture.Apply(true,true);
        return texture;
    }
}
