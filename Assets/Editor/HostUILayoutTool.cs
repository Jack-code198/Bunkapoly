#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Menu: Bunkapoly > Auto Layout Lobby UI
/// Arranges HostSetting_Popup, JoinRoom_Popup, Lobby_Panel (+4 slots) and Approval_Popup by child NAME.
/// Anything that is not found is simply skipped. Safe to run many times. Ctrl+Z undoes it.
/// MUST live in a folder called "Editor" (Assets/Editor/HostUILayoutTool.cs).
/// </summary>
public static class HostUILayoutTool
{
    [MenuItem("Bunkapoly/Auto Layout Lobby UI")]
    public static void Run()
    {
        int touched = 0;

        // ---------------- Host Setting popup ----------------
        RectTransform host = FindByName("HostSetting_Popup");
        if (host != null)
        {
            Center(host, Vector2.zero, new Vector2(680f, 820f));
            float y = 310f;

            if (FindDeep(host, "StartingIP_InputField") != null)
            {
                touched += Place(host, "StartingIP_InputField", new Vector2(0, y), new Vector2(440, 50));
                MakeLabel(host, "Label_StartingIP", "Starting IP", y + 38f);
                y -= 90f;
            }
            if (FindDeep(host, "RollTime_Slider") != null)
            {
                touched += Place(host, "RollTime_Slider", new Vector2(-70, y), new Vector2(300, 30));
                touched += Place(host, "RollTimeValue_Text", new Vector2(190, y), new Vector2(110, 40));
                CenterText(host, "RollTimeValue_Text", 24f);
                MakeLabel(host, "Label_RollTime", "Roll Time Limit", y + 38f);
                y -= 90f;
            }
            if (FindDeep(host, "BotCount_Dropdown") != null)
            {
                touched += Place(host, "BotCount_Dropdown", new Vector2(0, y), new Vector2(440, 50));
                MakeLabel(host, "Label_BotCount", "Bot Count", y + 38f);
                y -= 90f;
            }
            if (FindDeep(host, "HumanCount_Dropdown") != null)
            {
                touched += Place(host, "HumanCount_Dropdown", new Vector2(0, y), new Vector2(440, 50));
                MakeLabel(host, "Label_HumanCount", "Human Players", y + 38f);
                y -= 90f;
            }
            if (FindDeep(host, "RoomCode_Input") != null)
            {
                touched += Place(host, "RoomCode_Input", new Vector2(0, y), new Vector2(440, 50));
                MakeLabel(host, "Label_RoomCode", "Custom Room Code (optional)", y + 38f);
                SetPlaceholder(host, "RoomCode_Input", "e.g. BUNKA1");
                y -= 80f;
            }
            touched += Place(host, "StartHost_Button", new Vector2(-115, y), new Vector2(210, 55));
            touched += Place(host, "JoinRoom_Button", new Vector2(115, y), new Vector2(210, 55));
            y -= 70f;
            touched += Place(host, "CopyCode_Button", new Vector2(0, y), new Vector2(210, 50));
            y -= 75f;
            touched += Place(host, "Status_Text", new Vector2(0, y), new Vector2(580, 70));
            CenterText(host, "Status_Text", 22f);
            y -= 80f;
            touched += Place(host, "CloseHost_Button", new Vector2(0, y), new Vector2(210, 50));
        }

        // ---------------- Join Room popup ----------------
        RectTransform join = FindByName("JoinRoom_Popup");
        if (join != null)
        {
            Center(join, Vector2.zero, new Vector2(560f, 380f));
            touched += Place(join, "JoinCode_Input", new Vector2(0, 90), new Vector2(400, 55));
            touched += Place(join, "ConfirmJoin_Button", new Vector2(-110, 0), new Vector2(190, 55));
            touched += Place(join, "CancelJoin_Button", new Vector2(110, 0), new Vector2(190, 55));
            touched += Place(join, "JoinStatus_Text", new Vector2(0, -95), new Vector2(500, 70));
            CenterText(join, "JoinStatus_Text", 22f);
            SetLabel(join, "ConfirmJoin_Button", "Confirm Join");
            SetLabel(join, "CancelJoin_Button", "Cancel");
            SetPlaceholder(join, "JoinCode_Input", "Enter room code");
        }

        // ---------------- Lobby panel ----------------
        RectTransform lobby = FindByName("Lobby_Panel");
        if (lobby != null)
        {
            Stretch(lobby);
            TopBar(lobby, "LobbyTitle_Text", 30f, 80f);
            TopBar(lobby, "LobbyInfo_Text", 120f, 70f);
            touched += 2;
            CenterText(lobby, "LobbyTitle_Text", 44f);
            CenterText(lobby, "LobbyInfo_Text", 26f);

            float[] xs = { -495f, -165f, 165f, 495f };
            for (int i = 0; i < 4; i++)
            {
                RectTransform slot = FindDeep(lobby, "Slot_" + i);
                if (slot == null) continue;
                Center(slot, new Vector2(xs[i], 40f), new Vector2(300f, 440f));
                touched += Place(slot, "Avatar", new Vector2(0, 80), new Vector2(210, 210));
                touched += Place(slot, "Name", new Vector2(0, -75), new Vector2(280, 55));
                touched += Place(slot, "Status", new Vector2(0, -140), new Vector2(280, 45));
                CenterText(slot, "Name", 30f);
                CenterText(slot, "Status", 24f);
            }

            touched += Place(lobby, "HostStart_Button", new Vector2(190, -400), new Vector2(320, 75));
            touched += Place(lobby, "Ready_Button", new Vector2(190, -400), new Vector2(320, 75));

            // Opaque background so the map cards behind do not show through.
            Image bg = lobby.GetComponent<Image>();
            if (bg == null) bg = Undo.AddComponent<Image>(lobby.gameObject);
            Undo.RecordObject(bg, "Lobby background");
            bg.color = new Color(0.08f, 0.1f, 0.16f, 1f);
            bg.raycastTarget = true;

            // Back / Leave button.
            RectTransform leave = FindDeep(lobby, "Leave_Button|Back_Button");
            if (leave == null)
            {
                GameObject go = new GameObject("Leave_Button", typeof(RectTransform), typeof(Image), typeof(Button));
                Undo.RegisterCreatedObjectUndo(go, "Create Leave_Button");
                go.transform.SetParent(lobby, false);
                go.GetComponent<Image>().color = new Color(0.85f, 0.25f, 0.25f, 1f);

                GameObject lbl = new GameObject("Text (TMP)", typeof(RectTransform), typeof(TextMeshProUGUI));
                lbl.transform.SetParent(go.transform, false);
                RectTransform lrt = lbl.GetComponent<RectTransform>();
                lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
                lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
                TextMeshProUGUI tmp = lbl.GetComponent<TextMeshProUGUI>();
                tmp.text = "Back";
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontSize = 32f;
                tmp.color = Color.white;
                leave = go.GetComponent<RectTransform>();
            }
            Center(leave, new Vector2(-190, -400), new Vector2(320, 75));
            touched++;

            // Hook it up to HostSettingManager.leaveButton.
            HostSettingManager hsm = Object.FindFirstObjectByType<HostSettingManager>();
            Button leaveBtn = leave.GetComponent<Button>();
            if (hsm != null && leaveBtn != null)
            {
                SerializedObject so = new SerializedObject(hsm);
                SerializedProperty p = so.FindProperty("leaveButton");
                if (p != null)
                {
                    p.objectReferenceValue = leaveBtn;
                    so.ApplyModifiedProperties();
                }
            }

            // Re-bind the lobby fields by name so a wrongly dragged slot can never point at the wrong object.
            if (hsm != null)
            {
                SerializedObject so2 = new SerializedObject(hsm);
                BindRef(so2, "lobbyPanel", lobby.gameObject);
                BindRef(so2, "lobbyTitleText", FindDeep(lobby, "LobbyTitle_Text"), typeof(TMP_Text));
                BindRef(so2, "lobbyInfoText", FindDeep(lobby, "LobbyInfo_Text"), typeof(TMP_Text));
                BindRef(so2, "hostStartMatchButton", FindDeep(lobby, "HostStart_Button"), typeof(Button));
                BindRef(so2, "toggleReadyButton", FindDeep(lobby, "Ready_Button"), typeof(Button));
                so2.ApplyModifiedProperties();
            }

            SetLabel(lobby, "HostStart_Button", "Start Game");
            SetLabel(lobby, "Ready_Button", "Ready");
            SetLabel(lobby, "Leave_Button|Back_Button", "Back");
            lobby.SetAsLastSibling();
        }

        // ---------------- Approval popup ----------------
        RectTransform appr = FindByName("Approval_Popup|Approval_Panel|ApprovalPanel");
        RectTransform apprBtn = FindByName("Approve_Button|Approval_Button");
        RectTransform rejBtn = FindByName("Reject_Button");
        RectTransform apprMsg = FindByName("ApprovalMessage_Text|Approval_Message_Text");

        if (appr == null && (apprBtn != null || rejBtn != null))
        {
            // The buttons were created loose on the canvas: build a panel for them and move them in.
            Transform canvasTf = (apprBtn != null ? apprBtn : rejBtn).GetComponentInParent<Canvas>() != null
                ? (apprBtn != null ? apprBtn : rejBtn).GetComponentInParent<Canvas>().transform
                : null;
            if (canvasTf != null)
            {
                GameObject panel = new GameObject("Approval_Popup", typeof(RectTransform), typeof(Image));
                Undo.RegisterCreatedObjectUndo(panel, "Create Approval_Popup");
                panel.transform.SetParent(canvasTf, false);
                panel.GetComponent<Image>().color = new Color(0.1f, 0.12f, 0.18f, 0.95f);
                appr = panel.GetComponent<RectTransform>();
                if (apprBtn != null) Undo.SetTransformParent(apprBtn, appr, "Move into Approval_Popup");
                if (rejBtn != null) Undo.SetTransformParent(rejBtn, appr, "Move into Approval_Popup");
                if (apprMsg != null) Undo.SetTransformParent(apprMsg, appr, "Move into Approval_Popup");
                Debug.Log("[HostUILayoutTool] Created Approval_Popup and moved the Approve/Reject objects into it. Re-assign it to HostSettingManager > Approval Panel.");
            }
        }

        if (appr != null)
        {
            Center(appr, Vector2.zero, new Vector2(600f, 280f));
            touched += Place(appr, "ApprovalMessage_Text|Approval_Message_Text", new Vector2(0, 55), new Vector2(540, 110));
            touched += Place(appr, "Approve_Button|Approval_Button", new Vector2(-125, -75), new Vector2(210, 55));
            touched += Place(appr, "Reject_Button", new Vector2(125, -75), new Vector2(210, 55));
            CenterText(appr, "ApprovalMessage_Text|Approval_Message_Text", 26f);
            appr.SetAsLastSibling();
        }

        // Popups / panels must start hidden (code opens them when needed).
        HideByName("JoinRoom_Popup");
        HideByName("Lobby_Panel");
        HideByName("Approval_Popup|Approval_Panel|ApprovalPanel");
        HideByName("HostSetting_Popup");

        EditorSceneManager.MarkAllScenesDirty();
        Debug.Log("[HostUILayoutTool] Done. Arranged " + touched + " elements. (Press Ctrl+S to save the scene.)");
    }

