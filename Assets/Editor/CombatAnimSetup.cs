using System.Collections.Generic;
using System.IO;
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
/// 6. PlayerAnim_Female3D (Female 1) and PlayerAnim_Female2 3D (Female 2) get the same states as the male one,
///    but keep their OWN blink (the male blink does not move a female face), and the Character Library is told
///    which controller each character uses in 3D.
/// Safe to run again: it updates instead of duplicating.
/// </summary>
public static class CombatAnimSetup
{
    private const string AnimFolder = "Assets/Animation/";
    private const string MaleController = "Assets/Animation/PlayerAnim_Male_3D.controller";
    private const string Female1Controller = "Assets/Animation/PlayerAnim_Female3D.controller";
    private const string Female2Controller = "Assets/Animation/PlayerAnim_Female2 3D.controller";
    private static readonly string[] Controllers = { MaleController, Female1Controller, Female2Controller };

    // fbx file, clip name, trigger name, editor position
    private static readonly (string file, string clip, string trigger, Vector3 pos)[] Attacks =
    {
        ("punch.fbx",       "punch",       "Punch",     new Vector3(420, 140, 0)),
        ("knee punch.fbx",  "knee_punch",  "KneePunch", new Vector3(420, 220, 0)),
        ("throw.fbx",       "throw",       "Throw",     new Vector3(420, 300, 0)),
        ("punch combo.fbx", "punch_combo", "PunchCombo", new Vector3(640, 140, 0)),
        ("Hit Reaction.fbx", "hit_reaction", "Hit",     new Vector3(640, 220, 0)),
        // kicks (F, F F F chain, F while running / in the air, Q) and rolls (C)
        ("Mma_Kick.fbx",       "mma_kick",       "MmaKick",    new Vector3(860, 60, 0)),
        ("Mma_Kick_1.fbx",     "mma_kick_1",     "MmaKick1",   new Vector3(860, 130, 0)),
        ("Mma_Kick_2.fbx",     "mma_kick_2",     "MmaKick2",   new Vector3(860, 200, 0)),
        ("Mma_Kick_3.fbx",     "mma_kick_3",     "MmaKick3",   new Vector3(860, 270, 0)),
        ("Flying_Kick.fbx",    "flying_kick",    "FlyingKick", new Vector3(860, 340, 0)),
        ("Drop_Kick.fbx",      "drop_kick",      "DropKick",   new Vector3(860, 410, 0)),
        ("Flip_Kick.fbx",      "flip_kick",      "FlipKick",   new Vector3(860, 480, 0)),
        ("Stand_To_Roll.fbx",  "stand_to_roll",  "Roll",       new Vector3(1080, 140, 0)),
        ("Run_To_Rolling.fbx", "run_to_rolling", "RunRoll",    new Vector3(1080, 220, 0)),
    };

    [MenuItem("Bunkapoly/Setup Combat Animations")]
    public static void Run()
    {
        int done = 0;
        foreach (var a in Attacks)
            if (ConfigureClip(AnimFolder + a.file, a.clip, false, a.trigger != "Throw")) done++;

        ConfigureClip(AnimFolder + "Idle2.fbx", null, true);   // fix idle not looping
        ConfigureClip(AnimFolder + CrouchFile, "crouch_to_stand", false, false);
        ConfigureClip(AnimFolder + KoFile, "die", false, false);   // clip "die" (Defeated.fbx already has a clip called "defeated")

        MakeFromMale(Female1Controller);
        MakeFromMale(Female2Controller);

        foreach (string cPath in Controllers)
        {
            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(cPath);
            if (ctrl == null) { Debug.LogWarning("[CombatAnimSetup] Controller not found: " + cPath); continue; }
            SetupController(ctrl);
        }
        AssignToLibrary();
        AssetDatabase.SaveAssets();
        Debug.Log("[CombatAnimSetup] Done. " + done + " attack clips configured in PlayerAnim_Male_3D, PlayerAnim_Female3D and PlayerAnim_Female2 3D.");
    }

    // ---------------- Female controllers ----------------
    /// <summary>
    /// A female controller that is still the simple idle / walk / blink one becomes a copy of PlayerAnim_Male_3D
    /// (Locomotion, jump, every attack, crouch, KO), with the female's own blink clip put back in the Blink layer.
    /// Same file, same GUID, so anything already using it keeps working. Skipped once it has a Locomotion state.
    /// </summary>
    private static void MakeFromMale(string path)
    {
        AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (ctrl == null) { Debug.LogWarning("[CombatAnimSetup] Controller not found: " + path); return; }
        if (ctrl.layers.Length > 0 && ctrl.layers[0].stateMachine.states.Any(s => s.state.name == "Locomotion")) return;   // done before
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(MaleController) == null) { Debug.LogWarning("[CombatAnimSetup] Missing " + MaleController); return; }

        // 1) keep this character's own blink (it lives inside the controller file)
        List<AnimationClip> blinks = new List<AnimationClip>();
        for (int l = 1; l < ctrl.layers.Length; l++)
            foreach (ChildAnimatorState cs in ctrl.layers[l].stateMachine.states)
                if (cs.state.motion is AnimationClip c && c.name.ToLower().Contains("blink") && !blinks.Any(b => b.name == c.name))
                {
                    AnimationClip copy = Object.Instantiate(c);
                    copy.name = c.name;
                    blinks.Add(copy);
                }
        string name = Path.GetFileNameWithoutExtension(path);

