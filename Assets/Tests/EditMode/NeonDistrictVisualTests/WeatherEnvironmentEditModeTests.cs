using System;
using System.Linq;
using NeonDistrict.Core.Models;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static NeonDistrict.World.NeonDistrictVisualSetup;

namespace NeonDistrict.World.Tests
{
    public class WeatherEnvironmentEditModeTests
    {
        private Scene scene;
        private Material previousSky;
        private AmbientMode previousAmbientMode;
        private float previousAmbientIntensity, previousFogDensity;
        private bool previousFog;
        private FogMode previousFogMode;
        private Color previousFogColor;
        private DynamicWeatherLightingController weather;
        private Volume volume;
        private ReflectionProbe[] probes;
        private Material dusk, rain;

        [SetUp]
        public void SetUp()
        {
            // A preview scene can coexist with an unsaved untitled scene.
            // RenderSettings still target the active editor scene.
            previousSky = RenderSettings.skybox;
            previousAmbientMode = RenderSettings.ambientMode;
            previousAmbientIntensity = RenderSettings.ambientIntensity;
            previousFog = RenderSettings.fog;
            previousFogMode = RenderSettings.fogMode;
            previousFogColor = RenderSettings.fogColor;
            previousFogDensity = RenderSettings.fogDensity;
            scene = EditorSceneManager.NewPreviewScene();
            var root = new GameObject("Weather test");
            SceneManager.MoveGameObjectToScene(root, scene);
            weather = root.AddComponent<DynamicWeatherLightingController>();
            volume = root.AddComponent<Volume>();
            volume.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            probes = Array.ConvertAll(new[] { MainIntersection, CommercialPlaza, IndustrialDock },
                key => EnsureReflectionProbe(root.transform, key, Vector3.zero, Vector3.one));
            dusk = LoadSky("Dusk");
            rain = LoadSky("Rain");
        }

        private static Material LoadSky(string weatherName)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Settings/NeonDistrict{weatherName}Skybox.mat");
            Assert.IsNotNull(source, weatherName);
            var panoramic = Shader.Find("Skybox/Panoramic");
            Assert.IsNotNull(panoramic);
            if (source.shader == panoramic) return source;

            // Match RealisticAssetCatalogBaker.LoadSky when built-in shader IDs differ.
            var baked = AssetDatabase.LoadAllAssetsAtPath(RealisticAssetPaths.CatalogAssetPath)
                .OfType<Material>().SingleOrDefault(m => m.name == $"Baked_{weatherName}Skybox");
            if (baked) return baked;

            // A focused test may run before the first bake. Keep the authored HDRI and exposure.
            var copy = new Material(panoramic);
            EditorUtility.CopySerialized(source, copy);
            copy.shader = panoramic;
            return copy;
        }

        [TearDown]
        public void TearDown()
        {
            RenderSettings.skybox = previousSky;
            RenderSettings.ambientMode = previousAmbientMode;
            RenderSettings.ambientIntensity = previousAmbientIntensity;
            RenderSettings.fog = previousFog;
            RenderSettings.fogMode = previousFogMode;
            RenderSettings.fogColor = previousFogColor;
            RenderSettings.fogDensity = previousFogDensity;
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            if (dusk && !EditorUtility.IsPersistent(dusk)) UnityEngine.Object.DestroyImmediate(dusk);
            if (rain && !EditorUtility.IsPersistent(rain)) UnityEngine.Object.DestroyImmediate(rain);
        }

        private static void AssertSky(Material sky, Texture hdri, float exposure)
        {
            Assert.IsNotNull(sky);
            Assert.IsNotNull(sky.shader, sky.name);
            Assert.AreEqual("Skybox/Panoramic", sky.shader.name, sky.name);
            Assert.IsTrue(sky.HasFloat("_Exposure"), sky.name);
            Assert.AreEqual(exposure, sky.GetFloat("_Exposure"), 0.0001f, sky.name);
            Assert.IsTrue(sky.HasTexture("_MainTex"), sky.name);
            Assert.IsInstanceOf<Texture2D>(hdri, sky.name);
            Assert.AreSame(hdri, sky.GetTexture("_MainTex"), sky.name);
        }

        private void AssertActiveSky(Material source, Texture hdri)
        {
            var active = RenderSettings.skybox;
            Assert.AreSame(weather.ActiveSkyboxMaterial, active);
            Assert.AreNotSame(source, active);
            AssertSky(active, hdri, weather.CurrentState.SkyboxExposure);
            Assert.AreSame(source.shader, active.shader);
        }

