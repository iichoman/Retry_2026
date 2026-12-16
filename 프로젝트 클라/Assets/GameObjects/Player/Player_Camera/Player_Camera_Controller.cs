using UnityEngine;
using UnityEngine.InputSystem;

public class Player_Camera_Controller : MonoBehaviour
{
    [Header("requirements")]
    [SerializeField] private Defalult_Input input;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private Player_Camera_Action cameraAction;
    [SerializeField] private Player_LockOnSystem lockOnSystem;

    [Header("카메라 설정")]
    [SerializeField] private Vector3 offset = new Vector3(0f, .85f, -6.35f);
    [SerializeField] private Vector3 pivotOffset = new Vector3(0f, 1.6f, 0f);
    [SerializeField] public Vector2 angleLock = new Vector2(-80f, 80f);
    [SerializeField] private float followSpeed = 20f;
    [SerializeField] private bool smoothFollow = true;
    [SerializeField] private float lookSensitivity = .25f; // Degrees per pointer pixel
    [SerializeField] private float stickDegreesPerSecond = 120f;
    [SerializeField] private float initialPitch = 10f;

    [Header("Camera Zoom")]
    [SerializeField] private bool enableMouseZoom = true;
    [SerializeField, Min(0.1f)] private float minZoomDistance = 3f;
    [SerializeField, Min(0.1f)] private float maxZoomDistance = 12f;
    [SerializeField, Min(0.01f)] private float zoomSpeed = 1f;
    [SerializeField, Min(0.01f)] private float zoomLerp = 12f;

    [Header("Lock-On")]
    [SerializeField] private bool lockOnControlsCamera = true;
    [SerializeField, Min(0.01f)] private float lockOnRotationLerp = 12f;

    [SerializeField, Min(1f)] private float lockOnMaxYawSpeed = 130f;
    [SerializeField, Range(0f, 40f)] private float lockOnPitch = 14f;
    [SerializeField, Range(0f, .5f)] private float duelFocusWeight = .22f;
    [SerializeField, Min(0f)] private float maxDuelFocusOffset = 2f;
    [SerializeField, Min(.1f)] private float closeTargetDeadZone = .75f;
    [SerializeField, Min(1f)] private float lockOnMaxDistance = 6.5f;
    [SerializeField, Range(0f, 1.5f)] private float lockOnShoulderOffset = .8f;
    [SerializeField, Min(.1f)] private float lockOnBlendSpeed = 6f;
    private float aimWeight,aimYaw,aimPitch = 12f;
    private bool wasSkillAiming;
    public float SkillAimWeight=>aimWeight;
    private float lockOnWeight;
    private Vector3 duelFocusOffset;
    private Camera viewCamera;

    [Header("카메라 충돌 설정")]
    [SerializeField] private LayerMask collisionMask = 1025;
    [SerializeField] private float collisionRadius = 0.25f;
    [SerializeField] private float collisionBuffer = .065f;
    // No minimum retreat distance: forcing one would place the lens inside nearby walls.
    [SerializeField] private float collisionReturnLerp = 8f;
    [SerializeField] private bool preventPathClipping = true;
    [SerializeField, Min(1f)] private float pathClipResetDistanceMultiplier = 1.5f;

    private float yaw;
    private float pitch;
    private float targetZoomDistance;
    private float currentZoomDistance;
    private float distanceFraction = 1f;
    private float recoveryVelocity;
    private float closeFraming;
    private Vector2 lookInput;
    private bool hasValidCameraPosition;
    private Vector3 smoothedPivotPosition;
    private readonly RaycastHit[] collisionHits = new RaycastHit[64];
    private readonly Collider[] collisionOverlaps = new Collider[32];
    private readonly Collider[] caveOverlaps = new Collider[16];
    private readonly System.Collections.Generic.List<Renderer> hiddenBody = new();
    private bool bodyHidden;
    private SphereCollider collisionProbe;
    private const float CollisionSkin = .01f;

    public Transform CameraTransform => cameraTransform;

    // The local prefab has this controller even when camera actions are disabled.
    const float ImpactDuration=.31f;
    float impactStart=-1f, impactPower;
    public void TerrainImpact(float power)
    {
        if(!isActiveAndEnabled)return;
        float remaining=Mathf.Clamp01(1-(Time.unscaledTime-impactStart)/ImpactDuration);
        impactPower=Mathf.Max(impactPower*remaining*remaining,Mathf.Clamp01(power));
        impactStart=Time.unscaledTime;
    }

