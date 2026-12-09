using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Setup Combat Animations
/// 1. Sets punch / knee punch / throw FBX import (Humanoid, no loop, root baked so the character does not slide).
/// 2. Turns Loop Time ON for Idle2 (idle was freezing after one play).
/// 3. Adds Punch / KneePunch / Throw triggers + states to PlayerAnim_Male_3D (Any State -> attack -> back to Locomotion).
/// 5. Adds a "defeated" state (Defeated.fbx) used when a player is knocked out in the brawl.
/// 4. Adds Crouching (bool) + CrouchTime (float) and a "crouch" state that plays Crouch_To_Stand driven by CrouchTime.
/// Safe to run again: it updates instead of duplicating.
/// </summary>
public static class CombatAnimSetup
{
    private const string AnimFolder = "Assets/Animation/";
    private static readonly string[] Controllers = { "Assets/Animation/PlayerAnim_Male_3D.controller" };

    // fbx file, clip name, trigger name, editor position
    private static readonly (string file, string clip, string trigger, Vector3 pos)[] Attacks =
    {
        ("punch.fbx",       "punch",       "Punch",     new Vector3(420, 140, 0)),
        ("knee punch.fbx",  "knee_punch",  "KneePunch", new Vector3(420, 220, 0)),
        ("throw.fbx",       "throw",       "Throw",     new Vector3(420, 300, 0)),
        ("punch combo.fbx", "punch_combo", "PunchCombo", new Vector3(640, 140, 0)),
        ("Hit Reaction.fbx", "hit_reaction", "Hit",     new Vector3(640, 220, 0)),
    };

    [MenuItem("Bunkapoly/Setup Combat Animations")]
    public static void Run()
    {
        int done = 0;
        foreach (var a in Attacks)
            if (ConfigureClip(AnimFolder + a.file, a.clip, false, a.trigger != "Throw")) done++;

        ConfigureClip(AnimFolder + "Idle2.fbx", null, true);   // fix idle not looping
        ConfigureClip(AnimFolder + CrouchFile, "crouch_to_stand", false, false);
        ConfigureClip(AnimFolder + KoFile, "defeated", false, false);

        foreach (string cPath in Controllers)
        {
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(cPath);
            if (ctrl == null) { Debug.LogWarning("[CombatAnimSetup] Controller not found: " + cPath); continue; }
            SetupController(ctrl);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[CombatAnimSetup] Done. " + done + " attack clips configured. Check the Animator window of PlayerAnim_Male_3D.");
    }

    /// <summary>clipName null = keep existing names (only change loop).</summary>
    /// <param name="rootMotionXZ">true = the forward / sideways step is NOT baked into the pose, so PlayerControl can move the character with it
    /// (otherwise the body snaps back to where it started when the clip ends).</param>
    private static bool ConfigureClip(string path, string clipName, bool loop, bool rootMotionXZ = false)
    {
        ModelImporter imp = AssetImporter.GetAtPath(path) as ModelImporter;
        if (imp == null) { Debug.LogWarning("[CombatAnimSetup] Missing FBX: " + path); return false; }

        bool reimport = false;
        if (imp.animationType != ModelImporterAnimationType.Human)
        {
            imp.animationType = ModelImporterAnimationType.Human;
            imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            reimport = true;
        }
        if (!imp.importAnimation) { imp.importAnimation = true; reimport = true; }
        if (reimport) imp.SaveAndReimport();

        ModelImporterClipAnimation[] clips = imp.clipAnimations;
        if (clips == null || clips.Length == 0) clips = imp.defaultClipAnimations;
        if (clips == null || clips.Length == 0) { Debug.LogWarning("[CombatAnimSetup] No animation in " + path); return false; }

        for (int i = 0; i < clips.Length; i++)
        {
            ModelImporterClipAnimation c = clips[i];
            c.loopTime = loop;
            c.loopPose = loop;
            if (clipName != null)
            {
                c.name = clips.Length == 1 ? clipName : clipName + "_" + i;
                // Bake root into pose: the attack plays in place, CharacterController keeps control of position/rotation.
                c.lockRootRotation = true;
                c.lockRootHeightY = true;
                c.lockRootPositionXZ = !rootMotionXZ;
                c.keepOriginalOrientation = true;
                c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = true;
                c.heightFromFeet = false;
            }
            clips[i] = c;
        }
        imp.clipAnimations = clips;
        imp.SaveAndReimport();
        return true;
    }

    private static AnimationClip LoadClip(string path)
    {
        return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }

    private static void SetupController(AnimatorController ctrl)
    {
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState loco = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Locomotion") ?? sm.defaultState;
        if (loco == null) { Debug.LogWarning("[CombatAnimSetup] No Locomotion state in " + ctrl.name); return; }

        foreach (var a in Attacks)
        {
            AnimationClip clip = LoadClip(AnimFolder + a.file);
            if (clip == null) { Debug.LogWarning("[CombatAnimSetup] No clip in " + a.file); continue; }

            if (!ctrl.parameters.Any(p => p.name == a.trigger))
                ctrl.AddParameter(a.trigger, AnimatorControllerParameterType.Trigger);

            AnimatorState st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == a.clip);
            if (st == null) st = sm.AddState(a.clip, a.pos);
            st.motion = clip;
            st.writeDefaultValues = true;

            // Any State -> attack (remove old ones first so running again never duplicates)
            foreach (AnimatorStateTransition t in sm.anyStateTransitions.Where(t => t.destinationState == st).ToArray())
                sm.RemoveAnyStateTransition(t);
            AnimatorStateTransition enter = sm.AddAnyStateTransition(st);
            enter.AddCondition(AnimatorConditionMode.If, 0f, a.trigger);
            enter.hasExitTime = false;
            enter.duration = 0.06f;
            enter.hasFixedDuration = true;
            enter.canTransitionToSelf = false;

            // attack -> Locomotion when it finishes
            foreach (AnimatorStateTransition t in st.transitions.ToArray()) st.RemoveTransition(t);
            AnimatorStateTransition back = st.AddTransition(loco);
            back.hasExitTime = true;
            back.exitTime = 0.85f;
            back.duration = 0.15f;
            back.hasFixedDuration = true;
        }
        SetupComboEnd(ctrl, sm, loco);
        SetupKnockedOut(sm);
        SetupJumpSpeed(ctrl, sm);
        SetupCrouch(ctrl, sm, loco);
        EditorUtility.SetDirty(ctrl);
    }