    // ------------------------------------------------------------------
    private static int Place(RectTransform parent, string childName, Vector2 pos, Vector2 size)
    {
        RectTransform rt = FindDeep(parent, childName);
        if (rt == null) return 0;
        Center(rt, pos, size);
        return 1;
    }

    private static void Center(RectTransform rt, Vector2 pos, Vector2 size)
    {
        Undo.RecordObject(rt, "Auto Layout Lobby UI");
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        EditorUtility.SetDirty(rt);
    }

    private static void Stretch(RectTransform rt)
    {
        Undo.RecordObject(rt, "Auto Layout Lobby UI");
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
        EditorUtility.SetDirty(rt);
    }

    /// <summary>Anchors a text to the TOP-centre of its parent (stretches horizontally), ignoring layout components.</summary>
    private static void TopBar(RectTransform parent, string name, float topOffset, float height)
    {
        RectTransform rt = FindDeep(parent, name);
        if (rt == null) return;
        Undo.RecordObject(rt, "Auto Layout Lobby UI");
        rt.anchorMin = new Vector2(0.1f, 1f);
        rt.anchorMax = new Vector2(0.9f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -topOffset);
        rt.sizeDelta = new Vector2(0f, height);
        rt.localScale = Vector3.one;

        ContentSizeFitter fit = rt.GetComponent<ContentSizeFitter>();
        if (fit != null)
        {
            Undo.RecordObject(fit, "Auto Layout Lobby UI");
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
        }

        TMP_Text t = rt.GetComponent<TMP_Text>();
        if (t != null)
        {
            Undo.RecordObject(t, "Auto Layout Lobby UI");
            t.alignment = TextAlignmentOptions.Center;
            t.fontSize = name == "LobbyTitle_Text" ? 44f : 24f;
            t.enableAutoSizing = false;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
        }
        EditorUtility.SetDirty(rt);
    }