    public static void SampleTerrainImpact(ref Vector3 position,ref Quaternion rotation,float age,float strength)
    {
        if(age<0||age>=ImpactDuration||strength<=0)return;
        float life=1-age/ImpactDuration;
        float power=life*life*strength;
        float pulse=Mathf.Sin(age*84f)+.42f*Mathf.Sin(age*158f);
        position+=rotation*new Vector3(.048f*Mathf.Sin(age*91f),-.069f*pulse,-.055f)*power;
        rotation*=Quaternion.Euler(new Vector3(1.14f*pulse,.42f*Mathf.Sin(age*78f),.56f*Mathf.Sin(age*63f))*power);
    }

    public void SnapToFacing()
    {
        hasValidCameraPosition=false;
        yaw=transform.eulerAngles.y;
        pitch=Mathf.Clamp(initialPitch,angleLock.x,angleLock.y);
        lookInput=Vector2.zero;
    }

    private void Awake()
    {
        if (input == null)
            input = GetComponent<Defalult_Input>();

        if (cameraAction == null)
            cameraAction = GetComponent<Player_Camera_Action>();

        if (lockOnSystem == null)
            lockOnSystem = GetComponent<Player_LockOnSystem>();

        if (cameraTransform == null)
        {
            Camera mainCam = Camera.main;
            if (mainCam != null)
                cameraTransform = mainCam.transform;
            else
                cameraTransform = GetComponentInChildren<Camera>()?.transform;
        }
    }

    private void Start()
    {
        if (cameraTransform == null)
        {
            Debug.LogError("Player_Camera_Controller: Camera Transform 이 없습니다.", this);
            enabled = false;
            return;
        }

        viewCamera = cameraTransform.GetComponent<Camera>();
        float initialDistance = Mathf.Clamp(offset.magnitude, minZoomDistance, maxZoomDistance);
        targetZoomDistance = initialDistance;
        currentZoomDistance = initialDistance;
        hasValidCameraPosition = false;
        yaw = transform.eulerAngles.y;
        pitch = Mathf.Clamp(initialPitch, angleLock.x, angleLock.y);
    }

    private void LateUpdate()
    {
        if (cameraTransform == null)
            return;

        lookInput = input != null && input.IsGameplayInputEnabled ? input.Look : Vector2.zero;

        bool aiming=SkillClient.IsAiming || SkillClient.IsJudgementPending || GetComponent<PlayerSkillView>()?.IsGreatswordQ == true;
        if(aiming&&!wasSkillAiming){aimYaw=transform.eulerAngles.y;aimPitch=12f;cameraAction?.CancelAction();}
        if(!aiming&&wasSkillAiming){yaw=aimYaw;pitch=aimPitch;}
        wasSkillAiming=aiming;aimWeight=Mathf.MoveTowards(aimWeight,aiming?1:0,Time.unscaledDeltaTime*6);
        if(!aiming)HandleZoom();

        if (aiming)
            HandleAimLook();
        else if (ShouldUseLockOnCamera())
            HandleLockOnLook();
        else
            HandleLook();

        lockOnWeight = Mathf.Lerp(lockOnWeight, ShouldUseLockOnCamera() ? 1f : 0f,
            1f - Mathf.Exp(-lockOnBlendSpeed * Time.deltaTime));
        HandleFollow();
    }

    // Pointer delta is already integrated over a frame. Only a stick supplies a rate.
    private float LookScale => GameOptions.Sensitivity *
        (input != null && !input.LookIsPointer ? stickDegreesPerSecond * Time.unscaledDeltaTime : lookSensitivity);

    private void HandleLook()
    {
        Vector2 delta = lookInput * LookScale;
        yaw += delta.x;
        pitch -= delta.y;
        pitch = Mathf.Clamp(pitch, angleLock.x, angleLock.y);
    }

    private void HandleAimLook()
    {
        Vector2 delta = lookInput * LookScale;
        aimYaw += delta.x;
        // Keep the targeting ray below the horizon, including at maximum cast range.
        aimPitch = Mathf.Clamp(aimPitch - delta.y, 5f, 75f);
    }

    private void HandleZoom()
    {
        if (!enableMouseZoom || (input != null && !input.IsGameplayInputEnabled))
            return;

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        float scrollY = mouse.scroll.ReadValue().y;
        if (Mathf.Approximately(scrollY, 0f))
            return;

        float scrollSteps = Mathf.Abs(scrollY) >= 10f ? scrollY / 120f : scrollY;
        targetZoomDistance = Mathf.Clamp(
            targetZoomDistance - scrollSteps * zoomSpeed,
            minZoomDistance,
            maxZoomDistance
        );
    }

