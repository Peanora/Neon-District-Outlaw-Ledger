using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static NeonDistrict.World.NeonDistrictVisualSetup;

namespace NeonDistrict.World.Tests
{
    public class VisualSetupEditModeTests
    {
        private GameObject world;
        private VolumeProfile source;

        [SetUp]
        public void SetUp()
        {
            world = new GameObject("Test world");
            source = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(world);

        [Test]
        public void PcPipelineAndProfileHaveActiveOverrides()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            Assert.AreEqual(4, asset.msaaSampleCount);
            Assert.IsTrue(asset.supportsHDR);
            Assert.AreEqual(120f, asset.shadowDistance);
            Assert.IsTrue(asset.supportsSoftShadows);
            Assert.AreEqual(4, asset.shadowCascadeCount);
            Assert.IsNotNull(source);
            Assert.AreSame(source, new SerializedObject(asset).FindProperty("m_VolumeProfile").objectReferenceValue);
            Assert.IsTrue(source.TryGet(out Tonemapping tone) && tone.active && tone.mode.overrideState);
            Assert.AreEqual(TonemappingMode.ACES, tone.mode.value);
            Assert.IsTrue(source.TryGet(out Bloom bloom) && bloom.active && bloom.intensity.overrideState);
            Assert.That(bloom.intensity.value, Is.InRange(0.01f, 0.6f));
            Assert.IsTrue(source.TryGet(out Vignette vignette) && vignette.active && vignette.intensity.overrideState);
            Assert.That(vignette.intensity.value, Is.InRange(0.01f, 0.3f));
            Assert.IsTrue(source.TryGet(out ColorAdjustments colors) && colors.active && colors.contrast.overrideState);
            Assert.Greater(colors.contrast.value, 0f);
        }

        [Test]
        public void CameraReusesOnlyTheTargetWorldGlobalVolume()
        {
            var camera = world.AddComponent<Camera>();
            camera.allowHDR = camera.allowMSAA = false;
            var other = world.AddComponent<Volume>();
            other.isGlobal = true;
            var target = new GameObject("Target").transform;
            target.SetParent(world.transform);
            var local = target.gameObject.AddComponent<Volume>();
            local.isGlobal = false;
            var volume = ConfigureCamera(camera, target, source);
            volume.gameObject.layer = 8;
            Assert.AreSame(volume, ConfigureCamera(camera, target, source));
            Assert.AreEqual(1, target.GetComponentsInChildren<Volume>().Count(v => v.isGlobal));
            Assert.IsFalse(local.isGlobal);
            Assert.IsNull(other.sharedProfile);
            Assert.AreSame(source, volume.sharedProfile);
            Assert.IsFalse(volume.HasInstantiatedProfile());
            var data = camera.GetComponent<UniversalAdditionalCameraData>();
            Assert.IsTrue(camera.allowHDR && camera.allowMSAA && data.renderPostProcessing);
            Assert.AreNotEqual(0, data.volumeLayerMask.value & (1 << 8));
        }

        [Test]
        public void ProbesAreUpdatedByRegion()
        {
            foreach (var key in new[] { MainIntersection, CommercialPlaza, IndustrialDock })
            {
                var probe = EnsureReflectionProbe(world.transform, key, Vector3.zero, Vector3.one);
                var size = new Vector3(32, 16, 48);
                Assert.AreSame(probe, EnsureReflectionProbe(world.transform, key, Vector3.up, size));
                Assert.AreEqual(Vector3.up, probe.transform.position);
                Assert.AreEqual(size, probe.size);
                Assert.IsTrue(probe.hdr && probe.boxProjection);
                Assert.AreEqual(ReflectionProbeMode.Realtime, probe.mode);
                Assert.AreEqual(ReflectionProbeRefreshMode.OnAwake, probe.refreshMode);
            }
            Assert.AreEqual(3, world.GetComponentsInChildren<ReflectionProbe>().Length);
        }

        [Test]
        public void ExistingRegionWithoutProbeGetsComponentInPlace()
        {
            var region = new GameObject("ReflectionProbe_" + MainIntersection);
            region.transform.SetParent(world.transform, false);

            var probe = EnsureReflectionProbe(world.transform, MainIntersection, Vector3.up, Vector3.one);

            Assert.IsTrue(region.TryGetComponent<ReflectionProbe>(out var attached));
            Assert.AreSame(attached, probe);
            Assert.AreEqual(1, world.transform.childCount);
        }

        [Test]
        public void InvalidProbesLeaveWorldUntouched()
        {
            var error = Assert.Throws<ArgumentException>(() =>
                EnsureReflectionProbe(world.transform, "Unknown", Vector3.zero, Vector3.one));
            Assert.AreEqual("regionKey", error.ParamName);
            StringAssert.StartsWith("Unknown reflection region.", error.Message);
            foreach (float value in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            for (int axis = 0; axis < 3; axis++)
            {
                var size = Vector3.one;
                size[axis] = value;
                var invalid = Assert.Throws<ArgumentOutOfRangeException>(() =>
                    EnsureReflectionProbe(world.transform, MainIntersection, Vector3.zero, size));
                Assert.AreEqual("coverage", invalid.ParamName);
                StringAssert.StartsWith("Probe coverage must be finite and positive.", invalid.Message);
            }
            Assert.Zero(world.transform.childCount);
        }

        [Test]
        public void AuditImportedStreetCandidates()
        {
            var paths = RealisticAssetPaths.CommercialBuildings.Concat(RealisticAssetPaths.DowntownBuildings)
                .Concat(new[] { RealisticAssetPaths.ModularApartment, RealisticAssetPaths.PropStreetLamp,
                    RealisticAssetPaths.PropConcreteBarrier, RealisticAssetPaths.PropFireHydrant,
                    RealisticAssetPaths.PropTrashCan, RealisticAssetPaths.PropChainlinkFence,
                    RealisticAssetPaths.PropMilitaryCrate, RealisticAssetPaths.PropUtilityBox });
            int usable = 0;
            foreach (var path in paths)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!model)
                {
                    Debug.Log($"Missing model: {path}");
                    continue;
                }
                var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
                bool geometry = renderers.Length > 0 && renderers.All(r =>
                    r.TryGetComponent(out MeshFilter filter) && filter.sharedMesh && filter.sharedMesh.vertexCount > 0);
                bool materials = renderers.All(r => r.sharedMaterials.Length > 0 &&
                    r.sharedMaterials.All(m => m && m.shader && m.shader.name != "Hidden/InternalErrorShader"));
                var textures = AssetDatabase.GetDependencies(path)
                    .Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p)).Where(t => t).ToArray();
                var oversized = textures.Where(t => Mathf.Max(t.width, t.height) > 2048 && !t.streamingMipmaps);
                bool lod = model.GetComponentsInChildren<LODGroup>(true).Any(group => group.lodCount > 1);
                Debug.Log($"{model.name} meshes={geometry} materials={materials} LOD={lod} " +
                    $"textures={textures.Length} oversized={string.Join(", ", oversized.Select(t => t.name))}");
                if (geometry && materials && !oversized.Any()) usable++;
            }
            Assert.Greater(usable, 0, "No street candidates passed mesh, material and texture checks.");
        }
    }
}
