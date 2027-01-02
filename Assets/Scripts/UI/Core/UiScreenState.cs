using System;
using System.Collections.Generic;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using UnityEngine;

namespace NeonDistrict.UI.Core
{
    public enum UiScreenState
    {
        MainMenu = 0,
        GameplayHud = 1,
        TacticalMapAndContracts = 2,
        SafehouseTerminal = 3,
        GarageAndLoadout = 4,
        BlackMarketAndFactions = 5,
        PauseMenu = 6
    }

    public sealed class UiScreenDescriptor
    {
        public UiScreenState State { get; }
        public string PanelId { get; }
        public string DisplayNameZh { get; }
        public bool LocksCursor { get; }
        public bool PausesTime { get; }
        public bool BlocksGameplayInput { get; }

        public UiScreenDescriptor(
            UiScreenState state,
            string panelId,
            string displayNameZh,
            bool locksCursor,
            bool pausesTime,
            bool blocksGameplayInput)
        {
            State = state;
            PanelId = panelId;
            DisplayNameZh = displayNameZh;
            LocksCursor = locksCursor;
            PausesTime = pausesTime;
            BlocksGameplayInput = blocksGameplayInput;
        }
    }

    public static class UiScreenCatalog
    {
        private static readonly Dictionary<UiScreenState, UiScreenDescriptor> Descriptors =
            new Dictionary<UiScreenState, UiScreenDescriptor>
            {
                {
                    UiScreenState.MainMenu,
                    new UiScreenDescriptor(UiScreenState.MainMenu, "MainMenu", "主菜单", false, true, true)
                },
                {
                    UiScreenState.GameplayHud,
                    new UiScreenDescriptor(UiScreenState.GameplayHud, "GameplayHud", "实机 HUD", true, false, false)
                },
                {
                    UiScreenState.TacticalMapAndContracts,
                    new UiScreenDescriptor(UiScreenState.TacticalMapAndContracts, "TacticalMapAndContracts", "战术大地图与合约板", false, true, true)
                },
                {
                    UiScreenState.SafehouseTerminal,
                    new UiScreenDescriptor(UiScreenState.SafehouseTerminal, "SafehouseTerminal", "安全屋洗钱与财务终端", false, true, true)
                },
                {
                    UiScreenState.GarageAndLoadout,
                    new UiScreenDescriptor(UiScreenState.GarageAndLoadout, "GarageAndLoadout", "车库展厅与军械配装", false, true, true)
                },
                {
                    UiScreenState.BlackMarketAndFactions,
                    new UiScreenDescriptor(UiScreenState.BlackMarketAndFactions, "BlackMarketAndFactions", "动态黑市与势力声望", false, true, true)
                },
                {
                    UiScreenState.PauseMenu,
                    new UiScreenDescriptor(UiScreenState.PauseMenu, "PauseMenu", "暂停菜单", false, true, true)
                }
            };

        public static IReadOnlyCollection<UiScreenDescriptor> All => Descriptors.Values;

        public static UiScreenDescriptor Get(UiScreenState state)
        {
            return Descriptors.TryGetValue(state, out var descriptor)
                ? descriptor
                : Descriptors[UiScreenState.GameplayHud];
        }
    }

    public interface IUiScreenPanel
    {
        UiScreenState ScreenState { get; }
        GameObject RootObject { get; }
        bool IsVisible { get; }
        void SetVisible(bool visible);
        void Refresh();
    }

    [Serializable]
    public sealed class SaveSlotSummary
    {
        public int SlotIndex;
        public bool Exists;
        public bool IsCorrupted;
        public bool HasHealthyBackup;
        public string Label;
        public string TimestampText;
        public string SummaryText;

        public static List<SaveSlotSummary> CreateDefaultSlots(int count = 3)
        {
            var list = new List<SaveSlotSummary>(count);
            for (int i = 1; i <= count; i++)
            {
                list.Add(new SaveSlotSummary
                {
                    SlotIndex = i,
                    Exists = false,
                    IsCorrupted = false,
                    HasHealthyBackup = false,
                    Label = $"存档槽位 {i}",
                    TimestampText = "空槽位",
                    SummaryText = "暂无存档记录"
                });
            }
            return list;
        }
    }

    [Serializable]
    public sealed class UserSettingsData
    {
        public float MouseSensitivity = 1.0f;
        public float MasterVolume = 0.8f;
        public int QualityLevelIndex = 2;
        public bool ShowOnboardingHints = true;

        public UserSettingsData Clone()
        {
            return new UserSettingsData
            {
                MouseSensitivity = MouseSensitivity,
                MasterVolume = MasterVolume,
                QualityLevelIndex = QualityLevelIndex,
                ShowOnboardingHints = ShowOnboardingHints
            };
        }
    }

    public enum RadarBlipKind
    {
        District = 0,
        Facility = 1,
        Safehouse = 2,
        Police = 3,
        ContractObjective = 4,
        Vehicle = 5,
        Roadblock = 6,
        SearchZone = 7,
        ShadowTrailTarget = 8
    }

