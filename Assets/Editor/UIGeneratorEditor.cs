using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;

[CustomEditor(typeof(GameUIManager))]
public class UIGeneratorEditor : Editor
{
    public override void OnInspectorGUI()
    {
        // 只显示默认的 Inspector 面板，不执行任何自动查找逻辑
        DrawDefaultInspector();
    }
}
#endif