using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
public class Monster_Animation : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private Monster_Attack monsterAttack;
    [SerializeField] private Monster_State monsterState;
    [SerializeField] private NavMeshAgent navMeshAgent;
    [SerializeField] private string blendParameterName = "Mspeed";
    [SerializeField, Min(0f)] private float blendDampTime = 0.1f;
    [SerializeField, Min(0f)] private float attackTransitionDuration = 0.05f;
    [SerializeField, Min(0f)] private float hitTransitionDuration = 0.03f;
    [SerializeField] private string attackStateTag = "Attack";
    [SerializeField] private string hitStateTag = "Hit";

    private int blendHash;
    private bool wasInAttackState;
    private bool wasInHitState;
    private Vector3 previousPosition;
    private bool hasBlendParameter;
    private bool hasWarnedMissingBlendParameter;
    private int deathStateHash;
    private bool deathStarted;
    private bool corpsePoseHeld;
    private Transform chest;
    private float strideLean;
    private GoblinStance stance;
#if UNITY_EDITOR
    public float AuthoredSlip => stance?.authoredSlip ?? 0;
    public float CorrectedSlip => stance?.correctedSlip ?? 0;
    public int PlantedSamples => stance?.samples ?? 0;
#endif

    public bool IsAttacking => animator != null && IsInAttackState();

    private void Awake()
    {
        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>();
        }

        if (monsterAttack == null)
        {
            monsterAttack = GetComponent<Monster_Attack>();
        }

        if (monsterState == null)
        {
            monsterState = GetComponent<Monster_State>();
        }

        if (navMeshAgent == null)
        {
            navMeshAgent = GetComponent<NavMeshAgent>();
        }

        blendHash = Animator.StringToHash(blendParameterName);
        hasBlendParameter = HasFloatParameter(blendParameterName);
        previousPosition = transform.position;
        if (animator && animator.isHuman)
        {
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (monsterState && monsterState.Type == MonsterType.Normal && !GetComponent<MummyBreathView>())
            {
                // Offline navigation and replicated transforms both own the goblin root.
                animator.applyRootMotion = false;
                stance = new GoblinStance(animator);
            }
        }
    }

    private void Update()
    {
        if (animator == null)
        {
            return;
        }

        PlayPendingDeath();
        if (monsterState != null && monsterState.IsDead) return;

        if (hasBlendParameter)
        {
            float speed = GetCurrentMoveSpeed();
            strideLean = Mathf.Lerp(strideLean, Mathf.Clamp01(speed / 4f) * 4.5f, 1 - Mathf.Exp(-12 * Time.deltaTime));
            if (monsterAttack != null && monsterAttack.BlocksPursuit)
                animator.SetFloat(blendHash, 0f);
            else
                animator.SetFloat(blendHash, speed, blendDampTime, Time.deltaTime);
        }
        else
        {
            if (!hasWarnedMissingBlendParameter)
            {
                Debug.LogWarning(
                    $"Animator parameter '{blendParameterName}' was not found on {animator.runtimeAnimatorController?.name ?? "None"}.",
                    this
                );
                hasWarnedMissingBlendParameter = true;
            }
        }

        UpdateHitState();
        PlayPendingHit();

        if (monsterState != null && (monsterState.IsDead || monsterState.IsHit))
        {
            return;
        }

        UpdateAttackState();
        PlayPendingAttack();
    }

    private void OnDisable()
    {
        stance?.Release();
        strideLean = 0;
        wasInAttackState = false;
        wasInHitState = false;
        if (monsterAttack != null)
        {
            monsterAttack.CancelAttack();
        }
    }

    private float GetCurrentMoveSpeed()
    {
        Vector3 currentPosition = transform.position;

        if (navMeshAgent != null && navMeshAgent.enabled)
        {
            previousPosition = currentPosition;
            return navMeshAgent.velocity.magnitude;
        }

        Vector3 frameDelta = currentPosition - previousPosition;
        previousPosition = currentPosition;
        return frameDelta.magnitude / Mathf.Max(Time.deltaTime, 0.0001f);
    }

    private void UpdateAttackState()
    {
        bool isInAttackState = IsInAttackState();

        if (wasInAttackState && !isInAttackState && monsterAttack != null)
        {
            monsterAttack.NotifyAttackAnimationCompleted();
        }

        wasInAttackState = isInAttackState;
    }

    private void UpdateHitState()
    {
        bool isInHitState = IsInHitState();

        if (wasInHitState && !isInHitState && monsterState != null)
        {
            monsterState.NotifyHitAnimationCompleted();
        }

        wasInHitState = isInHitState;
    }

    private void PlayPendingHit()
    {
        if (monsterState == null)
        {
            return;
        }

        if (!monsterState.TryConsumeHitAnimationRequest(out string stateName))
        {
            return;
        }

        int stateHash = Animator.StringToHash(stateName);
        if (!animator.HasState(0, stateHash))
        {
            Debug.LogWarning($"Hit animation state was not found: {stateName}", this);
            monsterState.NotifyHitAnimationUnavailable();
            return;
        }

        monsterAttack?.CancelAttack();
        animator.CrossFadeInFixedTime(stateHash, hitTransitionDuration, 0, 0f);
        monsterState.NotifyHitAnimationStarted();
        wasInHitState = true;
        wasInAttackState = false;
    }

    private void PlayPendingDeath()
    {
        if (monsterState == null)
        {
            return;
        }

        if (!monsterState.TryConsumeDeathAnimationRequest(out string stateName))
        {
            return;
        }

        int stateHash = Animator.StringToHash(stateName);
        if (!animator.HasState(0, stateHash))
        {
            Debug.LogWarning($"Death animation state was not found: {stateName}", this);
            return;
        }

        monsterAttack?.CancelAttack();

        if (navMeshAgent != null && navMeshAgent.enabled)
        {
            navMeshAgent.ResetPath();
            navMeshAgent.isStopped = true;
        }

        deathStateHash = stateHash;
        deathStarted = true;
        corpsePoseHeld = false;
        animator.speed = 1f; // A fatal hit must play even if the monster was stunned.
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.Play(stateHash, 0, 0f);
        wasInAttackState = false;
        wasInHitState = false;
    }

    private void LateUpdate()
    {
        if (!deathStarted && animator && animator.isActiveAndEnabled && Time.deltaTime > 0)
        {
            bool swinging = monsterAttack && monsterAttack.BlocksPursuit;
            bool interrupted = monsterState && (monsterState.IsDead || monsterState.IsHit);
            if (swinging || interrupted || animator.speed <= 0) strideLean = 0;
            if (chest && strideLean > .05f && !animator.IsInTransition(0))
                chest.rotation = Quaternion.AngleAxis(strideLean,transform.right) * chest.rotation;
            if (stance != null)
            {
                if (!swinging || interrupted) stance.Release();
                else if (animator.speed > 0 && animator.GetCurrentAnimatorStateInfo(0).IsTag(attackStateTag))
                    stance.Solve(animator);
            }
        }
        if (!deathStarted || corpsePoseHeld || animator == null) return;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        // Also handles legacy controllers with an exit transition or a looping death clip.
        if (state.shortNameHash != deathStateHash || state.normalizedTime >= .999f)
            HoldCorpsePose();
    }

    public void ShowCorpse()
    {
        // An already-dead actor entering view should not replay its fall.
        PlayPendingDeath();
        if (deathStarted) HoldCorpsePose();
    }

    private void HoldCorpsePose()
    {
        animator.Play(deathStateHash, 0, .999f);
        animator.Update(0f);
        animator.speed = 0f;
        corpsePoseHeld = true;
    }

    private void PlayPendingAttack()
    {
        if (monsterAttack == null)
        {
            return;
        }

        if (!monsterAttack.TryConsumeAttackAnimationRequest(out string stateName))
        {
            return;
        }

        int stateHash = Animator.StringToHash(stateName);
        if (!animator.HasState(0, stateHash))
        {
            Debug.LogWarning($"Attack animation state was not found: {stateName}", this);
            return;
        }

        var mummy=GetComponent<MummyBreathView>();
        if(mummy!=null&&mummy.Phase>=3)stateHash=Animator.StringToHash(mummy.Phase==3?"ChargeWindup":"Charge");
        animator.CrossFadeInFixedTime(stateHash, attackTransitionDuration, 0, 0f);
        monsterAttack.NotifyAttackAnimationStarted();
        wasInAttackState = true;
    }

    private bool IsInAttackState()
    {
        AnimatorStateInfo currentState = animator.GetCurrentAnimatorStateInfo(0);
        if (currentState.IsTag(attackStateTag))
        {
            return true;
        }

        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo nextState = animator.GetNextAnimatorStateInfo(0);
            if (nextState.IsTag(attackStateTag))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInHitState()
    {
        AnimatorStateInfo currentState = animator.GetCurrentAnimatorStateInfo(0);
        if (currentState.IsTag(hitStateTag))
        {
            return true;
        }

        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo nextState = animator.GetNextAnimatorStateInfo(0);
            if (nextState.IsTag(hitStateTag))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasFloatParameter(string parameterName)
    {
        if (animator == null || string.IsNullOrWhiteSpace(parameterName))
        {
            return false;
        }

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].type != AnimatorControllerParameterType.Float)
            {
                continue;
            }

            if (parameters[i].name == parameterName)
            {
                return true;
            }
        }

        return false;
    }
}
