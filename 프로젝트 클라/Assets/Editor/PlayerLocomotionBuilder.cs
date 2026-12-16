using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using Object = UnityEngine.Object;

// Bake the missing side steps once. No per-frame pose sampling or IK baking in the player.
public static class PlayerLocomotionBuilder
{
    const string Folder = "Assets/GameObjects/Player/Player_Animation/";
    const string Clips = "Assets/GameObjects/Player/Player_Model/chA/";
    static AnimationClip Clip(string path, string name) => AssetDatabase.LoadAllAssetsAtPath(path)
        .OfType<AnimationClip>().Single(c => c.name == name && c.humanMotion);

    [MenuItem("Retry/Player/Rebuild directional locomotion")]
    public static void Build()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Folder+"Player_AnimCtrler.controller");
        var state = controller.layers[0].stateMachine.states.Single(s=>s.state.name=="Blend Tree").state;
        var speed = (BlendTree)state.motion;
        var idle = Clip(Clips+"Idle.fbx","Idle");
        var walk = Clip(Clips+"Walk.fbx","Walk");
        var run = Clip(Clips+"Run.fbx","Run");
        var left = BakeStep(walk, -1);
        var right = BakeStep(walk, 1);
        foreach (string name in new[]{"MoveX", "MoveZ"})
            if (!controller.parameters.Any(p=>p.name==name))
                controller.AddParameter(new AnimatorControllerParameter {
                    name=name, type=AnimatorControllerParameterType.Float, defaultFloat=name=="MoveZ" ? 1 : 0 });

        ChildMotion Child(Motion motion, float rate, Vector2 direction = default, float threshold = 0)
            => new ChildMotion { motion=motion, timeScale=rate, position=direction, threshold=threshold, directBlendParameter="speed" };

        BlendTree Directions(string name, AnimationClip forward, float rate, float lateralRate)
        {
            var tree = speed.children.Select(c=>c.motion).OfType<BlendTree>().FirstOrDefault(t=>t.name==name);
            if (tree == null)
            {
                tree = new BlendTree { name=name, hideFlags=HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(tree, controller);
            }
            tree.blendType = BlendTreeType.SimpleDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            tree.children = new[] {
                Child(forward,rate,Vector2.up), Child(right,lateralRate,Vector2.right),
                Child(forward,-rate,Vector2.down), Child(left,lateralRate,Vector2.left)
            };
            EditorUtility.SetDirty(tree);
            return tree;
        }

        var slow = Directions("Walk directions",walk,1.45f,1.72f);
        var fast = Directions("Run directions",run,1.18f,2.42f);
        speed.useAutomaticThresholds = false;
        speed.children = new[] { Child(idle,1), Child(slow,1,threshold:3.6f), Child(fast,1,threshold:9.2f) };
        EditorUtility.SetDirty(speed);

        // The ready layer is silent during actions. Keep the existing defense layer and its indices intact.
        const string upper = PlayerLocomotion.ReadyLayer;
        if (!controller.layers.Any(l=>l.name==upper)) controller.AddLayer(upper);
        var layers = controller.layers;
        layers[0].iKPass = true;
        var layer = layers.Single(l=>l.name==upper);
        layer.avatarMask = layers.Single(l=>l.name=="Defense Upper Body").avatarMask;
        layer.defaultWeight = 0;
        controller.layers = layers;
        void Pose(string name, AnimationClip clip)
        {
            var machine = layer.stateMachine;
            var pose = machine.states.Select(s=>s.state).FirstOrDefault(s=>s.name==name) ?? machine.AddState(name);
            pose.motion = clip;
            pose.speed = 0;
            EditorUtility.SetDirty(pose);
        }
        Pose("Sword ready",Clip("Assets/PlayerDefense/Animations/Quaternius.fbx","Rig|Sword_Idle"));
        Pose("Greatsword ready",Clip("Assets/CombatContent/KnightGreatsword/GreatswordParry.anim","GreatswordParry"));
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
    }

    static AnimationClip BakeStep(AnimationClip walk, int direction)
    {
        string name = direction < 0 ? "StepLeft" : "StepRight";
        var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/LocalPlayerPrefab.prefab"));
        actor.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            foreach (var component in actor.GetComponentsInChildren<MonoBehaviour>(true)) component.enabled=false;
            var animator = actor.GetComponent<Animator>();
            animator.applyRootMotion=false;
            animator.Rebind();
            animator.Update(0);
            using var human = new HumanPoseHandler(animator.avatar,actor.transform);
            var pose = new HumanPose();
            var curves = new Dictionary<int,AnimationCurve>();
            for (int i=0;i<HumanTrait.MuscleCount;i++)
            {
                string muscle = HumanTrait.MuscleName[i];
                if (muscle.Contains(" Leg ") || muscle.Contains(" Foot ")) curves[i]=new AnimationCurve();
            }
            var height = AnimationUtility.GetEditorCurve(walk, EditorCurveBinding.FloatCurve("",typeof(Animator),"RootT.y"));
            var crouch = new AnimationCurve();
            const int frames=42;
            for (int frame=0; frame<=frames; frame++)
            {
                float t = walk.length*frame/frames;
                walk.SampleAnimation(actor,frame==frames ? 0 : t);
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Vector3 drop = actor.transform.up*.046f;
                hips.position -= drop;
                crouch.AddKey(t,height.Evaluate(t)-.046f/animator.humanScale);
                Step(-1, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
                Step(1, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
                human.GetHumanPose(ref pose);
                foreach (var curve in curves) curve.Value.AddKey(t,pose.muscles[curve.Key]);

                void Step(int side, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones ankle)
                {
                    var hip=animator.GetBoneTransform(upper);
                    var knee=animator.GetBoneTransform(lower);
                    var foot=animator.GetBoneTransform(ankle);
                    // Reuse the authored lift and contact phases, moving the stride across the body.
                    var p=actor.transform.InverseTransformPoint(foot.position+drop);
                    float reach=Mathf.Clamp(p.z*.48f,-.156f,.156f);
                    var target=actor.transform.TransformPoint(side*.213f+direction*reach,p.y,
                        -.035f+side*direction*.092f+p.z*.12f);
                    var pole=actor.transform.TransformDirection(direction*.29f+side*.13f,0,1);
                    var orientation=Quaternion.AngleAxis(direction*14f+side*6f,actor.transform.up)*foot.rotation;
                    float a=Vector3.Distance(hip.position,knee.position), b=Vector3.Distance(knee.position,foot.position);
                    Vector3 line=(target-hip.position).normalized;
                    float d=Mathf.Clamp((target-hip.position).magnitude,.01f,a+b-.001f);
                    float along=(a*a-b*b+d*d)/(2*d);
                    float bend=Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
                    var desired=line*along+Vector3.ProjectOnPlane(pole,line).normalized*bend;
                    hip.rotation=Quaternion.FromToRotation(knee.position-hip.position,desired)*hip.rotation;
                    knee.rotation=Quaternion.FromToRotation(foot.position-knee.position,target-knee.position)*knee.rotation;
                    foot.rotation=orientation;
                }
            }

            string path=Folder+name+".anim";
            var result=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (result==null) { result=Object.Instantiate(walk); AssetDatabase.CreateAsset(result,path); }
            else EditorUtility.CopySerialized(walk,result);
            result.name=name;
            var bindings=curves.Keys.Select(k=>HumanTrait.MuscleName[k]).Append("RootT.y")
                .Select(n=>EditorCurveBinding.FloatCurve("",typeof(Animator),n)).ToArray();
            AnimationUtility.SetEditorCurves(result,bindings,curves.Values.Append(crouch).ToArray());
            AnimationUtility.SetAnimationEvents(result,Array.Empty<AnimationEvent>());
            var settings=AnimationUtility.GetAnimationClipSettings(result);
            settings.loopTime=true;
            settings.loopBlend=true;
            AnimationUtility.SetAnimationClipSettings(result,settings);
            EditorUtility.SetDirty(result);
            return result;
        }
        finally { Object.DestroyImmediate(actor); }
    }
}
