using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

public static class SiroccoValidation
{
    const string Folder="Artifacts/Sirocco/";
    static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);}

    // Regenerate the small lobby textures from the native Unity captures.
    public static void RefreshCards()
    {
        const string output="Assets/Resources/MapPreviews/";
        Directory.CreateDirectory(output);
        void Card(DungeonBiome kind,string filename)
        {
            var source=new Texture2D(2,2,TextureFormat.RGB24,true);
            var target=RenderTexture.GetTemporary(512,196);
            var previous=RenderTexture.active;
            try{
                Check(source.LoadImage(File.ReadAllBytes("Artifacts/"+filename+".png")),filename);
                float h=source.width*196f/(512*source.height);
                source.Apply(true);
                Graphics.Blit(source,target,new Vector2(1,h),new Vector2(0,(1-h)*.5f));
                Save(target,output+kind+".png");
            }finally{
                RenderTexture.active=previous;
                Object.DestroyImmediate(source);RenderTexture.ReleaseTemporary(target);
            }
        }
        Card(DungeonBiome.Stone,"Sirocco/Stone2");
        Card(DungeonBiome.SnowCave,"Presentation/SnowCave");
        Card(DungeonBiome.Desert,"Presentation/Desert");
        Card(DungeonBiome.Volcano,"TwinRealms/Volcano1");
        Card(DungeonBiome.Castle,"TwinRealms/Castle4");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }
    static void Save(RenderTexture rt,string filename)
    {
        var previous=RenderTexture.active;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        try{
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
            File.WriteAllBytes(filename,tex.EncodeToPNG());
        }finally{RenderTexture.active=previous;Object.DestroyImmediate(tex);}
    }
    static void Weather()
    {
        var win=ScriptableObject.CreateInstance<DesertPreview>();
        try{
            win.Generate(DungeonBiome.Desert,1211);win.ShowAt(0);
            var root=win.Dungeon;
            var camera=root.gameObject.scene.GetRootGameObjects().Select(o=>o.GetComponent<Camera>()).First(c=>c);
            var view=root.GetComponentInChildren<DungeonAtmosphere>();
            var storm=SandstormView.Install(root.transform,1211);
            var eye=camera.transform.position;
            var axis=Vector3.ProjectOnPlane(camera.transform.forward,Vector3.up).normalized;
            var s=new EnvironmentState{version=1,kind=6,id=1,state=1,serial=1,deadline=22000,
                x=eye.x+axis.x*24,y=1,z=eye.z+axis.z*24,dx=-axis.x,dz=-axis.z,width=14,length=48};
            Check(SandstormView.Sample(s,11000,out var p,out var size)&&
                Vector3.ProjectOnPlane(eye-p,Vector3.up).magnitude<.001f && size>12 && size<13,"Midpoint");
            Check(SandstormView.Sample(s,17000,out _,out size)&&size==14,"Maximum radius");
            Check(!SandstormView.Sample(s,22000,out _,out _),"Expiry");
            storm.Apply(s,null);
            s.x+=100;storm.Apply(s,null); // Stale snapshot cannot replace this path.
            void Shot(int time,bool inside,string name){
                Check(storm.RenderAt(time,eye)==inside,name);
                view.RenderPreview(win.Image);Save(win.Image,Folder+name+".png");
            }
            Shot(5350,false,"Approach");Shot(11000,true,"Inside");Shot(22000,false,"Clear");
            Check(storm.GetComponentsInChildren<MeshRenderer>().All(x=>!x.enabled),"Weather leaked");
            File.WriteAllText(Folder+"weather.txt","PASS path, stale state, radius, veil, expiry");
        }finally{Object.DestroyImmediate(win);}
    }
    // Visit open bays in a generated hall, looking toward a different wing.
    static void Windows()
    {
        var win=ScriptableObject.CreateInstance<DesertPreview>();
        try{
            win.Generate(DungeonBiome.Castle,1211);
            var g=win.Dungeon;
            var camera=g.gameObject.scene.GetRootGameObjects().Select(o=>o.GetComponent<Camera>()).First(c=>c);
            var view=g.GetComponentInChildren<DungeonAtmosphere>();
            Check(g.GetComponentsInChildren<MeshRenderer>().Any(r=>r.name=="Cloud sea"),"Castle sky");
            int count=0;
            foreach(var room in g.Rooms.OrderByDescending(r=>r.floorTiles.Count)){
                if(room.type!=RoomType.Normal)continue;
                var tile=new Vector3Int(room.bounds.xMax-1,0,room.bounds.zMin+room.bounds.size.z/2);
                if(!g.IsFloorTile(tile)||g.IsFloorTile(tile+Vector3Int.right))continue;
                int gap=1;while(gap<72&&!g.IsFloorTile(tile+Vector3Int.right*gap))gap++;
                if(gap<12||gap>65)continue;
                var eye=g.TileToWorldCenter(tile)+new Vector3(-2.2f,3.35f,.13f);
                camera.transform.SetPositionAndRotation(eye,Quaternion.Euler(-12,80,0));
                view.RenderPreview(win.Image); Save(win.Image,Folder+"Window"+count+".png");
                if(++count==5)break;
            }
            Check(count>0,"No facing halls");
        }finally{Object.DestroyImmediate(win);}
    }

    static void Stone()
    {
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var g=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<DungeonGenerator_ChunkMesh>(true)).First();
        g.generateOnStart=g.randomizeSeedOnGenerate=false;
        g.biome=DungeonBiome.Stone;g.seed=1211;
        g.GenerateDungeon();g.GetComponent<RoomObjectPlacer2>().PlaceRoomObjects();g.GetComponent<DungeonRoomPresentation>().Rebuild();
        var view=new GameObject("Stone preview").AddComponent<Camera>();
        view.enabled=false;view.nearClipPlane=.08f;view.farClipPlane=140;view.fieldOfView=62;
        var image=RenderTexture.GetTemporary(1440,810,24);
        var atmosphere=DungeonAtmosphere.Install(g,g.transform,view);
        try{
            view.targetTexture=image; int index=0;
            foreach(var room in g.Rooms.Where(r=>r.type==RoomType.Normal||r.type==RoomType.Reward)
                .OrderByDescending(r=>r.type==RoomType.Reward).ThenByDescending(r=>r.floorTiles.Count).Take(10)){
                var b=room.bounds;
                var center=g.TileToWorld(Vector3Int.FloorToInt(b.center));center.y=2.45f;
                var pos=center+new Vector3(-b.size.x*.29f,.42f,-b.size.z*.38f);
                view.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(center-pos));
                atmosphere.RenderPreview(image); Save(image,Folder+"Stone"+index++ +".png");
            }
        }finally{view.targetTexture=null;RenderTexture.ReleaseTemporary(image);}
    }
    public static void Polish()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Folder);
        try{
            ShaderUtil.allowAsyncCompilation=false;
            Windows();Stone();
            MonsterPresentationValidation.Validate();
            SwingChargeValidation.Validate();
            foreach(var name in new[]{"CombatGlow","HighChapel","Sandstorm"}){
                var shader=Resources.Load<Shader>(name);
                Check(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader),name);
            }
            File.WriteAllText(Folder+"polish.txt","PASS castle, knight, status, death, blades, shaders");
            EditorApplication.Exit(0);
        }catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Directory.CreateDirectory(Folder);
        try{Weather();Windows();Stone();RefreshCards();RoomMapValidation.Batch();}
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
