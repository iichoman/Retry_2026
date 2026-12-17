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
using Object = UnityEngine.Object;

// Batch-only regression checks. The source scene is never saved.
[InitializeOnLoad]
public static class PresentationValidation
{
    const string Folder = "Artifacts/Presentation/";
    const string Key = "Retry.PresentationValidation";
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Report(string message) { File.AppendAllText(Folder+"validation.txt",message+"\n"); Debug.Log(message); }
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Fail(Exception e) { Report(e.ToString()); Debug.LogException(e); EditorApplication.Exit(1); }

    static PresentationValidation()
    {
        if (Application.isBatchMode) EditorApplication.playModeStateChanged += state =>
        {
            if (state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            Play();
        };
    }

    public static async void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Folder+"validation.txt","");
        try
        {
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            await Frame();
            ShaderUtil.allowAsyncCompilation=false;
            var preview=ScriptableObject.CreateInstance<DesertPreview>();
            try { preview.Generate(); preview.ShowAt(0); Save(preview.Image,"desert-preview"); }
            finally { Object.DestroyImmediate(preview); }
            var ice=ScriptableObject.CreateInstance<SnowCavePreview>();
            try { ice.Generate(); Save(ice.Image,"snow-preview"); }
            finally { Object.DestroyImmediate(ice); }
            Check(!ShaderUtil.ShaderHasError(Resources.Load<Shader>("DungeonAir")),"Atmosphere shader");
            Report("Both isolated previews rendered");
            // Run the production map and main camera without starting a lobby connection.
            foreach (var go in scene.GetRootGameObjects())
            {
                bool needed=go.name=="Map" || go.name=="Main Camera" || go.name=="Directional Light" || go.name=="Global Volume";
                go.SetActive(needed);
                if (!needed) continue;
                foreach (var b in go.GetComponents<MonoBehaviour>())
                    b.enabled=b is DungeonGenerator_ChunkMesh || b is RoomObjectPlacer2 || b is DungeonRoomPresentation ||
                        b is Volume || b is UniversalAdditionalCameraData || b is UniversalAdditionalLightData;
            }
            GameObject.Find("Map").GetComponent<DungeonGenerator_ChunkMesh>().generateOnStart=false;
            EditorSceneManager.playModeStartScene=null;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        }
        catch (Exception e) { Fail(e); }
    }

    static Task Frame()
    {
        var t=new TaskCompletionSource<bool>();
        EditorApplication.delayCall+=()=>t.SetResult(true);
        EditorApplication.QueuePlayerLoopUpdate();
        return t.Task;
    }

    static async void Play()
    {
        try
        {
            await Awaitable.NextFrameAsync();
            ShaderUtil.allowAsyncCompilation=false;
            var g=Object.FindFirstObjectByType<DungeonGenerator_ChunkMesh>();
            var camera=Camera.main;
            camera.enabled=true;
            var data=camera.GetUniversalAdditionalCameraData();
            var original=data.antialiasing;
            var fog=RenderSettings.fog;
            var ambient=RenderSettings.ambientSkyColor;
            g.seed=1211; g.randomizeSeedOnGenerate=false;
            Vector3 spot=default;
            foreach (var biome in new[]{DungeonBiome.Stone,DungeonBiome.SnowCave,DungeonBiome.Desert})
            {
                g.biome=biome;
                g.GenerateDungeon();
                Physics.SyncTransforms();
                await Awaitable.NextFrameAsync();
                var fx=g.GetComponentsInChildren<DungeonAtmosphere>();
                Check(g.transform.Find("DungeonRoot_ChunkMesh").GetComponentsInChildren<MeshCollider>().Length>0,
                    biome+" lost its floor during regeneration");
                Check(fx.Length==1 && fx[0].GetComponent<Volume>().sharedProfile.TryGet<ColorAdjustments>(out var colors)
                    && colors.contrast.value>0,"Missing or duplicate grade");
                Check(data.renderPostProcessing && data.antialiasing==AntialiasingMode.SubpixelMorphologicalAntiAliasing
                    && data.antialiasingQuality==AntialiasingQuality.High,"SMAA");
                Check(fx[0].GetComponentsInChildren<Collider>().Length==0,"Weather has colliders");
                var start=g.GetAssignedStartRooms().First();
                spot=start.teamAnchorPosition;
                spot.y=1;
                Vector3 forward=Vector3.ProjectOnPlane(-spot,Vector3.up).normalized;
                camera.transform.SetPositionAndRotation(spot+Vector3.up*1.75f,Quaternion.LookRotation(forward));
                if (biome==DungeonBiome.SnowCave)
                {
                    var p=SnowCaveValidation.Viewpoints(g)[0];
                    camera.transform.SetPositionAndRotation(p.position,p.rotation);
                }
                if (biome==DungeonBiome.Desert)
                {
                    var b=g.Rooms.Where(r=>r.type==RoomType.Normal && r.bounds.size.z>=r.bounds.size.x)
                        .OrderByDescending(r=>r.bounds.size.z).First(r=>(DungeonSetDressing.Hash(g.seed^0x54555251,r.bounds.xMin,r.bounds.zMin)&16)!=0).bounds;
                    spot=g.TileToWorld(new Vector3Int(b.xMin+b.size.x/2,1,b.zMin+b.size.z/2));
                    camera.transform.SetPositionAndRotation(spot+new Vector3(-2.2f,1.68f,-3.9f),Quaternion.Euler(-3,2,0));
                }
                await Awaitable.NextFrameAsync();
                Capture(camera,biome.ToString());
                Report(biome+" grade, SMAA, haze, weather, no additional colliders, one active atmosphere");
            }
            await TestActor(camera,spot);
            TestRemote(spot);
            g.transform.Find("DungeonRoot_ChunkMesh").gameObject.SetActive(false);
            Check(RenderSettings.fog==fog && data.antialiasing==original && RenderSettings.ambientSkyColor==ambient,"Lighting or AA not restored");
            Report("PASS presentation");
            EditorApplication.Exit(0);
        }
        catch(Exception e) { Fail(e); }
    }

    static void Set(object obj,string field,object value) => obj.GetType().GetField(field,Flags).SetValue(obj,value);
    static void Call(object obj,string method,params object[] args) => obj.GetType().GetMethod(method,Flags).Invoke(obj,args);

    static async Task TestActor(Camera view,Vector3 spot)
    {
        var holder=new GameObject("Actor fixture"); holder.SetActive(false);
        var actor=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/LocalPlayerPrefab.prefab"),holder.transform);
        foreach(var b in actor.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled=false;
        actor.transform.SetPositionAndRotation(spot,Quaternion.Euler(0,180,0));
        holder.SetActive(true);
        var animator=actor.GetComponent<Animator>();
        var attack=actor.GetComponent<Player_Attack>();
        var motion=actor.GetComponent<PlayerLocomotion>();
        var carry=actor.GetComponent<WeaponBackCarry>();
        var target=new GameObject("Target").transform;
        target.position=spot+actor.transform.forward*4;
        var locked=actor.GetComponent<Player_LockOnSystem>();
        var body=actor.GetComponent<CharacterController>();
        body.enabled=false;
        Check(motion!=null && motion.enabled && !animator.applyRootMotion,"Locomotion missing");
        animator.Rebind();
        animator.Play("Blend Tree",0,0);
        animator.Update(0);
        void Step(int frames)
        {
            for(int i=0;i<frames;i++)
            {
                Call(carry,"Update"); Call(motion,"Tick",1/60f); animator.Update(1/60f);
                Call(motion,"LateUpdate"); Call(carry,"LateUpdate");
            }
        }
        view.fieldOfView=42;
        view.transform.SetPositionAndRotation(spot+new Vector3(-1.65f,1.76f,-4.9f),Quaternion.LookRotation(new Vector3(1.65f,-.35f,4.9f)));
        var atmosphere=Object.FindFirstObjectByType<DungeonAtmosphere>();
        foreach(string id in new[]{"test_sword",GreatswordWeapon.Id})
        {
            Check(attack.EquipWeapon(id),"Equip "+id);
            var weapon=actor.GetComponentsInChildren<Weapon_Sword>(true).First(w=>w.WeaponId==id);
            carry.RestoreGrip();
            var position=weapon.transform.localPosition; var rotation=weapon.transform.localRotation;
            animator.SetFloat("speed",0);
            Step(2);
            Check(carry.IsCarried && !motion.InCombat,"Rest pose");
            locked.enabled=true;
            Set(locked,"currentTarget",target); Set(locked,"lockOnActive",true);
            Step(25);
            Check(motion.InCombat && motion.ReadyWeight>(attack.IsGreatswordEquipped ? .8f : .49f) && !carry.IsCarried,"Combat ready");
            var right=animator.GetBoneTransform(HumanBodyBones.RightHand);
            var left=animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Vector3 Local(Vector3 v)=>actor.transform.InverseTransformPoint(v);
            Vector3 Blade(string name)=>Local(weapon.GetComponentsInChildren<Transform>(true).First(t=>t.name=="Blade Trail "+name).position);
            Report(id+" hands "+Local(left.position)+" "+Local(right.position)+" blade "+Blade("Base")+" to "+Blade("Tip"));
            // Let Unity skin and upload the evaluated pose before reading the camera.
            await Awaitable.NextFrameAsync();
            await Awaitable.NextFrameAsync();
            Check(motion.InCombat,"Lost lock");
            Call(atmosphere,"LateUpdate");
            Check(atmosphere.transform.Find("Foot shadows").GetComponent<MeshFilter>().sharedMesh.vertexCount>=4,"Actor shadow");
            Capture(view,id+"-ready");
            for(int i=1;i<=(id=="test_sword"?4:3);i++)
            {
                string action=(id=="test_sword"?"sword":"greatsword")+"_attack_"+i;
                animator.CrossFadeInFixedTime(action,.05f,0,0);
                Step(8);
                Check(animator.GetCurrentAnimatorStateInfo(0).IsName(action) && motion.ReadyWeight==0 &&
                    !carry.IsCarried && Vector3.Distance(position,weapon.transform.localPosition)<.0001f &&
                    Quaternion.Angle(rotation,weapon.transform.localRotation)<.04f,action+" pose or socket");
                Step(110);
                Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Blend Tree") && motion.ReadyWeight>.47f,"Recover "+action);
            }
            Check(Vector3.Distance(spot,actor.transform.position)<.0001f,"Root drift");
            foreach (var skill in new[]{"SkillQ","SkillE"})
            {
                animator.Play(skill,0,.2f);
                animator.Update(0);
                Step(2);
                Check(!carry.IsCarried && motion.ReadyWeight==0 && animator.GetCurrentAnimatorStateInfo(0).IsName(skill),"Skill overlay "+skill);
                animator.Play("Blend Tree",0,0); Step(20);
            }
            Report(id+" action priorities, socket, recovery, Q/E and root OK");
            if (id==GreatswordWeapon.Id)
            {
                var foot=animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                foreach (var move in new[]{Vector3.left,Vector3.right,Vector3.back,Vector3.forward})
                {
                    animator.SetFloat("speed",6);
                    float min=2,max=-2;
                    for(int i=0;i<76;i++)
                    {
                        actor.transform.position+=actor.transform.TransformDirection(move)*.02f;
                        Step(1);
                        var p=Local(foot.position);
                        if(i>18){float d=Vector3.Dot(p,move); min=Mathf.Min(min,d); max=Mathf.Max(max,d);}
                    }
                    var sampled=new Vector3(animator.GetFloat("MoveX"),0,animator.GetFloat("MoveZ"));
                    Report("Travel "+move+" foot excursion "+(max-min).ToString("F3"));
                    Check(Vector3.Dot(sampled,move)>.96f && max-min>.14f,"Missing directional stride");
                    if (move==Vector3.right)
                    {
                        await Awaitable.NextFrameAsync();
                        await Awaitable.NextFrameAsync();
                        Capture(view,"strafe");
                    }
                    actor.transform.position=spot;
                }
                animator.SetFloat("speed",0);
                Step(20);
                var ramp=GameObject.CreatePrimitive(PrimitiveType.Cube);
                ramp.transform.SetPositionAndRotation(spot+Vector3.up*.025f,Quaternion.Euler(0,0,13));
                ramp.transform.localScale=new Vector3(2,.12f,2);
                Physics.SyncTransforms();
                Step(48);
                float Correction(string side)
                {
                    var footState=typeof(PlayerLocomotion).GetField(side,Flags).GetValue(motion);
                    return (float)footState.GetType().GetField("correction").GetValue(footState);
                }
                float l=Correction("left"), r=Correction("right");
                Report($"Ramp corrections {l:F3} / {r:F3}");
                Check(Mathf.Abs(l-r)>.012f && l+r>.05f,"No foot IK on slope");
                ramp.SetActive(false);
                Physics.SyncTransforms();
            }
            locked.ClearLockOn();
            Step(330);
            Check(!motion.InCombat && motion.HandWeight==0 && carry.IsCarried,"Idle timeout");
        }
        Report("Local directional strides, slope IK, 5-second hold and stow OK");
        await CheckMovement(actor,view,target,spot);
        holder.SetActive(false);
    }

    // Use real Update/LateUpdate and CharacterController collision for the input-to-pose path.
    static async Task CheckMovement(GameObject actor,Camera view,Transform target,Vector3 spot)
    {
        bool record=Environment.GetEnvironmentVariable("RETRY_MOTION_PREVIEW")=="1";
        if (record) Directory.CreateDirectory(Folder+"frames");
        var movement=actor.GetComponent<Player_Movement>();
        var input=actor.GetComponent<Defalult_Input>();
        var locked=actor.GetComponent<Player_LockOnSystem>();
        var animator=actor.GetComponent<Animator>();
        var sword=actor.GetComponentInChildren<GreatswordWeapon>();
        var motion=actor.GetComponent<PlayerLocomotion>();
        actor.transform.position=spot+new Vector3(-2.55f,.06f,0);
        target.position=spot+Vector3.back*7;
        actor.GetComponent<CharacterController>().enabled=true;
        actor.GetComponent<Player_Animation>().enabled=true;
        movement.enabled=true;
        int previous=Time.captureFramerate;
        var oldTarget=view.targetTexture;
        var output=record ? RenderTexture.GetTemporary(1280,720,24) : null;
        int rendered=0;
        void Rendered(ScriptableRenderContext context,Camera camera)
        {
            if (camera==view) rendered++;
        }
        RenderPipelineManager.endCameraRendering+=Rendered;
        if(record) view.targetTexture=output;
        Time.captureFramerate=30;
        bool attackPlayed=false;
        try
        {
            for (int i=0;i<160;i++)
            {
                if (i==18)
                {
                    Set(locked,"currentTarget",target);
                    Set(locked,"lockOnActive",true);
                }
                float x=i>=33 && i<60 ? 1 : i>=111 && i<148 ? -1 : 0;
                Set(input,"moveInput",new Vector2(x,0));
                if (i==71) sword.RequestAttack();
                Vector3 center=Vector3.Lerp(spot,actor.transform.position,.71f)+Vector3.up*1.38f;
                var eye=center+new Vector3(-1.6f+.017f*i,.46f,-5.35f);
                view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(center-eye));
                await Awaitable.NextFrameAsync();
                if (i==55 || i==135)
                {
                    var toward=Vector3.ProjectOnPlane(target.position-actor.transform.position,Vector3.up);
                    Check(locked.IsLockedOn && Vector3.Angle(actor.transform.forward,toward)<6 && movement.CurrentSpeed>1.5f &&
                        animator.GetFloat("MoveX")*Mathf.Sign(x)<-.80f,"Input, strafe and facing "+i);
                }
                attackPlayed |= animator.GetCurrentAnimatorStateInfo(0).IsName("greatsword_attack_1");
                if (record)
                {
                    Check(rendered>i,"Game camera did not render");
                    Save(output,"frames/pose"+i.ToString("D3"));
                }
            }
            Check(attackPlayed && motion.ReadyWeight>.65f && actor.GetComponent<CharacterController>().isGrounded,"Live attack and recovery");
            Report("Live frames - lock-on facing, left/right movement, attack input, grounded recovery OK");
        }
        finally
        {
            Time.captureFramerate=previous;
            RenderPipelineManager.endCameraRendering-=Rendered;
            view.targetTexture=oldTarget;
            if(output!=null) RenderTexture.ReleaseTemporary(output);
        }
    }

    static void TestRemote(Vector3 spot)
    {
        var registry=new GameObject("Network playback").AddComponent<RemotePlayerRegistry>();
        registry.RemotePlayerPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/RemotePlayerPrefab.prefab");
        registry.OnEnterView(new PlayerEnterView{ clientId=77,hp=100,posX=spot.x,posY=spot.y,posZ=spot.z });
        var actor=registry.GetActor(77);
        var anim=actor.GetComponent<Animator>();
        anim.Rebind(); anim.Update(0);
        var motion=actor.GetComponent<PlayerLocomotion>();
        var defense=actor.GetComponent<PlayerDefenseAnimation>();
        void Tick(int frames)
        {
            for(int i=0;i<frames;i++)
            {
                Call(defense,"Update"); Call(motion,"Tick",1/60f); anim.Update(1/60f);
                Call(defense,"LateUpdate"); Call(motion,"LateUpdate");
            }
        }
        registry.OnEquipmentSync(new EquipmentSyncData{clientId=77,weaponKind=(int)WeaponKind.BIG_SWORD});
        for(int i=1;i<=30;i++)
        {
            registry.OnMove(new PlayerMove{clientId=77,posX=spot.x+i*.08f,posY=spot.y,posZ=spot.z,speed=6});
            Call(registry,"Update"); Tick(1);
        }
        Check(anim.GetFloat("MoveX")>.95f && motion.InCombat,"Remote strafe");
        registry.OnAttackBroadcast(new PlayerAttackBroadcast{attackerId=77,weaponKind=(int)WeaponKind.BIG_SWORD,comboIndex=2});
        Tick(6);
        Check(anim.GetCurrentAnimatorStateInfo(0).IsName("greatsword_attack_2") && motion.ReadyWeight==0,"Remote attack");
        Tick(100);
        registry.OnPresentation(new PlayerPresentation{entityId=77,action=5,serial=1,duration=.5f,remaining=.3f});
        Tick(2);
        Check(anim.GetCurrentAnimatorStateInfo(anim.GetLayerIndex("Defense Upper Body")).IsName("GreatswordParry") && motion.ReadyWeight==0,"Parry");
        registry.OnPresentation(new PlayerPresentation{entityId=77,action=4,serial=2,duration=.7f,remaining=.5f,dx=1});
        Tick(2);
        Check(anim.GetCurrentAnimatorStateInfo(0).IsName("DefenseRoll") && motion.ReadyWeight==0,"Roll");
        registry.OnHpChanged(77,80);
        Tick(5);
        Check(anim.GetCurrentAnimatorStateInfo(0).IsName("Hit") && motion.ReadyWeight==0,"Hit");
        Tick(65);
        registry.OnPresentation(new PlayerPresentation{entityId=77,action=4,serial=3,duration=.7f,remaining=.4f,dx=-1});
        Tick(2);
        registry.OnPresentation(new PlayerPresentation{entityId=77,action=0,serial=4});
        Tick(12);
        Check(anim.GetCurrentAnimatorStateInfo(0).IsName("Blend Tree"),"Roll recovery");
        registry.OnPlayerDied(77); Tick(60);
        Check(anim.GetCurrentAnimatorStateInfo(0).IsName("Die") && motion.HandWeight==0,"Dead");
        Report("Remote registry move, attack, greatsword parry, roll, hit and death OK");
    }

    static void Capture(Camera view,string name)
    {
        var rt=RenderTexture.GetTemporary(1280,720,24);
        try
        {
            RenderPipeline.SubmitRenderRequest(view,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});
            Save(rt,name);
        }
        finally { RenderTexture.ReleaseTemporary(rt); }
    }

    static void Save(RenderTexture target,string name)
    {
        Check(target!=null && target.IsCreated(),"Missing render "+name);
        var prev=RenderTexture.active;
        var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=target;
            tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            tex.Apply();
            File.WriteAllBytes(Folder+name+".png",tex.EncodeToPNG());
        }
        finally { RenderTexture.active=prev; Object.DestroyImmediate(tex); }
    }
}