    /// <summary>ComboEnd trigger: stops the punch combo early (when the player stops clicking).</summary>
    private static void SetupComboEnd(AnimatorController ctrl, AnimatorStateMachine sm, AnimatorState loco)
    {
        AnimatorState combo = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "punch_combo");
        if (combo == null) return;
        if (!ctrl.parameters.Any(p => p.name == "ComboEnd"))
            ctrl.AddParameter("ComboEnd", AnimatorControllerParameterType.Trigger);
        AnimatorStateTransition stop = combo.AddTransition(loco);
        stop.AddCondition(AnimatorConditionMode.If, 0f, "ComboEnd");
        stop.hasExitTime = false;
        stop.duration = 0.2f;
        stop.hasFixedDuration = true;
    }

    /// <summary>JumpSpeed float (default 1) multiplies the jump state's speed, so PlayerControl can fit the clip to the real air time.</summary>
    private static void SetupJumpSpeed(AnimatorController ctrl, AnimatorStateMachine sm)
    {
        AnimatorState jump = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "jump");
        if (jump == null) return;
        if (!ctrl.parameters.Any(p => p.name == "JumpSpeed"))
        {
            ctrl.AddParameter("JumpSpeed", AnimatorControllerParameterType.Float);
            AnimatorControllerParameter[] ps = ctrl.parameters;
            for (int i = 0; i < ps.Length; i++) if (ps[i].name == "JumpSpeed") ps[i].defaultFloat = 1f;
            ctrl.parameters = ps;
        }
        jump.speedParameterActive = true;
        jump.speedParameter = "JumpSpeed";
    }

    // ---------------- Knocked out (multiplayer brawl) ----------------
    private const string KoFile = "Dying Backwards.fbx";   // state stays named "defeated" so nothing else has to change

    /// <summary>"defeated" state: played by BrawlPlayer (CrossFade by name) when Health reaches 0. No way out - the round is over for that player.</summary>
    private static void SetupKnockedOut(AnimatorStateMachine sm)
    {
        AnimationClip clip = LoadClip(AnimFolder + KoFile);
        if (clip == null) { Debug.LogWarning("[CombatAnimSetup] No clip in " + KoFile + " - knocked-out players will just stand still."); return; }
        AnimatorState st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "defeated");
        if (st == null) st = sm.AddState("defeated", new Vector3(640, 380, 0));
        st.motion = clip;
        st.writeDefaultValues = true;
        foreach (AnimatorStateTransition t in st.transitions.ToArray()) st.RemoveTransition(t);
    }

    // ---------------- Crouch ----------------
    private const string CrouchFile = "Crouch_To_Stand.fbx";

    /// <summary>
    /// "crouch" state plays Crouch_To_Stand with its time driven by the CrouchTime float (0 = fully crouched, 1 = standing),
    /// so PlayerControl can play it backwards (crouch down), hold it, and forwards (stand up).
    /// </summary>
    private static void SetupCrouch(AnimatorController ctrl, AnimatorStateMachine sm, AnimatorState loco)
    {
        AnimationClip clip = LoadClip(AnimFolder + CrouchFile);
        if (clip == null) { Debug.LogWarning("[CombatAnimSetup] No clip in " + CrouchFile); return; }

        if (!ctrl.parameters.Any(p => p.name == "Crouching")) ctrl.AddParameter("Crouching", AnimatorControllerParameterType.Bool);
        if (!ctrl.parameters.Any(p => p.name == "CrouchTime"))
        {
            ctrl.AddParameter("CrouchTime", AnimatorControllerParameterType.Float);
            AnimatorControllerParameter[] ps = ctrl.parameters;
            for (int i = 0; i < ps.Length; i++) if (ps[i].name == "CrouchTime") ps[i].defaultFloat = 1f;
            ctrl.parameters = ps;
        }

        AnimatorState st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "crouch");
        if (st == null) st = sm.AddState("crouch", new Vector3(420, 380, 0));
        st.motion = clip;
        st.writeDefaultValues = true;
        st.timeParameterActive = true;
        st.timeParameter = "CrouchTime";

        foreach (AnimatorStateTransition t in sm.anyStateTransitions.Where(t => t.destinationState == st).ToArray())
            sm.RemoveAnyStateTransition(t);
        AnimatorStateTransition enter = sm.AddAnyStateTransition(st);
        enter.AddCondition(AnimatorConditionMode.If, 0f, "Crouching");
        enter.hasExitTime = false;
        enter.duration = 0.12f;
        enter.hasFixedDuration = true;
        enter.canTransitionToSelf = false;

        foreach (AnimatorStateTransition t in st.transitions.ToArray()) st.RemoveTransition(t);
        AnimatorStateTransition back = st.AddTransition(loco);
        back.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouching");
        back.hasExitTime = false;
        back.duration = 0.15f;
        back.hasFixedDuration = true;
    }
}
