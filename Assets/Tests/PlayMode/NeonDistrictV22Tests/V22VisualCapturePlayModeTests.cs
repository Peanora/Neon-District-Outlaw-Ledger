using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Models;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V22VisualCapturePlayModeTests : V22InputRoute
    {
        private readonly HashSet<string> saved = new HashSet<string>();
        private int reported;
        private float originalCaptureDelta;
        private static readonly Dictionary<string, string> ShotFiles = new Dictionary<string, string>
        {
            ["main_menu"] = "v22_shot_main_menu.png",
            ["onboarding"] = "v22_shot_onboarding.png",
            ["hud"] = "v22_shot_hud.png",
            ["tactical_map"] = "v22_shot_tactical_map.png",
            ["clear_dusk"] = "v22_shot_clear_dusk.png",
            ["neon_rainy_night"] = "v22_shot_neon_rainy_night.png",
            ["character_closeup"] = "v22_shot_player_closeup.png",
            ["combat_hit"] = "v22_shot_combat_damage.png",
            ["driving"] = "v22_shot_driving.png"
        };

        [Test]
        public void CaptureValidatesArgumentsBeforeUsingGraphics()
        {
            Assert.AreEqual("camera", Assert.Throws<ArgumentNullException>(
                () => V22RuntimeCapture.CapturePng(null, 1, 1)).ParamName);
            var root = new GameObject("CaptureValidation");
            try
            {
                var camera = root.AddComponent<Camera>();
                Assert.AreEqual("width", Assert.Throws<ArgumentOutOfRangeException>(
                    () => V22RuntimeCapture.CapturePng(camera, 0, 1)).ParamName);
                Assert.AreEqual("height", Assert.Throws<ArgumentOutOfRangeException>(
                    () => V22RuntimeCapture.CapturePng(camera, 1, -1)).ParamName);
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                    Assert.AreEqual("Graphics device required", Assert.Throws<InvalidOperationException>(
                        () => V22RuntimeCapture.CapturePng(camera, 1, 1)).Message);
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
            }
        }

        [UnityTest]
        public IEnumerator CaptureDistrictFromProductionCamera()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Graphics device required");
            saved.Clear();
            reported = 0;
            originalCaptureDelta = Time.captureDeltaTime;
            try
            {
                yield return RunRoute();
            }
            finally
            {
                Time.captureDeltaTime = originalCaptureDelta;
            }
            if (saved.Count != 9) failures.Add($"实机截图 {saved.Count}/9");
            foreach (var file in ShotFiles.Values)
                if (!saved.Contains(file)) failures.Add($"本轮未生成 {file}");
            ReportFailures("结束");
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private void ReportFailures(string stage)
        {
            while (reported < failures.Count)
                Debug.Log($"[V22采集 {stage} 帧={Time.frameCount} 图形={SystemInfo.graphicsDeviceType}] {failures[reported++]}");
        }

        protected override void Capture(string stage, Camera camera)
        {
            // Exclude synchronous readback stalls from the fire frame and final steering sequence.
            if (stage == "character_closeup" || stage == "driving") Time.captureDeltaTime = 1f / 60f;
            if (stage == "combat_hit") Time.captureDeltaTime = originalCaptureDelta;
            ReportFailures(stage);
            Texture2D decoded = null;
            string operation = "准备相机";
            try
            {
                if (!camera) throw new InvalidOperationException("生产相机已销毁或不存在");
                string file = ShotFiles[stage];
                bool combat = stage == "character_closeup" || stage == "combat_hit";
                var weather = DynamicWeatherLightingController.Instance;
                if (combat || stage == "clear_dusk" || stage == "neon_rainy_night")
                {
                    var expected = stage == "clear_dusk" ? WeatherMode.ClearDusk : WeatherMode.NeonRainyNight;
                    if (!weather || weather.IsTransitioning || weather.CurrentMode != expected)
                        failures.Add($"{stage} 天气未稳定至 {expected}");
                }
                decoded = new Texture2D(2, 2, TextureFormat.RGB24, false);
                var previous = camera.targetTexture;
                var active = RenderTexture.active;
                var srgbWrite = GL.sRGBWrite;
                var overlays = new List<(Canvas canvas, Camera original, float distance)>();
                foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                    if (canvas.isActiveAndEnabled && canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                        overlays.Add((canvas, canvas.worldCamera, canvas.planeDistance));
                byte[] png;
                string reference = "";
                try
                {
                    if (combat)
                    {
                        operation = "同帧相机对照";
                        reference = " 相机=" + Measure(decoded, V22RuntimeCapture.CaptureCameraOnly(camera, 1920, 1080));
                    }
                    operation = $"渲染 {camera.name} 叠加画布={overlays.Count}";
                    png = V22RuntimeCapture.CapturePng(camera, 1920, 1080);
                }
                finally
                {
                    if (!camera || camera.targetTexture != previous || RenderTexture.active != active ||
                        GL.sRGBWrite != srgbWrite)
                        failures.Add($"{stage} 渲染目标未恢复");
                    foreach (var savedCanvas in overlays)
                        if (!savedCanvas.canvas || savedCanvas.canvas.renderMode != RenderMode.ScreenSpaceOverlay ||
                            savedCanvas.canvas.worldCamera != savedCanvas.original ||
                            !Mathf.Approximately(savedCanvas.canvas.planeDistance, savedCanvas.distance))
                            failures.Add($"{stage} Canvas 未恢复 {savedCanvas.canvas}");
                }
                operation = $"校验 PNG 字节数={png?.Length}";
                string composite = Measure(decoded, png);
                var dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "visual-qa");
                operation = $"写入 {file}";
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, file), png);
                if (!saved.Add(file)) failures.Add($"重复截图 {stage}");
                Debug.Log($"[V22采集 帧={Time.frameCount}] {stage} -> visual-qa/{file} 字节={png.Length} " +
                    $"{camera.name}#{camera.GetEntityId()} HDR={camera.allowHDR} 色彩={QualitySettings.activeColorSpace} " +
                    $"天气={weather?.CurrentMode} 雨夜权重={weather?.RainNightBlend}{reference} 合成={composite}");
            }
            catch (Exception ex)
            {
                failures.Add($"{stage} 采集失败 [{operation}] {ex}");
            }
            finally
            {
                if (decoded) UnityEngine.Object.Destroy(decoded);
                ReportFailures(stage);
            }
        }

        private static string Measure(Texture2D decoded, byte[] png)
        {
            if (!decoded.LoadImage(png) || decoded.width != 1920 || decoded.height != 1080)
                throw new InvalidDataException("PNG 解码或尺寸错误");
            float min = 1, max = 0;
            double sum = 0;
            int samples = 0, dark = 0;
            var pixels = decoded.GetPixels32();
            for (int y = 10; y < decoded.height; y += 20)
            for (int x = 10; x < decoded.width; x += 20)
            {
                Color color = decoded.GetPixel(x, y);
                float value = color.grayscale;
                min = Mathf.Min(min, value);
                max = Mathf.Max(max, value);
                var pixel = pixels[y * decoded.width + x];
                double luma = .2126 * pixel.r + .7152 * pixel.g + .0722 * pixel.b;
                sum += luma;
                if (luma < 16) dark++;
                samples++;
            }
            if (max - min < .03f) throw new InvalidDataException($"画面亮度范围 {min}..{max}");
            return $"均亮度 {sum / samples:F1}，亮度低于16占比 {(double)dark / samples:P1}";
        }
    }
}
