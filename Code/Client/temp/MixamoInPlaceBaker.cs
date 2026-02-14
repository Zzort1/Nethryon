#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class MixamoInPlaceBaker
{
    [MenuItem("Tools/Animations/Create In-Place Copy (Flatten Hips XZ)")]
    private static void CreateInPlaceCopy()
    {
        var src = Selection.activeObject as AnimationClip;
        if (src == null)
        {
            Debug.LogError("Select an AnimationClip asset in the Project window first.");
            return; 
        }

        // Create writable copy
        var dst = new AnimationClip { name = src.name + "_InPlace" };
        EditorUtility.CopySerialized(src, dst);

        // Flatten any Transform position X/Z curves (commonly on mixamorig:Hips)
        var bindings = AnimationUtility.GetCurveBindings(src);
        foreach (var b in bindings)
        {
            if (b.type != typeof(Transform)) continue;

            // Most Mixamo forward drift is on hips
            // (Adjust if your rig uses a different bone name)
            bool isHips = b.path.EndsWith("mixamorig:Hips") || b.path.EndsWith("Hips");
            if (!isHips) continue;

            if (b.propertyName != "m_LocalPosition.x" && b.propertyName != "m_LocalPosition.z")
                continue;

            var curve = AnimationUtility.GetEditorCurve(src, b);
            if (curve == null || curve.length == 0) continue;

            float first = curve.keys[0].value;
            var keys = curve.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].value = first; // flatten to constant (no drift)
                keys[i].inTangent = 0f;
                keys[i].outTangent = 0f;
            }
            curve.keys = keys;

            AnimationUtility.SetEditorCurve(dst, b, curve);
        }

        // Also flatten Animator root motion curves if present (RootT.*)
        var floatBindings = AnimationUtility.GetCurveBindings(src);
        foreach (var b in floatBindings)
        {
            if (b.type != typeof(Animator)) continue;
            if (b.propertyName != "RootT.x" && b.propertyName != "RootT.z") continue;

            var curve = AnimationUtility.GetEditorCurve(src, b);
            if (curve == null || curve.length == 0) continue;

            float first = curve.keys[0].value;
            var keys = curve.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].value = first;
                keys[i].inTangent = 0f;
                keys[i].outTangent = 0f;
            }
            curve.keys = keys;

            AnimationUtility.SetEditorCurve(dst, b, curve);
        }

        // Save asset next to source
        var srcPath = AssetDatabase.GetAssetPath(src);
        var newPath = AssetDatabase.GenerateUniqueAssetPath(
            System.IO.Path.GetDirectoryName(srcPath) + "/" + dst.name + ".anim"
        );

        AssetDatabase.CreateAsset(dst, newPath);
        AssetDatabase.SaveAssets();

        Debug.Log($"Created in-place clip: {newPath}");
        Selection.activeObject = dst;
    }
}
#endif
