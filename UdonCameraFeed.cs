using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// One camera feed. Put this on (or next to) a Camera that the UdonCameraSystem viewer should be able to show.
/// It holds the feed's name, its starting field of view, and optional auto-panning with an optional camera
/// model (mesh) that turns with the camera. Leave the mesh empty for an invisible camera.
///
/// The pan is worked out from VRChat's server clock, so every player sees the camera (and its mesh) pointing
/// the same way at the same time without anything being synced.
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class UdonCameraFeed : UdonSharpBehaviour
{
    [Header("Feed")]
    [Tooltip("Shown on this feed's button in the viewer. Leave empty to just use the feed's number.")]
    public string feedName = "";
    [Tooltip("The camera for this feed (usually on this same object)")]
    public Camera feedCamera;
    [Tooltip("Field of view the feed starts with (degrees). The viewer's slider can change it while watching.")]
    public float defaultFov = 70f;

    [Header("Auto pan")]
    public bool autoPan = true;
    [Tooltip("How far the camera swings to each side of the direction it starts facing (degrees)")]
    public float panAngle = 45f;
    [Tooltip("Pan speed in degrees per second")]
    public float panSpeed = 15f;
    [Tooltip("Seconds the camera waits at each end of its sweep")]
    public float endPause = 1.5f;
    [Tooltip("Start the sweep this many seconds in, so several cameras don't all move in lockstep")]
    public float phaseSeconds = 0f;

    [Header("Optional camera body")]
    [Tooltip("A mesh (a real camera model) that turns with the camera. Leave empty for an invisible camera. Keep it separate from the camera: don't make it a child of the camera or the other way round.")]
    public Transform panMesh;

    Quaternion camBase;
    Quaternion meshBase;
    bool ready;

    void Start()
    {
        if (feedCamera == null) feedCamera = GetComponent<Camera>();
        if (feedCamera == null) return;

        feedCamera.fieldOfView = defaultFov;
        camBase = feedCamera.transform.localRotation;
        if (panMesh != null) meshBase = panMesh.localRotation;
        ready = true;
    }

    void Update()
    {
        if (!ready || !autoPan) return;

        // swing about the vertical axis in the parent's space, so a camera tilted down still pans level
        Quaternion yaw = Quaternion.Euler(0f, PanOffset(), 0f);
        feedCamera.transform.localRotation = yaw * camBase;
        if (panMesh != null) panMesh.localRotation = yaw * meshBase;
    }

    // Where the sweep is right now, in degrees from the centre line (-panAngle .. +panAngle).
    // One full cycle: sweep left to right, pause, sweep right to left, pause.
    float PanOffset()
    {
        float speed = Mathf.Max(0.1f, panSpeed);
        float sweep = (2f * panAngle) / speed;
        float pause = Mathf.Max(0f, endPause);
        float period = 2f * sweep + 2f * pause;
        if (period < 0.01f) return 0f;

        double cycles = (Networking.GetServerTimeInSeconds() + (double)phaseSeconds) / (double)period;
        int whole = (int)cycles;
        float t = (float)((cycles - (double)whole) * (double)period);

        if (t < sweep) return -panAngle + speed * t;
        t -= sweep;
        if (t < pause) return panAngle;
        t -= pause;
        if (t < sweep) return panAngle - speed * t;
        return -panAngle;
    }
}