        // 2) same content as the male controller (file copy keeps the .meta, so the GUID stays)
        File.Copy(Path.GetFullPath(MaleController), Path.GetFullPath(path), true);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (ctrl == null) { Debug.LogError("[CombatAnimSetup] Could not reload " + path); return; }
        ctrl.name = name;

        // 3) out with the male blink, in with the female one
        foreach (AnimationClip old in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().ToArray())
            if (old.name.ToLower().Contains("blink")) { AssetDatabase.RemoveObjectFromAsset(old); Object.DestroyImmediate(old, true); }
        foreach (AnimationClip b in blinks) AssetDatabase.AddObjectToAsset(b, ctrl);
        if (blinks.Count > 0)
        {
            for (int l = 1; l < ctrl.layers.Length; l++)
                foreach (ChildAnimatorState cs in ctrl.layers[l].stateMachine.states)
                    if (cs.state.motion == null || cs.state.motion.name.ToLower().Contains("blink")) cs.state.motion = blinks[0];
        }
        else Debug.LogWarning("[CombatAnimSetup] " + name + " had no blink clip to keep.");

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        Debug.Log("[CombatAnimSetup] " + name + " is now a full 3D controller (kept its blink: " + (blinks.Count > 0 ? blinks[0].name : "none") + ").");
    }

    /// <summary>Character Library: which controller each character uses in the 3D brawl (Female 1 / Female 2 their own, males the male one).</summary>
    private static void AssignToLibrary()
    {
        CharacterLibrary lib = Resources.Load<CharacterLibrary>("CharacterLibrary");
        if (lib == null || lib.characters == null) return;
        RuntimeAnimatorController male = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(MaleController);
        RuntimeAnimatorController f1 = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(Female1Controller);
        RuntimeAnimatorController f2 = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(Female2Controller);
        int femaleSeen = 0;
        foreach (CharacterLibrary.Entry e in lib.characters)
        {
            if (e == null) continue;
            string n = (e.displayName ?? "").Replace(" ", "").ToLower();
            RuntimeAnimatorController want;
            if (n.Contains("female2")) want = f2;
            else if (n.Contains("female1")) want = f1;
            else if (e.gender == CharacterLibrary.Gender.Female) want = femaleSeen == 0 ? f1 : f2;
            else want = male;
            if (e.gender == CharacterLibrary.Gender.Female) femaleSeen++;
            if (e.controller3D == null && want != null) e.controller3D = want;
        }
        EditorUtility.SetDirty(lib);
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
            // kicks / rolls play at the AttackSpeed float (PlayerControl sets it: faster moves, shorter recovery)
            if (a.trigger.Contains("Kick") || a.trigger.Contains("Roll"))
            {
                EnsureFloat(ctrl, "AttackSpeed", 1f);
                st.speedParameterActive = true;
                st.speedParameter = "AttackSpeed";
            }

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
        RemoveEyesClosed(ctrl);
        RemoveAimPose(ctrl);
        SetupJumpSpeed(ctrl, sm);
        SetupCrouch(ctrl, sm, loco);
        EditorUtility.SetDirty(ctrl);
    }

    private static void EnsureFloat(AnimatorController ctrl, string name, float def)
    {
        if (ctrl.parameters.Any(p => p.name == name)) return;
        ctrl.AddParameter(name, AnimatorControllerParameterType.Float);
        AnimatorControllerParameter[] ps = ctrl.parameters;
        for (int i = 0; i < ps.Length; i++) if (ps[i].name == name) ps[i].defaultFloat = def;
        ctrl.parameters = ps;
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

    // ---------------- Aim pose: removed (aiming keeps the normal animation) ----------------
    private const string UpperBodyMaskPath = "Assets/Animation/UpperBodyMask.mask";

    /// <summary>Takes out the "AimPose" layer, its AimWeight / AimPoseTime parameters and the upper-body mask, if an older run added them.</summary>
    private static void RemoveAimPose(AnimatorController ctrl)
    {
        for (int i = ctrl.layers.Length - 1; i >= 0; i--)
            if (ctrl.layers[i].name == "AimPose") ctrl.RemoveLayer(i);
        foreach (string p in new[] { "AimWeight", "AimPoseTime" })
        {
            int pi = System.Array.FindIndex(ctrl.parameters, x => x.name == p);
            if (pi >= 0) ctrl.RemoveParameter(pi);
        }
        if (AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath) != null) AssetDatabase.DeleteAsset(UpperBodyMaskPath);
    }

    // ---------------- Eyes closed on KO: removed (the Blink layer just keeps blinking) ----------------
    /// <summary>Takes out the EyesClosed state, its clip and the "Dead" bool if an older run added them. The Blink state stays.</summary>
    private static void RemoveEyesClosed(AnimatorController ctrl)
    {
        for (int l = 1; l < ctrl.layers.Length; l++)
        {
            AnimatorStateMachine bsm = ctrl.layers[l].stateMachine;
            foreach (ChildAnimatorState cs in bsm.states.Where(s => s.state.name == "EyesClosed").ToArray())
            {
                foreach (AnimatorStateTransition t in bsm.anyStateTransitions.Where(t => t.destinationState == cs.state).ToArray()) bsm.RemoveAnyStateTransition(t);
                bsm.RemoveState(cs.state);
            }
        }
        int pi = System.Array.FindIndex(ctrl.parameters, x => x.name == "Dead");
        if (pi >= 0) ctrl.RemoveParameter(pi);
        string path = AssetDatabase.GetAssetPath(ctrl);
        foreach (AnimationClip old in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => c.name.StartsWith("EyesClosed_")).ToArray())
        { AssetDatabase.RemoveObjectFromAsset(old); Object.DestroyImmediate(old, true); }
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