    private static void MakeLabel(RectTransform parent, string objName, string text, float y)
    {
        RectTransform rt = FindDeep(parent, objName);
        if (rt == null)
        {
            GameObject go = new GameObject(objName, typeof(RectTransform), typeof(TextMeshProUGUI));
            Undo.RegisterCreatedObjectUndo(go, "Create label");
            go.transform.SetParent(parent, false);
            rt = go.GetComponent<RectTransform>();
        }
        Center(rt, new Vector2(0f, y), new Vector2(440f, 28f));
        TextMeshProUGUI t = rt.GetComponent<TextMeshProUGUI>();
        if (t == null) return;
        Undo.RecordObject(t, "Create label");
        t.text = text;
        t.fontSize = 20f;
        t.alignment = TextAlignmentOptions.Left;
        t.color = Color.white;
        t.raycastTarget = false;
        EditorUtility.SetDirty(t);
    }

    private static void SetPlaceholder(RectTransform parent, string inputName, string text)
    {
        RectTransform rt = FindDeep(parent, inputName);
        if (rt == null) return;
        TMP_InputField input = rt.GetComponent<TMP_InputField>();
        if (input == null || input.placeholder == null) return;
        TMP_Text ph = input.placeholder as TMP_Text;
        if (ph == null) return;
        Undo.RecordObject(ph, "Set placeholder");
        ph.text = text;
        EditorUtility.SetDirty(ph);
    }