    private void HandleLockOnLook()
    {
        Vector3 toTarget = lockOnSystem.TargetAimPosition - (transform.position + pivotOffset);
        Vector3 horizontal = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        float t = 1f - Mathf.Exp(-lockOnRotationLerp * Time.deltaTime);
        // Do not spin 180 degrees when actors cross or overlap during a roll.
        if (horizontal.sqrMagnitude > closeTargetDeadZone * closeTargetDeadZone)
        {
            float targetYaw = Mathf.Atan2(horizontal.x, horizontal.z) * Mathf.Rad2Deg;
            float delta = Mathf.DeltaAngle(yaw, targetYaw) * t;
            yaw += Mathf.Clamp(delta, -lockOnMaxYawSpeed * Time.deltaTime, lockOnMaxYawSpeed * Time.deltaTime);
        }
        float elevation = Mathf.Atan2(toTarget.y, horizontal.magnitude + currentZoomDistance) * Mathf.Rad2Deg;
        float desiredPitch = Mathf.Clamp(lockOnPitch - elevation, angleLock.x, Mathf.Min(35f, angleLock.y));
        pitch = Mathf.Lerp(pitch, desiredPitch, t);
    }

    private bool ShouldUseLockOnCamera()
    {
        return !wasSkillAiming && lockOnControlsCamera &&
               lockOnSystem != null &&
               lockOnSystem.IsLockedOn &&
               lockOnSystem.CurrentTarget != null;
    }

    private void HandleFollow()
    {
        Vector3 anchor = transform.position + pivotOffset;
        if ((smoothedPivotPosition - anchor).sqrMagnitude > 16f)
            hasValidCameraPosition = false; // spawn, warp or respawn
        if (!hasValidCameraPosition)
        {
            smoothedPivotPosition = anchor;
            duelFocusOffset = Vector3.zero;
            recoveryVelocity = 0f;
            distanceFraction = 1f;
            closeFraming = 0f;
        }

        float dt = Time.deltaTime;
        float follow = smoothFollow ? 1f - Mathf.Exp(-followSpeed * dt) : 1f;
        Vector3 lag = Vector3.Lerp(smoothedPivotPosition, anchor, follow) - anchor;
        lag.y = Mathf.Clamp(lag.y, -.12f, .12f);
        smoothedPivotPosition = anchor + Vector3.ClampMagnitude(lag, .25f);

        float lockWeight = lockOnWeight * (1f - aimWeight);
        float viewPitch = Mathf.Lerp(pitch, aimPitch, aimWeight);
        Quaternion rotation = Quaternion.Euler(viewPitch, Mathf.LerpAngle(yaw, aimYaw, aimWeight), 0f);
        // Lower the resting offset in tight spaces without changing where the
        // player aims. Filter the measured distance to avoid bobbing under arches.
        float close = Mathf.InverseLerp(5.8f, 2.8f, currentZoomDistance * distanceFraction);
        closeFraming = Mathf.Lerp(closeFraming, close, 1f - Mathf.Exp(-12f * dt));
        float steep = Mathf.InverseLerp(50f, 78f, Mathf.Abs(viewPitch));
        float alignment = Mathf.Max(Mathf.Max(lockWeight, aimWeight), Mathf.Max(steep, closeFraming));
        Vector3 freeDirection = offset.sqrMagnitude > .001f ? offset.normalized : Vector3.back;
        Vector3 direction = rotation * Vector3.Slerp(freeDirection, Vector3.back, alignment);
        float framedZoom = Mathf.Lerp(targetZoomDistance, Mathf.Min(targetZoomDistance, lockOnMaxDistance), lockWeight);
        currentZoomDistance = Mathf.Lerp(currentZoomDistance, Mathf.Lerp(framedZoom, 2.2f, aimWeight),
            1f - Mathf.Exp(-zoomLerp * dt));

        Vector3 targetFocus = ShouldUseLockOnCamera()
            ? Vector3.ClampMagnitude((lockOnSystem.TargetAimPosition - anchor) * duelFocusWeight, maxDuelFocusOffset)
            : Vector3.zero;
        duelFocusOffset = Vector3.Lerp(duelFocusOffset, targetFocus, 1f - Mathf.Exp(-lockOnBlendSpeed * dt));
        Vector3 focus = Vector3.Lerp(smoothedPivotPosition + duelFocusOffset, transform.position + Vector3.up * 1.75f, aimWeight);
        Vector3 desired = focus + direction * currentZoomDistance
            + rotation * Vector3.right * (lockOnShoulderOffset * lockWeight + .22f * aimWeight);
        if (lockWeight > .001f)
            rotation = Quaternion.Slerp(rotation, Quaternion.LookRotation(focus - desired, Vector3.up), lockWeight);
        cameraAction?.ApplyAction(ref desired, ref rotation, 1f - aimWeight);
        SampleTerrainImpact(ref desired,ref rotation,Time.unscaledTime-impactStart,impactPower*(1f-aimWeight));

        // All offsets, including shake, share one arm from the actual body. Casting
        // from the offset focus instead can start on the far side of a thin wall.
        Vector3 safeAnchor = ResolveCameraOverlap(anchor);
        Vector3 position = ConstrainArm(safeAnchor, desired, cameraTransform.position);
        cameraTransform.SetPositionAndRotation(position, rotation);
        UpdateCloseView((position - anchor).sqrMagnitude);
        hasValidCameraPosition = true;
    }

