using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// One camera feed. Put this on (or next to) a Camera that the UdonCameraSystem viewer should be able to show.
/// It holds the feed's name, its starting field of view, auto-panning, the limits for the viewer's manual pan and
/// tilt controls, and an optional two-part camera body: one mesh that pans (turns left and right) and one that
/// tilts (tips up and down). Leave both meshes empty for an invisible camera.
///
/// "Sync Movement" makes the camera move the same way for every player: its automatic sweep follows VRChat's
/// server clock, and whatever anyone does with the viewer's arrow pad is shared with everybody. With it off,
/// everything is local to each player.
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class UdonCameraFeed : UdonSharpBehaviour
{
    [Header("Feed")]
    [Tooltip("Shown on this feed's button in the viewer. Leave empty to just use the feed's number.")]
    public string feedName = "";
    [Tooltip("The camera for this feed (usually on this same object)")]
    public Camera feedCamera;
    [Tooltip("Field of view the feed starts with (degrees). The viewer's FOV slider can change it while watching.")]
    public float defaultFov = 70f;

    [Header("Sync")]
    [Tooltip("On: every player sees the camera (and its meshes) move together. The automatic sweep follows VRChat's server clock, and manual movement from the viewer's arrow pad is shared with everyone, so anyone using the viewer moves it for the whole instance. Off (default): everything is local; each player's sweep starts from the same end when they join, like in the editor.")]
    public bool syncMovement = false;
    [Tooltip("Off: the viewer's arrow pad is hidden for this feed and the camera only moves by itself.")]
    public bool allowManualControl = true;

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
    [Tooltip("Flip the sweep: it starts on the other side and swings the other way first.")]
    public bool invertPan = false;

    [Header("Manual control limits (the viewer's arrow pad)")]
    [Tooltip("How far the arrow pad can turn the camera to each side of centre (degrees)")]
    public float manualPanLimit = 90f;
    [Tooltip("How far the arrow pad can tip the camera up (degrees)")]
    public float tiltUpLimit = 30f;
    [Tooltip("How far the arrow pad can tip the camera down (degrees)")]
    public float tiltDownLimit = 45f;

    [Header("Optional camera body (leave both empty for an invisible camera)")]
    [Tooltip("Turns left and right with the camera (the pan part of the rig, e.g. the swivel base).")]
    public Transform panMesh;
    [Tooltip("Tips up and down with the camera (the tilt part, e.g. the camera head). Make it a child of the pan mesh so it also turns with it. Put the SAME object in both fields for a single-piece camera.")]
    public Transform tiltMesh;
    [Tooltip("The axis the pan mesh turns about, in its parent's space. Up (0,1,0) for most models.")]
    public Vector3 panMeshAxis = Vector3.up;
    [Tooltip("The axis the tilt mesh tips about, in its own space. Right (1,0,0) for most models; change it if your model's axes differ.")]
    public Vector3 tiltMeshAxis = Vector3.right;
    [Tooltip("Tick if the pan mesh turns the wrong way for your model")]
    public bool invertMeshPan = false;
    [Tooltip("Tick if the tilt mesh tips the wrong way for your model")]
    public bool invertMeshTilt = false;

    // Manual control state. The viewer drives these through the methods below.
    [HideInInspector] public bool manual;
    [HideInInspector] public float manualPan;   // degrees, + = right
    [HideInInspector] public float manualTilt;  // degrees, + = up

    // what is sent to other players when Sync Movement is on
    [UdonSynced] bool netManual;
    [UdonSynced] float netPan;
    [UdonSynced] float netTilt;

    Quaternion camBase;
    Quaternion panBase;
    Quaternion tiltBase;
    Vector3 panAxisN = Vector3.up;
    Vector3 tiltAxisN = Vector3.right;
    float startTime;
    float curPan;   // the angles actually being shown right now
    float curTilt;
    float lastPush = -10f;
    bool pushPending;
    bool ready;
    bool wasDriven;

    void Start()
    {
        startTime = Time.time;
        if (feedCamera == null) feedCamera = GetComponent<Camera>();
        if (feedCamera == null) return;

        feedCamera.fieldOfView = defaultFov;
        camBase = feedCamera.transform.localRotation;
        if (panMesh != null) panBase = panMesh.localRotation;
        if (tiltMesh != null) tiltBase = tiltMesh.localRotation;
        if (panMeshAxis.sqrMagnitude > 0.0001f) panAxisN = panMeshAxis.normalized;
        if (tiltMeshAxis.sqrMagnitude > 0.0001f) tiltAxisN = tiltMeshAxis.normalized;
        ready = true;
    }

    void Update()
    {
        if (!ready) return;

        // share manual changes with everyone, at most ten times a second
        if (pushPending && Time.time - lastPush >= 0.1f) SendState();

        bool driven = manual || autoPan;
        if (!driven)
        {
            // neither auto nor manual: settle back to the resting pose once, then leave the camera alone
            if (wasDriven)
            {
                curPan = 0f;
                curTilt = 0f;
                Apply(0f, 0f);
                wasDriven = false;
            }
            return;
        }
        wasDriven = true;

        if (manual)
        {
            // ease toward the target so held buttons look smooth, and updates from other players don't snap
            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            curPan = Mathf.Lerp(curPan, manualPan, k);
            curTilt = Mathf.Lerp(curTilt, manualTilt, k);
        }
        else
        {
            curPan = AutoYaw();
            curTilt = 0f;
        }
        Apply(curPan, curTilt);
    }

    // ---- called by the viewer ----

    // Turning manual on starts from where the camera is pointing now, so it doesn't jump.
    public void SetManual(bool on)
    {
        if (!allowManualControl && on) return;
        if (on && !manual)
        {
            manualPan = Mathf.Clamp(autoPan ? AutoYaw() : 0f, -manualPanLimit, manualPanLimit);
            manualTilt = 0f;
        }
        manual = on;
        Push();
    }

    // Move the aim by a small amount (the viewer calls this every frame while an arrow is held).
    public void NudgeManual(float dPan, float dTilt)
    {
        if (!allowManualControl) return;
        if (!manual) SetManual(true);
        manualPan = Mathf.Clamp(manualPan + dPan, -manualPanLimit, manualPanLimit);
        manualTilt = Mathf.Clamp(manualTilt + dTilt, -tiltDownLimit, tiltUpLimit);
        Push();
    }

    // The circle in the middle of the arrow pad: point straight ahead.
    public void CenterManual()
    {
        if (!allowManualControl) return;
        if (!manual) SetManual(true);
        manualPan = 0f;
        manualTilt = 0f;
        Push();
    }

    // ---- network ----

    void Push()
    {
        if (syncMovement) pushPending = true;
    }

    void SendState()
    {
        pushPending = false;
        lastPush = Time.time;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        netManual = manual;
        netPan = manualPan;
        netTilt = manualTilt;
        RequestSerialization();
    }

    public override void OnDeserialization()
    {
        if (!syncMovement) return;
        manual = netManual;
        manualPan = netPan;
        manualTilt = netTilt;
    }

    // ---- rotation ----

    // yaw: degrees, + = right.  tilt: degrees, + = up.
    void Apply(float yaw, float tilt)
    {
        // the camera: turn about the vertical axis in the parent's space (so a camera angled down still pans
        // level), then tip about its own sideways axis
        Quaternion yawQ = Quaternion.Euler(0f, yaw, 0f);
        Quaternion tiltQ = Quaternion.Euler(-tilt, 0f, 0f);
        feedCamera.transform.localRotation = yawQ * camBase * tiltQ;

        float meshYaw = invertMeshPan ? -yaw : yaw;
        float meshTilt = invertMeshTilt ? tilt : -tilt; // same sense as the camera: + tilt looks up

        if (panMesh != null && panMesh == tiltMesh)
        {
            // one piece that does both
            panMesh.localRotation = Quaternion.AngleAxis(meshYaw, panAxisN) * panBase * Quaternion.AngleAxis(meshTilt, tiltAxisN);
            return;
        }
        if (panMesh != null) panMesh.localRotation = Quaternion.AngleAxis(meshYaw, panAxisN) * panBase;
        if (tiltMesh != null) tiltMesh.localRotation = tiltBase * Quaternion.AngleAxis(meshTilt, tiltAxisN);
    }

    float AutoYaw()
    {
        float a = PanOffset();
        return invertPan ? -a : a;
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

        // the sweep is a function of a clock: the shared server clock when Sync Movement is on (everyone sees the
        // same thing), otherwise the local clock, which starts at zero when you load in, like the editor
        double clock = syncMovement ? Networking.GetServerTimeInSeconds() : (double)(Time.time - startTime);
        double cycles = (clock + (double)phaseSeconds) / (double)period;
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
