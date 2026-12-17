using UnityEngine;

// The imported humanoid swing moves both feet even when the navigation root is
// fixed. Constrain only the planted leg chains, leaving the hands and root alone.
internal sealed class GoblinStance
{
    sealed class Leg
    {
        public Transform hip, knee, foot;
        public Vector3 anchor, previous, solved;
        public float length;
        public bool measuring;
        public Leg(Animator a,HumanBodyBones upper,HumanBodyBones lower,HumanBodyBones ankle)
        {
            hip=a.GetBoneTransform(upper);knee=a.GetBoneTransform(lower);foot=a.GetBoneTransform(ankle);
        }
    }
    readonly Leg left,right;
    bool planted;
#if UNITY_EDITOR
    public float authoredSlip,correctedSlip;
    public int samples;
#endif
    public GoblinStance(Animator a)
    {
        left=new Leg(a,HumanBodyBones.LeftUpperLeg,HumanBodyBones.LeftLowerLeg,HumanBodyBones.LeftFoot);
        right=new Leg(a,HumanBodyBones.RightUpperLeg,HumanBodyBones.RightLowerLeg,HumanBodyBones.RightFoot);
    }
    public void Release()=>planted=false;

    public void Solve(Animator a)
    {
        var clip=a.GetCurrentAnimatorStateInfo(0);
        float phase=clip.normalizedTime;
        if(phase<.02f||phase>=1){Release();return;}
        float w=Mathf.SmoothStep(0,1,(phase-.02f)/.06f)*Mathf.SmoothStep(0,1,(1-phase)/.10f);
        if(a.IsInTransition(0))w*=1-Mathf.Clamp01(a.GetAnimatorTransitionInfo(0).normalizedTime);
        Pin(left,w,a.transform.forward);
        Pin(right,w,a.transform.forward);
        planted=true;
    }

    void Pin(Leg leg,float weight,Vector3 forward)
    {
        if(!leg.foot||!leg.knee||!leg.hip)return;
        var raw=leg.foot.position;
        if(!planted){
            leg.anchor=raw;leg.measuring=false;
            leg.length=Vector3.Distance(leg.hip.position,leg.knee.position)+Vector3.Distance(leg.knee.position,raw);
        }
        if(leg.length<.001f)return;
        float lift=(raw.y-leg.anchor.y)/leg.length;
        // Keep authored vertical motion and allow a lifted foot to step forward.
        float contact=1-Mathf.SmoothStep(0,1,(lift-.055f)/.18f);
        if(contact<.1f){
            leg.anchor.x=raw.x;leg.anchor.z=raw.z;
        }
        var offset=leg.anchor-raw;offset.y=0;
        var target=raw+Vector3.ClampMagnitude(offset,leg.length*.53f)*(weight*contact);
        var rotation=leg.foot.rotation;
        var pole=leg.knee.position+forward*(leg.length*.05f*weight*contact);
        PlayerDefensePose.SolveLimb(leg.hip,leg.knee,leg.foot,target,pole);
        leg.foot.rotation=rotation;
#if UNITY_EDITOR
        bool sample=weight*contact>.95f;
        if(sample && leg.measuring){
            authoredSlip+=Vector3.ProjectOnPlane(raw-leg.previous,Vector3.up).magnitude;
            correctedSlip+=Vector3.ProjectOnPlane(leg.foot.position-leg.solved,Vector3.up).magnitude;
            samples++;
        }
        leg.previous=raw;leg.solved=leg.foot.position;leg.measuring=sample;
#endif
    }
}
