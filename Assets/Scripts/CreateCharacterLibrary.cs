#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class CreateCharacterLibrary
{
    [MenuItem("Bunkapoly/Create Character Library")]
    public static void Create()
    {
        const string folder = "Assets/Resources";
        const string path = folder + "/CharacterLibrary.asset";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "Resources");

        CharacterLibrary existing = AssetDatabase.LoadAssetAtPath<CharacterLibrary>(path);
        if (existing != null)
        {
            Selection.activeObject = existing;
            EditorGUIUtility.PingObject(existing);
            Debug.Log("[CharacterLibrary] Already exists: " + path);
            return;
        }

        CharacterLibrary lib = ScriptableObject.CreateInstance<CharacterLibrary>();
        string[] names = { "Male 1", "Male 2", "Female 1", "Female 2" };
        CharacterLibrary.Gender[] genders = { CharacterLibrary.Gender.Male, CharacterLibrary.Gender.Male, CharacterLibrary.Gender.Female, CharacterLibrary.Gender.Female };
        for (int i = 0; i < names.Length; i++)
            lib.characters.Add(new CharacterLibrary.Entry { displayName = names[i], gender = genders[i] });

        AssetDatabase.CreateAsset(lib, path);
        AssetDatabase.SaveAssets();
        Selection.activeObject = lib;
        EditorGUIUtility.PingObject(lib);
        Debug.Log("[CharacterLibrary] Created " + path + ". Drag the four character prefabs (and the Idle clip) into it.");
    }
}
#endif