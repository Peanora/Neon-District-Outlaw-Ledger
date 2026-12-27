using NeonDistrict.Core.Models;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.World.Tests
{
    public class V22RainEnvironmentEditModeTests : V22VisualSceneFixture
    {
        [Test]
        public void RainRepairsMissingParticlesAndRebindsWithoutRestartingTransition()
        {
            var root = MoveToPreview(new GameObject("RainTest"));
            try
            {
                var weather = root.AddComponent<DynamicWeatherLightingController>();
                var placeholder = MoveToPreview(new GameObject("Weather_RainParticles"));
                placeholder.transform.SetParent(root.transform, false);
                placeholder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                placeholder.transform.localScale = Vector3.one * 4f;
                placeholder.SetActive(false);
                var catalog = Resources.Load<RealisticAssetCatalog>("RealisticAssetCatalog");
                Assert.IsNotNull(catalog);
                weather.Initialize(catalog, root.transform);
                var first = weather.RainParticleSystem;
                Assert.IsTrue(first);
                Assert.AreSame(placeholder, first.gameObject);
                Assert.AreEqual(Quaternion.identity, first.transform.localRotation);
                Assert.AreEqual(Vector3.one, first.transform.localScale);
                Assert.IsTrue(placeholder.activeSelf);
                var renderer = first.GetComponent<ParticleSystemRenderer>();
                renderer.enabled = false;
                weather.Initialize(catalog, root.transform);
                Assert.IsTrue(renderer.enabled);
                Assert.AreEqual(ParticleSystemRenderMode.Stretch, renderer.renderMode);
                Assert.AreSame(first, weather.RainParticleSystem);
                Assert.AreEqual(1, root.GetComponentsInChildren<ParticleSystem>(true).Length);

                weather.SetWeather(WeatherMode.NeonRainyNight, 4f);
                weather.AdvanceTransition(2f);
                var rate = weather.CurrentState.RainParticleRate;
                Assert.Greater(rate, 0f);
                weather.Initialize(catalog, root.transform);
                Assert.IsTrue(weather.IsTransitioning);
                Assert.AreEqual(WeatherMode.NeonRainyNight, weather.TargetMode);
                Assert.AreEqual(.5f, weather.TransitionProgress);
                Assert.AreEqual(rate, first.emission.rateOverTime.constant, .001f);
                Object.DestroyImmediate(placeholder);
                weather.RegisterRainAnchor(root.transform);
                var repaired = weather.RainParticleSystem;
                Assert.IsTrue(repaired);
                Assert.IsTrue(repaired.main.useUnscaledTime);
                Assert.AreEqual(rate, repaired.emission.rateOverTime.constant, .001f);

                var anchor = MoveToPreview(new GameObject("SecondAnchor")).transform;
                anchor.SetParent(root.transform, false);
                var streaks = repaired.GetComponent<ParticleSystemRenderer>();
                streaks.enabled = false;
                streaks.renderMode = ParticleSystemRenderMode.Billboard;
                repaired.gameObject.SetActive(false);
                repaired.transform.localPosition = Vector3.right * 20f;
                weather.RegisterRainAnchor(anchor);
                Assert.AreSame(repaired, weather.RainParticleSystem);
                Assert.AreSame(anchor, repaired.transform.parent);
                Assert.AreEqual(Vector3.zero, repaired.transform.localPosition);
                Assert.IsTrue(repaired.gameObject.activeSelf);
                Assert.IsTrue(streaks.enabled);
                Assert.AreEqual(ParticleSystemRenderMode.Stretch, streaks.renderMode);
                Assert.AreEqual(rate, repaired.emission.rateOverTime.constant, .001f);
                Assert.AreEqual(.5f, weather.TransitionProgress);
                streaks.enabled = false;
                streaks.lengthScale = 0f;
                streaks.velocityScale = 0f;
                weather.RegisterRainAnchor(anchor);
                Assert.AreSame(repaired, weather.RainParticleSystem);
                Assert.IsTrue(streaks.enabled);
                Assert.Greater(streaks.lengthScale, 0f);
                Assert.Greater(streaks.velocityScale, 0f);
                Assert.AreEqual(.5f, weather.TransitionProgress);
                weather.SetWeather(WeatherMode.ClearDusk, 4f);
                weather.AdvanceTransition(1f);
                Assert.Less(repaired.emission.rateOverTime.constant, rate);
                repaired.Emit(3);
                Assert.Greater(repaired.particleCount, 0);
                weather.SetWeather(WeatherMode.ClearDusk, immediate: true);
                Assert.IsFalse(repaired.emission.enabled);
                Assert.AreEqual(0, repaired.particleCount);
                Assert.IsTrue(repaired.isStopped);
                Assert.AreEqual(0f, weather.RainNightBlend);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DiscoverySharesWeatherCopiesAcrossWindowsAndIsolatesSourceSlots()
        {
            var root = MoveToPreview(new GameObject("WeatherTest"));
            Material glass = null;
            Material wall = null;
            Material copy = null;
            try
            {
                glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Windows" };
                wall = new Material(glass) { name = "Brick" };
                var weather = root.AddComponent<DynamicWeatherLightingController>();
                var first = root.AddComponent<MeshRenderer>();
                first.sharedMaterials = new[] { wall, glass };
                var other = MoveToPreview(new GameObject("Facade"));
                other.transform.SetParent(root.transform);
                var second = other.AddComponent<MeshRenderer>();
                second.sharedMaterial = glass;
                weather.AutoDiscoverWorldTargets(root);
                copy = second.sharedMaterial;
                weather.AutoDiscoverWorldTargets(root);
                Assert.AreNotSame(glass, copy);
                Assert.AreSame(wall, first.sharedMaterials[0]);
                Assert.AreSame(copy, first.sharedMaterials[1]);
                Assert.AreSame(copy, second.sharedMaterial);
                var original = glass.GetColor("_EmissionColor");
                copy.SetColor("_EmissionColor", Color.yellow);
                Assert.AreEqual(original, glass.GetColor("_EmissionColor"));
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (copy) Object.DestroyImmediate(copy);
                Object.DestroyImmediate(glass);
                Object.DestroyImmediate(wall);
            }
        }

        [Test]
        public void RainyNightClampsRoadSmoothnessAndAttenuatesBumpScaleThenRestoresDryValues()
        {
            var root = MoveToPreview(new GameObject("RoadWetnessTest"));
            Material asphalt = null;
            try
            {
                var litShader = Shader.Find("Universal Render Pipeline/Lit");
                Assert.IsNotNull(litShader);
                asphalt = new Material(litShader) { name = "Asphalt_WetnessTest" };
                asphalt.SetFloat("_Smoothness", 0.28f);
                asphalt.SetFloat("_BumpScale", 1.0f);

                var weather = root.AddComponent<DynamicWeatherLightingController>();
                weather.RegisterRoadMaterial(asphalt, 0.28f);
                var catalog = Resources.Load<RealisticAssetCatalog>("RealisticAssetCatalog");
                Assert.IsNotNull(catalog);
                weather.Initialize(catalog, root.transform, WeatherMode.ClearDusk);

                Assert.AreEqual(0.28f, asphalt.GetFloat("_Smoothness"), 0.001f);
                Assert.AreEqual(1.0f, asphalt.GetFloat("_BumpScale"), 0.001f);

                weather.SetWeather(WeatherMode.NeonRainyNight, immediate: true);
                Assert.GreaterOrEqual(asphalt.GetFloat("_Smoothness"), 0.72f);
                Assert.LessOrEqual(asphalt.GetFloat("_Smoothness"), 0.82f);
                Assert.GreaterOrEqual(asphalt.GetFloat("_BumpScale"), 0.20f);
                Assert.LessOrEqual(asphalt.GetFloat("_BumpScale"), 0.28f);

                // External presets (e.g. game_catalog.json) with excessive smoothness must still be clamped.
                weather.ApplyWeatherPresets(null, new WeatherPresetConfig
                {
                    Mode = WeatherMode.NeonRainyNight,
                    TransitionDurationSeconds = 2.5,
                    RainParticleRate = 850.0,
                    RoadWetnessSmoothness = 0.88,
                    AmbientRainVolume = 0.65
                });
                Assert.GreaterOrEqual(asphalt.GetFloat("_Smoothness"), 0.72f);
                Assert.LessOrEqual(asphalt.GetFloat("_Smoothness"), 0.82f);
                Assert.GreaterOrEqual(asphalt.GetFloat("_BumpScale"), 0.20f);
                Assert.LessOrEqual(asphalt.GetFloat("_BumpScale"), 0.28f);

                weather.SetWeather(WeatherMode.ClearDusk, immediate: true);
                Assert.AreEqual(0.28f, asphalt.GetFloat("_Smoothness"), 0.001f);
                Assert.AreEqual(1.0f, asphalt.GetFloat("_BumpScale"), 0.001f);
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (asphalt) Object.DestroyImmediate(asphalt);
            }
        }
    }
}
