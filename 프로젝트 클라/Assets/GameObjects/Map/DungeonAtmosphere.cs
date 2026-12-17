using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.AI.Navigation;

// A generated map owns its grading, contact shadows and drifting weather.
// The two preview windows use isolated cameras and never replace the scene lighting.
[ExecuteAlways, DisallowMultipleComponent]
public sealed class DungeonAtmosphere : MonoBehaviour
{
    DungeonBiome biome;
    Camera view;
    UniversalAdditionalCameraData cameraData;
    AntialiasingMode previousAA;
    AntialiasingQuality previousQuality;
    bool previousPost, preview, installed;
    Volume grade;
    VolumeProfile profile;
    AmbientMode previousMode;
    Color sky, equator, ground, fogColor, keyColor;
    FogMode fogMode;
    float fogDensity, keyIntensity;
    bool fog;
    Light key;
    DungeonContact contacts;
    LavaField lava;
    float pulse;

    public static DungeonAtmosphere Install(DungeonGenerator_ChunkMesh dungeon, Transform parent, Camera previewCamera = null)
    {
        var node = new GameObject("Dungeon atmosphere");
        node.transform.SetParent(parent, false);
        var fx = node.AddComponent<DungeonAtmosphere>();
        fx.preview = previewCamera != null;
        fx.biome = dungeon.biome;
        fx.lava=dungeon.Lava;
        fx.CreateGrade();
        fx.CreateWeather(dungeon.seed);
        if (fx.preview) fx.Bind(previewCamera);
        else
        {
            fx.contacts = new DungeonContact(fx.CreateMesh("Foot shadows", true));
            if (fx.isActiveAndEnabled) fx.Activate();
        }
        return fx;
    }

    void CreateGrade()
    {
        bool snow = biome == DungeonBiome.SnowCave, sand = biome == DungeonBiome.Desert;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.HideAndDontSave;
        var balance = profile.Add<WhiteBalance>();
        balance.temperature.Override(snow ? -8 : sand ? 7 : biome==DungeonBiome.Castle ? -3 : biome==DungeonBiome.Volcano ? 0 : 4);
        var colors = profile.Add<ColorAdjustments>();
        colors.contrast.Override(snow ? 9 : sand ? 7 : 10);
        colors.saturation.Override(snow ? -4 : sand ? 5 : -5);
        colors.postExposure.Override(snow ? .12f : sand ? -.11f : biome==DungeonBiome.Volcano ? -.18f : .06f);
        var bloom = profile.Add<Bloom>();
        bloom.threshold.Override(snow ? .95f : 1.1f);
        bloom.intensity.Override(snow ? .32f : sand ? .14f : biome==DungeonBiome.Volcano ? .34f : biome==DungeonBiome.Castle ? .17f : .27f);
        grade = gameObject.AddComponent<Volume>();
        grade.enabled = !preview;
        grade.isGlobal = true;
        grade.priority = 12;
        grade.sharedProfile = profile;
    }

    void Bind(Camera camera)
    {
        if (camera == null) return;
        view = camera;
        cameraData = view.GetUniversalAdditionalCameraData();
        previousAA = cameraData.antialiasing;
        previousQuality = cameraData.antialiasingQuality;
        previousPost = cameraData.renderPostProcessing;
        cameraData.renderPostProcessing = true;
        cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        cameraData.antialiasingQuality = AntialiasingQuality.High;
    }

