using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CameraLayerCompositionValidation
    {
        public static void Run()
        {
            Shader shader = Shader.Find(ShaderNames.CameraLayerComposition);
            Shader uiShader = Shader.Find(ShaderNames.CompositionUI);
            if (!shader || !uiShader || !shader.isSupported || !uiShader.isSupported)
                throw new InvalidOperationException("相机合成 Shader 不可用。");

            Material material = new(shader);
            Material uiMaterial = new(uiShader);
            RenderTexture previousTarget = RenderTexture.active;
            RenderTexture source = new(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture background = new(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture coverage = new(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture result = new(8, 8, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Texture2D readback = new(1, 1, TextureFormat.RGBAFloat, false, true);
            Mesh quad = new()
            {
                vertices = new[] { new Vector3(-1, -1), new Vector3(-1, 1), new Vector3(1, 1), new Vector3(1, -1) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                colors = new[] { new Color(1, 1, 1, 0.5f), new Color(1, 1, 1, 0.5f), new Color(1, 1, 1, 0.5f), new Color(1, 1, 1, 0.5f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            CommandBuffer commands = new() { name = "Camera composition formula validation" };
            bool asynchronous = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                source.Create();
                background.Create();
                coverage.Create();
                result.Create();
                material.SetTexture("_CameraLayerCoverage", coverage);
                material.SetTexture("_CameraLayerBackground", background);
                material.SetFloat("_CameraLayerHasBackground", 1);
                material.SetVector("_CameraLayerViewport", new Vector4(0, 0, 1, 1));

                // 两张半透明白图的颜色贡献与覆盖率均应为 0.75。
                commands.SetRenderTarget(coverage);
                commands.ClearRenderTarget(false, true, Color.clear);
                commands.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                commands.DrawMesh(quad, Matrix4x4.identity, uiMaterial);
                commands.DrawMesh(quad, Matrix4x4.identity, uiMaterial);
                Graphics.ExecuteCommandBuffer(commands);
                Check(coverage, readback, new Color(0.75f, 0.75f, 0.75f, 0.75f), "两层 UI 覆盖率");

                Fill(source, new Color(0.4f, 0.2f, 0.1f, 1));
                Graphics.Blit(source, result, material, 0);
                Check(result, readback, new Color(0.4f, 0.2f, 0.1f, 0.75f), "后处理 Alpha 恢复");

                Fill(background, new Color(0.2f, 0.4f, 0.8f, 1));
                Graphics.Blit(source, result, material, 1);
                Check(result, readback, new Color(0.45f, 0.3f, 0.3f, 1), "前序背景混合");

                Fill(coverage, Color.clear);
                Fill(source, new Color(0.3f, 0, 0.1f, 1));
                Graphics.Blit(source, result, material, 1);
                Check(result, readback, new Color(0.5f, 0.4f, 0.9f, 1), "零覆盖率发光贡献");

                material.SetFloat("_CameraLayerHasBackground", 0);
                Graphics.Blit(source, result, material, 1);
                Check(result, readback, new Color(0.3f, 0, 0.1f, 0), "首个合成 Base 无前序");

                Fill(source, new Color(0.2f, 0.1f, 0.05f, 0.5f));
                Graphics.Blit(source, result, material, 2);
                Check(result, readback, new Color(0.3f, 0.3f, 0.45f, 1), "模糊完整背景");
                Debug.Log("相机图层 Shader 检查通过：6/6。此检查不覆盖 URP 相机调度、实际 Bloom 和画面方向。");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asynchronous;
                RenderTexture.active = previousTarget;
                commands.Release();
                foreach (RenderTexture texture in new[] { source, background, coverage, result })
                {
                    texture.Release();
                    Object.DestroyImmediate(texture);
                }
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(uiMaterial);
                Object.DestroyImmediate(quad);
            }
        }

        static void Fill(RenderTexture target, Color color)
        {
            RenderTexture.active = target;
            GL.Clear(false, true, color);
        }

        static void Check(RenderTexture target, Texture2D readback, Color expected, string name)
        {
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(4, 4, 1, 1), 0, 0);
            readback.Apply();
            Color actual = readback.GetPixel(0, 0);
            for (int channel = 0; channel < 4; channel++)
                if (Mathf.Abs(actual[channel] - expected[channel]) > 0.003f)
                    throw new InvalidOperationException($"{name}：预期 {expected}，实际 {actual}。");
        }
    }
}
