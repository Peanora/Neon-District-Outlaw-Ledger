using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V22WorldVisualPlayModeTests
    {
        [UnityTearDown]
        public IEnumerator UnloadDistrict()
        {
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (!scene.isLoaded) yield break;
            SceneManager.SetActiveScene(SceneManager.CreateScene("V22WorldCleanup"));
            yield return SceneManager.UnloadSceneAsync(scene);
            Time.timeScale = 1f;
        }

        [UnityTest]
        public IEnumerator DistrictSolidsAndRainLightingSurviveWeatherRoundTrip()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            var world = NeonDistrictBootstrap.Instance.WorldResult;
            var failures = new List<string>();
            // Sweep the sedan footprint along the northbound garage approach, excluding traffic.
            Physics.SyncTransforms();
            var roadRoot = world.WorldRoot.transform.Find("RoadAndSidewalks");
            foreach (Transform group in roadRoot)
                if (group.name.StartsWith("Markings_"))
                    foreach (var paint in group.GetComponentsInChildren<Collider>(true))
                        if (paint.enabled) failures.Add($"路面标线存在碰撞 {group.name}/{paint.name}");
            // Sweep from z=-34 to -26 with the maximum 3 x 2.6 x 6.5 m hull.
            var lane = new Bounds(new Vector3(4f, 1.34f, -30f), new Vector3(3f, 2.66f, 14.5f));
            var bed = roadRoot.Find("AsphaltRoadbed_200x200");
            var surface = bed ? bed.GetComponent<BoxCollider>() : null;
            if (bed && bed.GetComponents<Collider>().Count(c => c.enabled && !c.isTrigger) != 1)
                failures.Add("沥青路床应只有一个有效的实体碰撞体");
            foreach (float x in new[] { lane.min.x, 3f, lane.center.x, 5f, lane.max.x })
            foreach (float z in new[] { lane.min.z, -36.5f, -34f, -23.5f, lane.max.z })
            {
                var ray = new Ray(new Vector3(x, 1f, z), Vector3.down);
                if (!surface || !surface.enabled || surface.isTrigger ||
                    !surface.Raycast(ray, out var hit, 2f) || Mathf.Abs(hit.point.y) > .01f)
                    failures.Add($"北向车道路面未提供有效支撑 x={x}, z={z}");
            }
            foreach (var obstacle in world.WorldRoot.GetComponentsInChildren<Collider>())
                if (obstacle.enabled && !obstacle.isTrigger && !obstacle.attachedRigidbody &&
                    obstacle.bounds.Intersects(lane))
                    failures.Add($"车库北向车道受阻 {obstacle.name} {obstacle.bounds}");
            var lots = world.WorldRoot.GetComponentsInChildren<Transform>()
                .Where(NeonDistrictWorldBuilder.IsDistrictBuilding).ToArray();
            if (lots.Length < 40) failures.Add($"建筑数量 {lots.Length}");
            foreach (var lot in lots)
            {
                var core = lot.Find("SolidCore");
                var plinth = lot.Find("GroundBase");
                if (!core || !plinth || Mathf.Abs(plinth.GetComponent<Renderer>().bounds.min.y -
                    NeonDistrictWorldBuilder.SidewalkHeight) > .01f) failures.Add(lot.name);
                else if (!core.GetComponent<Renderer>().enabled || !plinth.GetComponent<Renderer>().enabled ||
                    core.GetComponents<Collider>().Any(c => c.enabled) ||
                    plinth.GetComponents<Collider>().Any(c => c.enabled))
                    failures.Add($"建筑内核或基座显示、碰撞异常 {lot.name}");
            }

            var weather = world.WeatherController;
            var lamp = world.StreetLights.First(l => l.name.StartsWith("StreetLampLight_"));
            var road = world.AsphaltMaterial;
            var previous = weather.CurrentMode;
            try
            {
                weather.SetWeather(WeatherMode.ClearDusk, immediate: true);
                var dusk = lamp.color;
                float dry = road.GetFloat("_Smoothness");
                weather.SetWeather(WeatherMode.NeonRainyNight, immediate: true);
                yield return null;
                var rain = weather.RainParticleSystem;
                if (!rain.emission.enabled || rain.main.startSize.constantMax > .025f ||
                    rain.GetComponent<ParticleSystemRenderer>().renderMode != ParticleSystemRenderMode.Stretch)
                    failures.Add("雨丝未启用或过粗");
                if (lamp.color.b >= dusk.b || weather.DirectionalLight.color.b <= weather.DirectionalLight.color.r)
                    failures.Add("路灯与月光色调");
                if (road.GetFloat("_Smoothness") <= dry) failures.Add("路面未变湿");
                weather.SetWeather(WeatherMode.ClearDusk, immediate: true);
                if (lamp.color != dusk || rain.emission.enabled || !Mathf.Approximately(road.GetFloat("_Smoothness"), dry))
                    failures.Add("黄昏未恢复");
            }
            finally
            {
                weather.SetWeather(previous, immediate: true);
            }
            Assert.IsEmpty(failures);
        }
    }
}
