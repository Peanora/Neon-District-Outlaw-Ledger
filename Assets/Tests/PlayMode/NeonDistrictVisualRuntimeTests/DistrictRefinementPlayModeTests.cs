using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class DistrictRefinementPlayModeTests
    {
        private Keyboard keyboard;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            Time.timeScale = 1f;
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (scene.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("RefinementCleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }

        [UnityTest]
        public IEnumerator StreetAndGarageStayRegisteredThroughWeatherInput()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            var runtime = GameRuntimeCoordinator.BootstrapForScene(
                System.IO.Path.Combine(Application.temporaryCachePath, "Refinement_" + System.Guid.NewGuid().ToString("N")),
                UiScreenState.GameplayHud);
            yield return null;
            var failures = new List<string>();
            var boot = runtime.Bootstrap;
            var world = boot.WorldResult.WorldRoot;
            var garage = world.transform.Find("District_SafehouseGarage");
            var portal = garage.Find("GaragePortal");
            if (!portal || portal.GetComponentsInChildren<Collider>().Any(c => c.enabled) ||
                !portal.Find("Chevron") || !portal.GetComponent<LODGroup>())
                failures.Add($"Garage portal missing, incomplete or blocking the approach: {portal}");
            var roads = world.transform.Find("RoadAndSidewalks");
            var road = roads.Find("AsphaltRoadbed_200x200").GetComponent<Renderer>().sharedMaterial;
            var sign = garage.Find("Safehouse_EntranceSign").GetComponent<Renderer>().sharedMaterial;
            var dry = road.GetFloat("_Smoothness");
            var dusk = sign.GetColor("_EmissionColor").maxColorComponent;
            foreach (Transform strip in roads)
            {
                if (!strip.name.EndsWith("_CurbEW")) continue;
                var ns = roads.Find(strip.name.Replace("_CurbEW", "_CurbNS"));
                float gap = Mathf.Abs(strip.position.x - ns.position.x)
                    - (strip.localScale.x + ns.localScale.x) * .5f;
                if (Mathf.Abs(gap) > .001f) failures.Add($"{strip.name} corner gap={gap}");
            }
            var all = world.GetComponentsInChildren<MeshRenderer>(true);
            var lots = world.GetComponentsInChildren<Transform>().Where(t => t.name.Contains("_Building_")).ToArray();
            if (lots.Length < 40 || !lots.Any(lot => lot.Find("Facade") &&
                    lot.Find("Facade").GetComponentInChildren<MeshRenderer>()))
                failures.Add($"Expected imported facades among the district lots, lots={lots.Length}");
            var coupe = world.transform.Find("StreetFurnitureAndVehicles/Vehicle_SportsCoupe_Showroom");
            if (coupe && !coupe.GetComponentsInChildren<LODGroup>(true).Any(lod =>
                    lod.lodCount > 0 && lod.GetLODs()[lod.lodCount - 1].screenRelativeTransitionHeight > 0))
                failures.Add("Showroom coupe lacks a distance cutoff");
            foreach (var mat in all.SelectMany(r => r.sharedMaterials).Distinct())
            {
                if (!mat) { failures.Add("Missing street material"); continue; }
                foreach (string key in mat.GetTexturePropertyNames())
                    if (mat.GetTexture(key) is Texture tex && Mathf.Max(tex.width, tex.height) > 2048)
                        failures.Add($"{mat.name}/{key}: {tex.name} {tex.width}x{tex.height}");
            }
            if (!DistrictVisualRefinement.TryApply(world, boot.Catalog, out var reason) ||
                world.GetComponentsInChildren<MeshRenderer>(true).Length != all.Length ||
                portal != garage.Find("GaragePortal") || !road.GetTexture("_BaseMap"))
                failures.Add($"Reapply changed geometry or lost road surface: {reason}");

            keyboard = InputSystem.AddDevice<Keyboard>();
            int requests = 0;
            runtime.UiController.OnWeatherToggleRequested += () => requests++;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F6));
            yield return null;
            bool received = keyboard.f6Key.isPressed;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            var weather = boot.WeatherController;
            float deadline = Time.realtimeSinceStartup + 8f;
            while (weather.IsTransitioning && Time.realtimeSinceStartup < deadline) yield return null;
            float wet = road.GetFloat("_Smoothness");
            float night = sign.GetColor("_EmissionColor").maxColorComponent;
            if (!received || requests != 1 || weather.CurrentMode != WeatherMode.NeonRainyNight ||
                wet <= dry || night <= dusk || night > 6.01f)
                failures.Add($"F6={received}, requests={requests}, screen={runtime.UiController.CurrentState}, " +
                    $"mode={weather.CurrentMode}, blend={weather.RainNightBlend}, road={dry}->{wet}, sign={dusk}->{night}");
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
