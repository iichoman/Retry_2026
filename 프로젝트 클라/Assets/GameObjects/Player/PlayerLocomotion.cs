using UnityEngine;

// Runs after movement, remote interpolation and defense. No character root motion is applied.
[DisallowMultipleComponent, DefaultExecutionOrder(240)]
public sealed class PlayerLocomotion : MonoBehaviour
{
    public const string ReadyLayer = "Weapon ready";
    const float CombatSeconds = 5f;
    static readonly int MoveX = Animator.StringToHash("MoveX"), MoveZ = Animator.StringToHash("MoveZ");
    static readonly int Speed = Animator.StringToHash("speed");
    static readonly int Sword = Animator.StringToHash("Sword ready"), Greatsword = Animator.StringToHash("Greatsword ready");
    static readonly int Locomotion = Animator.StringToHash("Blend Tree");
    Animator animator;
    Player_Attack attack;
    Player_State health;
    PlayerDefenseController defense;
    Player_LockOnSystem lockOn;
    WeaponBackCarry carry;
    CharacterController body;
    Transform leftArm, leftElbow, leftHand, rightArm, rightElbow, rightHand, chest, head;
    int layer = -1;
    Vector3 previous;
    Vector2 direction;
    Vector2 lean, lastVelocity;
    float hold, hand, ready, phase, sideTime;
    int floorMask;
    float pelvis;
    Foot left, right;
    bool locomoting;
    public float HandWeight => Mathf.SmoothStep(0, 1, hand);
    public bool InCombat => hold > 0;
    public float ReadyWeight => ready;

    struct Foot
    {
        public Transform bone;
        public float correction, weight;
        public Vector3 normal, target;
    }

    void Awake()
    {
        animator = GetComponent<Animator>();
        attack = GetComponent<Player_Attack>();
        health = GetComponent<Player_State>();
        defense = GetComponent<PlayerDefenseController>();
        carry = GetComponent<WeaponBackCarry>();
        body = GetComponent<CharacterController>();
        lockOn = GetComponent<Player_LockOnSystem>();
        if (animator == null || animator.runtimeAnimatorController == null || !animator.isHuman ||
            (layer = animator.GetLayerIndex(ReadyLayer)) < 0 || attack == null || carry == null)
        {
            enabled = false;
            return;
        }
        floorMask = LayerMask.GetMask("Wall","Default");
        left.bone = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        right.bone = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftElbow = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightElbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        attack.EquippedWeaponChanged += Changed;
    }

    void OnEnable()
    {
        previous = transform.position;
        direction = Vector2.up;
        lean = lastVelocity = Vector2.zero;
        ResetFeet();
    }

    void Changed(string id)
    {
        hand = ready = hold = 0;
        if (layer >= 0 && animator != null && animator.isActiveAndEnabled) animator.SetLayerWeight(layer,0);
    }

    void OnDisable()
    {
        locomoting = false;
        Changed(null);
    }

    void OnDestroy()
    {
        if (attack != null) attack.EquippedWeaponChanged -= Changed;
    }

    void Update() => Tick(Time.deltaTime);

