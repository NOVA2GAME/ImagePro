using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        [Serializable]
        public sealed class ResourceSample
        {
            public double Seconds;
            public int Meshes;
            public int Materials;
            public int RenderTextures;
            public int PanelTextures;
            public long RenderTextureBytes;
            public long UnityAllocatedBytes;
            public long UnityReservedBytes;
            public long ManagedUsedBytes;
        }

        [Serializable]
        public sealed class SoakResult
        {
            public string Mode;
            public int Width;
            public int Height;
            public double DurationSeconds;
            public int Cycles;
            public int VerifiedFrames;
            public double NativeMedianMs;
            public double NativeP95Ms;
            public double ReplayMedianMs;
            public double ReplayP95Ms;
            public List<ResourceSample> Samples = new();
        }

        IEnumerator ValidateSoak(RenderMode mode)
        {
            string prefix = "Soak-" + mode;
            Probe.SourceCanvas.renderMode = mode;
            Camera.main.orthographic = true;
            First.NativeReference = Second.NativeReference = false;
            First.enabled = Second.enabled = true;
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            Application.targetFrameRate = -1;
            yield return null;
            FirstText.ForceMeshUpdate();
            SecondText.ForceMeshUpdate();
            SoakResult result = new() { Mode = mode.ToString(), Width = Screen.width, Height = Screen.height };
            List<double> nativeTimes = new();
            List<double> replayTimes = new();

            // 原生对照没有逐面板模糊，只提供整帧耗时下界；不把两者差值当作独立 GPU 模糊成本。
            for (int i = 0; i < 120; i++) yield return null;
            for (int i = 0; i < 300; i++)
            {
                yield return null;
                nativeTimes.Add(Time.unscaledDeltaTime * 1000.0);
            }
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            double warmup = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < warmup) yield return null;
            WaitForEndOfFrame endOfFrame = new();
            yield return endOfFrame;
            double start = Time.realtimeSinceStartupAsDouble;
            double nextCycle = start + 2;
            double nextSample = start + 15;
            result.Samples.Add(CaptureResources(0));
            bool fresh = true;
            bool released = true;
            bool skipTiming = true;

            // 连续三分钟不主动 GC 或卸载资源。每两秒重建 B 的模糊资源；每十五秒保留一次趋势样本。
            // 对象扫描和日志造成的帧不计入耗时，但启停分配帧保留在整帧统计中。
            while (Time.realtimeSinceStartupAsDouble - start < 180)
            {
                yield return null;
                if (!skipTiming) replayTimes.Add(Time.unscaledDeltaTime * 1000.0);
                skipTiming = false;
                int before = Probe.ReplayCount;
                yield return endOfFrame;
                fresh &= Probe.SubmittedFrame == Time.frameCount && Probe.ReplayCount == before + 1
                    && First.RecordedFrame == Time.frameCount && Second.RecordedFrame == Time.frameCount;
                result.VerifiedFrames++;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextSample)
                {
                    result.Samples.Add(CaptureResources(now - start));
                    File.WriteAllText(Path.Combine(directory, prefix + "-Progress.json"), JsonUtility.ToJson(result, true));
                    Debug.Log($"{prefix}: {now - start:F0}s, {result.Cycles} cycles, {result.VerifiedFrames} frames");
                    nextSample = now + 15;
                    skipTiming = true;
                }
                if (now < nextCycle) continue;
                RenderTexture oldInput = First.Input;
                RenderTexture oldOutput = First.Output;
                First.enabled = false;
                yield return null;
                yield return endOfFrame;
                released &= !oldInput && !oldOutput && !First.Input && !First.Output;
                First.enabled = true;
                nextCycle = now + 2;
                result.Cycles++;
            }

            for (int i = 0; i < 4; i++) yield return null;
            yield return endOfFrame;
            result.DurationSeconds = Time.realtimeSinceStartupAsDouble - start;
            ResourceSample final = CaptureResources(result.DurationSeconds);
            result.Samples.Add(final);
            ResourceSample baseline = result.Samples[0];
            nativeTimes.Sort();
            replayTimes.Sort();
            result.NativeMedianMs = Percentile(nativeTimes, 0.5);
            result.NativeP95Ms = Percentile(nativeTimes, 0.95);
            result.ReplayMedianMs = Percentile(replayTimes, 0.5);
            result.ReplayP95Ms = Percentile(replayTimes, 0.95);
            report.SoakResults.Add(result);
            AddLifecycleCheck(prefix + "/CurrentFramesAndRelease", fresh && released && result.Cycles >= 60
                && result.VerifiedFrames >= 1000, $"{result.DurationSeconds:F1}s, {result.Cycles} cycles, {result.VerifiedFrames} frames");
            AddLifecycleCheck(prefix + "/StableNativeObjects", final.Meshes <= baseline.Meshes
                && final.Materials <= baseline.Materials && final.PanelTextures == baseline.PanelTextures
                && final.RenderTextures <= baseline.RenderTextures && final.RenderTextureBytes <= baseline.RenderTextureBytes,
                $"Mesh {baseline.Meshes}->{final.Meshes}; Material {baseline.Materials}->{final.Materials}; RT {baseline.RenderTextures}->{final.RenderTextures}; RT bytes {baseline.RenderTextureBytes}->{final.RenderTextureBytes}");
            File.WriteAllText(Path.Combine(directory, prefix + "-Result.json"), JsonUtility.ToJson(result, true));
            yield return CompareCase(prefix + "-AfterStress");
            Application.targetFrameRate = 60;
        }

        static double Percentile(List<double> values, double fraction)
        {
            if (values.Count == 0) return 0;
            return values[Math.Min(values.Count - 1, (int)Math.Ceiling(values.Count * fraction) - 1)];
        }

        static ResourceSample CaptureResources(double seconds)
        {
            RenderTexture[] textures = Resources.FindObjectsOfTypeAll<RenderTexture>();
            long textureBytes = 0;
            foreach (RenderTexture texture in textures) textureBytes += Profiler.GetRuntimeMemorySizeLong(texture);
            return new ResourceSample
            {
                Seconds = seconds,
                Meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length,
                Materials = Resources.FindObjectsOfTypeAll<Material>().Length,
                RenderTextures = textures.Length,
                PanelTextures = CountPanelTextures(),
                RenderTextureBytes = textureBytes,
                UnityAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong(),
                UnityReservedBytes = Profiler.GetTotalReservedMemoryLong(),
                ManagedUsedBytes = Profiler.GetMonoUsedSizeLong()
            };
        }
    }
}
