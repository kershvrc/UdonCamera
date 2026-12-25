// Place in Assets/Editor/UdonCameraBuilder.cs
// Menus (Tools > Udon Camera System):
//   Create Camera System            makes the viewer screen, resolution textures and the player-eyes camera
//   Add Selected Cameras As Feeds   turns the Cameras you have selected into feeds and builds their buttons
//   Rebuild Viewer UI               re-lays out the buttons (after removing feeds, or to reset the layout)
//
// Before running Create: make a program asset for UdonCameraSystem and one for UdonCameraFeed
// (Project window: Create > VRChat > Udon > Udon C# Program Asset, then drag the script into its Source field).
using System.Collections.Generic;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;

public static class UdonCameraBuilder
{
    const float W = 900f;
    const float H = 800f;

    static readonly int[] ResW = { 256, 384, 512, 768, 1024, 1280 };
    static readonly int[] ResH = { 144, 216, 288, 432, 576, 720 };
    const int DefaultRes = 2;

    static Font font;

    // filled in by MakePlayerList
    static GameObject listGO;
    static ScrollRect listScroll;
    static RectTransform listContent;
    static GameObject[] listRowGOs;
    static Text[] listRowTexts;

    // ================= Menu items =================

    [MenuItem("Tools/KershVRC/Udon Camera System/Create Camera System")]
    static void Create()
    {
        RenderTexture[] rts = GetOrCreateRenderTextures();

        GameObject root = new GameObject("UdonCameraSystem");
        Undo.RegisterCreatedObjectUndo(root, "Create camera system");
        UdonCameraSystem sys = UdonSharpUndo.AddComponent<UdonCameraSystem>(root);

        // the camera used to see through a player's eyes (only ever switched on if Allow Player View is ticked)
        GameObject pcGO = new GameObject("PlayerEyesCamera");
        pcGO.transform.SetParent(root.transform, false);
        Camera pc = pcGO.AddComponent<Camera>();
        ConfigureFeedCamera(pc, rts[DefaultRes], 80f);

        sys.resolutionTextures = rts;
        sys.defaultResolution = DefaultRes;
        sys.playerCamera = pc;
        sys.feeds = new UdonCameraFeed[0];
        sys.ApplyProxyModifications();

        BuildViewer(sys);
        Selection.activeGameObject = root;
        Debug.Log("Udon Camera System created. Move the 'ViewerCanvas' child where you want the screen, then select your cameras and run Tools > Udon Camera System > Add Selected Cameras As Feeds.");
    }

    [MenuItem("Tools/KershVRC/Udon Camera System/Add Selected Cameras As Feeds")]
    static void AddFeeds()
    {
        UdonCameraSystem sys = Object.FindObjectOfType<UdonCameraSystem>();
        if (sys == null)
        {
            EditorUtility.DisplayDialog("Udon Camera System", "No UdonCameraSystem in the open scene. Run Create Camera System first.", "OK");
            return;
        }
        if (sys.resolutionTextures == null || sys.resolutionTextures.Length == 0)
        {
            EditorUtility.DisplayDialog("Udon Camera System", "The camera system has no resolution textures. Delete it and run Create Camera System again.", "OK");
            return;
        }

        List<UdonCameraFeed> feeds = new List<UdonCameraFeed>();
        if (sys.feeds != null) feeds.AddRange(sys.feeds);

        RenderTexture startRT = sys.resolutionTextures[Mathf.Clamp(sys.defaultResolution, 0, sys.resolutionTextures.Length - 1)];
        int added = 0;
        GameObject[] sel = Selection.gameObjects;
        for (int i = 0; i < sel.Length; i++)
        {
            Camera cam = sel[i].GetComponent<Camera>();
            if (cam == null) continue;

            UdonCameraFeed feed = sel[i].GetComponent<UdonCameraFeed>();
            if (feed == null) feed = UdonSharpUndo.AddComponent<UdonCameraFeed>(sel[i]);
            if (feeds.Contains(feed)) continue;

            feed.feedCamera = cam;
            feed.defaultFov = cam.fieldOfView;
            feed.ApplyProxyModifications();

            ConfigureFeedCamera(cam, startRT, cam.fieldOfView);
            feeds.Add(feed);
            added++;
        }

        if (added == 0)
        {
            EditorUtility.DisplayDialog("Udon Camera System", "Select one or more GameObjects that have a Camera component first (they can already have a Udon Camera Feed on them).", "OK");
            return;
        }

        sys.feeds = feeds.ToArray();
        sys.ApplyProxyModifications();
        BuildViewer(sys);
        Debug.Log("Udon Camera System: added " + added + " feed(s). The viewer now has " + feeds.Count + " button(s). Set each feed's name, pan and mesh on its Udon Camera Feed component.");
    }

