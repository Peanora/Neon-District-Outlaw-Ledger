using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core
{
    public sealed class DomainAuditSummary
    {
        public bool AllChecksPassed { get; set; }
        public LedgerConservationReport LedgerReport { get; set; }
        public ReplayAuditReport ReplayReport { get; set; }
        public bool VehiclesCompliant { get; set; }
        public int OwnedVehicleCount { get; set; }
        public bool FactionsInBounds { get; set; }
        public bool CombatInBounds { get; set; }
        public bool EventLogMonotonic { get; set; }
        public int EventCount { get; set; }
        public bool HasActiveContract { get; set; }
        public string ActiveContractId { get; set; }
        public ContractStage ActiveContractStage { get; set; }
        public int ActiveSaveSlot { get; set; }
        public SaveLoadStatus LastLoadStatus { get; set; }
        public bool SaveHealthOk { get; set; }
        public string SaveHealthSummary { get; set; }
        public IReadOnlyList<SaveSlotHealthReport> SlotHealthReports { get; set; }
        public CityAlertLevel CurrentCityAlert { get; set; }
        public WeatherMode CurrentWeatherMode { get; set; }

        public string FormatForF9Display()
        {
            var sb = new StringBuilder();
            sb.AppendLine(AllChecksPassed ? "[F9 核查] 全部合规 (PASS)" : "[F9 核查] 存在异常 (FAIL)");
            sb.AppendLine(string.Format(
                "总账守恒: {0} | 差额={1} | 现金={2} 银行={3} 黑钱={4} 托管={5}",
                LedgerReport != null && LedgerReport.IsValid ? "OK" : "FAIL",
                LedgerReport != null ? LedgerReport.Discrepancy : 0,
                ReplayReport != null && ReplayReport.ReplayedAccounts != null ? ReplayReport.ReplayedAccounts.Cash : 0,
                ReplayReport != null && ReplayReport.ReplayedAccounts != null ? ReplayReport.ReplayedAccounts.Bank : 0,
                ReplayReport != null && ReplayReport.ReplayedAccounts != null ? ReplayReport.ReplayedAccounts.Dirty : 0,
                ReplayReport != null && ReplayReport.ReplayedAccounts != null ? ReplayReport.ReplayedAccounts.Escrow : 0));
            sb.AppendLine(string.Format(
                "事件重放: {0} | 事件数={1} | 差异数={2}",
                ReplayReport != null && ReplayReport.IsConsistent ? "一致" : "不一致",
                ReplayReport != null ? ReplayReport.EventCount : 0,
                ReplayReport != null && ReplayReport.MismatchDetails != null ? ReplayReport.MismatchDetails.Count : 0));
            sb.AppendLine(string.Format(
                "实体合规: 载具={0}({1}辆) | 势力={2} | 战斗数值={3} | 合约={4}",
                VehiclesCompliant ? "OK" : "FAIL",
                OwnedVehicleCount,
                FactionsInBounds ? "OK" : "FAIL",
                CombatInBounds ? "OK" : "FAIL",
                HasActiveContract ? (ActiveContractId + ":" + ActiveContractStage) : "空闲"));
            sb.AppendLine(string.Format(
                "存档健康: {0} | 槽位={1} | {2}",
                SaveHealthOk ? "OK" : "WARN",
                ActiveSaveSlot,
                SaveHealthSummary ?? string.Empty));
            sb.AppendLine(string.Format(
                "街区状态: 警戒={0} | 天气={1}",
                CurrentCityAlert,
                CurrentWeatherMode));
            return sb.ToString();
        }
    }

    public sealed class GameDomainSession
    {
        public const string StoreEquipmentRestrictedError = "STORE_EQUIPMENT_RESTRICTED";

        private static readonly FieldInfo VehicleOwnedField =
            typeof(VehicleRegistry).GetField("_ownedVehicles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VehicleSoldField =
            typeof(VehicleRegistry).GetField("_soldVehicleIds", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VehicleIdempotentOpsField =
            typeof(VehicleRegistry).GetField("_idempotentOps", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContractHistoryField =
            typeof(ContractStateMachine).GetField("_history", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContractActiveField =
            typeof(ContractStateMachine).GetField("_activeContract", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContractIdempotentOpsField =
            typeof(ContractStateMachine).GetField("_idempotentOps", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContractSettledByRunIdField =
            typeof(ContractStateMachine).GetField("_settledByRunId", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContractNextRunNumberField =
            typeof(ContractStateMachine).GetField("_nextRunNumber", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly DeterministicReplayEngine _replayEngine = new DeterministicReplayEngine();
        private WeatherLightingState _weatherState = WeatherLightingState.CreateDefault(WeatherMode.ClearDusk);
        private (string RunId, float? Seconds) _activeContractTimer;

        public ExternalConfigCatalog Catalog { get; private set; }
        public InitialEconomyConfig InitialEconomy { get; private set; }
        public DomainEventLog EventLog { get; private set; }
        public AccountLedger Ledger { get; private set; }
        public FactionReputationService Factions { get; private set; }
        public TradePriceModifierService TradePrices { get; private set; }
        public VehicleRegistry Vehicles { get; private set; }
        public ContractStateMachine Contracts { get; private set; }
        public PlayerCombatModel Combat { get; private set; }
        public CityAlertService CityAlert { get; private set; }
        public WeatherLightingState WeatherState { get { return _weatherState.Clone(); } }
        public AtomicSaveSlotStore SaveStore { get; private set; }

        public int ActiveSaveSlot { get; private set; }
        public SaveLoadStatus LastLoadStatus { get; private set; }
        public string LastLoadMessage { get; private set; }

        public GameDomainSession(
            ExternalConfigCatalog catalog,
            string saveDirectory = null,
            bool equipDefaultWeapons = true)
            : this(
                catalog,
                new AtomicSaveSlotStore(
                    string.IsNullOrWhiteSpace(saveDirectory)
                        ? Path.Combine(Path.GetTempPath(), "NeonDistrictSaves")
                        : saveDirectory),
                equipDefaultWeapons)
        {
        }

        public GameDomainSession(
            ExternalConfigCatalog catalog,
            AtomicSaveSlotStore saveStore,
            bool equipDefaultWeapons = true)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (saveStore == null) throw new ArgumentNullException("saveStore");

            Catalog = catalog;
            SaveStore = saveStore;
            ActiveSaveSlot = 0;
            LastLoadStatus = SaveLoadStatus.NotFound;
            LastLoadMessage = "Fresh session";

            InitializeFresh(CloneEconomy(catalog.Data.InitialEconomy), equipDefaultWeapons);
        }

        public static GameDomainSession CreateFromCatalogFile(
            string catalogPath,
            string saveDirectory = null,
            bool equipDefaultWeapons = true)
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            return new GameDomainSession(catalog, saveDirectory, equipDefaultWeapons);
        }

        public CityAlertState GetCityAlertState()
        {
            return CityAlert.GetState();
        }

        public CityAlertState RecordCrimeEvent(int crimeWeight, int currentWantedLevel, string idempotencyKey = "")
        {
            return CityAlert.RecordCrimeEvent(crimeWeight, currentWantedLevel, idempotencyKey);
        }

        public CityAlertState DecayCityAlert(double elapsedSeconds)
        {
            return CityAlert.DecayAlert(elapsedSeconds);
        }

        public double GetEffectiveBlackMarketFeeRate(string channelId)
        {
            LaunderChannelConfig channel;
            if (string.IsNullOrWhiteSpace(channelId) || !Catalog.TryGetLaunderChannel(channelId, out channel))
            {
                throw new ArgumentException("Unknown launder channel: " + channelId, "channelId");
            }

            int minWanted = Catalog.Data != null && Catalog.Data.Limits != null ? Catalog.Data.Limits.MinWantedLevel : 0;
            int maxWanted = Catalog.Data != null && Catalog.Data.Limits != null ? Catalog.Data.Limits.MaxWantedLevel : 5;
            int clampedWanted = Math.Max(minWanted, Math.Min(maxWanted, Combat.WantedLevel));

            double minRate = Math.Max(0.0, Math.Min(1.0, channel.MinFeeRate));
            double maxRate = Math.Max(minRate, Math.Min(1.0, channel.MaxFeeRate));
            double alertSurcharge = CityAlert != null ? CityAlert.GetBlackMarketFeeSurcharge() : 0.0;
            double rawRate = channel.BaseFeeRate + clampedWanted * channel.WantedSurchargePerStar + alertSurcharge;
            return Math.Max(minRate, Math.Min(maxRate, rawRate));
        }

        public bool IsStoreEquipmentRestricted(string itemId)
        {
            return CityAlert != null && CityAlert.IsEquipmentRestricted(itemId);
        }

        public LedgerResult PurchaseWeapon(string weaponId, AccountType paymentAccount, string idempotencyKey)
        {
            if (IsStoreEquipmentRestricted(weaponId))
            {
                return LedgerResult.Failure(
                    StoreEquipmentRestrictedError,
                    string.Format("当前街区处于{0}，正规商店已临时限购高危装备: {1}。", GetCityAlertState().DisplayName, weaponId));
            }

            WeaponConfig cfg;
            if (string.IsNullOrWhiteSpace(weaponId) || !Catalog.TryGetWeapon(weaponId, out cfg))
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Unknown weapon: " + weaponId);
            }

            LedgerResult res = Ledger.RecordExpense(
                paymentAccount,
                cfg.Price,
                TransactionPurpose.WeaponPurchase,
                idempotencyKey,
                "Buy weapon " + cfg.Id);
            if (res.Ok && !res.IsIdempotentReplay)
            {
                int existingSlot = FindEquippedWeaponSlot(cfg.Id);
                if (existingSlot < 0)
                {
                    int initialReserve = cfg.MagazineSize > 0
                        ? Math.Min(cfg.MagazineSize * 2, cfg.MaxReserveAmmo)
                        : 0;
                    Combat.EquipWeapon(cfg, cfg.MagazineSize, initialReserve);
                }
                else if (cfg.MagazineSize > 0)
                {
                    Combat.AddReserveAmmo(existingSlot, cfg.MagazineSize);
                }
            }
            return res;
        }

        public LedgerResult PurchaseArmor(string armorItemId, AccountType paymentAccount, string idempotencyKey)
        {
            if (IsStoreEquipmentRestricted(armorItemId))
            {
                return LedgerResult.Failure(
                    StoreEquipmentRestrictedError,
                    string.Format("当前街区处于{0}，正规商店已临时限购护甲装备: {1}。", GetCityAlertState().DisplayName, armorItemId));
            }

            return Combat.PurchaseArmorItem(armorItemId, paymentAccount, idempotencyKey);
        }

        public VehicleOperationResult PurchaseVehicle(string vehicleId, AccountType paymentAccount, string idempotencyKey)
        {
            if (IsStoreEquipmentRestricted(vehicleId))
            {
                return VehicleOperationResult.Failure(
                    StoreEquipmentRestrictedError,
                    string.Format("当前街区处于{0}，正规车行已临时限购高危载具: {1}。", GetCityAlertState().DisplayName, vehicleId));
            }

            return Vehicles.PurchaseVehicle(vehicleId, paymentAccount, idempotencyKey);
        }

        public LedgerResult LaunderDirtyMoney(
            long grossAmount,
            string channelId,
            string idempotencyKey,
            string note = "")
        {
            return LaunderDirtyMoney(grossAmount, Combat.WantedLevel, channelId, idempotencyKey, note);
        }

        public LedgerResult LaunderDirtyMoney(
            long grossAmount,
            int wantedLevel,
            string channelId,
            string idempotencyKey,
            string note = "")
        {
            double surcharge = CityAlert != null ? CityAlert.GetBlackMarketFeeSurcharge() : 0.0;
            return Ledger.LaunderDirtyMoney(grossAmount, wantedLevel, channelId, idempotencyKey, note, surcharge);
        }

        public VehicleOperationResult PurchaseVehicleUpgrade(
            string vehicleId,
            VehicleUpgradeType upgradeType,
            AccountType paymentAccount,
            string idempotencyKey)
        {
            return Vehicles.PurchaseUpgrade(vehicleId, upgradeType, paymentAccount, idempotencyKey);
        }

        public ContractOperationResult AdvanceGarageHeistStage(GarageHeistStage nextStage, string idempotencyKey)
        {
            return Contracts.AdvanceGarageHeistStage(nextStage, idempotencyKey);
        }

        public ContractOperationResult FailGarageHeistVehicleDestroyed(string targetVehicleId, string idempotencyKey)
        {
            return Contracts.FailContractVehicleDestroyed(targetVehicleId, idempotencyKey);
        }

        public ContractOperationResult AdvanceShadowTrailStage(
            ShadowTrailStage nextStage,
            string idempotencyKey,
            ShadowTrailDeliveryChoice choice = ShadowTrailDeliveryChoice.None)
        {
            return Contracts.AdvanceShadowTrailStage(nextStage, idempotencyKey, choice);
        }

        public ContractOperationResult ChooseShadowTrailDelivery(
            ShadowTrailDeliveryChoice choice,
            string idempotencyKey)
        {
            return Contracts.ChooseShadowTrailDelivery(choice, idempotencyKey);
        }

        public ContractOperationResult SettleShadowTrailContract(string runId, string idempotencyKey)
        {
            return Contracts.SettleShadowTrail(runId, idempotencyKey);
        }

        public long CalculateTradePrice(string factionId, long basePrice)
        {
            return TradePrices != null
                ? TradePrices.CalculateFinalPrice(factionId, basePrice)
                : Factions.CalculateAdjustedPrice(factionId, basePrice);
        }

        public WeatherLightingState GetWeatherLightingState()
        {
            return _weatherState.Clone();
        }

        public WeatherLightingState SetWeatherLightingState(
            WeatherMode mode,
            string idempotencyKey = "",
            string reason = "")
        {
            return SetWeatherLightingState(CreateWeatherStateForMode(mode), idempotencyKey, reason);
        }

        public WeatherLightingState SetWeatherLightingState(
            WeatherLightingState newState,
            string idempotencyKey = "",
            string reason = "")
        {
            WeatherLightingState normalized = NormalizeWeatherState(newState);
            WeatherMode previousMode = _weatherState != null ? _weatherState.Mode : WeatherMode.ClearDusk;
            _weatherState = normalized;

            if (normalized.Mode != previousMode && EventLog != null)
            {
                EventLog.Append(
                    DomainEventType.WeatherModeChanged,
                    "weather",
                    idempotencyKey ?? string.Empty,
                    null,
                    null,
                    TransactionPurpose.General,
                    0,
                    0,
                    0,
                    string.Empty,
                    string.IsNullOrEmpty(reason) ? ("Switch weather to " + normalized.Mode) : reason,
                    new Dictionary<string, string>
                    {
                        { "fromMode", previousMode.ToString() },
                        { "toMode", normalized.Mode.ToString() },
                        { "presetId", normalized.PresetId ?? string.Empty }
                    });
            }

            return _weatherState.Clone();
        }

        public GameSaveSnapshot CaptureSnapshot(int slotIndex, string label = "", float? contractRemainingSeconds = null)
        {
            var playerState = new PlayerSaveState
            {
                Health = Combat.Health,
                Armor = Combat.Armor,
                WantedLevel = Combat.WantedLevel,
                WantedCooldownRemaining = Combat.WantedCooldownRemaining,
                ActiveWeaponSlot = Combat.ActiveSlot
            };

            IReadOnlyList<WeaponSlotState> weapons = Combat.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponSlotState w = weapons[i];
                playerState.Weapons.Add(new WeaponSaveState
                {
                    SlotIndex = w.SlotIndex,
                    WeaponId = w.WeaponId,
                    MagazineAmmo = w.MagazineAmmo,
                    ReserveAmmo = w.ReserveAmmo
                });
            }

            var vehicles = new List<VehicleSaveState>();
            var vehicleUpgrades = new List<VehicleUpgradeAndInsuranceState>();
            IReadOnlyList<VehicleRecord> owned = Vehicles.GetAllOwnedVehicles();
            for (int i = 0; i < owned.Count; i++)
            {
                VehicleRecord v = owned[i];
                VehicleUpgradeAndInsuranceState upgrades = v.Upgrades != null
                    ? v.Upgrades.Clone()
                    : new VehicleUpgradeAndInsuranceState();
                vehicles.Add(new VehicleSaveState
                {
                    VehicleId = v.VehicleId,
                    State = v.State,
                    Durability = v.Durability,
                    MaxDurability = v.MaxDurability,
                    NitroCapacity = v.NitroCapacity,
                    PurchasePrice = v.PurchasePrice,
                    IsSpawnedInScene = v.IsSpawnedInScene,
                    Upgrades = upgrades.Clone()
                });
                vehicleUpgrades.Add(upgrades);
            }

            var factions = new List<FactionSaveState>();
            IReadOnlyList<FactionStanding> standings = Factions.GetAllStandings();
            for (int i = 0; i < standings.Count; i++)
            {
                FactionStanding f = standings[i];
                factions.Add(new FactionSaveState
                {
                    FactionId = f.FactionId,
                    Reputation = f.Reputation
                });
            }

            var history = new List<ContractSaveState>();
            IReadOnlyList<ActiveContractState> contractHistory = Contracts.History;
            for (int i = 0; i < contractHistory.Count; i++)
            {
                history.Add(ToContractSaveState(contractHistory[i]));
            }

            var events = new List<DomainEvent>(EventLog.Count);
            IReadOnlyList<DomainEvent> logEvents = EventLog.Events;
            for (int i = 0; i < logEvents.Count; i++)
            {
                events.Add(CloneEvent(logEvents[i]));
            }

            var active = Contracts.ActiveContract;
            // Only a save without a live world clock needs the current session's last reading.
            if (active != null && active.RunId == _activeContractTimer.RunId)
                contractRemainingSeconds ??= _activeContractTimer.Seconds;

            var tradeModifiers = new List<TradePriceModifierEntry>();
            if (TradePrices != null)
            {
                IReadOnlyList<TradePriceModifierEntry> currentMods = TradePrices.GetAllModifiers();
                for (int i = 0; i < currentMods.Count; i++)
                {
                    tradeModifiers.Add(currentMods[i].Clone());
                }
            }

            return new GameSaveSnapshot
            {
                SlotIndex = slotIndex,
                Label = label ?? string.Empty,
                SavedAtUtc = DateTime.UtcNow.ToString("O"),
                InitialEconomy = CloneEconomy(InitialEconomy),
                Accounts = Ledger.GetSnapshot(),
                Player = playerState,
                Vehicles = vehicles,
                Factions = factions,
                ActiveContract = active != null ? ToContractSaveState(active, contractRemainingSeconds) : null,
                ContractHistory = history,
                Events = events,
                CityAlert = CityAlert.GetState(),
                VehicleUpgrades = vehicleUpgrades,
                WeatherState = _weatherState.Clone(),
                TradePriceModifiers = tradeModifiers
            };
        }

        public SaveSlotWriteResult SaveToSlot(int slotIndex, string label = "", float? contractRemainingSeconds = null)
        {
            GameSaveSnapshot snapshot = CaptureSnapshot(slotIndex, label, contractRemainingSeconds);
            SaveSlotWriteResult result = SaveStore.SaveSlot(slotIndex, snapshot);
            if (result.Ok)
            {
                _activeContractTimer = (snapshot.ActiveContract?.RunId, snapshot.ActiveContract?.RemainingTimeSeconds);
                ActiveSaveSlot = slotIndex;
                LastLoadStatus = SaveLoadStatus.LoadedPrimary;
                LastLoadMessage = "Saved slot " + slotIndex;
            }
            return result;
        }

        public SaveSlotLoadResult LoadFromSlot(int slotIndex)
        {
            SaveSlotLoadResult result = SaveStore.LoadSlot(slotIndex);
            LastLoadStatus = result.Status;

            if (result.LoadedSuccessfully)
            {
                RestoreFromSnapshot(result.Snapshot);
                ActiveSaveSlot = slotIndex;
                LastLoadMessage = result.Status == SaveLoadStatus.RolledBackToBackup
                    ? "Rolled back to healthy backup: " + result.PrimaryError
                    : (result.MigratedFromVersion > 0
                        ? "Loaded and migrated from schema v" + result.MigratedFromVersion
                        : "Loaded primary slot " + slotIndex);
            }
            else if (result.Status == SaveLoadStatus.CorruptedNoBackup)
            {
                LastLoadMessage = "Rejected corrupted save: " + result.PrimaryError;
            }
            else
            {
                LastLoadMessage = "Save slot " + slotIndex + " not found";
            }

            return result;
        }

        public void RestoreFromSnapshot(GameSaveSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException("snapshot");

            InitialEconomy = CloneEconomy(snapshot.InitialEconomy ?? Catalog.Data.InitialEconomy);
            EventLog = new DomainEventLog();

            AccountSnapshot targetAccounts = snapshot.Accounts ?? new AccountSnapshot();
            var savedEvents = new List<DomainEvent>();
            if (snapshot.Events != null)
            {
                for (int i = 0; i < snapshot.Events.Count; i++)
                {
                    if (snapshot.Events[i] != null)
                    {
                        savedEvents.Add(CloneEvent(snapshot.Events[i]));
                    }
                }
            }

            var orderedEvents = new List<DomainEvent>(savedEvents);
            orderedEvents.Sort((a, b) => a.SequenceNumber.CompareTo(b.SequenceNumber));

            Ledger = RestoreLedgerFromEvents(InitialEconomy, orderedEvents, targetAccounts);
            Factions = new FactionReputationService(Catalog, EventLog);

            if (snapshot.Factions != null)
            {
                for (int i = 0; i < snapshot.Factions.Count; i++)
                {
                    FactionSaveState fs = snapshot.Factions[i];
                    FactionStanding standing;
                    if (Factions.TryGetStanding(fs.FactionId, out standing))
                    {
                        int delta = fs.Reputation - standing.Reputation;
                        if (delta != 0)
                        {
                            Factions.ApplyReputationDelta(standing.FactionId, delta, "RestoreSnapshot");
                        }
                    }
                }
            }

            Vehicles = new VehicleRegistry(Catalog, Ledger, EventLog, Factions);
            var ownedVehicleMap = VehicleOwnedField != null
                ? VehicleOwnedField.GetValue(Vehicles) as Dictionary<string, VehicleRecord>
                : null;
            if (snapshot.Vehicles != null)
            {
                for (int i = 0; i < snapshot.Vehicles.Count; i++)
                {
                    VehicleSaveState vs = snapshot.Vehicles[i];
                    Vehicles.RegisterOwnedVehicle(vs.VehicleId, vs.State, vs.Durability);
                    if (ownedVehicleMap != null)
                    {
                        VehicleRecord rec;
                        if (ownedVehicleMap.TryGetValue(vs.VehicleId, out rec))
                        {
                            if (vs.PurchasePrice > 0)
                            {
                                rec.PurchasePrice = vs.PurchasePrice;
                            }

                            VehicleUpgradeAndInsuranceState upState = null;
                            if (snapshot.VehicleUpgrades != null && i < snapshot.VehicleUpgrades.Count && snapshot.VehicleUpgrades[i] != null)
                            {
                                upState = snapshot.VehicleUpgrades[i];
                            }
                            else if (vs.Upgrades != null)
                            {
                                upState = vs.Upgrades;
                            }

                            if (upState != null)
                            {
                                ApplyRestoredVehicleUpgrades(rec, upState, vs);
                            }
                        }
                    }
                }
            }
            RestoreVehicleHistoryFromEvents(orderedEvents);

            bool hasSavedWeapons = snapshot.Player != null && snapshot.Player.Weapons != null && snapshot.Player.Weapons.Count > 0;
            Combat = new PlayerCombatModel(Catalog, Ledger, EventLog, !hasSavedWeapons);
            if (snapshot.Player != null)
            {
                Combat.SetHealth(snapshot.Player.Health);
                Combat.SetArmor(snapshot.Player.Armor);
                if (snapshot.Player.WantedLevel > 0)
                {
                    Combat.AddWantedHeat(snapshot.Player.WantedLevel, "RestoreSnapshot");
                    // Older saves without a timer use zero and keep the full cooldown.
                    double remaining = snapshot.Player.WantedCooldownRemaining;
                    if (remaining > 0 && remaining < Combat.WantedCooldownRemaining)
                    {
                        Combat.TickWantedCooldown(Combat.WantedCooldownRemaining - remaining);
                    }
                }

                if (hasSavedWeapons)
                {
                    for (int i = 0; i < snapshot.Player.Weapons.Count; i++)
                    {
                        WeaponSaveState ws = snapshot.Player.Weapons[i];
                        WeaponConfig wcfg;
                        if (Catalog.TryGetWeapon(ws.WeaponId, out wcfg))
                        {
                            Combat.EquipWeapon(wcfg, ws.MagazineAmmo, ws.ReserveAmmo);
                        }
                    }
                    Combat.SwitchWeapon(snapshot.Player.ActiveWeaponSlot);
                }
            }

            TradePrices = new TradePriceModifierService(Factions, EventLog);
            TradePrices.RestoreModifiers(snapshot.TradePriceModifiers);

            Contracts = new ContractStateMachine(Catalog, Ledger, Factions, Vehicles, EventLog, TradePrices);
            RestoreContractsFromSnapshotAndEvents(snapshot, orderedEvents);

            CityAlert = new CityAlertService(Catalog, EventLog);
            CityAlert.RestoreState(snapshot.CityAlert);

            _weatherState = snapshot.WeatherState != null
                ? NormalizeWeatherState(snapshot.WeatherState)
                : CreateWeatherStateForMode(WeatherMode.ClearDusk);

            // Restore the exact saved event log so sequence numbers continue cleanly from N+1
            EventLog.LoadEvents(savedEvents);

            var active = Contracts.ActiveContract;
            _activeContractTimer = (active?.RunId, snapshot.ActiveContract?.RemainingTimeSeconds);
            if (active != null && _activeContractTimer.Seconds == 0f)
            {
                Contracts.AbortOrFailContract(active.ContractId, "ContractTimeout",
                    "contract_timeout_" + active.RunId, isAbort: false);
            }
        }

        private AccountLedger RestoreLedgerFromEvents(
            InitialEconomyConfig initialEconomy,
            List<DomainEvent> orderedEvents,
            AccountSnapshot targetAccounts)
        {
            var replayed = new AccountLedger(initialEconomy, Catalog, EventLog);
            bool replayedOk = true;

            for (int i = 0; i < orderedEvents.Count; i++)
            {
                DomainEvent evt = orderedEvents[i];
                if (evt == null) continue;

                LedgerResult res = null;
                switch (evt.EventType)
                {
                    case DomainEventType.LedgerIncome:
                        if (evt.ToAccount.HasValue)
                        {
                            res = replayed.RecordIncome(evt.ToAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerExpense:
                        if (evt.FromAccount.HasValue)
                        {
                            res = replayed.RecordExpense(evt.FromAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerTransfer:
                        if (evt.FromAccount.HasValue && evt.ToAccount.HasValue)
                        {
                            res = replayed.Transfer(evt.FromAccount.Value, evt.ToAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowLock:
                        if (evt.FromAccount.HasValue)
                        {
                            res = replayed.LockEscrow(evt.FromAccount.Value, evt.Amount, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowRefund:
                        if (evt.ToAccount.HasValue)
                        {
                            res = replayed.RefundEscrow(evt.ToAccount.Value, evt.Amount, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowForfeit:
                        res = replayed.ForfeitEscrow(evt.Amount, evt.IdempotencyKey, evt.Reason);
                        break;
                    case DomainEventType.LedgerLaunder:
                        double surcharge = 0d;
                        if (evt.Metadata != null)
                        {
                            string surchargeStr;
                            if (evt.Metadata.TryGetValue("alertFeeSurcharge", out surchargeStr))
                            {
                                double.TryParse(surchargeStr, NumberStyles.Float, CultureInfo.InvariantCulture, out surcharge);
                            }
                        }
                        res = replayed.LaunderDirtyMoney(evt.Amount, evt.WantedLevel, evt.ChannelId, evt.IdempotencyKey, evt.Reason, surcharge);
                        break;
                }

                if (res != null && !res.Ok)
                {
                    replayedOk = false;
                    break;
                }
            }

            if (replayedOk
                && replayed.Cash == targetAccounts.Cash
                && replayed.Bank == targetAccounts.Bank
                && replayed.Dirty == targetAccounts.Dirty
                && replayed.Escrow == targetAccounts.Escrow)
            {
                return replayed;
            }

            return new AccountLedger(
                targetAccounts.Cash,
                targetAccounts.Bank,
                targetAccounts.Dirty,
                targetAccounts.Escrow,
                Catalog,
                EventLog);
        }

        private void RestoreVehicleHistoryFromEvents(List<DomainEvent> orderedEvents)
        {
            var soldSet = VehicleSoldField != null
                ? VehicleSoldField.GetValue(Vehicles) as HashSet<string>
                : null;
            var idempotentOps = VehicleIdempotentOpsField != null
                ? VehicleIdempotentOpsField.GetValue(Vehicles) as Dictionary<string, VehicleOperationResult>
                : null;

            var txByKey = new Dictionary<string, LedgerTransaction>(StringComparer.Ordinal);
            IReadOnlyList<LedgerTransaction> transactions = Ledger.Transactions;
            for (int i = 0; i < transactions.Count; i++)
            {
                LedgerTransaction tx = transactions[i];
                if (tx != null && !string.IsNullOrEmpty(tx.IdempotencyKey))
                {
                    txByKey[tx.IdempotencyKey] = tx;
                }
            }

            var trackedSold = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < orderedEvents.Count; i++)
            {
                DomainEvent evt = orderedEvents[i];
                if (evt == null || evt.Metadata == null)
                {
                    continue;
                }

                if (evt.EventType == DomainEventType.VehicleUpgradePurchased)
                {
                    if (idempotentOps != null && !string.IsNullOrEmpty(evt.IdempotencyKey))
                    {
                        VehicleRecord upRec;
                        Vehicles.TryGetVehicle(evt.AggregateId, out upRec);
                        LedgerTransaction matchedUpTx;
                        LedgerResult upLedgerRes = txByKey.TryGetValue(evt.IdempotencyKey, out matchedUpTx)
                            ? LedgerResult.Success(matchedUpTx)
                            : null;
                        idempotentOps[evt.IdempotencyKey] = VehicleOperationResult.Success(
                            upRec,
                            upLedgerRes,
                            false,
                            evt.Amount,
                            0,
                            evt.Amount);
                    }
                    continue;
                }

                if (evt.EventType != DomainEventType.VehicleStateChanged)
                {
                    continue;
                }

                string vehicleId = evt.AggregateId;
                if (string.IsNullOrEmpty(vehicleId)) continue;

                string action;
                evt.Metadata.TryGetValue("action", out action);
                if (string.Equals(action, "Sell", StringComparison.Ordinal))
                {
                    trackedSold.Add(vehicleId);
                }
                else if (string.Equals(action, "Purchase", StringComparison.Ordinal)
                    || string.Equals(action, "Register", StringComparison.Ordinal))
                {
                    trackedSold.Remove(vehicleId);
                }

                if (idempotentOps != null && !string.IsNullOrEmpty(evt.IdempotencyKey))
                {
                    VehicleRecord recSnapshot;
                    if (!Vehicles.TryGetVehicle(vehicleId, out recSnapshot))
                    {
                        VehicleConfig cfg;
                        if (Catalog.TryGetVehicle(vehicleId, out cfg))
                        {
                            VehicleState parsedState = VehicleState.GarageParked;
                            string toStateStr;
                            if (evt.Metadata.TryGetValue("toState", out toStateStr))
                            {
                                Enum.TryParse(toStateStr, out parsedState);
                            }

                            int durability = cfg.MaxDurability;
                            string durStr;
                            if (evt.Metadata.TryGetValue("durability", out durStr))
                            {
                                int.TryParse(durStr, out durability);
                            }

                            recSnapshot = new VehicleRecord
                            {
                                VehicleId = cfg.Id,
                                DisplayName = cfg.DisplayName,
                                VehicleClass = cfg.VehicleClass,
                                State = parsedState,
                                Durability = durability,
                                MaxDurability = cfg.MaxDurability,
                                PurchasePrice = cfg.Price,
                                RepairCostBase = cfg.RepairCostBase,
                                ImpoundFine = cfg.ImpoundFine,
                                IsSpawnedInScene = parsedState == VehicleState.StreetInUse
                            };
                        }
                    }

                    LedgerTransaction matchedTx;
                    LedgerResult ledgerRes = txByKey.TryGetValue(evt.IdempotencyKey, out matchedTx)
                        ? LedgerResult.Success(matchedTx)
                        : null;
                    idempotentOps[evt.IdempotencyKey] = VehicleOperationResult.Success(recSnapshot, ledgerRes);
                }
            }

            if (soldSet != null)
            {
                foreach (string soldId in trackedSold)
                {
                    if (!Vehicles.IsOwned(soldId))
                    {
                        soldSet.Add(soldId);
                    }
                }
            }
        }

        private void RestoreContractsFromSnapshotAndEvents(GameSaveSnapshot snapshot, List<DomainEvent> orderedEvents)
        {
            var historyList = ContractHistoryField != null
                ? ContractHistoryField.GetValue(Contracts) as List<ActiveContractState>
                : null;
            var idempotentOps = ContractIdempotentOpsField != null
                ? ContractIdempotentOpsField.GetValue(Contracts) as Dictionary<string, ContractOperationResult>
                : null;
            var settledByRunId = ContractSettledByRunIdField != null
                ? ContractSettledByRunIdField.GetValue(Contracts) as Dictionary<string, ContractOperationResult>
                : null;

            var statesByRunId = new Dictionary<string, ActiveContractState>(StringComparer.Ordinal);
            long maxRunNumber = 0;

            if (historyList != null)
            {
                if (snapshot.ContractHistory != null && snapshot.ContractHistory.Count > 0)
                {
                    for (int i = 0; i < snapshot.ContractHistory.Count; i++)
                    {
                        ActiveContractState restored = FromContractSaveState(snapshot.ContractHistory[i]);
                        if (restored == null) continue;
                        historyList.Add(restored);
                        if (!string.IsNullOrEmpty(restored.RunId))
                        {
                            statesByRunId[restored.RunId] = restored;
                            maxRunNumber = Math.Max(maxRunNumber, ParseRunNumber(restored.RunId));
                            if (settledByRunId != null && restored.Stage == ContractStage.Completed)
                            {
                                settledByRunId[restored.RunId] = ContractOperationResult.Success(restored);
                            }
                        }
                    }
                }
                else
                {
                    // Reconstruct terminal contract history from events when snapshot.ContractHistory is empty
                    var reconstructed = new Dictionary<string, ActiveContractState>(StringComparer.Ordinal);
                    for (int i = 0; i < orderedEvents.Count; i++)
                    {
                        DomainEvent evt = orderedEvents[i];
                        if (evt == null || evt.EventType != DomainEventType.ContractStageChanged || evt.Metadata == null)
                        {
                            continue;
                        }

                        string runId;
                        evt.Metadata.TryGetValue("runId", out runId);
                        if (string.IsNullOrEmpty(runId)) continue;

                        string contractId;
                        if (!evt.Metadata.TryGetValue("contractId", out contractId) || string.IsNullOrEmpty(contractId))
                        {
                            contractId = evt.AggregateId;
                        }

                        ContractStage toStage;
                        string toStageStr;
                        if (!evt.Metadata.TryGetValue("toStage", out toStageStr) || !Enum.TryParse(toStageStr, out toStage))
                        {
                            continue;
                        }

                        ContractApproach approach = ContractApproach.None;
                        string approachStr;
                        if (evt.Metadata.TryGetValue("approach", out approachStr))
                        {
                            Enum.TryParse(approachStr, out approach);
                        }

                        ActiveContractState state;
                        if (!reconstructed.TryGetValue(runId, out state))
                        {
                            ContractConfig cfg;
                            bool hasCfg = Catalog.TryGetContract(contractId, out cfg);
                            state = new ActiveContractState
                            {
                                RunId = runId,
                                ContractId = hasCfg ? cfg.Id : contractId,
                                Title = hasCfg ? cfg.Title : string.Empty,
                                FactionId = hasCfg ? cfg.FactionId : string.Empty,
                                RivalFactionId = hasCfg ? cfg.RivalFactionId : string.Empty,
                                DepositAccount = AccountType.Cash,
                                LockedDeposit = hasCfg ? cfg.DepositAmount : 0,
                                InvolvedVehicleId = string.Empty
                            };
                            reconstructed[runId] = state;
                        }

                        state.Stage = toStage;
                        if (approach != ContractApproach.None)
                        {
                            state.Approach = approach;
                        }

                        if (toStage == ContractStage.Completed || toStage == ContractStage.Aborted || toStage == ContractStage.Failed)
                        {
                            state.EscrowSettled = true;
                            if (toStage == ContractStage.Completed)
                            {
                                state.RewardClaimed = true;
                            }
                            historyList.Add(state);
                            statesByRunId[runId] = state;
                            maxRunNumber = Math.Max(maxRunNumber, ParseRunNumber(runId));
                        }
                    }
                }
            }

            ContractSaveState ac = snapshot.ActiveContract;
            ActiveContractState restoredActive = null;
            if (ac != null
                && ac.Stage != ContractStage.Inactive
                && ac.Stage != ContractStage.Completed
                && ac.Stage != ContractStage.Aborted
                && ac.Stage != ContractStage.Failed)
            {
                restoredActive = FromContractSaveState(ac);
                if (restoredActive != null && ContractActiveField != null)
                {
                    ContractActiveField.SetValue(Contracts, restoredActive);
                    if (!string.IsNullOrEmpty(restoredActive.RunId))
                    {
                        statesByRunId[restoredActive.RunId] = restoredActive;
                        maxRunNumber = Math.Max(maxRunNumber, ParseRunNumber(restoredActive.RunId));
                    }
                }
            }

            if (ContractNextRunNumberField != null)
            {
                long countBasedNext = (historyList != null ? historyList.Count : 0) + (restoredActive != null ? 1 : 0) + 1;
                long nextRunNumber = Math.Max(maxRunNumber + 1, countBasedNext);
                ContractNextRunNumberField.SetValue(Contracts, nextRunNumber);
            }

            if (idempotentOps != null)
            {
                for (int i = 0; i < orderedEvents.Count; i++)
                {
                    DomainEvent evt = orderedEvents[i];
                    if (evt == null
                        || evt.EventType != DomainEventType.ContractStageChanged
                        || string.IsNullOrEmpty(evt.IdempotencyKey))
                    {
                        continue;
                    }

                    ActiveContractState matched = null;
                    string runId = null;
                    if (evt.Metadata != null && evt.Metadata.TryGetValue("runId", out runId) && !string.IsNullOrEmpty(runId))
                    {
                        statesByRunId.TryGetValue(runId, out matched);
                    }

                    if (matched == null)
                    {
                        string contractId = evt.AggregateId;
                        if (evt.Metadata != null && evt.Metadata.ContainsKey("contractId"))
                        {
                            contractId = evt.Metadata["contractId"];
                        }
                        ContractStage toStage = ContractStage.Inactive;
                        string toStageStr;
                        if (evt.Metadata != null && evt.Metadata.TryGetValue("toStage", out toStageStr))
                        {
                            Enum.TryParse(toStageStr, out toStage);
                        }
                        ContractApproach approach = ContractApproach.None;
                        string approachStr;
                        if (evt.Metadata != null && evt.Metadata.TryGetValue("approach", out approachStr))
                        {
                            Enum.TryParse(approachStr, out approach);
                        }

                        ContractConfig cfg;
                        bool hasCfg = Catalog.TryGetContract(contractId, out cfg);
                        matched = new ActiveContractState
                        {
                            RunId = runId ?? string.Empty,
                            ContractId = hasCfg ? cfg.Id : (contractId ?? string.Empty),
                            Title = hasCfg ? cfg.Title : string.Empty,
                            FactionId = hasCfg ? cfg.FactionId : string.Empty,
                            RivalFactionId = hasCfg ? cfg.RivalFactionId : string.Empty,
                            Stage = toStage,
                            Approach = approach,
                            InvolvedVehicleId = string.Empty
                        };
                    }

                    idempotentOps[evt.IdempotencyKey] = ContractOperationResult.Success(matched);
                }
            }
        }

        private ActiveContractState FromContractSaveState(ContractSaveState cs)
        {
            if (cs == null) return null;

            string resolvedId = Contracts != null ? Contracts.ResolveContractId(cs.ContractId) : cs.ContractId;
            if (string.IsNullOrEmpty(resolvedId))
            {
                resolvedId = cs.ContractId ?? string.Empty;
            }

            ContractConfig cfg;
            bool hasCfg = Catalog.TryGetContract(resolvedId, out cfg);

            return new ActiveContractState
            {
                RunId = cs.RunId ?? string.Empty,
                ContractId = hasCfg ? cfg.Id : resolvedId,
                Title = hasCfg ? cfg.Title : string.Empty,
                FactionId = hasCfg ? cfg.FactionId : string.Empty,
                RivalFactionId = hasCfg ? cfg.RivalFactionId : string.Empty,
                Stage = cs.Stage,
                GarageHeistStage = cs.GarageHeistStage,
                ShadowTrailStage = cs.ShadowTrailStage,
                ShadowTrailChoice = cs.ShadowTrailChoice,
                ShadowTrail = cs.ShadowTrail != null ? cs.ShadowTrail.Clone() : null,
                Approach = cs.Approach,
                DepositAccount = cs.DepositAccount,
                LockedDeposit = cs.LockedDeposit,
                InvolvedVehicleId = cs.InvolvedVehicleId ?? string.Empty,
                RewardClaimed = cs.RewardClaimed,
                EscrowSettled = cs.EscrowSettled,
                DirtyRewardPaid = cs.DirtyRewardPaid,
                CleanRewardPaid = cs.CleanRewardPaid,
                DepositForfeited = cs.DepositForfeited,
                DepositRefunded = cs.DepositRefunded
            };
        }

        private static long ParseRunNumber(string runId)
        {
            if (string.IsNullOrEmpty(runId)) return 0;
            const string prefix = "run_";
            string digits = runId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? runId.Substring(prefix.Length)
                : runId;
            long parsed;
            return long.TryParse(digits, out parsed) && parsed > 0 ? parsed : 0;
        }

        public ReplayAuditReport RunDeterministicReplayAudit()
        {
            return _replayEngine.Verify(
                Catalog,
                InitialEconomy,
                EventLog.Events,
                Ledger.GetSnapshot(),
                Vehicles.GetAllOwnedVehicles(),
                Factions.GetAllStandings(),
                CityAlert != null ? (CityAlertLevel?)CityAlert.CurrentLevel : null,
                _weatherState != null ? (WeatherMode?)_weatherState.Mode : null);
        }

        public DomainAuditSummary GetAuditSummary()
        {
            LedgerConservationReport ledgerReport = Ledger.VerifyConservation();
            ReplayAuditReport replayReport = RunDeterministicReplayAudit();
            bool vehiclesCompliant = Vehicles.VerifyCompliance();
            bool factionsInBounds = Factions.VerifyBounds();
            bool combatInBounds = Combat.VerifyBounds();
            bool eventLogMonotonic = EventLog.VerifyMonotonicSequence();

            List<SaveSlotHealthReport> slotReports = SaveStore.InspectExistingSlots();
            bool anyUnrecoverableSlot = false;
            for (int i = 0; i < slotReports.Count; i++)
            {
                if (!slotReports[i].IsRecoverable)
                {
                    anyUnrecoverableSlot = true;
                    break;
                }
            }

            bool saveHealthOk = LastLoadStatus != SaveLoadStatus.CorruptedNoBackup && !anyUnrecoverableSlot;
            string saveHealthSummary = saveHealthOk
                ? (string.IsNullOrEmpty(LastLoadMessage) ? "All save slots healthy" : LastLoadMessage)
                : (string.IsNullOrEmpty(LastLoadMessage) ? "Corrupted save detected" : LastLoadMessage);

            ActiveContractState active = Contracts.ActiveContract;
            bool allPassed = ledgerReport.IsValid
                && replayReport.IsConsistent
                && vehiclesCompliant
                && factionsInBounds
                && combatInBounds
                && eventLogMonotonic
                && saveHealthOk;

            return new DomainAuditSummary
            {
                AllChecksPassed = allPassed,
                LedgerReport = ledgerReport,
                ReplayReport = replayReport,
                VehiclesCompliant = vehiclesCompliant,
                OwnedVehicleCount = Vehicles.OwnedCount,
                FactionsInBounds = factionsInBounds,
                CombatInBounds = combatInBounds,
                EventLogMonotonic = eventLogMonotonic,
                EventCount = EventLog.Count,
                HasActiveContract = active != null,
                ActiveContractId = active != null ? active.ContractId : string.Empty,
                ActiveContractStage = active != null ? active.Stage : ContractStage.Inactive,
                ActiveSaveSlot = ActiveSaveSlot,
                LastLoadStatus = LastLoadStatus,
                SaveHealthOk = saveHealthOk,
                SaveHealthSummary = saveHealthSummary,
                SlotHealthReports = slotReports.AsReadOnly(),
                CurrentCityAlert = CityAlert != null ? CityAlert.CurrentLevel : CityAlertLevel.Low,
                CurrentWeatherMode = _weatherState != null ? _weatherState.Mode : WeatherMode.ClearDusk
            };
        }

        private void InitializeFresh(InitialEconomyConfig initialEconomy, bool equipDefaultWeapons)
        {
            InitialEconomy = initialEconomy;
            EventLog = new DomainEventLog();
            Ledger = new AccountLedger(InitialEconomy, Catalog, EventLog);
            Factions = new FactionReputationService(Catalog, EventLog);
            TradePrices = new TradePriceModifierService(Factions, EventLog);
            Vehicles = new VehicleRegistry(Catalog, Ledger, EventLog, Factions);
            Contracts = new ContractStateMachine(Catalog, Ledger, Factions, Vehicles, EventLog, TradePrices);
            Combat = new PlayerCombatModel(Catalog, Ledger, EventLog, equipDefaultWeapons);
            CityAlert = new CityAlertService(Catalog, EventLog);
            _weatherState = CreateWeatherStateForMode(WeatherMode.ClearDusk);
        }

        private int FindEquippedWeaponSlot(string weaponId)
        {
            IReadOnlyList<WeaponSlotState> weapons = Combat.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                if (string.Equals(weapons[i].WeaponId, weaponId, StringComparison.Ordinal))
                {
                    return weapons[i].SlotIndex;
                }
            }
            return -1;
        }

        private void ApplyRestoredVehicleUpgrades(
            VehicleRecord rec,
            VehicleUpgradeAndInsuranceState upState,
            VehicleSaveState vs)
        {
            rec.Upgrades = upState.Clone();

            VehicleConfig vcfg;
            bool hasVcfg = Catalog.TryGetVehicle(rec.VehicleId, out vcfg);
            int baseMaxDur = hasVcfg ? vcfg.MaxDurability : rec.MaxDurability;
            double baseNitro = hasVcfg ? vcfg.NitroCapacity : rec.NitroCapacity;

            int resolvedMaxDur = baseMaxDur;
            if (rec.Upgrades.HasArmorReinforcement)
            {
                VehicleUpgradeConfig armorCfg;
                if (Catalog.TryGetVehicleUpgradeByType(VehicleUpgradeType.ArmorReinforcement, out armorCfg))
                {
                    int ratioBonus = (int)Math.Round(
                        baseMaxDur * Math.Max(0.0, armorCfg.DurabilityBonusRatio),
                        MidpointRounding.AwayFromZero);
                    resolvedMaxDur = baseMaxDur + Math.Max(0, ratioBonus + Math.Max(0, armorCfg.FlatDurabilityBonus));
                }
            }
            if (vs != null && vs.MaxDurability > resolvedMaxDur)
            {
                resolvedMaxDur = vs.MaxDurability;
            }
            rec.MaxDurability = resolvedMaxDur;

            if (vs != null)
            {
                int targetDur = vs.State == VehicleState.DamagedNeedsRepair
                    ? 0
                    : Math.Max(0, Math.Min(vs.Durability, rec.MaxDurability));
                rec.Durability = targetDur;
            }

            double resolvedNitro = baseNitro + Math.Max(0.0, rec.Upgrades.BonusNitroCapacity);
            if (rec.Upgrades.HasNitroExpansion && rec.Upgrades.BonusNitroCapacity <= 0.0)
            {
                VehicleUpgradeConfig nitroCfg;
                if (Catalog.TryGetVehicleUpgradeByType(VehicleUpgradeType.NitroExpansion, out nitroCfg))
                {
                    double bonus = Math.Max(0.0, baseNitro * Math.Max(0.0, nitroCfg.NitroCapacityBonusRatio))
                        + Math.Max(0.0, nitroCfg.FlatNitroBonus);
                    rec.Upgrades.BonusNitroCapacity = bonus;
                    resolvedNitro = baseNitro + bonus;
                }
            }
            if (vs != null && vs.NitroCapacity > resolvedNitro)
            {
                resolvedNitro = vs.NitroCapacity;
            }
            rec.NitroCapacity = resolvedNitro;
        }

        private WeatherLightingState CreateWeatherStateForMode(WeatherMode mode)
        {
            WeatherLightingState state = WeatherLightingState.CreateDefault(mode);
            WeatherPresetConfig preset;
            if (Catalog != null && Catalog.TryGetWeatherPreset(mode, out preset))
            {
                if (!string.IsNullOrEmpty(preset.Id)) state.PresetId = preset.Id;
                if (!string.IsNullOrEmpty(preset.DisplayName)) state.DisplayName = preset.DisplayName;
            }
            return state;
        }

        private WeatherLightingState NormalizeWeatherState(WeatherLightingState source)
        {
            if (source == null)
            {
                return CreateWeatherStateForMode(WeatherMode.ClearDusk);
            }

            WeatherLightingState defaults = CreateWeatherStateForMode(source.Mode);
            return new WeatherLightingState
            {
                Mode = source.Mode,
                TargetMode = source.IsTransitioning ? source.TargetMode : source.Mode,
                IsTransitioning = source.IsTransitioning,
                RainNightBlend = Math.Max(0.0, Math.Min(1.0, source.RainNightBlend)),
                TransitionProgress = Math.Max(0.0, Math.Min(1.0, source.TransitionProgress)),
                PresetId = string.IsNullOrWhiteSpace(source.PresetId) ? defaults.PresetId : source.PresetId,
                DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? defaults.DisplayName : source.DisplayName
            };
        }

        private static InitialEconomyConfig CloneEconomy(InitialEconomyConfig source)
        {
            if (source == null) return new InitialEconomyConfig();
            return new InitialEconomyConfig
            {
                Cash = source.Cash,
                Bank = source.Bank,
                Dirty = source.Dirty,
                Escrow = source.Escrow
            };
        }

        private static ContractSaveState ToContractSaveState(ActiveContractState state, float? remainingTimeSeconds = null)
        {
            return new ContractSaveState
            {
                RunId = state.RunId,
                ContractId = state.ContractId,
                RemainingTimeSeconds = remainingTimeSeconds,
                Stage = state.Stage,
                GarageHeistStage = state.GarageHeistStage,
                ShadowTrailStage = state.ShadowTrailStage,
                ShadowTrailChoice = state.ShadowTrailChoice,
                ShadowTrail = state.ShadowTrail != null ? state.ShadowTrail.Clone() : null,
                Approach = state.Approach,
                DepositAccount = state.DepositAccount,
                LockedDeposit = state.LockedDeposit,
                InvolvedVehicleId = state.InvolvedVehicleId,
                RewardClaimed = state.RewardClaimed,
                EscrowSettled = state.EscrowSettled,
                DirtyRewardPaid = state.DirtyRewardPaid,
                CleanRewardPaid = state.CleanRewardPaid,
                DepositForfeited = state.DepositForfeited,
                DepositRefunded = state.DepositRefunded
            };
        }

        private static DomainEvent CloneEvent(DomainEvent e)
        {
            return new DomainEvent
            {
                SequenceNumber = e.SequenceNumber,
                EventId = e.EventId,
                EventType = e.EventType,
                TimestampUtc = e.TimestampUtc,
                AggregateId = e.AggregateId,
                IdempotencyKey = e.IdempotencyKey,
                FromAccount = e.FromAccount,
                ToAccount = e.ToAccount,
                Purpose = e.Purpose,
                Amount = e.Amount,
                FeeAmount = e.FeeAmount,
                WantedLevel = e.WantedLevel,
                ChannelId = e.ChannelId,
                Reason = e.Reason,
                Metadata = e.Metadata != null
                    ? new Dictionary<string, string>(e.Metadata, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }
    }
}
