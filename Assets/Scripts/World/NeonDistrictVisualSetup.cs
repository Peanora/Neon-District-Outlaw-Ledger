using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonDistrict.World
{
    public static class NeonDistrictVisualSetup
    {
        public const string ProfilePath = "Assets/Settings/DefaultVolumeProfile.asset";
        public const string GlobalVolumeName = "Global Volume";
        public const string MainCrossroads = "MainCrossroads";
        public const string MainIntersection = "MainIntersection";
        public const string CommercialPlaza = NeonDistrictWorldBuilder.AnchorCommercial;
        public const string IndustrialDock = NeonDistrictWorldBuilder.AnchorIndustrial;

        public static Volume ConfigureCamera(Camera camera, Transform worldRoot, VolumeProfile sourceProfile)
        {
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (!worldRoot) throw new ArgumentNullException(nameof(worldRoot));
            if (!sourceProfile) throw new ArgumentNullException(nameof(sourceProfile));

            Volume volume = null;
            foreach (var candidate in worldRoot.GetComponentsInChildren<Volume>(true))
            {
                if (!candidate.isGlobal) continue;
                volume = candidate;
                break;
            }
            if (!volume)
            {
                var child = new GameObject(GlobalVolumeName);
                child.transform.SetParent(worldRoot, false);
                volume = child.AddComponent<Volume>();
            }

            volume.isGlobal = true;
            volume.enabled = true;
            volume.weight = 1f;
            if (volume.sharedProfile != sourceProfile)
            {
                volume.sharedProfile = sourceProfile;
                if (Application.isPlaying) volume.profile = null;
            }
            if (Application.isPlaying) _ = volume.profile;

            camera.allowHDR = true;
            camera.allowMSAA = true;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.volumeLayerMask |= 1 << volume.gameObject.layer;
            return volume;
        }

        public static ReflectionProbe ConfigureProbe(Transform worldRoot, string regionKey, Bounds coverage)
        {
            if (!worldRoot) throw new ArgumentNullException(nameof(worldRoot));
            if (regionKey == null) throw new ArgumentNullException(nameof(regionKey));
            if (regionKey != MainCrossroads && regionKey != CommercialPlaza && regionKey != IndustrialDock)
                throw new ArgumentException("Unknown reflection region.", nameof(regionKey));

            // Baked worlds and the weather controller use MainIntersection for the crossroads.
            string key = regionKey == MainCrossroads ? MainIntersection : regionKey;
            return EnsureReflectionProbe(worldRoot, key, coverage.center, coverage.size);
        }

        public static ReflectionProbe EnsureReflectionProbe(Transform worldRoot, string regionKey,
            Vector3 position, Vector3 coverage)
        {
            if (!worldRoot) throw new ArgumentNullException(nameof(worldRoot));
            if (regionKey == null) throw new ArgumentNullException(nameof(regionKey));
            if (regionKey != MainIntersection && regionKey != CommercialPlaza && regionKey != IndustrialDock)
                throw new ArgumentException("Unknown reflection region.", nameof(regionKey));
            for (int i = 0; i < 3; i++)
                if (!(coverage[i] > 0f) || float.IsInfinity(coverage[i]) ||
                    float.IsNaN(position[i]) || float.IsInfinity(position[i]))
                    throw new ArgumentOutOfRangeException(nameof(coverage), "Probe coverage must be finite and positive.");

            string name = "ReflectionProbe_" + regionKey;
            var target = worldRoot.Find(name);
            if (!target)
            {
                target = new GameObject(name).transform;
                target.SetParent(worldRoot, false);
            }
            target.position = position;
            if (!target.TryGetComponent<ReflectionProbe>(out var probe))
                probe = target.gameObject.AddComponent<ReflectionProbe>();
            var local = target.worldToLocalMatrix;
            var size = Vector3.zero;
            for (int axis = 0; axis < 3; axis++)
                size[axis] = Mathf.Abs(local[axis, 0]) * coverage.x
                           + Mathf.Abs(local[axis, 1]) * coverage.y
                           + Mathf.Abs(local[axis, 2]) * coverage.z;
            probe.size = size;
            probe.center = Vector3.zero;
            probe.boxProjection = true;
            probe.hdr = true;
            probe.resolution = 128;
            probe.mode = ReflectionProbeMode.Realtime;
            if (Application.isPlaying || probe.refreshMode == ReflectionProbeRefreshMode.ViaScripting)
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            else
                probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            return probe;
        }

        private static Camera configuredCamera;
        private static Volume globalVolume;
        private static DynamicWeatherLightingController weather;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            configuredCamera = null;
            globalVolume = null;
            weather = null;
            RenderPipelineManager.beginCameraRendering -= PrepareCamera;
            RenderPipelineManager.beginCameraRendering += PrepareCamera;
        }

        // The bootstrap can construct the world after AfterSceneLoad, or reuse a baked one.
        private static void PrepareCamera(ScriptableRenderContext context, Camera camera) => PrepareCamera(camera);

        public static void PrepareCamera(Camera camera)
        {
            if (!camera) throw new ArgumentNullException(nameof(camera));
            if (!Application.isPlaying || camera.cameraType != CameraType.Game || !camera.CompareTag("MainCamera"))
                return;
            if (camera != configuredCamera || !globalVolume)
            {
                var scene = camera.gameObject.scene;
                if (scene.name != "NeonDistrict") return;
                Transform world = null;
                Volume sceneVolume = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name == NeonDistrictWorldBuilder.WorldRootName) world = root.transform;
                    if (root.name == GlobalVolumeName) sceneVolume = root.GetComponent<Volume>();
                }
                if (!world) return;
                var source = Array.Find(Resources.FindObjectsOfTypeAll<VolumeProfile>(),
                    candidate => candidate.name == "DefaultVolumeProfile");
                if (!source) return;
                if (sceneVolume && sceneVolume.isGlobal) sceneVolume.transform.SetParent(world, true);
                globalVolume = ConfigureCamera(camera, world, source);
                configuredCamera = camera;
                weather = world.GetComponent<DynamicWeatherLightingController>();
                ConfigureProbe(world, MainCrossroads, new Bounds(new Vector3(0, 3, 0), new Vector3(48, 26, 48)));
                ConfigureProbe(world, CommercialPlaza, new Bounds(new Vector3(36, 3, 36), new Vector3(64, 40, 64)));
                ConfigureProbe(world, IndustrialDock, new Bounds(new Vector3(-42, 3, -42), new Vector3(72, 32, 72)));
            }

            if (!weather) return;
            float blend = weather.RainNightBlend;
            var profile = globalVolume.profile;
            if (profile.TryGet(out Bloom bloom)) bloom.intensity.Override(Mathf.Lerp(0.22f, 0.38f, blend));
            if (profile.TryGet(out ColorAdjustments colors))
                colors.colorFilter.Override(Color.Lerp(new Color(1f, 0.97f, 0.93f), new Color(0.86f, 0.93f, 1f), blend));
        }
    }
}