    [MenuItem("Tools/KershVRC/Udon Camera System/Rebuild Viewer UI")]
    static void Rebuild()
    {
        UdonCameraSystem sys = Object.FindObjectOfType<UdonCameraSystem>();
        if (sys == null)
        {
            EditorUtility.DisplayDialog("Udon Camera System", "No UdonCameraSystem in the open scene.", "OK");
            return;
        }

        // drop feeds whose component or camera has been deleted
        List<UdonCameraFeed> keep = new List<UdonCameraFeed>();
        if (sys.feeds != null)
        {
            for (int i = 0; i < sys.feeds.Length; i++)
            {
                if (sys.feeds[i] != null && sys.feeds[i].feedCamera != null) keep.Add(sys.feeds[i]);
            }
        }
        sys.feeds = keep.ToArray();
        sys.ApplyProxyModifications();
        BuildViewer(sys);
        Debug.Log("Udon Camera System: viewer rebuilt with " + keep.Count + " feed button(s).");
    }

    // ================= Setup helpers =================

    // A feed camera must never be able to draw to the player's own screen: it always has a texture to draw
    // into and starts switched off. The viewer turns on only the one being watched.
    static void ConfigureFeedCamera(Camera cam, RenderTexture rt, float fov)
    {
        cam.targetTexture = rt;
        cam.fieldOfView = fov;
        cam.nearClipPlane = 0.05f;
        cam.depth = -10f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        if (cam.cullingMask == -1) cam.cullingMask = ~((1 << 5) | (1 << 12)); // leave out the UI layers
        cam.enabled = false;
    }

