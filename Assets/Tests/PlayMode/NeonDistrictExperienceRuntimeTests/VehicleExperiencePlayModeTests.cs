using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.Experience
{
    public class VehicleParkingPlayModeTests
    {
        private const string Sedan = "veh_sedan_01";
        private const string Sports = "veh_sports_01";
        private const string Police = "veh_police_01";
        private ExternalConfigCatalog _config;
        private RealisticAssetCatalog _assets;
        private VehicleWorldSpawner _spawner;
        private AccountLedger _ledger;
        private VehicleRegistry _registry;

        [SetUp]
        public void SetUp()
        {
            _config = ExternalConfigCatalog.LoadFromFile(Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json"));
            _assets = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
            _spawner = new GameObject("ParkingTest").AddComponent<VehicleWorldSpawner>();
            _ledger = new AccountLedger(_config.Data.InitialEconomy, _config, new DomainEventLog());
            _registry = new VehicleRegistry(_config, _ledger);
        }

        [TearDown]
        public void TearDown()
        {
            if (_spawner) Object.Destroy(_spawner.gameObject);
            if (_assets) Object.Destroy(_assets);
        }

        private void Bind() => _spawner.Initialize(_registry, _config, _assets, hideStaticShowroomPlaceholders: false);

        private RealisticVehicleController Vehicle(string id)
        {
            Assert.IsTrue(_spawner.TryGetSpawnedVehicle(id, out var vehicle), id);
            return vehicle;
        }

        private static void RequireSuccess(VehicleOperationResult result) => Assert.IsTrue(result.Ok, result.ErrorMessage);

        private static Vector2 GroundPosition(RealisticVehicleController vehicle) =>
            new Vector2(vehicle.transform.position.x, vehicle.transform.position.z);

        [Test]
        public void ReplayedWreckKeepsShowroomBayThroughPurchaseAndRepair()
        {
            RequireSuccess(_registry.RegisterOwnedVehicle(Sports, VehicleState.DamagedNeedsRepair));
            _registry = VehicleRegistry.ReplayFromEvents(_config, _ledger, _ledger.EventLog.Events);
            Bind();
            var sports = Vehicle(Sports);
            var original = sports.transform.position;
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, sports.CurrentState);

            RequireSuccess(_registry.PurchaseVehicle(Sedan, AccountType.Bank, "buy_sedan"));
            _spawner.SyncWithRegistry();
            var sedan = Vehicle(Sedan);
            var purchased = sedan.transform.position;
            Assert.Greater(Vector3.Distance(original, purchased), 4f);
            Assert.AreEqual(original, sports.transform.position);

            RequireSuccess(_registry.RepairVehicle(Sports, AccountType.Bank, "repair_sports"));
            _spawner.SyncWithRegistry();
            Assert.IsTrue(sports.CanBeDriven);
            Assert.AreEqual(original, sports.transform.position);
            Assert.AreEqual(purchased, sedan.transform.position);
        }

        [TestCase(VehicleState.GarageParked)]
        [TestCase(VehicleState.PoliceImpounded)]
        public void ArrivalsRespectLaterOccupantsAndReuseOnlyVacatedBays(VehicleState area)
        {
            bool impound = area == VehicleState.PoliceImpounded;
            RequireSuccess(_registry.RegisterOwnedVehicle(Sedan, VehicleState.StreetInUse));
            RequireSuccess(_registry.RegisterOwnedVehicle(Sports, area));
            Bind();
            var sedan = Vehicle(Sedan);
            var sports = Vehicle(Sports);
            var first = sports.transform.position;
            Assert.AreEqual(impound ? new Vector2(-22f, -16f) : new Vector2(31.2f, -31.2f), GroundPosition(sports));
            RequireSuccess(impound ? _registry.ImpoundVehicle(Sedan) : _spawner.ParkVehicleInGarage(Sedan));
            _spawner.SyncWithRegistry();
            var second = sedan.transform.position;
            Assert.AreEqual(area, sedan.CurrentState);
            Assert.AreEqual(first, sports.transform.position);
            Assert.AreEqual(impound ? new Vector2(-22f, -22f) : new Vector2(36.8f, -31.2f), GroundPosition(sedan));

            RequireSuccess(impound ? _registry.RedeemImpoundedVehicle(Sports, AccountType.Bank, "release_sports")
                : _spawner.DeployVehicleToStreet(Sports, Vector3.zero));
            RequireSuccess(_registry.RegisterOwnedVehicle(Police, area));
            _spawner.SyncWithRegistry();
            var police = Vehicle(Police);
            Assert.AreEqual(first, police.transform.position);
            Assert.AreEqual(second, sedan.transform.position);
            Assert.AreEqual(impound ? new Vector2(31.2f, -31.2f) : Vector2.zero, GroundPosition(sports));

            // Rebind in a different order, with the second bay's occupant first.
            _registry = new VehicleRegistry(_config, _ledger);
            RequireSuccess(_registry.RegisterOwnedVehicle(Sedan, area));
            RequireSuccess(_registry.RegisterOwnedVehicle(Police, area));
            RequireSuccess(_registry.RegisterOwnedVehicle(Sports, sports.CurrentState));
            Bind();
            _spawner.SyncWithRegistry();
            Assert.AreSame(sedan, Vehicle(Sedan));
            Assert.AreSame(police, Vehicle(Police));
            Assert.AreEqual(second, sedan.transform.position);
            Assert.AreEqual(first, police.transform.position);
        }
    }

    public class VehicleExperiencePlayModeTests
    {
        private float _previousDelta;

        [SetUp]
        public void SetFrameTime()
        {
            _previousDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
        }

        [TearDown]
        public void RestoreFrameTime() => Time.captureDeltaTime = _previousDelta;

        [UnityTest]
        public IEnumerator StreetPickupDriveBrakeReverseAndReturnToFoot()
        {
            var failures = new List<string>();
            using var input = new ExperienceInputProbe(failures);
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
            yield return null;
            var game = GameRuntimeCoordinator.Instance;
            if (game == null || !game.IsInitialized || !game.VehicleMount || !game.Bootstrap.PlayerRig ||
                !game.UiController || !game.Bootstrap.PlayerRig.FollowCamera)
                failures.Add($"场景 {SceneManager.GetActiveScene().path} 未就绪，协调器={game}");
            else
                yield return Drive(game, input, failures);
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private static IEnumerator Drive(GameRuntimeCoordinator game, ExperienceInputProbe input, List<string> failures)
        {
            const string id = "veh_sedan_01";
            var player = game.Bootstrap.PlayerRig;
            var camera = player.FollowCamera;
            var ui = game.UiController;
            yield return input.Click(ui.MainMenu.NewGameButton, "新游戏");
            var mount = game.VehicleMount;
            void Check(bool result, string stage)
            {
                if (!result) failures.Add($"帧 {Time.frameCount} {stage}，控制={mount.ActiveInputOwner}，" +
                    $"玩家={player.transform.position}，界面={ui.CurrentState}，拒绝={mount.LastRejectionReason}");
            }
            Check(!mount.TryGetEntryTarget(out var traffic) && !traffic && !game.Session.Vehicles.IsOwned(id),
                "出生时交通车不应成为上车目标");
            yield return input.Tap(Key.G);
            yield return input.Click(game.GaragePanel.GetPurchaseButton(id), "购车");
            yield return input.Click(game.GaragePanel.GetDeployButton(id), "出库");
            yield return input.Tap(Key.Escape);
            yield return null;
            game.VehicleSpawner.TryGetSpawnedVehicle(id, out var car);
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            Check(car && car.CanBeDriven && car.GetComponentsInChildren<MeshRenderer>().Any(r =>
                r.enabled && r.bounds.size.sqrMagnitude > 1f && GeometryUtility.TestPlanesAABB(planes, r.bounds)),
                $"出生视野无可驾驶轿车，车位={car?.transform.position}");
            Vector3 spawn = player.transform.position;
            yield return input.KeyDown(Key.W);
            for (int i = 0; i < 60 && player.transform.position.z < spawn.z + 1.1f; i++) yield return null;
            yield return input.Release();
            int consumed = PlayerVehicleMountController.LastInteractConsumedFrame;
            Check(player.transform.position.z > spawn.z + 0.7f && mount.TryGetEntryTarget(out var target) &&
                target == car && mount.TryGetEntryTarget(out var again) && again == car &&
                !car.IsPlayerControlled && !mount.TryGetDrivenVehicle(out var before) && !before &&
                consumed == PlayerVehicleMountController.LastInteractConsumedFrame, $"接近与重复查询，车位={car?.transform.position}");
            yield return input.Tap(Key.Escape);
            Check(!mount.TryGetEntryTarget(out var paused) && !paused, "暂停时仍可上车");
            yield return input.Click(ui.PauseMenu.ResumeButton, "继续");
            yield return input.Tap(Key.E);
            Check(mount.TryGetDrivenVehicle(out var driven) && driven == car && car.IsPlayerControlled &&
                !mount.TryGetEntryTarget(out var entry) && !entry && !player.enabled && !player.Controller.enabled &&
                !player.CharacterVisualRoot.gameObject.activeSelf && ui.GameplayHud.DrivingPanelRoot.activeInHierarchy,
                "E 未切换驾驶控制、角色或仪表盘");

            if (car)
            {
                var body = car.GetComponent<Rigidbody>();
                var wheel = car.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "sedan_car_wheel_lf");
                Quaternion WheelPose() => wheel ? Quaternion.Inverse(car.transform.rotation) * wheel.rotation : Quaternion.identity;
                float Longitudinal() => Vector3.Dot(body.linearVelocity, car.transform.forward);
                var start = car.transform.position;
                var rest = WheelPose();
                yield return input.KeyDown(Key.W);
                for (int i = 0; i < 12; i++) yield return null;
                float early = car.DisplaySpeedKph;
                var drivingPosition = car.transform.position;
                game.VehicleSpawner.SyncWithRegistry();
                Check(car.IsPlayerControlled && car.transform.position == drivingPosition && car.DisplaySpeedKph == early,
                    "同步车辆打断驾驶或改变位置、速度");
                Check(wheel && Quaternion.Angle(rest, WheelPose()) > 2f, $"轮胎没有随行驶滚动，轮胎={wheel}，时速={early}");
                for (int i = 0; i < 22; i++) yield return null;
                float speed = car.DisplaySpeedKph;
                Check(early > 0f && speed > early && car.transform.position.z > start.z + 0.7f &&
                    Mathf.Abs(mount.CurrentDashboard.SpeedKmh - speed) < 0.01f,
                    $"W 加速 {early}->{speed} km/h，位置={start}->{car.transform.position}");
                float yaw = car.transform.eulerAngles.y;
                yield return input.KeyDown(Key.D);
                for (int i = 0; i < 10; i++) yield return null;
                float turn = Mathf.DeltaAngle(yaw, car.transform.eulerAngles.y);
                yield return input.Release();
                for (int i = 0; i < 10; i++) yield return null;
                float settled = car.transform.eulerAngles.y;
                for (int i = 0; i < 6; i++) yield return null;
                float residual = Mathf.Abs(Mathf.DeltaAngle(settled, car.transform.eulerAngles.y));
                Check(turn > 3f && residual < 1f && Vector3.Dot(camera.transform.forward, car.transform.forward) > 0.85f &&
                    Vector3.Distance(player.transform.position, car.transform.position) < 0.3f,
                    $"D 转向={turn}，回正后偏转={residual}，镜头={camera.transform.forward}，车位={car.transform.position}");
                float rolling = Longitudinal();
                yield return input.KeyDown(Key.S);
                for (int i = 0; i < 4; i++) yield return null;
                float braking = Longitudinal();
                Check(braking > 0f && braking < rolling, $"S 制动 {rolling}->{braking} m/s");
                for (int i = 0; i < 45 && Longitudinal() > -1.2f; i++) yield return null;
                Check(Longitudinal() < -1f && car.DisplaySpeedKph > 3.5f,
                    $"S 倒车 {Longitudinal()} m/s，显示={car.DisplaySpeedKph} km/h");
                yield return input.KeyDown(Key.Space);
                for (int i = 0; i < 20; i++) yield return null;
                yield return input.Release();
                Check(car.DisplaySpeedKph < 0.25f && !car.IsDrifting, $"手刹停车时速={car.DisplaySpeedKph}");
            }
            yield return input.Tap(Key.E);
            Check(!mount.TryGetDrivenVehicle(out var after) && !after && !mount.TryGetEntryTarget(out _) &&
                car && !car.IsPlayerControlled && player.enabled && player.Controller.enabled &&
                player.CharacterVisualRoot.gameObject.activeInHierarchy && !ui.GameplayHud.DrivingPanelRoot.activeInHierarchy,
                "E 下车后控制、冷却或仪表盘异常");
            Vector3 exit = player.transform.position;
            yield return input.KeyDown(Key.W);
            for (int i = 0; i < 22; i++) yield return null;
            yield return input.Release();
            Check(Vector3.Distance(exit, player.transform.position) > 0.5f && car && car.DisplaySpeedKph < 0.25f &&
                mount.MountCount == 1 && mount.DismountCount == 1, $"下车后 W 未恢复徒步，起点={exit}，车速={car?.DisplaySpeedKph}");
        }
    }
}