    private static void BindRef(SerializedObject so, string field, GameObject go)
    {
        if (go == null) return;
        SerializedProperty p = so.FindProperty(field);
        if (p != null) p.objectReferenceValue = go;
    }

    private static void BindRef(SerializedObject so, string field, RectTransform rt, System.Type componentType)
    {
        if (rt == null) return;
        SerializedProperty p = so.FindProperty(field);
        if (p == null) return;
        Component c = rt.GetComponent(componentType);
        if (c != null) p.objectReferenceValue = c;
    }

    private static void SetLabel(RectTransform parent, string buttonName, string text)
    {
        RectTransform btn = FindDeep(parent, buttonName);
        if (btn == null) return;
        TMP_Text t = btn.GetComponentInChildren<TMP_Text>(true);
        if (t == null) return;
        Undo.RecordObject(t, "Set button label");
        t.text = text;
        EditorUtility.SetDirty(t);
    }

    private static void CenterText(RectTransform parent, string childName, float fontSize)
    {
        RectTransform rt = FindDeep(parent, childName);
        if (rt == null) return;
        TMP_Text t = rt.GetComponent<TMP_Text>();
        if (t == null) return;
        Undo.RecordObject(t, "Auto Layout Lobby UI");
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = fontSize;
        t.textWrappingMode = TextWrappingModes.Normal;
        EditorUtility.SetDirty(t);
    }

    private static RectTransform FindDeep(Transform parent, string name)
    {
        if (parent == null) return null;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform c = parent.GetChild(i);
            if (NameMatches(c.name, name)) return c as RectTransform;
            RectTransform r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>Finds a scene object by name even when it is inactive.</summary>
    private static RectTransform FindByName(string name)
    {
        RectTransform[] all = Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (RectTransform rt in all)
        {
            if (rt != null && NameMatches(rt.name, name) && rt.gameObject.scene.IsValid()) return rt;
        }
        return null;
    }

    /// <summary>"A|B|C" matches any of those names.</summary>
    private static bool NameMatches(string actual, string pattern)
    {
        string[] options = pattern.Split('|');
        for (int i = 0; i < options.Length; i++)
            if (actual == options[i].Trim()) return true;
        return false;
    }

    private static void HideByName(string name)
    {
        RectTransform rt = FindByName(name);
        if (rt == null || !rt.gameObject.activeSelf) return;
        Undo.RecordObject(rt.gameObject, "Hide panel");
        rt.gameObject.SetActive(false);
    }
}
#endif