        [Test]
        public void GradingAndSkyFollowBlendAcrossRebindReversalAndImmediateChange()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>("Assets/Resources/RealisticAssetCatalog.asset");
            Assert.IsNotNull(catalog);
            AssertSky(dusk, catalog.duskHdriTexture, 1.08f);
            AssertSky(rain, catalog.nightHdriTexture, 0.9f);
            Assert.IsNotNull(dusk.GetTexture("_MainTex"));
            Assert.AreSame(catalog.duskHdriTexture, dusk.GetTexture("_MainTex"));
            Assert.AreSame(catalog.nightHdriTexture, rain.GetTexture("_MainTex"));
            Assert.AreNotSame(catalog.duskHdriTexture, catalog.nightHdriTexture);
            float exposure = rain.GetFloat("_Exposure");
            Assert.IsTrue(volume.sharedProfile.TryGet(out Bloom sourceBloom));
            float original = sourceBloom.intensity.value;
            weather.BindVisualEnvironment(volume, probes, dusk, rain);
            weather.Initialize(catalog);
            AssertActiveSky(dusk, catalog.duskHdriTexture);
            Assert.AreEqual(AmbientMode.Skybox, RenderSettings.ambientMode);
            Assert.AreNotSame(dusk, RenderSettings.skybox);
            Assert.AreSame(catalog.duskHdriTexture, RenderSettings.skybox.GetTexture("_MainTex"));
            Assert.IsTrue(volume.profile.TryGet(out Bloom bloom));
            Assert.IsTrue(volume.profile.TryGet(out ColorAdjustments colors));
            Assert.AreNotSame(sourceBloom, bloom);
            foreach (var probe in probes)
            {
                Assert.AreEqual(ReflectionProbeMode.Realtime, probe.mode);
                Assert.AreEqual(ReflectionProbeRefreshMode.ViaScripting, probe.refreshMode);
            }

            int starts = 0, changes = 0;
            weather.OnWeatherTransitionStarted += (from, to) => starts++;
            weather.OnWeatherChanged += mode => changes++;
            float dryFog = RenderSettings.fogDensity;
            float dryBloom = bloom.intensity.value;
            Color warm = colors.colorFilter.value;
            weather.SetWeather(WeatherMode.NeonRainyNight, 4f);
            weather.AdvanceTransition(2f);
            var midSky = RenderSettings.skybox;
            AssertActiveSky(rain, catalog.nightHdriTexture);
            weather.BindVisualEnvironment(volume, probes, dusk, rain);
            Assert.AreSame(midSky, RenderSettings.skybox);
            AssertActiveSky(rain, catalog.nightHdriTexture);
            Assert.AreEqual(WeatherMode.ClearDusk, weather.CurrentMode);
            Assert.AreEqual(WeatherMode.NeonRainyNight, weather.TargetMode);
            Assert.AreEqual(0.5f, weather.RainNightBlend);
            Assert.AreEqual(0.5f, weather.TransitionProgress);
            Assert.AreEqual(1, starts);
            Assert.AreEqual(0, changes);
            float midBloom = bloom.intensity.value;
            float midFog = RenderSettings.fogDensity;
            Color middle = colors.colorFilter.value;
            Assert.Greater(midBloom, dryBloom);
            Assert.Greater(midFog, dryFog);
            Assert.Less(middle.r, warm.r);
            weather.SetWeather(WeatherMode.ClearDusk, 4f);
            Assert.AreEqual(midBloom, bloom.intensity.value);
            weather.AdvanceTransition(1f);
            AssertActiveSky(dusk, catalog.duskHdriTexture);
            Assert.Less(bloom.intensity.value, midBloom);
            weather.AdvanceTransition(1f);
            AssertActiveSky(dusk, catalog.duskHdriTexture);
            Assert.AreEqual(dryBloom, bloom.intensity.value);
            Assert.IsFalse(weather.IsTransitioning);
            weather.SetWeather(WeatherMode.NeonRainyNight, immediate: true);
            AssertActiveSky(rain, catalog.nightHdriTexture);
            Assert.AreEqual(1, changes);
            Assert.Greater(bloom.intensity.value, midBloom);
            Assert.Greater(RenderSettings.fogDensity, midFog);
            Assert.Less(colors.colorFilter.value.r, middle.r);
            Assert.AreSame(catalog.nightHdriTexture, RenderSettings.skybox.GetTexture("_MainTex"));
            Assert.AreNotSame(rain, RenderSettings.skybox);
            Assert.AreEqual(original, sourceBloom.intensity.value);
            Assert.AreEqual(exposure, rain.GetFloat("_Exposure"));
        }

        [Test]
        public void RejectsMissingInputsDuplicateRegionsAndIncompleteProfile()
        {
            Assert.AreEqual("volume", Assert.Throws<ArgumentNullException>(() =>
                weather.BindVisualEnvironment(null, probes, dusk, rain)).ParamName);
            Assert.AreEqual("probes", Assert.Throws<ArgumentNullException>(() =>
                weather.BindVisualEnvironment(volume, null, dusk, rain)).ParamName);
            Assert.AreEqual("duskSkybox", Assert.Throws<ArgumentNullException>(() =>
                weather.BindVisualEnvironment(volume, probes, null, rain)).ParamName);
            Assert.AreEqual("rainSkybox", Assert.Throws<ArgumentNullException>(() =>
                weather.BindVisualEnvironment(volume, probes, dusk, null)).ParamName);
            foreach (var invalid in new[] { new[] { probes[0], probes[1] },
                new[] { probes[0], probes[1], null }, new[] { probes[0], probes[1], probes[0] } })
            {
                var error = Assert.Throws<ArgumentException>(() =>
                    weather.BindVisualEnvironment(volume, invalid, dusk, rain));
                Assert.AreEqual("probes", error.ParamName);
                StringAssert.StartsWith("Three distinct district probes are required.", error.Message);
            }
            volume.profile.Remove<Bloom>();
            Assert.AreEqual("District volume profile is incomplete.", Assert.Throws<InvalidOperationException>(() =>
                weather.BindVisualEnvironment(volume, probes, dusk, rain)).Message);
        }
    }
}
