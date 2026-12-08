#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Replace Player Models.
/// Puts the new character models (Male1, Female1, Female2, Male2) under the old pawns (player, player 1, player 2, player 3):
///   - the old pawn keeps its PlayerController and everything else (nothing else in the game needs changing)
///   - its old picture is switched off (not deleted), its Animator Controller is given to the new model
///   - the new model gets the same height as the old one, and stands at the pawn's feet
/// Undo with Ctrl+Z. Open the scene first (Japan, then China).
/// </summary>
public static class ReplacePlayerModels
{
    // old pawn name -> new model name. Change here if your names are different.
    private static readonly string[] OldNames = { "player", "player 1", "player 2", "player 3" };
    private static readonly string[] NewNames = { "Male1", "Female1", "Female2", "Male2" };

    [MenuItem("Bunkapoly/Replace Player Models")]
    public static void Run()
    {
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Replace player models");
        int group = Undo.GetCurrentGroup();

        var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        int done = 0;

        for (int i = 0; i < OldNames.Length; i++)
        {
            Transform oldT = null, modelT = null;
            foreach (Transform t in all)
            {
                if (oldT == null && string.Equals(t.name.Trim(), OldNames[i], System.StringComparison.OrdinalIgnoreCase) && t.GetComponent<PlayerController>() != null) oldT = t;
                if (modelT == null && t.name == NewNames[i] && t.GetComponentInParent<PlayerController>() == null && t.GetComponentInChildren<Animator>(true) != null) modelT = t;
            }
            if (oldT == null) { Debug.LogWarning("[ReplaceModels] Pawn '" + OldNames[i] + "' (with PlayerController) not found - skipped."); continue; }
            if (modelT == null) { Debug.LogWarning("[ReplaceModels] Model '" + NewNames[i] + "' not found in the scene (or already inside a pawn) - skipped '" + OldNames[i] + "'."); continue; }

            // 1) size and Animator Controller of the old pawn
            var oldRends = new List<Renderer>();
            Bounds ob = new Bounds(); bool hasOld = false;
            foreach (Renderer r in oldT.GetComponentsInChildren<Renderer>(false))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r.name == "ColorRing" || !r.enabled) continue;
                oldRends.Add(r);
                if (!hasOld) { ob = r.bounds; hasOld = true; } else ob.Encapsulate(r.bounds);
            }
            Animator oldAnim = oldT.GetComponentInChildren<Animator>(true);
            RuntimeAnimatorController ctrl = oldAnim != null ? oldAnim.runtimeAnimatorController : null;

            // 2) switch the old picture off, remove the old Animator (PlayerController would otherwise pick it)
            foreach (Renderer r in oldRends) { Undo.RecordObject(r, "Hide old pawn"); r.enabled = false; }
            if (oldAnim != null)
            {
                try { Undo.DestroyObjectImmediate(oldAnim); }
                catch { Undo.RecordObject(oldAnim, "Disable old Animator"); oldAnim.enabled = false; Debug.LogWarning("[ReplaceModels] Could not remove the old Animator of '" + oldT.name + "', only disabled it. Remove it by hand (right click > Remove Component)."); }
            }

            // 3) put the new model under the pawn
            Undo.SetTransformParent(modelT, oldT, "Put model under pawn");
            Undo.RecordObject(modelT, "Place model");
            modelT.localPosition = Vector3.zero;
            modelT.localRotation = Quaternion.identity;

            // 4) same height as the old pawn
            Bounds nb = new Bounds(); bool hasNew = false;
            foreach (Renderer r in modelT.GetComponentsInChildren<Renderer>(false))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                if (!hasNew) { nb = r.bounds; hasNew = true; } else nb.Encapsulate(r.bounds);
            }
            if (hasOld && hasNew && nb.size.y > 0.0001f && ob.size.y > 0.0001f)
            {
                float k = ob.size.y / nb.size.y;
                modelT.localScale = modelT.localScale * k;
            }
            else Debug.LogWarning("[ReplaceModels] '" + oldT.name + "': could not match the size, the model keeps its own size. Set Scale by hand.");

            // 5) Animator of the new model
            Animator na = modelT.GetComponentInChildren<Animator>(true);
            if (na != null)
            {
                Undo.RecordObject(na, "Animator");
                if (ctrl != null) na.runtimeAnimatorController = ctrl;
                else Debug.LogWarning("[ReplaceModels] '" + oldT.name + "' had no Animator Controller to copy - drag your IsWalking controller onto the Animator of '" + modelT.name + "' by hand.");
                na.applyRootMotion = false;
            }

            var pc = oldT.GetComponent<PlayerController>();
            if (pc != null) { Undo.RecordObject(pc, "PlayerController"); pc.playerMeshRenderer = null; EditorUtility.SetDirty(pc); }

            Debug.Log("[ReplaceModels] '" + oldT.name + "'  <-  '" + modelT.name + "'   (old height " + (hasOld ? ob.size.y.ToString("0.000") : "?") + ", controller " + (ctrl != null ? ctrl.name : "none") + ")");
            done++;
        }

        Undo.CollapseUndoOperations(group);
        if (done > 0) EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[ReplaceModels] Done: " + done + " of " + OldNames.Length + " pawns. Save the scene (Ctrl+S).");
    }
}
#endif