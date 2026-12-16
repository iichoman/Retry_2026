using System.Collections.Generic;
using UnityEngine;

/// <summary>Moves the equipped model between its authored grip and the actor's back.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(300)]
public sealed class WeaponBackCarry : MonoBehaviour
{
    sealed class Grip
    {
        public Weapon_Sword weapon;
        public Vector3 position;
        public Quaternion rotation;
        public Quaternion backRotation;
        public Transform bladeBase, bladeTip;
    }
    readonly List<Grip> grips = new();
    Player_Attack attack;
    Player_State health;
    Animator animator;
    PlayerLocomotion locomotion;
    PlayerDefenseController defense;
    CharacterController body;
    Transform chest;
    bool bound;
    public bool IsCarried { get; private set; }

    public bool TryGetBlade(out Vector3 hilt, out Vector3 axis)
    {
        foreach (var grip in grips)
        {
            if (grip.weapon == null || !grip.weapon.gameObject.activeInHierarchy || grip.bladeBase == null
                || grip.bladeTip == null || grip.weapon.WeaponId != attack.EquippedWeaponId) continue;
            hilt = grip.bladeBase.position;
            axis = (grip.bladeTip.position - hilt).normalized;
            return axis.sqrMagnitude > .9f;
        }
        hilt = axis = default;
        return false;
    }

    public void Bind()
    {
        if (bound) return;
        attack = GetComponent<Player_Attack>(); health = GetComponent<Player_State>();
        body = GetComponent<CharacterController>();
        defense = GetComponent<PlayerDefenseController>();
        animator = GetComponentInChildren<Animator>(true);
        if (animator != null && animator.isHuman) chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        foreach (var weapon in GetComponentsInChildren<Weapon_Sword>(true))
        {
            if (weapon is GreatswordWeapon great) great.CorrectBladeFacing();
            var grip = new Grip { weapon = weapon, position = weapon.transform.localPosition, rotation = weapon.transform.localRotation };
            foreach (var part in weapon.GetComponentsInChildren<Transform>(true))
            {
                if (part.name == "Blade Trail Base") grip.bladeBase = part;
                if (part.name == "Blade Trail Tip") grip.bladeTip = part;
            }
            if (grip.bladeBase != null && grip.bladeTip != null)
            {
                var direction = grip.bladeTip.position - grip.bladeBase.position;
                var desired = (-transform.up - transform.right * .42f).normalized;
                grip.backRotation = Quaternion.Inverse(transform.rotation) * Quaternion.FromToRotation(direction.normalized, desired) * weapon.transform.rotation;
            }
            grips.Add(grip);
        }
        bound = true;
    }
    void Awake() => Bind();
    void Update() { if (IsCarried) RestoreGrip(); }
    void LateUpdate()
    {
        if (locomotion == null) locomotion = GetComponent<PlayerLocomotion>();
        // Always use the exact authored socket during the swing, including its first frame.
        BlendGrip(ShouldDraw() ? 1 : locomotion != null ? locomotion.HandWeight : 0);
    }
    void OnDisable() => RestoreGrip();
    public void RestoreGrip()
    {
        foreach (var grip in grips) if (grip.weapon != null)
        { grip.weapon.transform.localPosition = grip.position; grip.weapon.transform.localRotation = grip.rotation; }
        IsCarried = false;
    }
    public bool ShouldDraw()
    {
        if (health != null && health.IsDead) return false;
        if (attack != null && attack.ActiveAnimationComboIndex > 0 || PlayerSkillView.Busy(gameObject)
            || (defense != null && defense.IsParrying)) return true;
        if (animator == null || !animator.isActiveAndEnabled) return false;
        return DrawnState(animator.GetCurrentAnimatorStateInfo(0))
            || animator.IsInTransition(0) && DrawnState(animator.GetNextAnimatorStateInfo(0));
    }
    static bool DrawnState(AnimatorStateInfo state)
    {
        return state.IsTag("Skill") || state.IsTag("Attack");
    }
    public void ApplyPose(bool drawn) => BlendGrip(drawn ? 1 : 0);
    void BlendGrip(float weight)
    {
        Bind(); RestoreGrip();
        if (weight >= 1 || attack == null || !attack.IsSwordEquipped) return;
        foreach (var grip in grips)
        {
            if (grip.weapon == null || !grip.weapon.gameObject.activeInHierarchy || grip.weapon.WeaponId != attack.EquippedWeaponId
                || grip.bladeBase == null || grip.bladeTip == null) continue;
            Vector3 direction = grip.bladeTip.position - grip.bladeBase.position;
            if (direction.sqrMagnitude < .0001f) continue;
            var root = grip.weapon.transform;
            // Hilt above the right shoulder, blade diagonally down the back. No extra hitbox or duplicate model.
            var onBack = transform.rotation * grip.backRotation;
            float scale = body != null ? body.height * .5f : 1f;
            var shoulder = chest != null ? chest.position : transform.position + transform.up * 1.35f * scale;
            var anchor = shoulder + (transform.up * .4f + transform.right * .28f - transform.forward * .30f) * scale;
            if (weight > 0 && locomotion != null && locomotion.ReachWeapon(anchor,
                onBack * Quaternion.Inverse(root.rotation), grip.bladeBase.position, direction.normalized)) return;
            root.rotation = onBack;
            root.position += anchor - grip.bladeBase.position;
            IsCarried = true;
        }
    }
}
