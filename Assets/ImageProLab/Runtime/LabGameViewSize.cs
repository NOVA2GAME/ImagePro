#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;

namespace Nova.IMGPro.CompositionLab
{
    // 仅用于编辑器验收：实际改变 Game View 固定分辨率，结束时还原选择并删除本轮临时尺寸。
    sealed class LabGameViewSize : IDisposable
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        readonly EditorWindow view;
        readonly PropertyInfo selected;
        readonly object group;
        readonly int originalIndex;
        readonly int builtinCount;
        readonly int customCount;
        int added;

        public LabGameViewSize()
        {
            Assembly assembly = typeof(UnityEditor.Editor).Assembly;
            Type sizesType = assembly.GetType("UnityEditor.GameViewSizes");
            Type singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
            object sizes = singleton.GetProperty("instance").GetValue(null);
            object groupType = sizesType.GetProperty("currentGroupType", Flags).GetValue(sizes);
            group = sizesType.GetMethod("GetGroup", Flags).Invoke(sizes, new[] { groupType });
            builtinCount = (int)group.GetType().GetMethod("GetBuiltinCount", Flags).Invoke(group, null);
            customCount = (int)group.GetType().GetMethod("GetCustomCount", Flags).Invoke(group, null);
            view = EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
            selected = view.GetType().GetProperty("selectedSizeIndex", Flags);
            originalIndex = (int)selected.GetValue(view);
        }

        public void Select(int width, int height)
        {
            Assembly assembly = typeof(UnityEditor.Editor).Assembly;
            Type sizeType = assembly.GetType("UnityEditor.GameViewSize");
            Type sizeKind = assembly.GetType("UnityEditor.GameViewSizeType");
            object size = Activator.CreateInstance(sizeType, Flags, null,
                new[] { Enum.Parse(sizeKind, "FixedResolution"), (object)width, height, "Blur UI temporary validation" }, null);
            group.GetType().GetMethod("AddCustomSize", Flags).Invoke(group, new[] { size });
            selected.SetValue(view, builtinCount + customCount + added++);
            view.Repaint();
        }

        public void Dispose()
        {
            selected.SetValue(view, originalIndex);
            // RemoveCustomSize 接受包含内置尺寸的全局索引，从末尾删除避免重排影响。
            for (int i = added - 1; i >= 0; i--)
                group.GetType().GetMethod("RemoveCustomSize", Flags).Invoke(group, new object[] { builtinCount + customCount + i });
            view.Repaint();
        }
    }
}
#endif