    public readonly struct TradePriceModifierState
    {
        public readonly string FactionId;
        public readonly string FactionDisplayName;
        public readonly int Reputation;
        public readonly double BaseFactionMultiplier;
        public readonly double ContractModifierDelta;
        public readonly double EffectiveMultiplier;
        public readonly string SourceReason;

        public bool IsDiscount => EffectiveMultiplier < 0.9999;
        public bool IsMarkup => EffectiveMultiplier > 1.0001;
        public double DeltaPercent => (EffectiveMultiplier - 1.0) * 100.0;

        public TradePriceModifierState(
            string factionId,
            string factionDisplayName,
            int reputation,
            double baseFactionMultiplier,
            double contractModifierDelta,
            double effectiveMultiplier,
            string sourceReason = "")
        {
            FactionId = factionId ?? string.Empty;
            FactionDisplayName = string.IsNullOrWhiteSpace(factionDisplayName) ? (factionId ?? string.Empty) : factionDisplayName;
            Reputation = reputation;
            BaseFactionMultiplier = baseFactionMultiplier;
            ContractModifierDelta = contractModifierDelta;
            EffectiveMultiplier = effectiveMultiplier;
            SourceReason = sourceReason ?? string.Empty;
        }

        public string FormatDeltaTagZh()
        {
            int pct = Mathf.RoundToInt((float)Math.Abs(DeltaPercent));
            if (IsDiscount) return $"折扣 -{pct}%";
            if (IsMarkup) return $"溢价 +{pct}%";
            return "平价 100%";
        }

        public string FormatCompactZh()
        {
            return $"{FactionDisplayName} {EffectiveMultiplier:F2}x({FormatDeltaTagZh()})";
        }
    }

    public readonly struct RadarBlipData
    {
        public readonly RadarBlipKind Kind;
        public readonly string Label;
        public readonly Vector3 WorldPosition;

        public RadarBlipData(RadarBlipKind kind, string label, Vector3 worldPosition)
        {
            Kind = kind;
            Label = label ?? string.Empty;
            WorldPosition = worldPosition;
        }
    }

    public sealed class HudSnapshot
    {
        public float Health = 100f;
        public float MaxHealth = 100f;
        public float Armor = 50f;
        public float MaxArmor = 100f;

        public string WeaponName = "M9A1 战术手枪";
        public int MagazineAmmo = 15;
        public int MagazineCapacity = 15;
        public int ReserveAmmo = 60;
        public bool IsReloading;

        public int WantedStars;
        public float WantedDecayRemainingSeconds;
        public float WantedDecayTotalSeconds = 25f;
        public bool PoliceLineOfSight;

        public long Cash = 1500;
        public long Bank = 8500;
        public long Dirty;
        public long Escrow;

        public bool HasActiveContract;
        public string ContractTitle = string.Empty;
        public string ContractStageLabel = string.Empty;
        public string ContractObjective = string.Empty;
        public float ContractRemainingSeconds;

        public bool IsDriving;
        public string VehicleName = string.Empty;
        public float SpeedKmh;
        public float NitroNormalized = 1f;
        public float VehicleDurabilityNormalized = 1f;
        public string VehicleStatusLabel = "街头使用";

        public Vector3 PlayerWorldPosition;
        public float PlayerYawDegrees;
        public Vector3? WaypointWorldPosition;
        public List<RadarBlipData> Blips = new List<RadarBlipData>();

        public string ContextPromptKey = string.Empty;
        public string ContextPromptAction = string.Empty;

        public bool ShowOnboarding = true;
        public string OnboardingTitle = "新手引导 · 法外账本";
        public string OnboardingBody = "WASD 移动 / Shift 冲刺 / C 蹲伏 / 空格 跳跃\nM 战术地图合约 · Tab 洗钱终端 · G 车库配装 · B 黑市声望 · F6 切换天气 · F9 总账核查";

        // V2: City alert, dynamic black-market tax, garage heist 4-stage progress & weather
        public CityAlertLevel CityAlertLevel = CityAlertLevel.Low;
        public string CityAlertDisplayName = "低警戒";
        public double BlackMarketFeeSurcharge;
        public double EffectiveBlackMarketFeeRate = 0.15;
        public int RoadblockCount;

        public bool IsGarageHeistActive;
        public GarageHeistStage GarageHeistStage = GarageHeistStage.None;

        public WeatherMode CurrentWeatherMode = WeatherMode.ClearDusk;
        public string WeatherDisplayName = "晴朗黄昏";

        // V2.3: Adaptive tactical minimap, pursuit search/roadblock layers & Shadow Trail HUD
        public List<Vector3> NavigationPathWorldPoints = new List<Vector3>();
        public List<Vector3> DiscoveredPolicePositions = new List<Vector3>();
        public List<Vector3> RoadblockPositions = new List<Vector3>();
        public bool HasPoliceSearchZone;
        public Vector3 PoliceSearchCenter;
        public float PoliceSearchRadius;
        public float PoliceSearchRemainingSeconds;
        public string PursuitPhaseLabel = string.Empty;
        public bool IsPlayerInCover;
        public bool IsVehicleDisguised;
        public string LastEvadeMethod = string.Empty;

        public bool IsShadowTrailActive;
        public ShadowTrailStage ShadowTrailStage = ShadowTrailStage.Available;
        public ShadowTrailTargetBehavior ShadowTrailTargetBehavior = ShadowTrailTargetBehavior.Normal;
        public float ShadowTrailDistanceMeters;
        public float ShadowTrailSuspicionNormalized;
        public float ShadowTrailLostContactRemainingSeconds;
        public float ShadowTrailInvestigationProgress;
        public bool ShadowTrailTooCloseWarning;
        public bool ShadowTrailTooFarWarning;
        public bool ShadowTrailCanRetry;
        public string ShadowTrailStatusHint = string.Empty;
    }
}
