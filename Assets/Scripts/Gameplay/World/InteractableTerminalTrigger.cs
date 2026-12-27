using System;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.World
{
    public enum TerminalKind
    {
        ArmoryBench = 0,
        GarageTerminal = 1,
        ContractBoard = 2,
        LaunderTerminal = 3,
        StreetAtm = 4
    }

    public readonly struct TerminalOpenRequest
    {
        public readonly TerminalKind Kind;
        public readonly string TerminalId;
        public readonly string DisplayNameZh;
        public readonly string TargetUiScreenName;
        public readonly Vector3 WorldPosition;

        public TerminalOpenRequest(
            TerminalKind kind,
            string terminalId,
            string displayNameZh,
            string targetUiScreenName,
            Vector3 worldPosition)
        {
            Kind = kind;
            TerminalId = terminalId ?? string.Empty;
            DisplayNameZh = displayNameZh ?? string.Empty;
            TargetUiScreenName = targetUiScreenName ?? string.Empty;
            WorldPosition = worldPosition;
        }
    }

    public sealed class InteractableTerminalTrigger : MonoBehaviour
    {
        private static readonly List<InteractableTerminalTrigger> ActiveTriggers = new List<InteractableTerminalTrigger>();

        public static event Action<TerminalOpenRequest> OnAnyTerminalOpened;
        public event Action<TerminalOpenRequest> OnTerminalOpened;

        private Transform _playerTransform;
        private ThirdPersonPlayerRig _playerRig;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private Material _screenMaterial;
        private Light _highlightLight;
        private Color _baseAccentColor;

        public TerminalKind Kind { get; private set; }
        public string TerminalId { get; private set; } = string.Empty;
        public string DisplayNameZh { get; private set; } = string.Empty;
        public string TargetUiScreenName { get; private set; } = string.Empty;
        public float InteractRadius { get; private set; } = 3.2f;
        public float HighlightRadius { get; private set; } = 6.5f;

        public bool IsPlayerInRange { get; private set; }
        public bool IsHighlighted { get; private set; }
        public string PromptTextZh { get; private set; } = string.Empty;
        public int OpenTriggerCount { get; private set; }
        public float LastTriggeredTime { get; private set; }

        public static IReadOnlyList<InteractableTerminalTrigger> AllActive => ActiveTriggers;

        public void Initialize(
            TerminalKind kind,
            string terminalId,
            string displayNameZh,
            string targetUiScreenName,
            Transform playerTransform,
            RealisticAssetCatalog assetCatalog = null,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            float interactRadius = 3.2f,
            float highlightRadius = 6.5f)
        {
            Kind = kind;
            TerminalId = string.IsNullOrWhiteSpace(terminalId) ? kind.ToString() : terminalId;
            DisplayNameZh = string.IsNullOrWhiteSpace(displayNameZh) ? kind.ToString() : displayNameZh;
            TargetUiScreenName = string.IsNullOrWhiteSpace(targetUiScreenName) ? "SafehouseTerminal" : targetUiScreenName;
            _playerTransform = playerTransform;
            _playerRig = playerTransform != null ? playerTransform.GetComponent<ThirdPersonPlayerRig>() : null;
            _focusState = focusState;
            _audioController = audioController;
            InteractRadius = Mathf.Max(1.2f, interactRadius);
            HighlightRadius = Mathf.Max(InteractRadius, highlightRadius);
            PromptTextZh = $"[E] 打开{DisplayNameZh}";

            BuildTerminalVisuals(assetCatalog);
            UpdateProximityState();
        }

        private void OnEnable()
        {
            if (!ActiveTriggers.Contains(this))
            {
                ActiveTriggers.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveTriggers.Remove(this);
        }

        private void Update()
        {
            UpdateProximityState();

            if (!IsPlayerInRange) return;
            if (_focusState != null && !_focusState.IsGameplayInputEnabled) return;
            if (_playerRig != null && !_playerRig.enabled) return; // Mounted in vehicle -> E is reserved for dismount

            var kb = Keyboard.current;
            if (kb != null && kb.eKey.wasPressedThisFrame)
            {
                // Check before consuming E even when this terminal updates before the mount controller.
                if (_playerTransform != null && ContractWorldOrchestrator.HasActiveObjectiveInRange(_playerTransform.position))
                {
                    return;
                }

                if (!IsClosestInRangeTerminal() || PlayerVehicleMountController.WasInteractConsumedThisFrame) return;
                foreach (var mount in FindObjectsByType<PlayerVehicleMountController>(FindObjectsSortMode.None))
                    if (mount.HasCandidateFor(_playerTransform)) return;
                if (PlayerVehicleMountController.TryConsumeInteractKeyThisFrame())
                {
                    TriggerOpen();
                }
            }
        }

        public TerminalOpenRequest TriggerOpen()
        {
            OpenTriggerCount++;
            LastTriggeredTime = Time.unscaledTime;
            _audioController?.PlayInteract();

            var req = new TerminalOpenRequest(Kind, TerminalId, DisplayNameZh, TargetUiScreenName, transform.position);
            OnTerminalOpened?.Invoke(req);
            OnAnyTerminalOpened?.Invoke(req);
            return req;
        }

        private void UpdateProximityState()
        {
            if (_playerTransform == null)
            {
                IsPlayerInRange = false;
                SetHighlightVisual(false);
                return;
            }

            float dist = Vector3.Distance(_playerTransform.position, transform.position);
            IsPlayerInRange = dist <= InteractRadius;
            bool shouldHighlight = dist <= HighlightRadius;
            SetHighlightVisual(shouldHighlight);
        }

        private bool IsClosestInRangeTerminal()
        {
            if (_playerTransform == null) return true;
            float myDistSqr = (_playerTransform.position - transform.position).sqrMagnitude;

            for (int i = 0; i < ActiveTriggers.Count; i++)
            {
                var other = ActiveTriggers[i];
                if (other == null || other == this || !other.IsPlayerInRange) continue;
                float otherDistSqr = (_playerTransform.position - other.transform.position).sqrMagnitude;
                if (otherDistSqr < myDistSqr - 0.001f)
                {
                    return false;
                }
            }
            return true;
        }

        private void SetHighlightVisual(bool highlighted)
        {
            IsHighlighted = highlighted;
            if (_highlightLight != null)
            {
                _highlightLight.intensity = highlighted ? 12f : 3.5f;
                _highlightLight.range = highlighted ? 7.5f : 4.2f;
            }
            if (_screenMaterial != null)
            {
                float mult = highlighted ? 4.2f : 1.6f;
                _screenMaterial.SetColor("_EmissionColor", _baseAccentColor * mult);
            }
        }

        private void BuildTerminalVisuals(RealisticAssetCatalog catalog)
        {
            _baseAccentColor = ResolveAccentColor(Kind);

            GameObject propPrefab = ResolvePropPrefab(catalog, Kind);
            if (propPrefab != null)
            {
                int dummy = 0;
                NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    propPrefab,
                    transform,
                    TerminalId + "_Body",
                    transform.position,
                    transform.eulerAngles.y,
                    Kind == TerminalKind.StreetAtm ? 1.65f : 1.45f,
                    addBoxCollider: true,
                    addLodCulling: false,
                    ref dummy);
            }

            _screenMaterial = RealisticAssetCatalog.CreateEmissiveMaterial("Mat_Terminal_" + TerminalId, _baseAccentColor, _baseAccentColor, 2.5f);
            var screen = GameObject.CreatePrimitive(PrimitiveType.Cube);
            screen.name = TerminalId + "_HoloScreen";
            screen.transform.SetParent(transform, false);
            screen.transform.localPosition = new Vector3(0f, 1.55f, 0f);
            screen.transform.localScale = new Vector3(0.75f, 0.45f, 0.08f);
            screen.GetComponent<Renderer>().sharedMaterial = _screenMaterial;
            var col = screen.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            var lightGo = new GameObject(TerminalId + "_HighlightLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.15f, 0f);
            _highlightLight = lightGo.AddComponent<Light>();
            _highlightLight.type = LightType.Point;
            _highlightLight.color = _baseAccentColor;
            _highlightLight.range = 4.5f;
            _highlightLight.intensity = 4f;
            _highlightLight.shadows = LightShadows.None;
        }

        private static GameObject ResolvePropPrefab(RealisticAssetCatalog catalog, TerminalKind kind)
        {
            if (catalog == null) return null;
            switch (kind)
            {
                case TerminalKind.ArmoryBench: return catalog.lockerPrefab ?? catalog.tablePrefab;
                case TerminalKind.GarageTerminal: return catalog.toolCartPrefab ?? catalog.tablePrefab;
                case TerminalKind.ContractBoard: return catalog.tablePrefab ?? catalog.bigShelfPrefab;
                case TerminalKind.LaunderTerminal: return catalog.tablePrefab ?? catalog.utilityBoxPrefab;
                case TerminalKind.StreetAtm: return catalog.utilityBoxPrefab ?? catalog.lockerPrefab;
                default: return catalog.tablePrefab;
            }
        }

        private static Color ResolveAccentColor(TerminalKind kind)
        {
            switch (kind)
            {
                case TerminalKind.ArmoryBench: return new Color(1f, 0.45f, 0.18f);
                case TerminalKind.GarageTerminal: return new Color(0.2f, 0.78f, 1f);
                case TerminalKind.ContractBoard: return new Color(1f, 0.82f, 0.2f);
                case TerminalKind.LaunderTerminal: return new Color(0.18f, 0.95f, 0.58f);
                case TerminalKind.StreetAtm: return new Color(0.35f, 0.92f, 1f);
                default: return Color.cyan;
            }
        }

        public static List<InteractableTerminalTrigger> SpawnDefaultWorldTerminals(
            Transform parent,
            RealisticAssetCatalog catalog,
            Transform playerTransform,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null)
        {
            var spawned = new List<InteractableTerminalTrigger>(5);
            float sidewalkY = NeonDistrictWorldBuilder.SidewalkHeight + 0.04f;

            Vector3 armoryPos = FindAnchorOrFallback("Station_ArmoryBench", new Vector3(29.0f, sidewalkY, -27.8f));
            Vector3 garagePos = FindAnchorOrFallback("Station_VehicleShowroom", new Vector3(31.5f, sidewalkY, -26.0f)) + new Vector3(0f, 0f, 2.8f);
            Vector3 contractPos = FindAnchorOrFallback("Station_ContractLaunderTerminal", new Vector3(38.8f, sidewalkY, -27.5f));
            Vector3 launderPos = FindAnchorOrFallback("Station_SaveTerminal", new Vector3(38.8f, sidewalkY, -31.5f));
            Vector3 atmPos = new Vector3(11.5f, NeonDistrictWorldBuilder.SidewalkHeight, 14.5f);

            spawned.Add(CreateTerminal(parent, TerminalKind.ArmoryBench, "Terminal_ArmoryBench", "安全屋配装台", "GarageAndLoadout", armoryPos, 90f, catalog, playerTransform, focusState, audioController));
            spawned.Add(CreateTerminal(parent, TerminalKind.GarageTerminal, "Terminal_Garage", "车库展厅终端", "GarageAndLoadout", garagePos, 0f, catalog, playerTransform, focusState, audioController));
            spawned.Add(CreateTerminal(parent, TerminalKind.ContractBoard, "Terminal_ContractBoard", "战术合约板", "TacticalMapAndContracts", contractPos, 270f, catalog, playerTransform, focusState, audioController));
            spawned.Add(CreateTerminal(parent, TerminalKind.LaunderTerminal, "Terminal_Launder", "安全屋洗钱终端", "SafehouseTerminal", launderPos, 270f, catalog, playerTransform, focusState, audioController));
            spawned.Add(CreateTerminal(parent, TerminalKind.StreetAtm, "Terminal_StreetAtm", "街头 ATM 终端", "SafehouseTerminal", atmPos, 180f, catalog, playerTransform, focusState, audioController));

            return spawned;
        }

        private static InteractableTerminalTrigger CreateTerminal(
            Transform parent,
            TerminalKind kind,
            string id,
            string displayNameZh,
            string targetScreen,
            Vector3 pos,
            float yaw,
            RealisticAssetCatalog catalog,
            Transform playerTransform,
            RuntimeFocusState focusState,
            UrbanAudioController audioController)
        {
            var go = new GameObject(id);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            var trigger = go.AddComponent<InteractableTerminalTrigger>();
            trigger.Initialize(kind, id, displayNameZh, targetScreen, playerTransform, catalog, focusState, audioController);
            return trigger;
        }

        private static Vector3 FindAnchorOrFallback(string anchorName, Vector3 fallback)
        {
            var go = GameObject.Find(anchorName);
            return go != null ? go.transform.position : fallback;
        }
    }
}