    void Activate()
    {
        if (installed) return;
        installed = true;
        Bind(Camera.main);
        previousMode = RenderSettings.ambientMode;
        sky = RenderSettings.ambientSkyColor;
        equator = RenderSettings.ambientEquatorColor;
        ground = RenderSettings.ambientGroundColor;
        fog = RenderSettings.fog;
        fogMode = RenderSettings.fogMode;
        fogDensity = RenderSettings.fogDensity;
        fogColor = RenderSettings.fogColor;

        bool snow = biome == DungeonBiome.SnowCave, sand = biome == DungeonBiome.Desert;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = snow ? new Color(.48f,.65f,.81f) : sand ? new Color(.62f,.73f,.94f) : new Color(.38f,.39f,.47f);
        RenderSettings.ambientEquatorColor = snow ? new Color(.29f,.44f,.59f) : sand ? new Color(.45f,.49f,.61f) : new Color(.31f,.27f,.24f);
        RenderSettings.ambientGroundColor = snow ? new Color(.37f,.50f,.55f) : sand ? new Color(.58f,.41f,.28f) : new Color(.19f,.15f,.14f);
        // Matches the built-in distance haze of the custom snow/sand terrain on Lit actors and props.
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = snow ? .022f : sand ? .009f : .026f;
        RenderSettings.fogColor = snow ? new Color(.26f,.44f,.59f) : sand ? new Color(.86f,.73f,.59f) : new Color(.145f,.135f,.158f);
        if(biome==DungeonBiome.Castle||biome==DungeonBiome.Volcano){
            bool chapel=biome==DungeonBiome.Castle;
            RenderSettings.ambientSkyColor=chapel?new Color(.67f,.74f,.87f):new Color(.48f,.47f,.63f);
            RenderSettings.ambientEquatorColor=chapel?new Color(.52f,.55f,.61f):new Color(.41f,.32f,.34f);
            RenderSettings.ambientGroundColor=chapel?new Color(.28f,.31f,.38f):new Color(.57f,.21f,.09f);
            RenderSettings.fogColor=chapel?new Color(.67f,.71f,.78f):new Color(.27f,.235f,.32f);
            RenderSettings.fogDensity=chapel?.012f:.021f;
        }
        foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.gameObject.scene != gameObject.scene || light.type != LightType.Directional ||
                !light.enabled || light.GetComponent<DesertDaylight>() != null) continue;
            key = light;
            keyColor = key.color;
            keyIntensity = key.intensity;
            // The desert already owns a low, shadow-casting sun.
            key.intensity = sand ? 0 : snow ? 1.55f : 1.2f;
            key.color = biome==DungeonBiome.Castle?new Color(.91f,.95f,1f):biome==DungeonBiome.Volcano?new Color(.82f,.82f,1f):snow ? new Color(.73f,.87f,1f) : new Color(1f,.87f,.71f);
            break;
        }
    }

    void OnEnable()
    {
        if (profile != null && !preview && Application.isPlaying) Activate();
    }

    void OnDisable()
    {
        if (cameraData != null)
        {
            cameraData.antialiasing = previousAA;
            cameraData.antialiasingQuality = previousQuality;
            cameraData.renderPostProcessing = previousPost;
            cameraData = null;
        }
        if (!installed) return;
        installed = false;
        if (key != null) { key.color = keyColor; key.intensity = keyIntensity; }
        RenderSettings.ambientMode = previousMode;
        RenderSettings.ambientSkyColor = sky;
        RenderSettings.ambientEquatorColor = equator;
        RenderSettings.ambientGroundColor = ground;
        RenderSettings.fog = fog;
        RenderSettings.fogMode = fogMode;
        RenderSettings.fogDensity = fogDensity;
        RenderSettings.fogColor = fogColor;
    }

    void OnDestroy()
    {
        if (profile == null) return;
        foreach (var component in profile.components) CoreUtils.Destroy(component);
        CoreUtils.Destroy(profile);
    }

    void LateUpdate()
    {
        if (!installed) return;
        if (view == null) Bind(Camera.main);
        if(lava!=null&&!NetworkRuntime.IsOnline && (pulse+=Time.deltaTime)>=.5f){
            pulse-=.5f;
            DungeonContact.OfflineLava(lava,gameObject.scene);
        }
        if (view != null) contacts.Draw(view);
    }

#if UNITY_EDITOR
    public void RenderPreview(RenderTexture target)
    {
        grade.enabled = true;
        try { RenderPipeline.SubmitRenderRequest(view, new UniversalRenderPipeline.SingleCameraRequest { destination = target }); }
        finally { grade.enabled = false; }
    }
#endif

    Mesh CreateMesh(string label, bool shadows)
    {
        var child = new GameObject(label);
        child.transform.SetParent(transform, false);
        child.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        var owner = child.AddComponent<DungeonMasonryResources>();
        var mesh = new Mesh { name = label };
        owner.Own(mesh);
        var material = new Material(Resources.Load<Shader>("DungeonAir")) { name = label };
        owner.Own(material);
        material.SetFloat("_Style", shadows ? -1 : biome==DungeonBiome.Volcano ? 3 : biome==DungeonBiome.Castle ? 4 : biome == DungeonBiome.Desert ? 2 : biome == DungeonBiome.SnowCave ? 1 : 0);
        material.renderQueue = shadows ? 2950 : 3010;
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = child.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.allowOcclusionWhenDynamic = false;
        return mesh;
    }

    void CreateWeather(int seed)
    {
        // Store one repeatable field of random seeds. Its motion is evaluated on the GPU, in world space.
        int count = biome == DungeonBiome.Stone ? 620 : 1152;
        var mesh = CreateMesh("Drifting " + biome, false);
        var random = new System.Random(seed ^ 0x57EA);
        var vertices = new Vector3[count * 4];
        var uv = new Vector2[vertices.Length];
        var indices = new int[count * 6];
        for (int i=0; i<count; i++)
        {
            var point = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            int v = i*4, t = i*6;
            vertices[v] = vertices[v+1] = vertices[v+2] = vertices[v+3] = point;
            uv[v] = new Vector2(-1,-1); uv[v+1] = new Vector2(-1,1);
            uv[v+2] = new Vector2(1,1); uv[v+3] = new Vector2(1,-1);
            indices[t] = v; indices[t+1] = indices[t+3] = v+1;
            indices[t+2] = indices[t+5] = v+3; indices[t+4] = v+2;
        }
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = indices;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2400);
        mesh.UploadMeshData(true);
    }
}
