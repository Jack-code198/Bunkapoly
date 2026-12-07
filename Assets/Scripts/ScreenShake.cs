using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Shakes the whole screen (every Game camera) for earthquakes / tsunami / typhoon.
/// Nothing to place in the scene: the first call to ScreenShake.Play() creates the object by itself.
/// The shake is applied only while the camera is RENDERING and then taken back, so it never fights with
/// Cinemachine or the dice camera and never leaves the camera moved.
/// </summary>
[DefaultExecutionOrder(-500)]
public class ScreenShake : MonoBehaviour
{
    private static ScreenShake inst;

    [Tooltip("Camera rotation shake in degrees at strength 1.")]
    public float rotationDegrees = 2.0f;
    [Tooltip("Camera position shake in world units at strength 1.")]
    public float positionUnits = 0.15f;
    [Tooltip("How fast the shake wobbles (times per second).")]
    public float frequency = 22f;

    private float power, total, left, seed, useFreq;
    private Vector3 curPos, curRot;
    private readonly Dictionary<Camera, (Vector3 pos, Quaternion rot)> saved = new Dictionary<Camera, (Vector3, Quaternion)>();

    /// <summary>strength 1 = a normal rumble, 2 = very strong. Weaker shakes never cut a stronger one short.</summary>
    /// <param name="freq">0 = default fast rumble (earthquake). 2-4 = slow side-to-side sway (typhoon).</param>
    public static void Play(float strength, float seconds, float freq = 0f)
    {
        if (strength <= 0f || seconds <= 0f) return;
        if (inst == null)
        {
            var go = new GameObject("ScreenShake");
            inst = go.AddComponent<ScreenShake>();
        }
        inst.Begin(strength, seconds, freq);
    }

    public static void Stop() { if (inst != null) inst.left = 0f; }

    private void Begin(float strength, float seconds, float freq)
    {
        if (left > 0f && Current() > strength) return;
        power = strength;
        total = Mathf.Max(0.1f, seconds);
        left = total;
        seed = Random.value * 100f;
        useFreq = freq > 0f ? freq : frequency;
    }

    private float Current()
    {
        if (left <= 0f || total <= 0f) return 0f;
        float t = left / total;              // 1 -> 0
        return power * Mathf.Clamp01(t * 1.6f);   // strong for most of the time, fades at the end
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBegin;
        RenderPipelineManager.endCameraRendering += OnEnd;
        Camera.onPreCull += OnPreCullBuiltIn;
        Camera.onPostRender += OnPostRenderBuiltIn;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBegin;
        RenderPipelineManager.endCameraRendering -= OnEnd;
        Camera.onPreCull -= OnPreCullBuiltIn;
        Camera.onPostRender -= OnPostRenderBuiltIn;
        if (inst == this) inst = null;
    }

    private void Update()
    {
        if (left > 0f) left -= Time.unscaledDeltaTime;
        float p = Current();
        if (p <= 0f) { curPos = Vector3.zero; curRot = Vector3.zero; return; }
        float t = Time.unscaledTime * useFreq;
        bool sway = useFreq < 8f;                       // slow = side-to-side sway: more roll, a little more tilt
        curRot = new Vector3(N(t, 1f), N(t, 2f), N(t, 3f) * (sway ? 1.4f : 0.6f)) * (rotationDegrees * p);
        curPos = new Vector3(N(t, 4f), N(t, 5f), N(t, 6f)) * (positionUnits * p);
    }

    private float N(float t, float k) { return Mathf.PerlinNoise(t * 0.5f + seed, k * 17.3f) * 2f - 1f; }

    private void OnBegin(ScriptableRenderContext ctx, Camera cam) { Apply(cam); }
    private void OnEnd(ScriptableRenderContext ctx, Camera cam) { Restore(cam); }
    private void OnPreCullBuiltIn(Camera cam) { if (GraphicsSettings.currentRenderPipeline == null) Apply(cam); }
    private void OnPostRenderBuiltIn(Camera cam) { if (GraphicsSettings.currentRenderPipeline == null) Restore(cam); }

    private void Apply(Camera cam)
    {
        if (cam == null || cam.cameraType != CameraType.Game || cam.targetTexture != null) return;
        if (curPos == Vector3.zero && curRot == Vector3.zero) return;
        Transform t = cam.transform;
        saved[cam] = (t.position, t.rotation);
        t.position += t.TransformDirection(curPos);
        t.rotation = t.rotation * Quaternion.Euler(curRot);
    }

    private void Restore(Camera cam)
    {
        if (cam == null) return;
        if (saved.TryGetValue(cam, out var s))
        {
            cam.transform.SetPositionAndRotation(s.pos, s.rot);
            saved.Remove(cam);
        }
    }
}