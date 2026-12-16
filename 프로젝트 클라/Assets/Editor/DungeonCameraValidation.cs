using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Isolated batch test. Never saves the scene or connects to a game server.
[InitializeOnLoad]
public static class DungeonCameraValidation
{
    const string Folder = "Artifacts/Camera/";
    const string Key = "Retry.DungeonCameraValidation";
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Report(string text) => File.AppendAllText(Folder+"validation.txt", text+"\n");
    static void Fail(Exception ex) { Report(ex.ToString()); Debug.LogException(ex); EditorApplication.Exit(1); }
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Set(object obj,string field,object value) => obj.GetType().GetField(field,Private).SetValue(obj,value);
    static void Call(object obj,string method) => obj.GetType().GetMethod(method,Private).Invoke(obj,null);

    static DungeonCameraValidation()
    {
        if (Application.isBatchMode) EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            Play();
        };
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Folder+"frames");
        File.WriteAllText(Folder+"validation.txt","");
        try
        {
            Report(CameraCollisionValidation.Run());
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            foreach (var go in scene.GetRootGameObjects())
            {
                bool needed = go.name=="Map" || go.name=="Main Camera" || go.name=="Directional Light" || go.name=="Global Volume";
                go.SetActive(needed);
                if (!needed) continue;
                foreach (var b in go.GetComponents<MonoBehaviour>())
                    b.enabled = b is DungeonGenerator_ChunkMesh || b is RoomObjectPlacer2 || b is DungeonRoomPresentation ||
                        b is Volume || b is UniversalAdditionalCameraData || b is UniversalAdditionalLightData;
            }
            GameObject.Find("Map").GetComponent<DungeonGenerator_ChunkMesh>().generateOnStart=false;
            EditorSceneManager.playModeStartScene=null;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        }
        catch (Exception e) { Fail(e); }
    }

    static async void Play()
    {
        try
        {
            await Awaitable.NextFrameAsync();
            ShaderUtil.allowAsyncCompilation = false;
            Time.captureFramerate = 30;
            var g = Object.FindFirstObjectByType<DungeonGenerator_ChunkMesh>();
            var view = Camera.main;
            view.enabled = true;
            Check(view.nearClipPlane <= .11f && view.fieldOfView >= 65, "Gameplay lens settings");
            int scenes = SceneManager.sceneCount;
            g.seed = 1211;
            g.randomizeSeedOnGenerate = false;
            int frame = 0;
            foreach (var biome in new[]{DungeonBiome.Stone, DungeonBiome.SnowCave, DungeonBiome.Desert})
            {
                g.biome = biome;
                g.GenerateDungeon();
                Physics.SyncTransforms();
                for(int i=0;i<4;i++) await Awaitable.NextFrameAsync();
                Check(SceneManager.sceneCount == scenes + (g.IsCave ? 1 : 0), "Unexpected scene after "+biome+" "+SceneManager.sceneCount);
                if (g.IsDesert)
                {
                    Check(DungeonCameraGeometry.Active == null, "Invisible roof in open desert");
                    Report("Desert cleared cave physics and indoor limits");
                    break;
                }
                Check(DungeonCameraGeometry.Active != null, "Missing indoor geometry");
                var holder = new GameObject("Camera fixture");
                holder.SetActive(false);
                var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/LocalPlayerPrefab.prefab"),holder.transform);
                foreach(var b in actor.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled=false;
                holder.SetActive(true);
                actor.GetComponent<CharacterController>().enabled=false;
                var rig=actor.GetComponent<Player_Camera_Controller>();
                Set(rig,"cameraTransform",view.transform);
                Set(rig,"input",null);
                Call(rig,"Start");
                var animator=actor.GetComponent<Animator>();
                animator.Rebind();
                animator.Play("Blend Tree",0,0);
                animator.Update(0);
                actor.GetComponent<Player_Attack>().EquipWeapon("test_sword");
                Sweep(g,view,rig);
                CheckWallExit(g,view,rig);
                if (Environment.GetEnvironmentVariable("RETRY_CAMERA_VIDEO")=="1")
                    frame=await Film(g,view,rig,frame);
                Object.Destroy(holder);
                await Awaitable.NextFrameAsync();
            }
            Report("PASS camera");
            EditorApplication.Exit(0);
        }
        catch(Exception e) { Fail(e); }
    }

    static readonly Collider[] Contacts = new Collider[32];
    static readonly Vector3[] Corners = new Vector3[4];

    static void Inspect(DungeonGenerator_ChunkMesh g, Camera view)
    {
        var lens=view.transform;
        bool Inside(Vector3 p)
        {
            var tile=g.WorldToTile(p);
            tile.y=0;
            return g.IsFloorTile(tile) && p.y >= 1 && p.y <= g.mapHeight;
        }
        Check(Inside(lens.position),"Lens outside walkable volume "+lens.position);
        Check(DungeonCameraGeometry.Active.Overlaps(lens.position,.245f,Contacts)==0,"Lens overlaps rendered cave "+lens.position);
        view.CalculateFrustumCorners(new Rect(0,0,1,1),view.nearClipPlane,Camera.MonoOrStereoscopicEye.Mono,Corners);
        foreach(var corner in Corners)
        {
            var p=lens.TransformPoint(corner);
            Check(Inside(p) && DungeonCameraGeometry.Active.Overlaps(p,.01f,Contacts)==0, "Near plane outside "+p);
        }
    }

    static void Sweep(DungeonGenerator_ChunkMesh g, Camera view, Player_Camera_Controller rig)
    {
        var bounds= DungeonCameraGeometry.Active;
        var directions=new[]{Vector3Int.left,Vector3Int.forward,Vector3Int.back,Vector3Int.right};
        var sites=g.FloorTiles.Where(t=>directions.Any(d=>!g.IsFloorTile(t+d)))
            .OrderBy(t=>DungeonSetDressing.Hash(g.seed,t.x,t.z)).Take(32).ToList();
        sites.AddRange(g.Corridors.Select(c=>new Vector3Int(c.corner.x,0,c.corner.z)).Where(g.IsFloorTile).Take(12));
        Check(sites.Count>=32,"Need enough boundary samples");
        int checkedViews=0, lowCeilings=0, visibleWalls=0;
        Set(rig,"targetZoomDistance",12f);
        Set(rig,"currentZoomDistance",12f);
        foreach(var tile in sites)
        {
            rig.transform.position=g.TileToWorldCenter(tile)+Vector3.up;
            Physics.SyncTransforms();
            var anchor=rig.transform.position+Vector3.up*1.6f;
            if (bounds.Sweep(anchor, Vector3.up, .26f, 12, 0) < g.mapHeight-anchor.y-.4f) lowCeilings++;
            foreach (int pitch in new[]{-80,-15,0,10,25,50,80})
            for (int yaw=0;yaw<360;yaw+=15)
            {
                Set(rig,"pitch",(float)pitch);
                Set(rig,"yaw",(float)yaw);
                Set(rig,"hasValidCameraPosition",false);
                Call(rig,"HandleFollow");
                Inspect(g,view);
                var delta=view.transform.position-anchor;
                if(delta.magnitude>.8f && bounds.Overlaps(anchor,.26f,Contacts)==0)
                    Check(bounds.Sweep(anchor,delta.normalized,.2f,delta.magnitude,0) >= delta.magnitude-.01f,
                        "Wall between player and camera at "+anchor+" yaw "+yaw+" pitch "+pitch+" lens "+view.transform.position);
                if (delta.magnitude>2) visibleWalls++;
                checkedViews++;
            }
        }
        Check(visibleWalls>checkedViews/20,"Camera stuck at pivot");
        Check(!g.IsCave || lowCeilings>0, "No visible arch detected below the gameplay roof");
        Report(g.biome+" seed "+g.seed+" | "+checkedViews+" views, "+sites.Count+" wall/corner sites, "+lowCeilings+" low roof hits");
        // Exercise ongoing camera motion including rapid reversals, combat shake and Q transitions.
        // The action component is optional on the player prefab. Exercise its offsets
        // here as well without enabling additional screen shake on the live prefab.
        var action=rig.GetComponent<Player_Camera_Action>() ?? rig.gameObject.AddComponent<Player_Camera_Action>();
        Set(rig,"cameraAction",action);
        action.BeginComboAttack(2);
        for(int i=0;i<180;i++)
        {
            float aim=Mathf.Clamp01(Mathf.Min(i-50,130-i)/6f);
            Set(rig,"yaw",i*6f);
            Set(rig,"pitch",35f*Mathf.Sin(i*.15f));
            Set(rig,"aimWeight",aim);
            Set(rig,"aimPitch",32f);
            Set(rig,"aimYaw",-i*6f);
            if(i==32) action.PlayImpact();
            if(i==50) action.CancelAction();
            Call(rig,"HandleFollow");
            Inspect(g,view);
            if(i==90) Check(Mathf.Abs(view.fieldOfView-66f)<.02f,"Action FOV stuck while aiming");
        }
        Check(Mathf.Abs(view.fieldOfView-66f)<.01f,"Action zoom was not restored");
        Report(g.biome+" 180 orbit/impact/aim frames passed");
    }

    static void CheckWallExit(DungeonGenerator_ChunkMesh g, Camera view, Player_Camera_Controller rig)
    {
        // Let the character controller's skin enter the wall by 8 cm, then move
        // across the corridor. Test a continuous path, including body restoration.
        var start=g.FloorTiles.First(t=>!g.IsFloorTile(t+Vector3Int.back)
            && Enumerable.Range(0,10).All(i=>g.IsFloorTile(t+Vector3Int.forward*i)
                && g.IsFloorTile(t+Vector3Int.forward*i+Vector3Int.right)
                && g.IsFloorTile(t+Vector3Int.forward*i+Vector3Int.left)));
        var point=g.TileToWorldCenter(start)+Vector3.up+Vector3.back*.08f;
        rig.transform.SetPositionAndRotation(point,Quaternion.identity);
        Call(rig,"Start");
        Set(rig,"yaw",0f);
        Set(rig,"pitch",8f);
        var model=rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        Check(model.Length>0,"Actor has no body");
        float nearest=100, step=0;
        for (int i=0;i<100;i++)
        {
            rig.transform.position=point+Vector3.forward*Mathf.Clamp((i-10)*.13f,0,8.2f);
            var last=view.transform.position;
            Physics.SyncTransforms();
            Call(rig,"HandleFollow");
            Inspect(g,view);
            if (i==10)
            {
                nearest=Vector3.Distance(view.transform.position,point+Vector3.up*1.6f);
                Check(nearest<.65f && model.All(m=>m.forceRenderingOff),"Body inside lens at "+point);
            }
            if (i>10) step=Mathf.Max(step,Vector3.Distance(view.transform.position,last));
        }
        float settled=Vector3.Distance(view.transform.position,rig.transform.position+Vector3.up*1.6f);
        Check(settled>5.9f && model.Any(m=>!m.forceRenderingOff),"No open-space recovery at "+point+" "+settled);
        Check(step<.6f,"Abrupt camera jump at wall "+step);
        Report(g.biome+" movement from wall "+nearest.ToString("F2")+" to "+settled.ToString("F2")+
            " m, max movement/frame "+step.ToString("F2")+" m, local body restored");
    }

    static async Task<int> Film(DungeonGenerator_ChunkMesh g, Camera view, Player_Camera_Controller rig, int index)
    {
        var pose=SnowCaveValidation.Viewpoints(g).First();
        float yaw=pose.rotation.eulerAngles.y;
        var spot=pose.position;
        spot.y=1;
        rig.transform.SetPositionAndRotation(spot,Quaternion.Euler(0,yaw,0));
        rig.enabled=true;
        Call(rig,"Start");
        var old=view.targetTexture;
        var rt=RenderTexture.GetTemporary(1280,720,24);
        view.targetTexture=rt;
        float nearest=float.MaxValue, farthest=0;
        try
        {
            Set(rig,"pitch",7f);
            for(int i=0;i<12;i++) await Awaitable.NextFrameAsync();
            for(int i=0;i<120;i++)
            {
                float cycle=i/119f*Mathf.PI*2;
                Set(rig,"yaw",yaw+Mathf.Sin(cycle)*68f);
                Set(rig,"pitch",7f+36f*Mathf.Pow(Mathf.Sin(cycle*.5f),6f));
                await Awaitable.NextFrameAsync();
                Inspect(g,view);
                float distance=Vector3.Distance(spot+Vector3.up*1.6f,view.transform.position);
                nearest=Mathf.Min(distance,nearest);
                farthest=Mathf.Max(distance,farthest);
                Save(rt,"pose"+(index++).ToString("D3"));
            }
            Check(farthest-nearest>1,"Orbit did not test return from collision");
            Report(g.biome+" live orbit lens distance "+nearest.ToString("F2")+" to "+farthest.ToString("F2")+" m");
        }
        finally
        {
            view.targetTexture=old;
            RenderTexture.ReleaseTemporary(rt);
        }
        return index;
    }

    static void Save(RenderTexture target,string file)
    {
        var old=RenderTexture.active;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            image.Apply();
            File.WriteAllBytes(Folder+"frames/"+file+".png",image.EncodeToPNG());
        }
        finally { RenderTexture.active=old; Object.DestroyImmediate(image); }
    }
}
