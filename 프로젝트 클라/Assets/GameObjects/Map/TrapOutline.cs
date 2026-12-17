using UnityEngine;
using UnityEngine.Rendering;

// A single ground quad per hazard. The shader measures distance to its edge in metres.
internal sealed class TrapOutline
{
    internal const float ArrowOffset = 1.4f; // Env::ArrowOffset, behind the pressure plate
    static readonly int Footprint = Shader.PropertyToID("_Footprint");
    readonly MeshRenderer renderer;
    readonly MaterialPropertyBlock properties = new();
    Vector4 dimensions;

    internal TrapOutline(Transform parent, EnvironmentState state)
    {
        bool circle = state.kind == SnowPropView.Icicle;
        bool lane = state.kind == 2;
        float length = circle ? state.width : state.length + (lane ? ArrowOffset : 0f);
        Vector3 axis = lane ? new Vector3(state.dx, 0, state.dz) : Vector3.forward;
        Vector3 center = lane ? axis * ((state.length - ArrowOffset) * .5f) : Vector3.zero;

        var area = new GameObject(circle ? "Ice warning" : "Danger area");
        area.transform.SetParent(parent, false);
        area.transform.localPosition = center + Vector3.up * (circle ? .042f : .072f);
        area.transform.localRotation = Quaternion.LookRotation(Vector3.down, axis);
        area.transform.localScale = new Vector3(state.width, length, 1);
        area.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        renderer = area.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sharedMaterial = Resources.Load<Material>("TrapOutline");
        dimensions = new Vector4(state.width, length, circle ? 1f : 0f, 0);
        renderer.enabled = false;
    }

    internal void Show(float progress)
    {
        dimensions.w = Mathf.Clamp01(progress);
        properties.SetVector(Footprint, dimensions);
        renderer.SetPropertyBlock(properties);
        renderer.enabled = true;
    }

    internal void Hide()
    {
        if (renderer.enabled) renderer.enabled = false;
    }
}
