using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Single-room visual study. The source and the cutaway only exist in a private preview scene.
// Neither the terrain mask nor any runtime material is modified.
public sealed class VolcanoCalderaPreview : EditorWindow
{
    const string Folder="Artifacts/Caldera/";
    const string ShaderPath="Assets/Editor/CalderaHorizon.shader";
    int seed=1211, selected;
    bool open=true;
    float yaw, pitch;
    DesertPreview source;
    DungeonAtmosphere air;
    Camera view;
    GameObject set;
    DungeonMasonryResources owner;
    readonly List<Renderer> masked=new();
    readonly List<(Vector3 lip,Vector3 eye,Quaternion rotation)> banks=new();

    [MenuItem("Tools/Retry/Volcano Caldera Preview")]
    static void Open()
    {
        var w=GetWindow<VolcanoCalderaPreview>("화산 분화구 비교");
        w.minSize=new Vector2(530,320);
        if(!w.source)w.Generate();
    }

    void OnDisable()=>ResetPreview();

    void ResetPreview()
    {
        if(source)DestroyImmediate(source);
        source=null;masked.Clear();banks.Clear();
    }

    void OnGUI()
    {
        using(new EditorGUILayout.HorizontalScope()){
            GUILayout.Label("시드",GUILayout.Width(30));
            seed=EditorGUILayout.IntField(seed,GUILayout.Width(90));
            if(GUILayout.Button("다시 생성"))Generate();
            using(new EditorGUI.DisabledScope(!set)){
                if(GUILayout.Button("다음 지점"))Select((selected+1)%banks.Count);
                if(GUILayout.Button(open?"기존 동굴 보기":"개방형 보기")){open=!open;Draw();}
            }
        }
        if(!source||!set){
            EditorGUILayout.HelpBox("열 수 있는 용암 가장자리를 찾지 못했습니다. 다른 시드를 사용하세요.",MessageType.Info);
            return;
        }
        var area=GUILayoutUtility.GetRect(1,1,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
        GUI.DrawTexture(area,source.Image,ScaleMode.ScaleToFit,false);
        EditorGUILayout.LabelField($"시드 {source.Dungeon.seed}   ·   지점 {selected+1}/{banks.Count}   ·   {(open?"분화구 시안":"기존 동굴")}   ·   드래그로 시선 조절   ·   지형 미리보기 전용");
        var ev=Event.current;
        if(ev.type==EventType.MouseDrag&&ev.button==0&&area.Contains(ev.mousePosition)){
            yaw=Mathf.Clamp(yaw+ev.delta.x*.15f,-40,40);
            pitch=Mathf.Clamp(pitch+ev.delta.y*.15f,-42,15);
            Draw();ev.Use();
        }
    }

    void Generate()
    {
        ResetPreview();
        source=CreateInstance<DesertPreview>();
        source.LegacyVolcanoStudy=true;
        source.Generate(DungeonBiome.Volcano,seed);
        var dungeon=source.Dungeon;
        if(!dungeon)throw new InvalidOperationException(source.Label);
        air=dungeon.GetComponentInChildren<DungeonAtmosphere>();
        view=dungeon.gameObject.scene.GetRootGameObjects().Select(g=>g.GetComponent<Camera>()).First(c=>c);
        // Pick an uninterrupted, flooded edge facing away from the walkable bank.
        foreach(var room in dungeon.Rooms.Where(r=>r.type==RoomType.Normal&&r.floorTiles.Count>350)
                     .OrderByDescending(r=>r.floorTiles.Count)){
            int best=0;
            (Vector3,Vector3,Quaternion) shot=default;
            foreach(var f in new[]{Vector3Int.right,Vector3Int.back,Vector3Int.left,Vector3Int.forward}){
                var side=new Vector3Int(f.z,0,-f.x);
                foreach(var p in room.floorTiles.OrderBy(p=>p.x).ThenBy(p=>p.z)){
                    if(dungeon.IsFloorTile(p+f)||!dungeon.Lava.Hazard(p))continue;
                    int score=0;
                    for(int j=-9;j<=9;j++){
                        var t=p+side*j;
                        for(int k=-2;k<=2;k++){
                            var edge=t+f*k;
                            if(!room.floorTiles.Contains(edge)||dungeon.IsFloorTile(edge+f))continue;
                            if(dungeon.Lava.Hazard(edge))score+=6-Mathf.Abs(k);
                            if(dungeon.Lava.Hazard(edge-f))score+=2;
                            break;
                        }
                    }
                    if(score<55||score+12<=best)continue;
                    foreach(int dx in new[]{-6,6,0}){
                        var start=p-12*f+dx*side;
                        if(!room.floorTiles.Contains(start)||dungeon.Lava.Uneven(start,1))continue;
                        int clear=0;
                        for(int i=0;i<=12;i++){
                            var t=Vector3Int.RoundToInt(Vector3.Lerp(start,p,i/12f));
                            if(!room.floorTiles.Contains(t)||!room.floorTiles.Contains(t-side)||!room.floorTiles.Contains(t+side))break;
                            clear++;
                        }
                        int quality=score+(dx!=0?12:0);
                        if(clear<11||quality<=best)continue;
                        best=quality;
                        shot=(dungeon.TileToWorldCenter(p)+.5f*(Vector3)f,dungeon.TileToWorldCenter(start)+Vector3.up*2.82f,Quaternion.LookRotation(f));
                    }
                }
            }
            if(best>0)banks.Add(shot);
            if(banks.Count>=6)break;
        }
        if(banks.Count>0)Select(0);
    }

    void Select(int i)
    {
        foreach(var r in masked)r.forceRenderingOff=false;
        masked.Clear();
        if(set)DestroyImmediate(set);
        selected=i;
        var (lip,eye,rotation)=banks[i];
        yaw=Vector3.SignedAngle(rotation*Vector3.forward,Vector3.ProjectOnPlane(lip-eye,Vector3.up),Vector3.up)*.86f;
        pitch=-4;
        var dungeon=source.Dungeon;
        var chunks=dungeon.transform.Find("DungeonRoot_ChunkMesh").GetComponentsInChildren<MeshFilter>();
        set=new GameObject("Caldera study");
        set.transform.SetParent(dungeon.transform,false);
        set.transform.SetPositionAndRotation(lip,rotation);
        owner=set.AddComponent<DungeonMasonryResources>();
        var toLocal=set.transform.worldToLocalMatrix;
        var rock=chunks.First(m=>m.name.StartsWith("CaveShell_")).GetComponent<MeshRenderer>().sharedMaterial;
        var melt=chunks.First(m=>m.name.StartsWith("Lava_")).GetComponent<MeshRenderer>().sharedMaterial;

        // Retain the foreground of the generated room. Isolate the backdrop in this
        // study, so no neighbouring rooms or their ceilings appear across the caldera.
        foreach(var mf in chunks){
            var r=mf.GetComponent<MeshRenderer>();
            if(!r||!mf.sharedMesh)continue;
            Vector3 center=toLocal.MultiplyPoint3x4(r.bounds.center);
            float radius=r.bounds.extents.magnitude;
            if(center.z+radius < -10)continue;
            bool floor=mf.name.StartsWith("BasaltFloor")||mf.name.StartsWith("MeltBed");
            bool detail=mf.name.StartsWith("CaveFormations")||mf.name.StartsWith("Lava_");
            masked.Add(r);
            if(center.z-radius>9||Mathf.Abs(center.x)-radius>42)continue;
            var transformMatrix=toLocal*mf.transform.localToWorldMatrix;
            var mesh=mf.sharedMesh;
            var vertices=mesh.vertices;
            var indices=mesh.triangles;
            var keep=new List<int>(indices.Length);
            for(int k=0;k<vertices.Length;k++)vertices[k]=transformMatrix.MultiplyPoint3x4(vertices[k]);
            for(int k=0;k<indices.Length;k+=3){
                var p=(vertices[indices[k]]+vertices[indices[k+1]]+vertices[indices[k+2]])/3;
                float depth=floor?2.9f:detail?-7.9f:-6.2f;
                if(p.z>Mathf.Min(8,depth+.026f*p.x*p.x))continue;
                keep.Add(indices[k]);keep.Add(indices[k+1]);keep.Add(indices[k+2]);
            }
            if(keep.Count==0)continue;
            if(keep.Count==indices.Length){masked.RemoveAt(masked.Count-1);continue;}
            var clipped=Instantiate(mesh);
            clipped.triangles=keep.ToArray();
            var go=Show(clipped,r.sharedMaterial);
            go.transform.SetPositionAndRotation(mf.transform.position,mf.transform.rotation);
        }
        Landscape(rock,melt,dungeon.seed+i*179);
        Draw();
    }

    void Draw()
    {
        foreach(var r in masked)r.forceRenderingOff=open;
        set.SetActive(open);
        var shot=banks[selected];
        view.transform.SetPositionAndRotation(shot.eye,shot.rotation*Quaternion.Euler(pitch,yaw,0));
        air.RenderPreview(source.Image);
        Repaint();
    }

    GameObject Show(Mesh mesh,Material mat)
    {
        owner.Own(mesh);
        var go=new GameObject(mesh.name);
        go.transform.SetParent(set.transform,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=mat;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        return go;
    }

    public static void Batch()
    {
        if(!Application.isBatchMode)return;
        Directory.CreateDirectory(Folder);
        int code=0;
        var window=CreateInstance<VolcanoCalderaPreview>();
        var old=RenderTexture.active;
        Texture2D image=null;
        try{
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(!shader||!shader.isSupported||ShaderUtil.ShaderHasError(shader))throw new Exception("Caldera shader error");
            window.Generate();
            if(!window.set)throw new Exception("No suitable shoreline");
            var rt=window.source.Image;
            image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            for(int i=0;i<window.banks.Count;i++){
                window.Select(i);
                var (lip,eye,facing)=window.banks[i];
                Debug.Log($"Caldera {i} {lip} eye {eye} yaw {window.yaw}");
                void Save(string name){
                    window.Draw();
                    RenderTexture.active=rt;
                    image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    RenderTexture.active=old;
                    File.WriteAllBytes(Folder+name+i+".png",image.EncodeToPNG());
                }
                window.open=false;Save("Cave");window.open=true;Save("Open");
                window.yaw*=.54f;window.pitch=-10;Save("Wide");
                window.yaw*=3.25f;window.pitch=1;Save("Path");
            }
            Debug.Log($"Caldera study PASS {window.banks.Count}");
        }catch(Exception e){Debug.LogException(e);code=1;}
        finally{RenderTexture.active=old;if(image)DestroyImmediate(image);DestroyImmediate(window);}
        EditorApplication.Exit(code);
    }

    sealed class Surface
    {
        readonly List<Vector3> v=new();
        readonly List<int> tri=new();
        readonly List<Color> c=new();
        public void Face(Vector3 a,Vector3 b,Vector3 d,Vector3 e,Color tint)
        {
            int start=v.Count;
            v.Add(a);v.Add(b);v.Add(d);v.Add(e);
            for(int i=0;i<4;i++)c.Add(tint);
            tri.Add(start);tri.Add(start+1);tri.Add(start+2);
            tri.Add(start);tri.Add(start+2);tri.Add(start+3);
        }
        public Mesh Bake(string name)
        {
            var m=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
            m.SetVertices(v);m.SetTriangles(tri,0);m.SetColors(c);m.RecalculateNormals();return m;
        }
    }

    // Camera-independent sky, water and three layers of basalt geometry in the local frame of the shore.
    void Landscape(Material rock,Material melt,int key)
    {
        var rng=new System.Random(key);
        float Range(float a,float b)=>Mathf.Lerp(a,b,(float)rng.NextDouble());
        var ground=new Surface();var flow=new Surface();
        var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        var material=new Material(shader);
        material.SetTexture("_Noise",rock.GetTexture("_Detail"));
        material.SetTexture("_Stone",rock.GetTexture("_RockTex"));
        owner.Own(material);
        Vector3 Ring(float a)=>new(Mathf.Cos(a),0,Mathf.Sin(a));
        // Each outcrop has a broken crown, irregular radius and an independent lean.
        void Pillar(float x,float z,float width,float h,float lean=0)
        {
            var center=new Vector3(x,-.12f,z);
            float angle=Range(0,1);
            int n=rng.Next(5,8);
            var tip=new Vector3(x+lean,h,z+Range(-.16f,.16f)*width);
            float slope=Range(-.35f,.35f);
            float tone=Range(.8f,1.1f);
            var b=new Vector3[n];var t=new Vector3[n];
            for(int i=0;i<n;i++){
                var ray=Ring(angle+i*(Mathf.PI*2/n))*width*Range(.92f,1.12f);
                b[i]=center+ray*1.08f;
                t[i]=tip+ray+Vector3.up*(ray.x*slope+.21f*ray.z);
            }
            for(int i=0;i<n;i++){
                int j=(i+1)%n;
                var color=new Color(tone,.5f,0);
                var rim=Vector3.down*Mathf.Min(.13f,width*.1f);
                var a=Vector3.Lerp(t[i],tip,.12f);var d=Vector3.Lerp(t[j],tip,.12f);
                ground.Face(b[i],t[i]+rim,t[j]+rim,b[j],color);
                ground.Face(t[i]+rim,a,d,t[j]+rim,color);
                ground.Face(a,tip,tip,d,color);
            }
        }
        void Fall(float x,float z,float h,float w)
        {
            for(int i=0;i<16;i++){
                Vector3 P(int k,int side){
                    float v=k/16f;
                    return new(x+side*w*(.67f+.32f*v+.41f*Mathf.Pow(v,8)),Mathf.Lerp(h,.66f,v),z-1.3f*Mathf.Sqrt(v)-w*.34f*(1-side*side));
                }
                for(int j=-1;j<=0;j++)flow.Face(P(i,j),P(i,j+1),P(i+1,j+1),P(i+1,j),Color.red);
            }
        }
        // Fine noise in the distant rock silhouette keeps the two ridgelines visually distinct.
        var horizon=new Color(0,0,1);
        ground.Face(new(-820,-120,225),new(-820,540,225),new(820,540,225),new(820,-120,225),horizon);
        flow.Face(new(-170,.77f,-8),new(-170,.77f,136),new(170,.77f,136),new(170,.77f,-8),Color.black);
        for(int i=-86;i<=86;i++){
            float x=i*1.9f;
            float height=8+16*Mathf.PerlinNoise(x*.038f+11,17.31f)+Range(-2.5f,2.5f);
            Pillar(x,Range(75,79),2.99f,height,Range(-3,3));
        }
        // A broken arc of towers, with gaps framing the horizon.
        for(int i=-55;i<=55;i++){
            float x=i*1.36f;
            float z=35+Mathf.Sin(.245f*x)*3.6f+Range(-2.3f,1);
            float h=6.4f+5*Mathf.Sin(x*.21f+.35f)+2.6f*Mathf.Cos(.42f*x+2.5f);
            Pillar(x,z,Range(1.18f,2.15f),h+Range(1.1f,5.6f),Range(-1.25f,1.25f));
            Pillar(x,z-3,Range(1,2.2f),h*Range(.28f,.8f)+1);
        }
        for(int side=-1;side<=1;side+=2){
            float cx=side*13;
            for(int i=-13;i<=13;i++){
                float x=cx+side*i*.71f;
                float z=17.8f+3*Mathf.Sin(.56f*i)+Range(-.45f,.45f);
                float h=1.1f+Mathf.SmoothStep(0,1,Mathf.InverseLerp(-13,-4,i))*(10+4*Mathf.Sin(i*.52f+.7f))+Range(-.4f,1.22f);
                Pillar(x,z,Range(.73f,1.44f),h,side*Range(-.59f,.28f));
                Pillar(x,z-2,Range(.7f,1.24f),h*Range(.28f,.69f));
            }
            for(int j=0;j<4;j++){
                float x=cx+side*(j-1)*.79f;
                float top=11.2f+Range(-.46f,.48f);
                Pillar(x,14.6f,1.06f,top);
                if(j==1||j==2)Fall(x,13.56f,top-.19f,j==1?.73f:.35f);
                Pillar(x,11.9f,.92f,3.55f);
            }
            Fall(cx,11f,3.53f,1.23f);
            // Leave room to see out from under the original cave overhang.
            for(int i=0;i<22;i++){
                float x=side*(10.48f+Range(-.8f,3.5f));
                float z=Range(-4,4);
                float h=Range(3.5f,11.8f)+1;
                Pillar(x,z,Range(.74f,1.52f),h,side*Range(-1.2f,1.2f));
                Pillar(x*.83f,z-.7f,Range(.37f,1.07f),h*Range(.21f,.59f));
            }
            for(int i=0;i<11;i++){
                float x=side*Range(1.3f,9);
                Pillar(x,Range(2.1f,10.5f),Range(.29f,1.23f),Range(.64f,1.34f),side*.17f);
            }
        }
        // A thick, irregular vault around the opening also hides the cut edges of the
        // existing ceiling from the low camera. Consecutive rings share a cross-section.
        const int segments=35, facets=9;
        Vector3[] previous=null;
        for(int k=0;k<=segments;k++){
            float a=Mathf.PI*k/segments;
            float x=Mathf.Cos(a),y=Mathf.Sin(a);
            var ring=new Vector3[facets];
            float ridge=.28f*Mathf.Cos(6*a)+Range(-.23f,.23f);
            for(int j=0;j<facets;j++){
                float b=j*(Mathf.PI*2/facets);
                float r=Mathf.Cos(b)*Range(2.3f,2.93f)+ridge;
                ring[j]=new Vector3((12.75f+r)*x,(10.27f+r)*y-.32f,
                    -5.11f+3.1f*x*x+Mathf.Sin(b)*Range(1.86f,2.72f)+.54f*ridge);
            }
            if(previous!=null)for(int j=0;j<facets;j++){
                int q=(j+1)%facets;
                ground.Face(previous[j],ring[j],ring[q],previous[q],new Color(Range(.72f,1.07f),0,0));
            }
            previous=ring;
        }
        Show(ground.Bake("Columnar basalt and ash sky"),material);
        Show(flow.Bake("Distant melt"),melt);
    }
}