    void Tick(float dt)
    {
        Vector3 displacement = transform.position - previous;
        previous = transform.position;
        if (animator == null || !animator.isActiveAndEnabled || dt <= 0) return;
        if (defense == null) defense = GetComponent<PlayerDefenseController>();
        bool remote = defense != null && defense.IsRemotePresentation;
        bool locked = !remote && lockOn != null && lockOn.isActiveAndEnabled && lockOn.IsLockedOn;
        bool dead = health != null && health.IsDead;
        bool hit = health != null && health.IsHit;
        bool active = carry.ShouldDraw();
        var state = animator.GetCurrentAnimatorStateInfo(0);
        bool transition = animator.IsInTransition(0);
        var next = transition ? animator.GetNextAnimatorStateInfo(0) : state;
        bool stagger = hit || state.IsTag("Hit") || next.IsTag("Hit");
        bool action = active || stagger || dead || (defense != null && defense.IsBusy);
        locomoting = !action && state.shortNameHash == Locomotion && next.shortNameHash == Locomotion;

        // Direction is measured from the displayed position/yaw, also available on remote players.
        Vector3 local = transform.InverseTransformDirection(displacement);
        Vector2 step = new Vector2(local.x, local.z);
        bool valid = step.sqrMagnitude > dt*dt*.01f && step.sqrMagnitude < 4;
        // Use displayed velocity for both local and remote characters. Ease into
        // a stride and counterbalance a sharp stop without touching hit poses.
        Vector2 velocity = valid && locomoting ? Vector2.ClampMagnitude(step / dt, 8f) : Vector2.zero;
        Vector2 acceleration = Vector2.ClampMagnitude((velocity - lastVelocity) / dt, 25f);
        lastVelocity = velocity;
        Vector2 tilt = Vector2.ClampMagnitude(velocity * .82f + acceleration * .115f, 7f);
        lean = locomoting && step.sqrMagnitude < 4 ?
            Vector2.Lerp(lean, tilt, 1 - Mathf.Exp(-dt * 11)) : Vector2.zero;
        if (valid && !action)
        {
            Vector2 wanted = remote || locked ? step.normalized : Vector2.up;
            direction = Vector2.Lerp(direction,wanted,1 - Mathf.Exp(-dt*19f));
            if (direction.sqrMagnitude < .01f) direction = wanted;
            sideTime = remote && wanted.y < .52f ? sideTime+dt : 0;
        }
        else sideTime = 0;
        if (step.sqrMagnitude >= 4) { direction=Vector2.up; ResetFeet(); }
        animator.SetFloat(MoveX, direction.x);
        animator.SetFloat(MoveZ, direction.y);

        if (dead || !attack.IsSwordEquipped)
        {
            hold = hand = ready = 0;
        }
        else
        {
            // No lock-on bit is sent. A sustained strafe also readies the remote actor.
            if (active || stagger || locked || sideTime > .16f) hold = CombatSeconds;
            else hold = Mathf.Max(0,hold-dt);
            hand = active ? 1 : Mathf.MoveTowards(hand,InCombat ? 1 : 0,dt*2.9f);
            bool great = attack.IsGreatswordEquipped;
            float speed = Mathf.Clamp01(animator.GetFloat(Speed)*.1f);
            float target = HandWeight * (great ? .99f-.07f*speed : .59f-.13f*speed);
            // Release immediately before a strike, roll or parry, then ease back after recovery.
            ready = !locomoting ? 0 : Mathf.MoveTowards(ready,target,dt*6.5f);
            if (ready > 0)
            {
                phase += dt*(1.96f+speed*1.7f);
                float cycle = .5f - .5f*Mathf.Cos(phase);
                animator.Play(great ? Greatsword : Sword, layer, great ? .085f*cycle : cycle);
            }
        }
        animator.SetLayerWeight(layer, ready);
    }