    // One texture per resolution preset; the viewer swaps between them when you press - / +.
    static RenderTexture[] GetOrCreateRenderTextures()
    {
        string dir = "Assets/UdonCameraSystem";
        if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets", "UdonCameraSystem");

        RenderTexture[] rts = new RenderTexture[ResW.Length];
        for (int i = 0; i < ResW.Length; i++)
        {
            string path = dir + "/Cam_" + ResW[i] + "x" + ResH[i] + ".renderTexture";
            RenderTexture rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt == null)
            {
                rt = new RenderTexture(ResW[i], ResH[i], 16, RenderTextureFormat.ARGB32);
                rt.name = "Cam_" + ResW[i] + "x" + ResH[i];
                AssetDatabase.CreateAsset(rt, path);
            }
            rts[i] = rt;
        }
        return rts;
    }

    // ================= The viewer screen =================

    static void BuildViewer(UdonCameraSystem sys)
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        UdonBehaviour udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(sys);
        Transform root = sys.transform;

        // keep the screen where you put it when rebuilding
        Vector3 pos = root.position + new Vector3(0f, 1.6f, 0f);
        Quaternion rot = root.rotation;
        Vector3 scale = Vector3.one * 0.0015f;
        Transform old = root.Find("ViewerCanvas");
        if (old != null)
        {
            pos = old.position;
            rot = old.rotation;
            scale = old.localScale;
            Undo.DestroyObjectImmediate(old.gameObject);
        }

        GameObject canvasGO = new GameObject("ViewerCanvas", typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(canvasGO, "Build camera viewer");
        canvasGO.transform.SetParent(root, false);
        canvasGO.transform.position = pos;
        canvasGO.transform.rotation = rot;
        canvasGO.transform.localScale = scale;

        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvasGO.AddComponent<GraphicRaycaster>();
        canvasGO.GetComponent<RectTransform>().sizeDelta = new Vector2(W, H);

        BoxCollider col = canvasGO.AddComponent<BoxCollider>();
        col.size = new Vector3(W, H, 10f);
        col.isTrigger = true;
        canvasGO.AddComponent<VRCUiShape>();

        RectTransform bg = NewRect(canvasGO.transform, "Background");
        bg.anchorMin = Vector2.zero;
        bg.anchorMax = Vector2.one;
        bg.offsetMin = Vector2.zero;
        bg.offsetMax = Vector2.zero;
        Image bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.color = new Color(0.0784f, 0.1412f, 0.1373f, 0.96f);
        bgImg.raycastTarget = false;

        Transform p = canvasGO.transform;
        Color nav = new Color(0.22f, 0.24f, 0.35f);
        Color act = new Color(0.18f, 0.35f, 0.55f);
        Color blue = new Color(0.7f, 0.8f, 1f);
        Color dim = new Color(0.6f, 0.6f, 0.7f);

        // ---- title + screen ----
        Text title = MakeText(p, "Title", "NO CAMERAS", new Vector2(0, 372), new Vector2(600, 36), 28, new Color(0.9255f, 0.6451f, 0.8157f, 1f), FontStyle.Bold, TextAnchor.MiddleCenter);

        // ---- power toggle (top right) ----
        GameObject powerBtn = MakeButton(p, udon, "ON", "TogglePower", new Vector2(370f, 372f), new Vector2(110f, 40f), new Color(0.9216f, 0.9412f, 0.9373f, 1f));
        Text powerLabel = powerBtn.GetComponentInChildren<Text>();
        Image powerImage = powerBtn.GetComponent<Image>();

        RectTransform frame = NewRect(p, "ScreenFrame");
        frame.anchoredPosition = new Vector2(0f, 170f);
        frame.sizeDelta = new Vector2(664f, 377f);
        Image frameImg = frame.gameObject.AddComponent<Image>();
        frameImg.color = new Color(0.0392f, 0.0706f, 0.0686f, 0.9f);
        frameImg.raycastTarget = false;

        RectTransform screenRT = NewRect(p, "Screen");
        screenRT.anchoredPosition = new Vector2(0f, 170f);
        screenRT.sizeDelta = new Vector2(656f, 369f);
        RawImage screen = screenRT.gameObject.AddComponent<RawImage>();
        if (sys.resolutionTextures != null && sys.resolutionTextures.Length > 0)
            screen.texture = sys.resolutionTextures[Mathf.Clamp(sys.defaultResolution, 0, sys.resolutionTextures.Length - 1)];
        screen.raycastTarget = false;

        Text hint = MakeText(p, "Hint", "No camera selected", new Vector2(0, 170), new Vector2(600, 60), 24, new Color(0.5422f, 0.5812f, 0.5773f, 1f), FontStyle.Normal, TextAnchor.MiddleCenter);

        // ---- field of view + resolution ----
        Text fovLabel = MakeText(p, "FovLabel", "FOV: 70", new Vector2(-300f, -60f), new Vector2(130, 36), 20, new Color(0.9216f, 0.9412f, 0.9373f, 1f), FontStyle.Bold, TextAnchor.MiddleCenter);
        Slider fov = MakeSlider(p, "FovSlider", new Vector2(-120f, -60f), 230f, sys.minFov, sys.maxFov, 70f);
        MakeButton(p, udon, "-", "ResDown", new Vector2(60f, -60f), new Vector2(60f, 40f), new Color(0.6418f, 0.3782f, 0.4278f, 1f));
        Text resLabel = MakeText(p, "ResolutionLabel", "512x288", new Vector2(170f, -60f), new Vector2(150, 36), 20, new Color(0.9216f, 0.9412f, 0.9373f, 1f), FontStyle.Bold, TextAnchor.MiddleCenter);
        MakeButton(p, udon, "+", "ResUp", new Vector2(280f, -60f), new Vector2(60f, 40f), new Color(0.6418f, 0.3782f, 0.4278f, 1f));

        // ---- manual control: arrow pad (hold an arrow to keep moving), circle in the middle to recentre ----
        // hidden when watching a player's eyes, or when the feed doesn't allow manual control
        GameObject manualGroup = MakeGroup(p, "ManualGroup");
        Transform mg = manualGroup.transform;
        Color pad = new Color(0.22f, 0.26f, 0.40f);
        Vector2 padCentre = new Vector2(330f, -150f);
        Vector2 arrow = new Vector2(56f, 46f);
        MakeHoldButton(mg, udon, "^", "HoldUp", padCentre + new Vector2(0f, 45f), arrow, new Color(0.6226f, 0.3824f, 0.4628f, 1f));
        MakeHoldButton(mg, udon, "v", "HoldDown", padCentre + new Vector2(0f, -45f), arrow, new Color(0.5843f, 0.3906f, 0.5326f, 1f));
        MakeHoldButton(mg, udon, "<", "HoldLeft", padCentre + new Vector2(-72f, 0f), arrow, new Color(0.6035f, 0.3865f, 0.4977f, 1f));
        MakeHoldButton(mg, udon, ">", "HoldRight", padCentre + new Vector2(72f, 0f), arrow, new Color(0.6035f, 0.3865f, 0.4977f, 1f));
        MakeCenterButton(mg, udon, padCentre, 46f, new Color(0.8132f, 0.4172f, 0.5608f, 1f));

        GameObject modeBtn = MakeButton(mg, udon, "MODE: AUTO", "ToggleMode", new Vector2(-300f, -180f), new Vector2(190f, 40f), new Color(0.9216f, 0.9412f, 0.9373f, 1f));
        Text modeLabel = modeBtn.GetComponentInChildren<Text>();
        modeLabel.fontSize = 18;
        Text panTiltLabel = MakeText(mg, "PanTiltLabel", "Automatic sweep", new Vector2(-80f, -180f), new Vector2(210f, 36), 18, new Color(0.9216f, 0.9412f, 0.9373f, 1f), FontStyle.Bold, TextAnchor.MiddleCenter);

        // ---- see through a player's eyes (hidden by the script unless Allow Player View is ticked) ----
        GameObject playerGroup = MakeGroup(p, "PlayerViewGroup");
        Text headerLabel = MakePlayerHeader(playerGroup.transform, udon, new Vector2(-190f, -125f), new Vector2(400f, 42f));
        MakePlayerList(playerGroup.transform, udon);

        // ---- one button per feed ----
        int n = sys.feeds == null ? 0 : sys.feeds.Length;
        int shown = Mathf.Min(n, UdonCameraSystem.MAX_FEEDS);
        if (n > shown) Debug.LogWarning("Udon Camera System: the viewer has buttons for the first " + UdonCameraSystem.MAX_FEEDS + " feeds only; the other " + (n - shown) + " are ignored.");

        Text[] labels = new Text[shown];
        for (int i = 0; i < shown; i++)
        {
            int c = i % 8;
            int r = i / 8;
            Vector2 bp = new Vector2(-350f + c * 100f, -250f - r * 54f);

            string nm = (sys.feeds[i] != null && sys.feeds[i].feedName != null) ? sys.feeds[i].feedName.Trim() : "";
            GameObject b = MakeButton(p, udon, nm.Length > 0 ? nm : (i + 1).ToString(), "ShowFeed" + i, bp, new Vector2(92f, 44f), act);
            Text lbl = b.GetComponentInChildren<Text>();
            lbl.resizeTextForBestFit = true; // long names shrink to fit the button
            lbl.resizeTextMinSize = 9;
            lbl.resizeTextMaxSize = 22;
            lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
            lbl.verticalOverflow = VerticalWrapMode.Truncate;
            labels[i] = lbl;
        }

        // ---- hand everything to the script ----
        sys.viewerRoot = canvasGO.transform;
        sys.screen = screen;
        sys.titleLabel = title;
        sys.hintLabel = hint;
        sys.feedButtonLabels = labels;
        sys.fovSlider = fov;
        sys.fovLabel = fovLabel;
        sys.resolutionLabel = resLabel;
        sys.powerLabel = powerLabel;
        sys.powerImage = powerImage;
        sys.manualGroup = manualGroup;
        sys.panTiltLabel = panTiltLabel;
        sys.modeLabel = modeLabel;
        sys.playerGroup = playerGroup;
        sys.playerHeaderLabel = headerLabel;
        sys.playerList = listGO;
        sys.playerScroll = listScroll;
        sys.playerContent = listContent;
        sys.playerRowObjects = listRowGOs;
        sys.playerRowTexts = listRowTexts;
        sys.ApplyProxyModifications();
        EditorUtility.SetDirty(sys);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(sys.gameObject.scene);
    }

    // An arrow button that keeps acting while it is held: pressing it starts the move, letting go (or sliding
    // the pointer off it) stops it. A plain button can only report a click, so this uses pointer events.
    static void MakeHoldButton(Transform parent, UdonBehaviour udon, string label, string downEvent, Vector2 pos, Vector2 size, Color color)
    {
        // the click MakeButton wires up just calls ReleaseHold, which is harmless
        GameObject go = MakeButton(parent, udon, label, "ReleaseHold", pos, size, color);
        go.GetComponentInChildren<Text>().fontSize = 30;

        EventTrigger trigger = go.AddComponent<EventTrigger>();
        AddTrigger(trigger, EventTriggerType.PointerDown, udon, downEvent);
        AddTrigger(trigger, EventTriggerType.PointerUp, udon, "ReleaseHold");
        AddTrigger(trigger, EventTriggerType.PointerExit, udon, "ReleaseHold");
    }

    static void AddTrigger(EventTrigger trigger, EventTriggerType type, UdonBehaviour udon, string eventName)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = type;
        UnityEventTools.AddStringPersistentListener(entry.callback, new UnityAction<string>(udon.SendCustomEvent), eventName);
        trigger.triggers.Add(entry);
    }

    // The round button in the middle of the arrow pad.
    static void MakeCenterButton(Transform parent, UdonBehaviour udon, Vector2 pos, float diameter, Color color)
    {
        RectTransform rt = NewRect(parent, "CenterButton");
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(diameter, diameter);

        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"); // a round sprite
        img.color = color;

        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(udon.SendCustomEvent), "CenterView");
    }

    // The closed player dropdown.
    static Text MakePlayerHeader(Transform parent, UdonBehaviour udon, Vector2 pos, Vector2 size)
    {
        RectTransform rt = NewRect(parent, "PlayerHeader");
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = rt.gameObject.AddComponent<Image>();
        img.color = new Color(0.16f, 0.17f, 0.25f);
        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = img;

        Text label = MakeText(rt, "PlayerHeaderLabel", "See through a player's eyes  v", Vector2.zero, new Vector2(size.x - 16f, size.y - 6f), 20, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
        UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(udon.SendCustomEvent), "TogglePlayerList");
        return label;
    }

    // The open list: a scrollable column of rows, one per possible player. It opens over the screen.
    static void MakePlayerList(Transform parent, UdonBehaviour udon)
    {
        GameObject list = MakeGroup(parent, "PlayerList");

        RectTransform content;
        ScrollRect sr = MakeScroll(list.transform, "PlayerListScroll", "PlayerListContent", new Vector2(0f, 170f), new Vector2(380f, 360f), new Color(0.2133f, 0.2605f, 0.2648f, 0.98f), out content);

        int rows = UdonCameraSystem.PLAYER_ROWS;
        GameObject[] rowGOs = new GameObject[rows];
        Text[] texts = new Text[rows];
        for (int r = 0; r < rows; r++)
        {
            RectTransform rt = NewRect(content, "PlayerRow" + r);
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -4f - r * UdonCameraSystem.PLAYER_ROW_HEIGHT);
            rt.sizeDelta = new Vector2(344f, 36f);

            Image img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0.4479f, 0.3085f, 0.4101f, 1f);
            Button b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;

            texts[r] = MakeText(rt, "RowText" + r, "", Vector2.zero, new Vector2(324f, 34f), 22, new Color(0.9216f, 0.9412f, 0.9373f, 1f), FontStyle.Bold, TextAnchor.MiddleLeft);
            UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(udon.SendCustomEvent), "PickPlayer" + r);
            rowGOs[r] = rt.gameObject;
        }

        list.SetActive(false);
        listGO = list;
        listScroll = sr;
        listContent = content;
        listRowGOs = rowGOs;
        listRowTexts = texts;
    }

    // ================= UI building helpers =================

    static RectTransform NewRect(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    static GameObject MakeGroup(Transform parent, string name)
    {
        RectTransform rt = NewRect(parent, name);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;
        return rt.gameObject;
    }

    static Text MakeText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, Color color, FontStyle style, TextAnchor anchor)
    {
        RectTransform rt = NewRect(parent, name);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Text t = rt.gameObject.AddComponent<Text>();
        t.font = font;
        t.text = content;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = color;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    static GameObject MakeButton(Transform parent, UdonBehaviour udon, string label, string eventName, Vector2 pos, Vector2 size, Color color)
    {
        RectTransform rt = NewRect(parent, label + " Button");
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = rt.gameObject.AddComponent<Image>();
        img.color = color;

        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = img;

        MakeText(rt, "Label", label, Vector2.zero, size, 22, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);

        // OnClick -> UdonBehaviour.SendCustomEvent(eventName)
        UnityEventTools.AddStringPersistentListener(b.onClick, new UnityAction<string>(udon.SendCustomEvent), eventName);
        return rt.gameObject;
    }

    static Slider MakeSlider(Transform parent, string name, Vector2 pos, float width, float min, float max, float value)
    {
        RectTransform rt = NewRect(parent, name);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(width, 30f);

        // near-invisible graphic so the whole row receives pointer events
        Image hit = rt.gameObject.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0.01f);

        RectTransform track = NewRect(rt, "Background");
        track.anchorMin = new Vector2(0f, 0.5f);
        track.anchorMax = new Vector2(1f, 0.5f);
        track.sizeDelta = new Vector2(0f, 8f);
        track.anchoredPosition = Vector2.zero;
        Image trackImg = track.gameObject.AddComponent<Image>();
        trackImg.color = new Color(0.2f, 0.2f, 0.28f);
        trackImg.raycastTarget = false;

        RectTransform fillArea = NewRect(rt, "Fill Area");
        fillArea.anchorMin = new Vector2(0f, 0.5f);
        fillArea.anchorMax = new Vector2(1f, 0.5f);
        fillArea.offsetMin = new Vector2(8f, -4f);
        fillArea.offsetMax = new Vector2(-8f, 4f);

        RectTransform fill = NewRect(fillArea, "Fill");
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.sizeDelta = new Vector2(10f, 0f);
        Image fillImg = fill.gameObject.AddComponent<Image>();
        fillImg.color = new Color(0.3f, 0.55f, 0.9f);
        fillImg.raycastTarget = false;

        RectTransform handleArea = NewRect(rt, "Handle Slide Area");
        handleArea.anchorMin = Vector2.zero;
        handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = new Vector2(10f, 0f);
        handleArea.offsetMax = new Vector2(-10f, 0f);

        RectTransform handle = NewRect(handleArea, "Handle");
        handle.anchorMin = Vector2.zero;
        handle.anchorMax = new Vector2(0f, 1f);
        handle.sizeDelta = new Vector2(20f, 0f);
        Image handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.color = new Color(0.9f, 0.92f, 1f);

        Slider s = rt.gameObject.AddComponent<Slider>();
        s.fillRect = fill;
        s.handleRect = handle;
        s.targetGraphic = handleImg;
        s.direction = Slider.Direction.LeftToRight;
        s.minValue = min;
        s.maxValue = max;
        s.value = value;
        return s;
    }

    // A vertical scroll view with a draggable scrollbar. The caller fills `content`.
    static ScrollRect MakeScroll(Transform parent, string name, string contentName, Vector2 pos, Vector2 size, Color bg, out RectTransform content)
    {
        RectTransform rt = NewRect(parent, name);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        Image img = rt.gameObject.AddComponent<Image>(); // raycast target on: blocks clicks behind it, and dragging scrolls
        img.color = bg;

        RectTransform viewport = NewRect(rt, "Viewport");
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(4f, 4f);
        viewport.offsetMax = new Vector2(-20f, -4f);
        viewport.gameObject.AddComponent<RectMask2D>();
        Image vimg = viewport.gameObject.AddComponent<Image>();
        vimg.color = new Color(0f, 0f, 0f, 0.01f);

        content = NewRect(viewport, contentName);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, size.y);

        RectTransform sbRT = NewRect(rt, "Scrollbar");
        sbRT.anchorMin = new Vector2(1f, 0f);
        sbRT.anchorMax = new Vector2(1f, 1f);
        sbRT.pivot = new Vector2(1f, 0.5f);
        sbRT.sizeDelta = new Vector2(14f, 0f);
        sbRT.anchoredPosition = Vector2.zero;
        Image sbBg = sbRT.gameObject.AddComponent<Image>();
        sbBg.color = new Color(0.15f, 0.15f, 0.2f);

        RectTransform area = NewRect(sbRT, "Sliding Area");
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(2f, 2f);
        area.offsetMax = new Vector2(-2f, -2f);

        RectTransform handle = NewRect(area, "Handle");
        handle.anchorMin = Vector2.zero;
        handle.anchorMax = Vector2.one;
        handle.offsetMin = Vector2.zero;
        handle.offsetMax = Vector2.zero;
        Image handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.color = new Color(0.5f, 0.55f, 0.8f);

        Scrollbar sb = sbRT.gameObject.AddComponent<Scrollbar>();
        sb.handleRect = handle;
        sb.targetGraphic = handleImg;
        sb.direction = Scrollbar.Direction.BottomToTop;

        ScrollRect sr = rt.gameObject.AddComponent<ScrollRect>();
        sr.viewport = viewport;
        sr.content = content;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 30f;
        sr.verticalScrollbar = sb;
        sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        return sr;
    }
}