    private Vector3 ConstrainArm(Vector3 origin, Vector3 desired, Vector3 previous)
    {
        Vector3 arm = desired - origin;
        float length = arm.magnitude;
        if (length < .001f) return origin;

        float limit = ClearDistance(origin, arm / length, length) / length;
        if (limit <= distanceFraction)
        {
            // Never ease into an obstruction. Ease out with zero initial velocity.
            distanceFraction = limit;
            recoveryVelocity = 0f;
        }
        else
        {
            distanceFraction = Mathf.SmoothDamp(distanceFraction, limit, ref recoveryVelocity,
                1f / Mathf.Max(.1f, collisionReturnLerp));
        }

        Vector3 candidate = origin + arm * distanceFraction;
        bool blockedPath = preventPathClipping && hasValidCameraPosition
            && (previous - origin).sqrMagnitude <= Mathf.Pow(length * pathClipResetDistanceMultiplier, 2)
            && (previous - candidate).sqrMagnitude > .0001f
            && !ClearSegment(previous, candidate)
            && HasCameraClearance(previous) && ClearSegment(origin, previous);
        if (!blockedPath && HasCameraClearance(candidate)) return candidate;

        // Slide inward on the *new* heading when sweeping around a corner. Keeping
        // the old heading until it clears can leave the view stuck behind a pillar.
        float low = 0f, high = distanceFraction;
        for (int i = 0; i < 7; i++)
        {
            float mid = (low + high) * .5f;
            Vector3 sample = origin + arm * mid;
            if (HasCameraClearance(sample) && (!blockedPath || ClearSegment(previous, sample))) low = mid;
            else high = mid;
        }
        distanceFraction = low;
        recoveryVelocity = 0f;
        return origin + arm * low;
    }

    private bool ClearSegment(Vector3 start, Vector3 end)
    {
        Vector3 delta = end - start;
        float length = delta.magnitude;
        return length < .001f || ClearDistance(start, delta / length, length) >= length - .0001f;
    }

    // Only suppress the local body when the lens would be inside it. Leave UI,
    // particle effects, gameplay components and other players untouched.
    private void UpdateCloseView(float distanceSquared)
    {
        if (bodyHidden && distanceSquared > 1f)
        {
            bodyHidden = false;
            foreach (var r in hiddenBody) if (r != null) r.forceRenderingOff = false;
            hiddenBody.Clear();
        }
        else if (!bodyHidden && distanceSquared < .65f * .65f)
        {
            bodyHidden = true;
            GetComponentsInChildren(true, hiddenBody);
            for (int i = hiddenBody.Count - 1; i >= 0; i--)
            {
                var r = hiddenBody[i];
                if (r.forceRenderingOff || !(r is SkinnedMeshRenderer || r is MeshRenderer))
                    hiddenBody.RemoveAt(i);
                else r.forceRenderingOff = true;
            }
        }
    }

    private void OnDisable()
    {
        hasValidCameraPosition = false;
        UpdateCloseView(float.PositiveInfinity);
    }

