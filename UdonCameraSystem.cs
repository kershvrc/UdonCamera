using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

/// <summary>
/// A camera viewer: one screen that can show any number of camera feeds, with a button per feed, a field-of-view
/// slider and resolution presets. Optionally it can also show the view through any player's eyes, chosen from a
/// scrolling list of everyone in the instance (off unless "Allow Player View" is ticked).
///
/// Everything here is local to the viewer: only the camera being watched renders, and only while you are close to
/// the screen, so idle feeds cost nothing. Feeds are UdonCameraFeed components; the builder tool creates the
/// screen and one button per feed (Tools > Udon Camera System).
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class UdonCameraSystem : UdonSharpBehaviour
{
    public const int MAX_FEEDS = 16;
    public const int PLAYER_ROWS = 40;
    public const float PLAYER_ROW_HEIGHT = 40f;

    [Header("Feeds (the builder fills this in)")]
    public UdonCameraFeed[] feeds;
    [Tooltip("Which feed is shown first (0 = the first one)")]
    public int defaultFeed = 0;

    [Header("Rendering")]
    [Tooltip("Only render while you are within this many metres of the screen. 0 = always render.")]
    public float activeRange = 15f;
    [Tooltip("Resolution presets, smallest first (made by the builder). The viewer's - / + buttons step through them.")]
    public RenderTexture[] resolutionTextures;
    [Tooltip("Index into the presets to start on")]
    public int defaultResolution = 2;
    public float minFov = 20f;
    public float maxFov = 120f;
    [Tooltip("Start with the viewer switched on. The power button on the screen turns it off and on.")]
    public bool startPowered = true;
    [Tooltip("How fast holding left or right moves the camera (degrees per second)")]
    public float manualPanSpeed = 40f;
    [Tooltip("How fast holding up or down moves the camera (degrees per second)")]
    public float manualTiltSpeed = 30f;

    [Header("See through a player's eyes")]
    [Tooltip("Off: the player-view controls are hidden and the feature is switched off. On: a dropdown of everyone in the instance lets you watch through their eyes.")]
    public bool allowPlayerView = false;
    public Camera playerCamera;
    [Tooltip("Field of view for the player-eyes camera")]
    public float playerCameraFov = 80f;

    [Header("Viewer UI (the builder fills this in)")]
    public Transform viewerRoot;
    public RawImage screen;
    public Text titleLabel;
    public Text hintLabel;
    public Text[] feedButtonLabels;
    public Slider fovSlider;
    public Text fovLabel;
    public Text resolutionLabel;
    public Text powerLabel;
    public Image powerImage;
    public GameObject manualGroup;  // the arrow pad, status text and mode button (hidden when watching a player)
    public Text panTiltLabel;
    public Text modeLabel;
    public GameObject playerGroup;
    public Text playerHeaderLabel;
    public GameObject playerList;
    public ScrollRect playerScroll;
    public RectTransform playerContent;
    public GameObject[] playerRowObjects;
    public Text[] playerRowTexts;

    const string PLAYER_HEADER_TEXT = "See through a player's eyes  v";

    Camera activeCam;
    int activeFeed = -1;
    bool playerMode;
    int watchedId = -1;
    int resIndex;
    float fovValue = 70f;
    bool inRange = true;
    float tick;
    bool listOpen;
    bool powered = true;
    int holdPan;    // -1 / 0 / +1 while an arrow is held
    int holdTilt;
    float holdStart;
    int[] listIds = new int[0];

    void Start()
    {
        if (resolutionTextures != null && resolutionTextures.Length > 0)
            resIndex = Mathf.Clamp(defaultResolution, 0, resolutionTextures.Length - 1);

        // every camera stays off until someone is looking at its feed
        if (feeds != null)
        {
            for (int i = 0; i < feeds.Length; i++)
            {
                if (feeds[i] != null && feeds[i].feedCamera != null) feeds[i].feedCamera.enabled = false;
            }
        }
        if (playerCamera != null)
        {
            // keep it free of any scaled or moving parent
            playerCamera.transform.SetParent(null);
            playerCamera.fieldOfView = playerCameraFov;
            playerCamera.enabled = false;
        }

        // button text: the feed's name, or just its number
        if (feedButtonLabels != null)
        {
            for (int i = 0; i < feedButtonLabels.Length; i++)
            {
                if (feedButtonLabels[i] != null) feedButtonLabels[i].text = FeedLabel(i);
            }
        }

        if (playerGroup != null) playerGroup.SetActive(allowPlayerView);
        if (playerList != null) playerList.SetActive(false);
        SetText(playerHeaderLabel, PLAYER_HEADER_TEXT);
        UpdateResolutionLabel();

        if (feeds != null && feeds.Length > 0) SelectFeed(Mathf.Clamp(defaultFeed, 0, feeds.Length - 1));
        else ShowIdle();

        UpdatePowerVisuals();
        if (!startPowered) SetPower(false);
    }

    // ================= Feeds =================

    bool HasName(int i)
    {
        if (feeds == null || i < 0 || i >= feeds.Length || feeds[i] == null) return false;
        string n = feeds[i].feedName;
        return n != null && n.Trim().Length > 0;
    }

    // Button text: the name if the feed has one, otherwise just its number (1, 2, 3...).
    string FeedLabel(int i)
    {
        if (HasName(i)) return feeds[i].feedName.Trim();
        return (i + 1).ToString();
    }

    void SelectFeed(int i)
    {
        if (feeds == null || i < 0 || i >= feeds.Length) return;
        if (feeds[i] == null || feeds[i].feedCamera == null) return;

        StopCurrent();
        activeFeed = i;
        playerMode = false;
        watchedId = -1;
        activeCam = feeds[i].feedCamera;
        BeginCurrent();
        SetText(titleLabel, "CAM " + (i + 1) + (HasName(i) ? " - " + FeedLabel(i) : ""));
        RefreshManualUI();
    }

    void ShowIdle()
    {
        SetText(titleLabel, "NO CAMERAS");
        SetActive(manualGroup, false);
        if (hintLabel != null)
        {
            hintLabel.text = "No camera feeds are assigned";
            hintLabel.gameObject.SetActive(true);
        }
    }

    void ShowFeed(int i)
    {
        if (!powered) SetPower(true);
        SelectFeed(i);
        SetListOpen(false);
        SetText(playerHeaderLabel, PLAYER_HEADER_TEXT);
    }

    // Starts rendering the active camera into the current resolution preset and shows it on the screen.
    void BeginCurrent()
    {
        RenderTexture rt = CurrentRT();
        if (rt != null)
        {
            activeCam.targetTexture = rt;
            if (screen != null) screen.texture = rt;
        }
        activeCam.enabled = inRange && powered;

        fovValue = activeCam.fieldOfView;
        if (fovSlider != null) fovSlider.value = fovValue;
        UpdateFovLabel();

        if (hintLabel != null) hintLabel.gameObject.SetActive(false);
    }

    void StopCurrent()
    {
        ReleaseHold();
        if (activeCam != null) activeCam.enabled = false;
        activeCam = null;
    }

    // ================= Resolution & field of view =================

    RenderTexture CurrentRT()
    {
        if (resolutionTextures == null || resolutionTextures.Length == 0) return null;
        return resolutionTextures[resIndex];
    }

    public void ResUp() { ChangeRes(1); }
    public void ResDown() { ChangeRes(-1); }

    void ChangeRes(int d)
    {
        if (resolutionTextures == null || resolutionTextures.Length == 0) return;
        resIndex = Mathf.Clamp(resIndex + d, 0, resolutionTextures.Length - 1);
        RenderTexture rt = resolutionTextures[resIndex];
        if (activeCam != null) activeCam.targetTexture = rt;
        if (screen != null) screen.texture = rt;
        UpdateResolutionLabel();
    }

    void UpdateResolutionLabel()
    {
        RenderTexture rt = CurrentRT();
        SetText(resolutionLabel, rt == null ? "n/a" : rt.width + "x" + rt.height);
    }

    void UpdateFovLabel()
    {
        SetText(fovLabel, "FOV: " + fovValue.ToString("0"));
    }

    // The slider only reports through polling, so compare it with the camera's current field of view.
    void SyncFov()
    {
        if (fovSlider == null || activeCam == null) return;
        float v = fovSlider.value;
        if (Mathf.Abs(v - fovValue) > 0.01f)
        {
            fovValue = v;
            activeCam.fieldOfView = v;
            UpdateFovLabel();
        }
    }

    // ================= Only render when someone is near the screen =================

    void UpdateRange()
    {
        bool want = true;
        VRCPlayerApi lp = Networking.LocalPlayer;
        if (activeRange > 0f && viewerRoot != null && Utilities.IsValid(lp))
            want = Vector3.Distance(lp.GetPosition(), viewerRoot.position) <= activeRange;

        inRange = want;
        bool run = want && powered;
        if (activeCam != null && activeCam.enabled != run) activeCam.enabled = run;
    }

    void Update()
    {
        if (playerMode && powered) FollowPlayer();
        if (powered)
        {
            SyncFov();
            ApplyHold(Time.deltaTime);
        }

        tick += Time.deltaTime;
        if (tick < 0.2f) return;
        tick = 0f;
        UpdateRange();
        UpdateManualLabels();
    }

    // ================= See through a player's eyes =================

    public void TogglePlayerList()
    {
        if (!allowPlayerView) return;
        SetListOpen(!listOpen);
    }

    void SetListOpen(bool open)
    {
        listOpen = open && allowPlayerView;
        if (playerList != null) playerList.SetActive(listOpen);
        if (listOpen)
        {
            RefreshList();
            if (playerScroll != null) playerScroll.verticalNormalizedPosition = 1f;
        }
    }

    void RefreshList()
    {
        VRCPlayerApi[] all = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
        VRCPlayerApi.GetPlayers(all);
        int[] ids = new int[all.Length];
        int n = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (Utilities.IsValid(all[i]))
            {
                ids[n] = all[i].playerId;
                n++;
            }
        }

        // sort by player id (= join order)
        for (int i = 1; i < n; i++)
        {
            int v = ids[i];
            int j = i - 1;
            while (j >= 0 && ids[j] > v)
            {
                ids[j + 1] = ids[j];
                j--;
            }
            ids[j + 1] = v;
        }

        listIds = new int[n];
        for (int i = 0; i < n; i++) listIds[i] = ids[i];

        if (playerRowTexts != null)
        {
            for (int r = 0; r < playerRowTexts.Length; r++)
            {
                GameObject rowGO = (playerRowObjects != null && r < playerRowObjects.Length) ? playerRowObjects[r] : null;
                bool filled = false;
                if (r < n && playerRowTexts[r] != null)
                {
                    VRCPlayerApi p = VRCPlayerApi.GetPlayerById(listIds[r]);
                    if (Utilities.IsValid(p))
                    {
                        playerRowTexts[r].text = p.isLocal ? p.displayName + " (you)" : p.displayName;
                        filled = true;
                    }
                }
                if (rowGO != null) rowGO.SetActive(filled);
            }
        }

        if (playerContent != null) playerContent.sizeDelta = new Vector2(0f, n * PLAYER_ROW_HEIGHT + 8f);
    }

    void PickPlayer(int r)
    {
        if (r < 0 || r >= listIds.Length) return;
        if (!powered) SetPower(true);
        SelectPlayer(listIds[r]);
        SetListOpen(false);
    }

    void SelectPlayer(int playerId)
    {
        if (!allowPlayerView || playerCamera == null) return;
        VRCPlayerApi p = VRCPlayerApi.GetPlayerById(playerId);
        if (!Utilities.IsValid(p)) return;

        StopCurrent();
        activeFeed = -1;
        playerMode = true;
        watchedId = playerId;
        activeCam = playerCamera;
        BeginCurrent();
        FollowPlayer();
        SetText(titleLabel, "EYES: " + p.displayName);
        SetText(playerHeaderLabel, p.displayName + "  v");
        RefreshManualUI(); // hides the pan / tilt controls: you can only zoom through a player's eyes
    }

    // Per frame while watching a player: put the camera at their eyes.
    void FollowPlayer()
    {
        VRCPlayerApi p = VRCPlayerApi.GetPlayerById(watchedId);
        if (!Utilities.IsValid(p) || playerCamera == null)
        {
            // they left: go back to a normal feed
            playerMode = false;
            watchedId = -1;
            SetText(playerHeaderLabel, PLAYER_HEADER_TEXT);
            if (feeds != null && feeds.Length > 0)
            {
                SelectFeed(Mathf.Clamp(defaultFeed, 0, feeds.Length - 1));
            }
            else
            {
                StopCurrent();
                ShowIdle();
            }
            return;
        }

        VRCPlayerApi.TrackingData head = p.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        // a little in front of the eyes so their own head isn't in the shot
        playerCamera.transform.SetPositionAndRotation(head.position + head.rotation * Vector3.forward * 0.1f, head.rotation);
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        if (listOpen) RefreshList();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (listOpen) RefreshList();
    }

    // ================= Manual pan / tilt =================
    // The arrow pad moves the feed's camera (and its pan / tilt meshes). Hold an arrow to keep moving, let go
    // to stop; the circle in the middle points the camera straight ahead. Pressing an arrow takes manual
    // control, and MODE hands the camera back to its automatic sweep. If the feed has Sync Movement ticked,
    // everyone sees the camera move; otherwise it only moves for you.

    UdonCameraFeed CurrentFeed()
    {
        if (playerMode || activeFeed < 0 || feeds == null || activeFeed >= feeds.Length) return null;
        return feeds[activeFeed];
    }

    void SetActive(GameObject g, bool on)
    {
        if (g != null) g.SetActive(on);
    }

    // Shows the arrow pad for the feed on screen (hidden when watching a player, or if the feed doesn't allow it).
    void RefreshManualUI()
    {
        UdonCameraFeed f = CurrentFeed();
        SetActive(manualGroup, f != null && f.allowManualControl);
        UpdateManualLabels();
    }

    void UpdateManualLabels()
    {
        UdonCameraFeed f = CurrentFeed();
        if (f == null) return;
        SetText(modeLabel, f.manual ? "MODE: MANUAL" : "MODE: AUTO");
        SetText(panTiltLabel, f.manual ? "Pan " + f.manualPan.ToString("0") + "   Tilt " + f.manualTilt.ToString("0") : "Automatic sweep");
    }

    // The arrow buttons call these when pressed; ReleaseHold when let go (or when the pointer slides off).
    public void HoldLeft() { StartHold(-1, 0); }
    public void HoldRight() { StartHold(1, 0); }
    public void HoldUp() { StartHold(0, 1); }
    public void HoldDown() { StartHold(0, -1); }

    public void ReleaseHold()
    {
        holdPan = 0;
        holdTilt = 0;
    }

    void StartHold(int p, int t)
    {
        UdonCameraFeed f = CurrentFeed();
        if (f == null || !f.allowManualControl || !powered) return;
        holdPan = p;
        holdTilt = t;
        holdStart = Time.time;
    }

    // Per frame: keep moving while an arrow is held. A hold also times out after 15 seconds, in case the
    // release is never delivered (for example if the laser pointer is taken away).
    void ApplyHold(float dt)
    {
        if (holdPan == 0 && holdTilt == 0) return;
        UdonCameraFeed f = CurrentFeed();
        if (f == null || !powered || Time.time - holdStart > 15f)
        {
            ReleaseHold();
            return;
        }
        f.NudgeManual(holdPan * manualPanSpeed * dt, holdTilt * manualTiltSpeed * dt);
        UpdateManualLabels();
    }

    // The circle in the middle of the arrow pad.
    public void CenterView()
    {
        UdonCameraFeed f = CurrentFeed();
        if (f == null || !f.allowManualControl) return;
        f.CenterManual();
        UpdateManualLabels();
    }

    public void ToggleMode()
    {
        UdonCameraFeed f = CurrentFeed();
        if (f == null || !f.allowManualControl) return;
        f.SetManual(!f.manual);
        UpdateManualLabels();
    }

    // ================= Power =================

    public void TogglePower() { SetPower(!powered); }

    void UpdatePowerVisuals()
    {
        if (powerLabel != null) powerLabel.text = powered ? "ON" : "OFF";
        if (powerImage != null) powerImage.color = powered ? new Color(0.20f, 0.50f, 0.30f) : new Color(0.55f, 0.25f, 0.20f);
    }

    // Off: no camera renders and the screen goes blank. On: whatever was showing comes back.
    void SetPower(bool on)
    {
        powered = on;
        UpdatePowerVisuals();

        if (!on)
        {
            if (activeCam != null) activeCam.enabled = false;
            if (screen != null) screen.gameObject.SetActive(false);
            SetListOpen(false);
            ReleaseHold();
            SetActive(manualGroup, false);
            SetText(titleLabel, "CAMERAS OFF");
            if (hintLabel != null)
            {
                hintLabel.text = "Cameras are off";
                hintLabel.gameObject.SetActive(true);
            }
            return;
        }

        if (screen != null) screen.gameObject.SetActive(true);

        // resume what was on screen (the watched player, else the last feed, else the default feed)
        if (playerMode && watchedId >= 0) SelectPlayer(watchedId);
        else if (activeFeed >= 0) SelectFeed(activeFeed);

        if (activeCam == null)
        {
            if (feeds != null && feeds.Length > 0) SelectFeed(Mathf.Clamp(defaultFeed, 0, feeds.Length - 1));
            else ShowIdle();
        }
    }

    // ================= Small helpers =================

    void SetText(Text t, string s)
    {
        if (t != null) t.text = s;
    }

    // ================= Button events (a button can only call a method with no arguments) =================

    public void ShowFeed0() { ShowFeed(0); }
    public void ShowFeed1() { ShowFeed(1); }
    public void ShowFeed2() { ShowFeed(2); }
    public void ShowFeed3() { ShowFeed(3); }
    public void ShowFeed4() { ShowFeed(4); }
    public void ShowFeed5() { ShowFeed(5); }
    public void ShowFeed6() { ShowFeed(6); }
    public void ShowFeed7() { ShowFeed(7); }
    public void ShowFeed8() { ShowFeed(8); }
    public void ShowFeed9() { ShowFeed(9); }
    public void ShowFeed10() { ShowFeed(10); }
    public void ShowFeed11() { ShowFeed(11); }
    public void ShowFeed12() { ShowFeed(12); }
    public void ShowFeed13() { ShowFeed(13); }
    public void ShowFeed14() { ShowFeed(14); }
    public void ShowFeed15() { ShowFeed(15); }

    public void PickPlayer0() { PickPlayer(0); }
    public void PickPlayer1() { PickPlayer(1); }
    public void PickPlayer2() { PickPlayer(2); }
    public void PickPlayer3() { PickPlayer(3); }
    public void PickPlayer4() { PickPlayer(4); }
    public void PickPlayer5() { PickPlayer(5); }
    public void PickPlayer6() { PickPlayer(6); }
    public void PickPlayer7() { PickPlayer(7); }
    public void PickPlayer8() { PickPlayer(8); }
    public void PickPlayer9() { PickPlayer(9); }
    public void PickPlayer10() { PickPlayer(10); }
    public void PickPlayer11() { PickPlayer(11); }
    public void PickPlayer12() { PickPlayer(12); }
    public void PickPlayer13() { PickPlayer(13); }
    public void PickPlayer14() { PickPlayer(14); }
    public void PickPlayer15() { PickPlayer(15); }
    public void PickPlayer16() { PickPlayer(16); }
    public void PickPlayer17() { PickPlayer(17); }
    public void PickPlayer18() { PickPlayer(18); }
    public void PickPlayer19() { PickPlayer(19); }
    public void PickPlayer20() { PickPlayer(20); }
    public void PickPlayer21() { PickPlayer(21); }
    public void PickPlayer22() { PickPlayer(22); }
    public void PickPlayer23() { PickPlayer(23); }
    public void PickPlayer24() { PickPlayer(24); }
    public void PickPlayer25() { PickPlayer(25); }
    public void PickPlayer26() { PickPlayer(26); }
    public void PickPlayer27() { PickPlayer(27); }
    public void PickPlayer28() { PickPlayer(28); }
    public void PickPlayer29() { PickPlayer(29); }
    public void PickPlayer30() { PickPlayer(30); }
    public void PickPlayer31() { PickPlayer(31); }
    public void PickPlayer32() { PickPlayer(32); }
    public void PickPlayer33() { PickPlayer(33); }
    public void PickPlayer34() { PickPlayer(34); }
    public void PickPlayer35() { PickPlayer(35); }
    public void PickPlayer36() { PickPlayer(36); }
    public void PickPlayer37() { PickPlayer(37); }
    public void PickPlayer38() { PickPlayer(38); }
    public void PickPlayer39() { PickPlayer(39); }
}