    // The two source rigs have different hand spacing. Refine the stance after retargeting
    // and before WeaponBackCarry, never during an action or its hit window.
    void LateUpdate()
    {
        if (!locomoting || chest == null || Time.deltaTime <= 0 || !animator.isActiveAndEnabled ||
            animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Locomotion || animator.IsInTransition(0)) return;
        Vector3 x=transform.right, y=transform.up, z=transform.forward;
        if (lean.sqrMagnitude > .001f)
        {
            var tilt = Quaternion.AngleAxis(lean.y, x) * Quaternion.AngleAxis(-lean.x, z);
            chest.rotation = tilt * chest.rotation;
            if (head) head.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(tilt), .68f) * head.rotation;
        }
        if (ready <= 0 || !carry.TryGetBlade(out var hilt, out var axis)) return;
        if (attack.IsGreatswordEquipped)
        {
            // Put the supporting palm on the pommel, below the dominant hand.
            Vector3 wrist = hilt - axis*.39f - x*.042f - z*.04f;
            Quaternion rotation = leftHand.rotation;
            PlayerDefensePose.SolveLimb(leftArm,leftElbow,leftHand,
                Vector3.Lerp(leftHand.position,wrist,ready),chest.position-x*.54f-y*.42f);
            leftHand.rotation = rotation;
        }
        else
        {
            float w = Mathf.SmoothStep(0,1,ready*1.85f);
            var guard = chest.position + x*.31f - y*.12f + z*.24f;
            var grip = Quaternion.FromToRotation(axis, z*.79f + y*.52f + x*.27f)*rightHand.rotation;
            var original = rightHand.rotation;
            PlayerDefensePose.SolveLimb(rightArm,rightElbow,rightHand,
                Vector3.Lerp(rightHand.position,guard,w),chest.position+x*.58f-y*.50f-z*.24f);
            rightHand.rotation = Quaternion.Slerp(original,grip,w);
            head.rotation = Quaternion.AngleAxis(-17f*w,x)*head.rotation;
        }
    }

    // Keep the model on the back until the right hand reaches the socket.
    // The rest of the draw is driven by the hand, around the outside of the shoulder.
    public bool ReachWeapon(Vector3 anchor, Quaternion toBack, Vector3 hilt, Vector3 axis)
    {
        if (!locomoting || chest == null || animator.IsInTransition(0) ||
            animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Locomotion) return false;
        float reach = Mathf.SmoothStep(0,1,hand/.28f);
        float t = Mathf.SmoothStep(0,1,(hand-.28f)/.72f);
        Vector3 backWrist = anchor + toBack*(rightHand.position-hilt);
        Vector3 wrist = Vector3.Lerp(backWrist,rightHand.position,t)
            + (transform.right*.20f + transform.up*.12f)*(4*t*(1-t));
        Vector3 outside = (transform.right - transform.forward*.23f).normalized;
        Vector3 blade = t < .5f ? Vector3.Slerp(toBack*axis,outside,t*2) : Vector3.Slerp(outside,axis,t*2-1);
        Quaternion delta = Quaternion.Slerp(toBack,Quaternion.identity,t);
        delta = Quaternion.FromToRotation(delta*axis,blade)*delta;
        Quaternion rotation = rightHand.rotation;
        Vector3 pole = chest.position + transform.right*.68f - transform.forward*.13f;
        PlayerDefensePose.SolveLimb(rightArm,rightElbow,rightHand,Vector3.Lerp(rightHand.position,wrist,reach),
            Vector3.Lerp(rightElbow.position,pole,reach*(1-t)));
        rightHand.rotation = Quaternion.Slerp(rotation,delta*rotation,reach);
        return reach >= 1;
    }

    void ResetFeet()
    {
        pelvis = left.correction = right.correction = left.weight = right.weight = 0;
        left.normal = right.normal = Vector3.up;
    }

    // Only the humanoid pose moves. Maintain the swing foot's authored clearance.
    void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != 0 || layer < 0 || !locomoting || animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Locomotion
            || (body != null && body.enabled && Application.isPlaying && !body.isGrounded))
        {
            ResetFeet();
            return;
        }
        if (defense != null && defense.IsRemotePresentation)
        {
            var view = Camera.main;
            if (view == null || (view.transform.position-transform.position).sqrMagnitude > 22*22) { ResetFeet(); return; }
        }

        float response = 1 - Mathf.Exp(-18f*Time.deltaTime);
        // Widen the idle stance when ready, then give each step back to the movement clip.
        float stance = HandWeight * (1 - Mathf.Clamp01(animator.GetFloat(Speed)/3f));
        var offset = (transform.forward*.115f - transform.right*.095f) * stance;
        Sample(ref left, animator.leftFeetBottomHeight, response, offset);
        Sample(ref right, animator.rightFeetBottomHeight, response, -offset);
        float lowest = Mathf.Min(0, Mathf.Min(left.correction*left.weight, right.correction*right.weight));
        pelvis = Mathf.Lerp(pelvis, Mathf.Max(-.13f,lowest), response);
        animator.bodyPosition += Vector3.up * (pelvis - stance*.046f*Mathf.Min(left.weight,right.weight));
        Apply(left, AvatarIKGoal.LeftFoot);
        Apply(right, AvatarIKGoal.RightFoot);
    }

    void Sample(ref Foot foot, float bottomHeight, float response, Vector3 offset)
    {
        foot.target = foot.bone.position + offset;
        var p = foot.target;
        float lift = p.y - transform.position.y - bottomHeight;
        p.y = transform.position.y + .37f;
        bool found = Physics.Raycast(p,Vector3.down,out var hit,.70f,floorMask,QueryTriggerInteraction.Ignore)
            && hit.normal.y > .72f && !hit.transform.IsChildOf(transform);
        float slope = found ? hit.point.y - transform.position.y : 0;
        float weight = found && Mathf.Abs(slope)<.26f ? Mathf.InverseLerp(.19f,.035f,lift) : 0;
        foot.correction = Mathf.Lerp(foot.correction,Mathf.Clamp(slope,-.20f,.20f),response);
        foot.normal = Vector3.Slerp(foot.normal,found ? hit.normal : Vector3.up,response);
        foot.weight = Mathf.Lerp(foot.weight,weight,response);
    }

    void Apply(Foot foot, AvatarIKGoal goal)
    {
        animator.SetIKPositionWeight(goal,foot.weight);
        animator.SetIKRotationWeight(goal,foot.weight);
        animator.SetIKPosition(goal,foot.target + Vector3.up*foot.correction);
        animator.SetIKRotation(goal,Quaternion.FromToRotation(Vector3.up,foot.normal)*animator.GetIKRotation(goal));
    }
}
