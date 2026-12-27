using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Models;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class DynamicWeatherVisualPlayModeTests
    {
        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();
        }

        [UnityTest]
        public IEnumerator WeatherTransition_ClearDuskToNeonRainyNight_UpdatesLightingSkyboxNeonRainWetnessAudioAndScreenshots()
        {
            var failures = new List<string>();

            var catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            if (catalog == null)
            {
                failures.Add("RealisticAssetCatalog.LoadOrCreateRuntime() returned null.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            if (catalog.duskHdriTexture == null) failures.Add("Catalog missing duskHdriTexture.");
            if (catalog.nightHdriTexture == null) failures.Add("Catalog missing nightHdriTexture.");
            if (catalog.urpParticlesUnlitShader == null) failures.Add("Catalog missing urpParticlesUnlitShader.");
            if (catalog.urpParticlesUnlitTemplateMaterial == null) failures.Add("Catalog missing urpParticlesUnlitTemplateMaterial.");
            if (catalog.rainAmbienceClip == null) failures.Add("Catalog missing rainAmbienceClip.");

            var world = NeonDistrictWorldBuilder.BuildWorld(catalog, destroyExisting: true);
            if (world == null || world.WorldRoot == null)
            {
                failures.Add("NeonDistrictWorldBuilder.BuildWorld returned null world.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }
            _createdObjects.Add(world.WorldRoot);

            var controller = world.WeatherController;
            if (controller == null)
            {
                failures.Add("WorldBuildResult.WeatherController is null after BuildWorld.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            Camera cam = EnsureTestCamera();
            Vector3 viewPos = new Vector3(0f, 3.6f, -18f);
            Quaternion viewRot = Quaternion.LookRotation((new Vector3(12f, 3.0f, 16f) - viewPos).normalized, Vector3.up);
            cam.transform.SetPositionAndRotation(viewPos, viewRot);

            yield return null;

            // 1. Validate ClearDusk baseline state
            if (controller.CurrentMode != WeatherMode.ClearDusk)
            {
                failures.Add($"Expected initial CurrentMode=ClearDusk, got {controller.CurrentMode}.");
            }
            if (controller.RegisteredNeonMaterialCount < 2)
            {
                failures.Add($"Expected >=2 registered neon materials, got {controller.RegisteredNeonMaterialCount}.");
            }
            if (controller.RegisteredStreetlightCount < 8)
            {
                failures.Add($"Expected >=8 registered streetlights, got {controller.RegisteredStreetlightCount}.");
            }
            if (controller.RegisteredRoadMaterialCount < 1)
            {
                failures.Add($"Expected >=1 registered road material, got {controller.RegisteredRoadMaterialCount}.");
            }

            float duskSunIntensity = controller.DirectionalLight != null ? controller.DirectionalLight.intensity : -1f;
            float duskRoadSmoothness = world.AsphaltMaterial != null && world.AsphaltMaterial.HasProperty("_Smoothness")
                ? world.AsphaltMaterial.GetFloat("_Smoothness")
                : -1f;
            float duskNeonLuminance = MeasureMaxEmissionLuminance(world.NeonEmissiveMaterials);
            float duskStreetlightIntensity = world.StreetLights.Count > 0 && world.StreetLights[0] != null
                ? world.StreetLights[0].intensity
                : -1f;
            float duskRainRate = controller.RainParticleSystem != null
                ? controller.RainParticleSystem.emission.rateOverTime.constant
                : -1f;
            float duskRainVol = controller.RainAmbienceSource != null ? controller.RainAmbienceSource.volume : -1f;
            Texture duskSkyTex = controller.ActiveSkyboxMaterial != null ? controller.ActiveSkyboxMaterial.GetTexture("_MainTex") : null;

            if (duskSunIntensity < 0.8f) failures.Add($"ClearDusk sun intensity too low: {duskSunIntensity:F2}");
            if (duskRoadSmoothness < 0f || duskRoadSmoothness > 0.40f) failures.Add($"ClearDusk asphalt smoothness out of dry range: {duskRoadSmoothness:F2}");
            if (duskRainRate > 1f) failures.Add($"ClearDusk rain particle rate should be ~0, got {duskRainRate:F1}");
            if (duskRainVol > 0.05f) failures.Add($"ClearDusk rain audio volume should be ~0, got {duskRainVol:F2}");
            if (catalog.duskHdriTexture != null && !ReferenceEquals(duskSkyTex, catalog.duskHdriTexture))
            {
                failures.Add("ClearDusk skybox _MainTex does not match catalog.duskHdriTexture.");
            }

            var duskShot = CaptureViewStats(cam, "weather_clear_dusk", failures);

            // 2. Trigger smooth transition to NeonRainyNight and verify intermediate interpolation
            var receivedEvents = new List<WeatherMode>();
            controller.OnWeatherChanged += mode => receivedEvents.Add(mode);
            controller.SetWeather(WeatherMode.NeonRainyNight, transitionDurationSeconds: 0.4f);

            if (!controller.IsTransitioning)
            {
                failures.Add("Controller should report IsTransitioning=true immediately after smooth SetWeather.");
            }

            controller.AdvanceTransition(0.18f);
            float midBlend = controller.RainNightBlend;
            if (midBlend <= 0.05f || midBlend >= 0.95f)
            {
                failures.Add($"Expected mid-transition RainNightBlend in (0.05, 0.95), got {midBlend:F3}.");
            }

            // Finish transition and let rain particles spawn & camera anchor sync
            controller.AdvanceTransition(0.35f);
            yield return null;
            if (controller.RainParticleSystem != null)
            {
                controller.RainParticleSystem.Simulate(0.35f, withChildren: true, restart: false);
                controller.RainParticleSystem.Play();
            }
            yield return null;

            // 3. Validate NeonRainyNight settled state
            if (controller.IsTransitioning)
            {
                failures.Add("Controller should finish transitioning after full duration.");
            }
            if (controller.CurrentMode != WeatherMode.NeonRainyNight)
            {
                failures.Add($"Expected CurrentMode=NeonRainyNight, got {controller.CurrentMode}.");
            }
            if (!receivedEvents.Contains(WeatherMode.NeonRainyNight))
            {
                failures.Add("OnWeatherChanged did not fire with WeatherMode.NeonRainyNight.");
            }

            float nightSunIntensity = controller.DirectionalLight != null ? controller.DirectionalLight.intensity : -1f;
            float nightRoadSmoothness = world.AsphaltMaterial != null && world.AsphaltMaterial.HasProperty("_Smoothness")
                ? world.AsphaltMaterial.GetFloat("_Smoothness")
                : -1f;
            float nightNeonLuminance = MeasureMaxEmissionLuminance(world.NeonEmissiveMaterials);
            float nightStreetlightIntensity = world.StreetLights.Count > 0 && world.StreetLights[0] != null
                ? world.StreetLights[0].intensity
                : -1f;
            float nightRainRate = controller.RainParticleSystem != null
                ? controller.RainParticleSystem.emission.rateOverTime.constant
                : -1f;
            float nightRainVol = controller.RainAmbienceSource != null ? controller.RainAmbienceSource.volume : -1f;
            Texture nightSkyTex = controller.ActiveSkyboxMaterial != null ? controller.ActiveSkyboxMaterial.GetTexture("_MainTex") : null;

            if (nightSunIntensity >= duskSunIntensity)
            {
                failures.Add($"Expected NeonRainyNight sun intensity ({nightSunIntensity:F2}) < ClearDusk ({duskSunIntensity:F2}).");
            }
            if (nightRoadSmoothness < 0.78f || nightRoadSmoothness <= duskRoadSmoothness)
            {
                failures.Add($"Expected NeonRainyNight wet asphalt smoothness >= 0.78 and > dusk ({duskRoadSmoothness:F2}), got {nightRoadSmoothness:F2}.");
            }
            if (nightNeonLuminance <= duskNeonLuminance * 1.5f)
            {
                failures.Add($"Expected NeonRainyNight neon emission ({nightNeonLuminance:F2}) to be boosted >1.5x over dusk ({duskNeonLuminance:F2}).");
            }
            if (nightStreetlightIntensity <= duskStreetlightIntensity * 1.5f)
            {
                failures.Add($"Expected NeonRainyNight streetlight intensity ({nightStreetlightIntensity:F2}) > 1.5x dusk ({duskStreetlightIntensity:F2}).");
            }
            if (nightRainRate < 400f)
            {
                failures.Add($"Expected NeonRainyNight rain particle emission rate >= 400, got {nightRainRate:F1}.");
            }
            if (controller.RainParticleSystem == null || !controller.RainParticleSystem.isPlaying)
            {
                failures.Add("RainParticleSystem should be playing during NeonRainyNight.");
            }
            if (nightRainVol < 0.45f)
            {
                failures.Add($"Expected NeonRainyNight rain ambience volume >= 0.45, got {nightRainVol:F2}.");
            }
            if (catalog.nightHdriTexture != null && !ReferenceEquals(nightSkyTex, catalog.nightHdriTexture))
            {
                failures.Add("NeonRainyNight skybox _MainTex does not match catalog.nightHdriTexture.");
            }
            if (controller.RainAnchor != null)
            {
                float horizDist = Vector2.Distance(
                    new Vector2(controller.RainAnchor.position.x, controller.RainAnchor.position.z),
                    new Vector2(cam.transform.position.x, cam.transform.position.z));
                if (horizDist > 1.5f)
                {
                    failures.Add($"RainAnchor did not follow main camera horizontally: dist={horizDist:F2}m.");
                }
            }

            // 4. Capture NeonRainyNight screenshot and verify measurable visual contrast vs ClearDusk
            var nightShot = CaptureViewStats(cam, "weather_neon_rainy_night", failures);
            if (duskShot.Pixels != null && nightShot.Pixels != null && duskShot.Pixels.Length == nightShot.Pixels.Length)
            {
                double meanAbsDiff = ComputeMeanAbsPixelDiff(duskShot.Pixels, nightShot.Pixels);
                if (meanAbsDiff < 0.03)
                {
                    failures.Add($"ClearDusk vs NeonRainyNight screenshots lack measurable visual contrast: meanAbsDiff={meanAbsDiff:F4}.");
                }
            }

            Assert.IsEmpty(failures, "Dynamic weather visual PlayMode checks failed:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator WeatherTransition_MidTransitionInterruption_ReversesSmoothlyWithoutSnapping()
        {
            var failures = new List<string>();
            var catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            var world = NeonDistrictWorldBuilder.BuildWorld(catalog, destroyExisting: true);
            _createdObjects.Add(world.WorldRoot);

            var controller = world.WeatherController;
            Assert.IsNotNull(controller, "WeatherController must be mounted on built world.");

            yield return null;

            controller.SetWeather(WeatherMode.NeonRainyNight, transitionDurationSeconds: 1.0f);
            controller.AdvanceTransition(0.45f);
            float blendBeforeInterrupt = controller.RainNightBlend;

            if (blendBeforeInterrupt <= 0.15f || blendBeforeInterrupt >= 0.85f)
            {
                failures.Add($"Expected mid-transition blend in (0.15, 0.85), got {blendBeforeInterrupt:F3}.");
            }

            // Interrupt back to ClearDusk mid-flight
            controller.SetWeather(WeatherMode.ClearDusk, transitionDurationSeconds: 0.8f);
            float blendRightAfterInterrupt = controller.RainNightBlend;

            if (!controller.IsTransitioning)
            {
                failures.Add("Interrupted transition should remain IsTransitioning=true.");
            }
            if (Mathf.Abs(blendRightAfterInterrupt - blendBeforeInterrupt) > 0.02f)
            {
                failures.Add($"Interrupting transition snapped blend from {blendBeforeInterrupt:F3} to {blendRightAfterInterrupt:F3}.");
            }

            controller.AdvanceTransition(1.0f);
            if (controller.IsTransitioning)
            {
                failures.Add("Interrupted reverse transition should complete after 1.0s.");
            }
            if (controller.CurrentMode != WeatherMode.ClearDusk || controller.RainNightBlend > 0.01f)
            {
                failures.Add($"Expected settled ClearDusk (blend=0), got mode={controller.CurrentMode}, blend={controller.RainNightBlend:F3}.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private Camera EnsureTestCamera()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("WeatherTest_MainCamera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
                _createdObjects.Add(go);
            }
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = 450f;
            return cam;
        }

        private static float MeasureMaxEmissionLuminance(List<Material> materials)
        {
            float maxLum = 0f;
            if (materials == null) return maxLum;
            for (int i = 0; i < materials.Count; i++)
            {
                var mat = materials[i];
                if (mat == null || !mat.HasProperty("_EmissionColor")) continue;
                Color c = mat.GetColor("_EmissionColor");
                float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                if (lum > maxLum) maxLum = lum;
            }
            return maxLum;
        }

        private struct ShotStats
        {
            public double MeanLum;
            public double StdDev;
            public Color32[] Pixels;
        }

        private static ShotStats CaptureViewStats(Camera cam, string label, List<string> failures)
        {
            const int width = 320;
            const int height = 180;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var stats = new ShotStats();

            try
            {
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                Color32[] pixels = tex.GetPixels32();
                stats.Pixels = pixels;

                double sumLum = 0;
                double sumSq = 0;
                int count = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    double lum = (0.2126 * pixels[i].r + 0.7152 * pixels[i].g + 0.0722 * pixels[i].b) / 255.0;
                    sumLum += lum;
                    sumSq += lum * lum;
                    count++;
                }

                stats.MeanLum = count > 0 ? sumLum / count : 0;
                double variance = count > 0 ? Math.Max(0, (sumSq / count) - (stats.MeanLum * stats.MeanLum)) : 0;
                stats.StdDev = Math.Sqrt(variance);

                if (stats.MeanLum < 0.025)
                {
                    failures.Add($"Screenshot [{label}] appears blank/black: meanLum={stats.MeanLum:F4}, stdDev={stats.StdDev:F4}.");
                }
                else if (stats.StdDev < 0.015)
                {
                    failures.Add($"Screenshot [{label}] appears flat/solid: meanLum={stats.MeanLum:F4}, stdDev={stats.StdDev:F4}.");
                }

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string outDir = Path.Combine(projectRoot, "visual-qa");
                Directory.CreateDirectory(outDir);
                File.WriteAllBytes(Path.Combine(outDir, label + ".png"), tex.EncodeToPNG());
            }
            catch (Exception ex)
            {
                failures.Add($"Screenshot [{label}] threw exception: {ex.Message}");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(tex);
            }

            return stats;
        }

        private static double ComputeMeanAbsPixelDiff(Color32[] a, Color32[] b)
        {
            double sum = 0;
            int count = 0;
            for (int i = 0; i < a.Length; i += 4)
            {
                sum += (Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b)) / (3.0 * 255.0);
                count++;
            }
            return count > 0 ? sum / count : 0;
        }
    }
}