    private float EffectiveCollisionRadius
    {
        get
        {
            if (viewCamera == null) return collisionRadius;
            float halfHeight = viewCamera.nearClipPlane * Mathf.Tan(viewCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            // The sphere is centred on the camera, so include forward near-plane distance too.
            float lensRadius = Mathf.Sqrt(viewCamera.nearClipPlane * viewCamera.nearClipPlane
                + halfHeight * halfHeight * (1 + viewCamera.aspect * viewCamera.aspect));
            return Mathf.Max(collisionRadius, lensRadius) + CollisionSkin;
        }
    }

    private bool IgnoreCollision(Collider body)
    {
        return body == null || body.transform == transform || body.transform.IsChildOf(transform)
            || body.GetComponentInParent<Player_State>() != null || body.GetComponentInParent<Monster_State>() != null;
    }

    private Vector3 ClampToClearSegment(Vector3 origin, Vector3 destination)
    {
        // SphereCast does not report an object already overlapping its starting sphere.
        origin = ResolveCameraOverlap(origin);
        Vector3 delta = destination - origin;
        float length = delta.magnitude;
        if (length < .001f) return origin;
        return origin + delta / length * ClearDistance(origin, delta / length, length);
    }

    private float ClearDistance(Vector3 origin, Vector3 direction, float length)
    {
        if (length < .001f) return 0;
        var hits = collisionHits;
        float radius = EffectiveCollisionRadius;
        int count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, length, collisionMask, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) { hits = Physics.SphereCastAll(origin, radius, direction, length, collisionMask, QueryTriggerInteraction.Ignore); count = hits.Length; }
        float safe = length;
        for (int i = 0; i < count; i++)
            if (!IgnoreCollision(hits[i].collider)) safe = Mathf.Min(safe, Mathf.Max(0f, hits[i].distance - collisionBuffer));
        var dungeon = DungeonCameraGeometry.Active;
        return dungeon != null && safe > 0 ? dungeon.Sweep(origin, direction, radius, safe, collisionBuffer) : safe;
    }

    private int Overlaps(Vector3 point, out Collider[] bodies)
    {
        bodies = collisionOverlaps;
        float radius = EffectiveCollisionRadius;
        int count = Physics.OverlapSphereNonAlloc(point, radius, bodies, collisionMask, QueryTriggerInteraction.Ignore);
        if (count == bodies.Length) { bodies = Physics.OverlapSphere(point, radius, collisionMask, QueryTriggerInteraction.Ignore); count = bodies.Length; }
        var dungeon = DungeonCameraGeometry.Active;
        if (dungeon == null) return count;
        int extra = dungeon.Overlaps(point, radius, caveOverlaps);
        if (extra == 0) return count;
        if (count + extra > bodies.Length) System.Array.Resize(ref bodies, count + extra);
        System.Array.Copy(caveOverlaps, 0, bodies, count, extra);
        count += extra;
        return count;
    }

    private bool HasCameraClearance(Vector3 point)
    {
        int count = Overlaps(point, out var bodies);
        for (int i = 0; i < count; i++) if (!IgnoreCollision(bodies[i])) return false;
        return true;
    }

    private Vector3 ResolveCameraOverlap(Vector3 point)
    {
        for (int iteration = 0; iteration < 12; iteration++)
        {
            int count = Overlaps(point, out var bodies);
            bool moved = false;
            for (int i = 0; i < count; i++)
            {
                var body = bodies[i];
                if (IgnoreCollision(body)) continue;
                if (collisionProbe == null)
                {
                    var probe = new GameObject("Camera clearance probe") { hideFlags = HideFlags.HideAndDontSave, layer = 2 };
                    // Enabled only during the synchronous query, never during a physics step.
                    collisionProbe = probe.AddComponent<SphereCollider>();
                    collisionProbe.isTrigger = true;
                    collisionProbe.enabled = false;
                }
                collisionProbe.radius = EffectiveCollisionRadius;
                collisionProbe.enabled = true;
                try
                {
                    if (!Physics.ComputePenetration(collisionProbe, point, Quaternion.identity,
                        body, body.transform.position, body.transform.rotation, out var direction, out float distance)) continue;
                    point += direction * (distance + CollisionSkin);
                    moved = true;
                }
                finally { collisionProbe.enabled = false; }
            }
            if (!moved) break;
        }
        return point;
    }

    private void OnDestroy()
    {
        if (collisionProbe == null) return;
        if (Application.isPlaying) Destroy(collisionProbe.gameObject);
        else DestroyImmediate(collisionProbe.gameObject);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || cameraTransform == null)
            return;

        Gizmos.color = Color.cyan;

        Vector3 pivotPosition = transform.position + pivotOffset;
        Vector3 dir = cameraTransform.position - pivotPosition;
        float dist = dir.magnitude;
        if (dist > 0.001f)
            dir /= dist;

        Gizmos.DrawLine(pivotPosition, pivotPosition + dir * dist);
        Gizmos.DrawWireSphere(pivotPosition + dir * Mathf.Min(dist, 1f), collisionRadius);
        Gizmos.DrawWireSphere(cameraTransform.position, collisionRadius);
    }
#endif
}
