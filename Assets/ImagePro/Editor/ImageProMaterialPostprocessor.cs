using System;
using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    internal sealed class ImageProMaterialPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets,
            string[] movedFromAssetPaths, bool didDomainReload)
        {
            if (didDomainReload)
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
                    LockAsset(AssetDatabase.GUIDToAssetPath(guid));
                return;
            }

            foreach (string path in importedAssets) LockAsset(path);
            foreach (string path in movedAssets) LockAsset(path);
        }

        static void LockAsset(string path)
        {
            if (IsProjectMaterialPath(path)) LockShaderSelection(AssetDatabase.LoadAssetAtPath<Material>(path));
        }

        internal static void LockShaderSelection(Material material)
        {
            if (!material || !material.shader || material.shader.name != ImagePro.ImageProShaderName) return;

            HideFlags flags = material.hideFlags;
            if ((flags & HideFlags.NotEditable) == 0 && IsProjectMaterialPath(AssetDatabase.GetAssetPath(material)))
                material.hideFlags = flags | HideFlags.NotEditable;
        }

        static bool IsProjectMaterialPath(string path) => path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase);
    }
}
