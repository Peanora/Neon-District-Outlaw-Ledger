using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Persistence
{
    public sealed class WeaponSaveState
    {
        public int SlotIndex { get; set; }
        public string WeaponId { get; set; }
        public int MagazineAmmo { get; set; }
        public int ReserveAmmo { get; set; }
    }

    public sealed class PlayerSaveState
    {
        public int Health { get; set; }
        public int Armor { get; set; }
        public int WantedLevel { get; set; }
        public double WantedCooldownRemaining { get; set; }
        public int ActiveWeaponSlot { get; set; }
        public List<WeaponSaveState> Weapons { get; set; }

        public PlayerSaveState()
        {
            Weapons = new List<WeaponSaveState>();
        }
    }

    public sealed class VehicleSaveState
    {
        public string VehicleId { get; set; }
        public VehicleState State { get; set; }
        public int Durability { get; set; }
        public long PurchasePrice { get; set; }
        public bool IsSpawnedInScene { get; set; }
    }

    public sealed class FactionSaveState
    {
        public string FactionId { get; set; }
        public int Reputation { get; set; }
    }

    public sealed class ContractSaveState
    {
        public string RunId { get; set; }
        public string ContractId { get; set; }
        public ContractStage Stage { get; set; }
        public ContractApproach Approach { get; set; }
        public AccountType DepositAccount { get; set; }
        public long LockedDeposit { get; set; }
        public string InvolvedVehicleId { get; set; }
        public bool RewardClaimed { get; set; }
        public bool EscrowSettled { get; set; }
        public long DirtyRewardPaid { get; set; }
        public long CleanRewardPaid { get; set; }
        public long DepositForfeited { get; set; }
        public long DepositRefunded { get; set; }
    }

    public sealed class GameSaveSnapshot
    {
        public int SlotIndex { get; set; }
        public string Label { get; set; }
        public string SavedAtUtc { get; set; }
        public InitialEconomyConfig InitialEconomy { get; set; }
        public AccountSnapshot Accounts { get; set; }
        public PlayerSaveState Player { get; set; }
        public List<VehicleSaveState> Vehicles { get; set; }
        public List<FactionSaveState> Factions { get; set; }
        public ContractSaveState ActiveContract { get; set; }
        public List<ContractSaveState> ContractHistory { get; set; }
        public List<DomainEvent> Events { get; set; }

        public GameSaveSnapshot()
        {
            Label = string.Empty;
            SavedAtUtc = string.Empty;
            InitialEconomy = new InitialEconomyConfig();
            Accounts = new AccountSnapshot();
            Player = new PlayerSaveState();
            Vehicles = new List<VehicleSaveState>();
            Factions = new List<FactionSaveState>();
            ContractHistory = new List<ContractSaveState>();
            Events = new List<DomainEvent>();
        }
    }

    public sealed class SaveEnvelopeParseResult
    {
        public bool Ok { get; set; }
        public SaveSlotEnvelope Envelope { get; set; }
        public GameSaveSnapshot Snapshot { get; set; }
        public int MigratedFromVersion { get; set; }
        public string ErrorMessage { get; set; }

        public bool WasMigrated
        {
            get { return MigratedFromVersion > 0 && MigratedFromVersion < SaveSlotEnvelope.CurrentSchemaVersion; }
        }
    }

    public sealed class SaveSlotEnvelope
    {
        public const int MinSupportedSchemaVersion = 1;
        public const int CurrentSchemaVersion = 2;

        private static readonly Dictionary<string, string> LegacyFactionAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "DistrictChamber", "street_guild" },
                { "UndergroundCrew", "underground_crew" },
                { "IndustrialSyndicate", "industrial_syndicate" }
            };

        public int SchemaVersion { get; set; }
        public int SlotIndex { get; set; }
        public string SavedAtUtc { get; set; }
        public string Sha256 { get; set; }
        public GameSaveSnapshot Payload { get; set; }

        public static SaveSlotEnvelope Create(int slotIndex, GameSaveSnapshot snapshot, string savedAtUtc = null)
        {
            if (snapshot == null) throw new ArgumentNullException("snapshot");

            string timestamp = string.IsNullOrEmpty(savedAtUtc)
                ? (string.IsNullOrEmpty(snapshot.SavedAtUtc) ? DateTime.UtcNow.ToString("O") : snapshot.SavedAtUtc)
                : savedAtUtc;

            snapshot.SlotIndex = slotIndex;
            snapshot.SavedAtUtc = timestamp;

            Dictionary<string, object> payloadMap = SnapshotToMap(snapshot);
            string hash = ComputeEnvelopeHash(CurrentSchemaVersion, slotIndex, payloadMap);

            return new SaveSlotEnvelope
            {
                SchemaVersion = CurrentSchemaVersion,
                SlotIndex = slotIndex,
                SavedAtUtc = timestamp,
                Sha256 = hash,
                Payload = snapshot
            };
        }

        public string ToJson()
        {
            Dictionary<string, object> payloadMap = SnapshotToMap(Payload ?? new GameSaveSnapshot());
            string hash = string.IsNullOrEmpty(Sha256)
                ? ComputeEnvelopeHash(SchemaVersion, SlotIndex, payloadMap)
                : Sha256;

            var root = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "schemaVersion", SchemaVersion },
                { "slotIndex", SlotIndex },
                { "savedAtUtc", SavedAtUtc ?? string.Empty },
                { "sha256", hash },
                { "payload", payloadMap }
            };
            return CanonicalJson.Serialize(root);
        }

        public static string CreateLegacyV1Json(int slotIndex, Dictionary<string, object> v1Payload, string savedAtUtc = null)
        {
            if (v1Payload == null) throw new ArgumentNullException("v1Payload");

            string timestamp = string.IsNullOrEmpty(savedAtUtc) ? DateTime.UtcNow.ToString("O") : savedAtUtc;
            string hash = ComputeEnvelopeHash(1, slotIndex, v1Payload);
            var root = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "schemaVersion", 1 },
                { "slotIndex", slotIndex },
                { "savedAtUtc", timestamp },
                { "sha256", hash },
                { "payload", v1Payload }
            };
            return CanonicalJson.Serialize(root);
        }

        public static SaveEnvelopeParseResult TryParseAndVerify(string json, int? expectedSlotIndex = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fail("Save file is empty.");
            }

            Dictionary<string, object> root;
            try
            {
                object parsed = CanonicalJson.Parse(json);
                root = parsed as Dictionary<string, object>;
                if (root == null)
                {
                    return Fail("Save root must be a JSON object.");
                }
            }
            catch (Exception ex)
            {
                return Fail("Malformed save JSON: " + ex.Message);
            }

            int schemaVersion;
            int slotIndex;
            string savedAtUtc;
            string storedSha256;
            Dictionary<string, object> payloadObj;

            if (!TryGetInt(root, "schemaVersion", out schemaVersion))
            {
                return Fail("Missing or invalid schemaVersion.");
            }
            if (schemaVersion < MinSupportedSchemaVersion || schemaVersion > CurrentSchemaVersion)
            {
                return Fail("Unsupported save schemaVersion: " + schemaVersion);
            }
            if (!TryGetInt(root, "slotIndex", out slotIndex))
            {
                return Fail("Missing or invalid slotIndex.");
            }
            if (expectedSlotIndex.HasValue && slotIndex != expectedSlotIndex.Value)
            {
                return Fail(string.Format("Save slotIndex mismatch: expected {0}, got {1}.", expectedSlotIndex.Value, slotIndex));
            }

            savedAtUtc = GetString(root, "savedAtUtc", string.Empty);
            storedSha256 = GetString(root, "sha256", string.Empty);
            if (string.IsNullOrWhiteSpace(storedSha256))
            {
                return Fail("Missing SHA-256 integrity digest.");
            }

            object rawPayload;
            if (!root.TryGetValue("payload", out rawPayload) || !(rawPayload is Dictionary<string, object>))
            {
                return Fail("Missing or invalid payload object.");
            }
            payloadObj = (Dictionary<string, object>)rawPayload;

            string computedHash = ComputeEnvelopeHash(schemaVersion, slotIndex, payloadObj);
            if (!string.Equals(storedSha256, computedHash, StringComparison.OrdinalIgnoreCase))
            {
                return Fail("SHA-256 integrity verification failed (possible tampering or corruption).");
            }

            int migratedFrom = 0;
            Dictionary<string, object> workingPayload = payloadObj;
            if (schemaVersion < CurrentSchemaVersion)
            {
                migratedFrom = schemaVersion;
                workingPayload = MigratePayloadToCurrent(payloadObj, schemaVersion);
            }

            GameSaveSnapshot snapshot;
            string snapshotError;
            if (!TryMapToSnapshot(workingPayload, slotIndex, savedAtUtc, out snapshot, out snapshotError))
            {
                return Fail("Invalid save payload: " + snapshotError);
            }

            var envelope = new SaveSlotEnvelope
            {
                SchemaVersion = CurrentSchemaVersion,
                SlotIndex = slotIndex,
                SavedAtUtc = savedAtUtc,
                Sha256 = schemaVersion == CurrentSchemaVersion
                    ? computedHash
                    : ComputeEnvelopeHash(CurrentSchemaVersion, slotIndex, SnapshotToMap(snapshot)),
                Payload = snapshot
            };

            return new SaveEnvelopeParseResult
            {
                Ok = true,
                Envelope = envelope,
                Snapshot = snapshot,
                MigratedFromVersion = migratedFrom,
                ErrorMessage = string.Empty
            };
        }

        public static string ComputeEnvelopeHash(int schemaVersion, int slotIndex, Dictionary<string, object> payloadMap)
        {
            string canonicalPayload = CanonicalJson.Serialize(payloadMap);
            string preimage = schemaVersion.ToString(CultureInfo.InvariantCulture)
                + "|" + slotIndex.ToString(CultureInfo.InvariantCulture)
                + "|" + canonicalPayload;
            return ComputeSha256Hex(preimage);
        }

        public static string ComputeSha256Hex(string input)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(input ?? string.Empty);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        private static Dictionary<string, object> MigratePayloadToCurrent(Dictionary<string, object> v1Payload, int fromVersion)
        {
            var migrated = new Dictionary<string, object>(v1Payload, StringComparer.Ordinal);
            if (fromVersion == 1)
            {
                if (!migrated.ContainsKey("label"))
                {
                    migrated["label"] = "Migrated Slot (v1->v2)";
                }

                // v1 accounts could store "dirtyMoney" instead of "dirty"
                object accRaw;
                if (migrated.TryGetValue("accounts", out accRaw) && accRaw is Dictionary<string, object>)
                {
                    var acc = new Dictionary<string, object>((Dictionary<string, object>)accRaw, StringComparer.Ordinal);
                    if (!acc.ContainsKey("dirty") && acc.ContainsKey("dirtyMoney"))
                    {
                        acc["dirty"] = acc["dirtyMoney"];
                        acc.Remove("dirtyMoney");
                    }
                    if (!acc.ContainsKey("escrow"))
                    {
                        acc["escrow"] = 0L;
                    }
                    migrated["accounts"] = acc;

                    if (!migrated.ContainsKey("initialEconomy"))
                    {
                        migrated["initialEconomy"] = new Dictionary<string, object>(acc, StringComparer.Ordinal);
                    }
                }

                // v1 player lacked wantedCooldownRemaining
                object playerRaw;
                if (migrated.TryGetValue("player", out playerRaw) && playerRaw is Dictionary<string, object>)
                {
                    var player = new Dictionary<string, object>((Dictionary<string, object>)playerRaw, StringComparer.Ordinal);
                    if (!player.ContainsKey("wantedCooldownRemaining"))
                    {
                        player["wantedCooldownRemaining"] = 0.0;
                    }
                    migrated["player"] = player;
                }

                // Normalize legacy faction aliases in v1 saves
                object factionsRaw;
                if (migrated.TryGetValue("factions", out factionsRaw) && factionsRaw is List<object>)
                {
                    var oldList = (List<object>)factionsRaw;
                    var newList = new List<object>(oldList.Count);
                    for (int i = 0; i < oldList.Count; i++)
                    {
                        var item = oldList[i] as Dictionary<string, object>;
                        if (item == null) continue;
                        var copy = new Dictionary<string, object>(item, StringComparer.Ordinal);
                        string fid = GetString(copy, "factionId", string.Empty);
                        string normalized;
                        if (LegacyFactionAliases.TryGetValue(fid, out normalized))
                        {
                            copy["factionId"] = normalized;
                        }
                        newList.Add(copy);
                    }
                    migrated["factions"] = newList;
                }

                if (!migrated.ContainsKey("contractHistory"))
                {
                    migrated["contractHistory"] = new List<object>();
                }
                if (!migrated.ContainsKey("events"))
                {
                    migrated["events"] = new List<object>();
                }
            }
            return migrated;
        }

        private static Dictionary<string, object> SnapshotToMap(GameSaveSnapshot s)
        {
            var initial = s.InitialEconomy ?? new InitialEconomyConfig();
            var accounts = s.Accounts ?? new AccountSnapshot();
            var player = s.Player ?? new PlayerSaveState();

            var weaponsList = new List<object>();
            if (player.Weapons != null)
            {
                for (int i = 0; i < player.Weapons.Count; i++)
                {
                    WeaponSaveState w = player.Weapons[i];
                    weaponsList.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "slotIndex", w.SlotIndex },
                        { "weaponId", w.WeaponId ?? string.Empty },
                        { "magazineAmmo", w.MagazineAmmo },
                        { "reserveAmmo", w.ReserveAmmo }
                    });
                }
            }

            var vehiclesList = new List<object>();
            if (s.Vehicles != null)
            {
                for (int i = 0; i < s.Vehicles.Count; i++)
                {
                    VehicleSaveState v = s.Vehicles[i];
                    vehiclesList.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "vehicleId", v.VehicleId ?? string.Empty },
                        { "state", v.State.ToString() },
                        { "durability", v.Durability },
                        { "purchasePrice", v.PurchasePrice },
                        { "isSpawnedInScene", v.IsSpawnedInScene }
                    });
                }
            }

            var factionsList = new List<object>();
            if (s.Factions != null)
            {
                for (int i = 0; i < s.Factions.Count; i++)
                {
                    FactionSaveState f = s.Factions[i];
                    factionsList.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "factionId", f.FactionId ?? string.Empty },
                        { "reputation", f.Reputation }
                    });
                }
            }

            var historyList = new List<object>();
            if (s.ContractHistory != null)
            {
                for (int i = 0; i < s.ContractHistory.Count; i++)
                {
                    historyList.Add(ContractToMap(s.ContractHistory[i]));
                }
            }

            var eventsList = new List<object>();
            if (s.Events != null)
            {
                for (int i = 0; i < s.Events.Count; i++)
                {
                    eventsList.Add(EventToMap(s.Events[i]));
                }
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "slotIndex", s.SlotIndex },
                { "label", s.Label ?? string.Empty },
                { "savedAtUtc", s.SavedAtUtc ?? string.Empty },
                {
                    "initialEconomy", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "cash", initial.Cash },
                        { "bank", initial.Bank },
                        { "dirty", initial.Dirty },
                        { "escrow", initial.Escrow }
                    }
                },
                {
                    "accounts", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "cash", accounts.Cash },
                        { "bank", accounts.Bank },
                        { "dirty", accounts.Dirty },
                        { "escrow", accounts.Escrow }
                    }
                },
                {
                    "player", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "health", player.Health },
                        { "armor", player.Armor },
                        { "wantedLevel", player.WantedLevel },
                        { "wantedCooldownRemaining", player.WantedCooldownRemaining },
                        { "activeWeaponSlot", player.ActiveWeaponSlot },
                        { "weapons", weaponsList }
                    }
                },
                { "vehicles", vehiclesList },
                { "factions", factionsList },
                { "activeContract", s.ActiveContract != null ? ContractToMap(s.ActiveContract) : null },
                { "contractHistory", historyList },
                { "events", eventsList }
            };
        }

        private static Dictionary<string, object> ContractToMap(ContractSaveState c)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "runId", c.RunId ?? string.Empty },
                { "contractId", c.ContractId ?? string.Empty },
                { "stage", c.Stage.ToString() },
                { "approach", c.Approach.ToString() },
                { "depositAccount", c.DepositAccount.ToString() },
                { "lockedDeposit", c.LockedDeposit },
                { "involvedVehicleId", c.InvolvedVehicleId ?? string.Empty },
                { "rewardClaimed", c.RewardClaimed },
                { "escrowSettled", c.EscrowSettled },
                { "dirtyRewardPaid", c.DirtyRewardPaid },
                { "cleanRewardPaid", c.CleanRewardPaid },
                { "depositForfeited", c.DepositForfeited },
                { "depositRefunded", c.DepositRefunded }
            };
        }

        private static Dictionary<string, object> EventToMap(DomainEvent e)
        {
            var metaMap = new Dictionary<string, object>(StringComparer.Ordinal);
            if (e.Metadata != null)
            {
                foreach (var kv in e.Metadata)
                {
                    metaMap[kv.Key] = kv.Value ?? string.Empty;
                }
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "sequenceNumber", e.SequenceNumber },
                { "eventId", e.EventId ?? string.Empty },
                { "eventType", e.EventType.ToString() },
                { "timestampUtc", e.TimestampUtc ?? string.Empty },
                { "aggregateId", e.AggregateId ?? string.Empty },
                { "idempotencyKey", e.IdempotencyKey ?? string.Empty },
                { "fromAccount", e.FromAccount.HasValue ? e.FromAccount.Value.ToString() : null },
                { "toAccount", e.ToAccount.HasValue ? e.ToAccount.Value.ToString() : null },
                { "purpose", e.Purpose.ToString() },
                { "amount", e.Amount },
                { "feeAmount", e.FeeAmount },
                { "wantedLevel", e.WantedLevel },
                { "channelId", e.ChannelId ?? string.Empty },
                { "reason", e.Reason ?? string.Empty },
                { "metadata", metaMap }
            };
        }

        private static bool TryMapToSnapshot(
            Dictionary<string, object> map,
            int slotIndex,
            string savedAtUtc,
            out GameSaveSnapshot snapshot,
            out string error)
        {
            snapshot = null;
            error = string.Empty;

            try
            {
                var accMap = GetObject(map, "accounts");
                if (accMap == null)
                {
                    error = "Missing accounts section.";
                    return false;
                }

                var accounts = new AccountSnapshot
                {
                    Cash = GetLong(accMap, "cash", 0),
                    Bank = GetLong(accMap, "bank", 0),
                    Dirty = GetLong(accMap, "dirty", 0),
                    Escrow = GetLong(accMap, "escrow", 0)
                };
                if (accounts.Cash < 0 || accounts.Bank < 0 || accounts.Dirty < 0 || accounts.Escrow < 0)
                {
                    error = "Account balances cannot be negative.";
                    return false;
                }

                var initMap = GetObject(map, "initialEconomy") ?? accMap;
                var initialEconomy = new InitialEconomyConfig
                {
                    Cash = GetLong(initMap, "cash", 0),
                    Bank = GetLong(initMap, "bank", 0),
                    Dirty = GetLong(initMap, "dirty", 0),
                    Escrow = GetLong(initMap, "escrow", 0)
                };
                if (initialEconomy.Cash < 0 || initialEconomy.Bank < 0 || initialEconomy.Dirty < 0 || initialEconomy.Escrow < 0)
                {
                    error = "InitialEconomy balances cannot be negative.";
                    return false;
                }

                var playerMap = GetObject(map, "player");
                var player = new PlayerSaveState();
                if (playerMap != null)
                {
                    player.Health = GetInt(playerMap, "health", 100);
                    player.Armor = GetInt(playerMap, "armor", 0);
                    player.WantedLevel = GetInt(playerMap, "wantedLevel", 0);
                    player.WantedCooldownRemaining = GetDouble(playerMap, "wantedCooldownRemaining", 0.0);
                    player.ActiveWeaponSlot = GetInt(playerMap, "activeWeaponSlot", 0);
                    if (player.Health < 0 || player.Armor < 0 || player.WantedLevel < 0)
                    {
                        error = "Player combat stats cannot be negative.";
                        return false;
                    }

                    var weaponsList = GetList(playerMap, "weapons");
                    if (weaponsList != null)
                    {
                        for (int i = 0; i < weaponsList.Count; i++)
                        {
                            var wm = weaponsList[i] as Dictionary<string, object>;
                            if (wm == null) continue;
                            player.Weapons.Add(new WeaponSaveState
                            {
                                SlotIndex = GetInt(wm, "slotIndex", i),
                                WeaponId = GetString(wm, "weaponId", string.Empty),
                                MagazineAmmo = GetInt(wm, "magazineAmmo", 0),
                                ReserveAmmo = GetInt(wm, "reserveAmmo", 0)
                            });
                        }
                    }
                }

                var vehicles = new List<VehicleSaveState>();
                var vehiclesList = GetList(map, "vehicles");
                if (vehiclesList != null)
                {
                    for (int i = 0; i < vehiclesList.Count; i++)
                    {
                        var vm = vehiclesList[i] as Dictionary<string, object>;
                        if (vm == null) continue;
                        VehicleState parsedState;
                        if (!Enum.TryParse(GetString(vm, "state", "GarageParked"), true, out parsedState))
                        {
                            error = "Invalid vehicle state in save.";
                            return false;
                        }
                        vehicles.Add(new VehicleSaveState
                        {
                            VehicleId = GetString(vm, "vehicleId", string.Empty),
                            State = parsedState,
                            Durability = GetInt(vm, "durability", 100),
                            PurchasePrice = GetLong(vm, "purchasePrice", 0),
                            IsSpawnedInScene = GetBool(vm, "isSpawnedInScene", parsedState == VehicleState.StreetInUse)
                        });
                    }
                }

                var factions = new List<FactionSaveState>();
                var factionsList = GetList(map, "factions");
                if (factionsList != null)
                {
                    for (int i = 0; i < factionsList.Count; i++)
                    {
                        var fm = factionsList[i] as Dictionary<string, object>;
                        if (fm == null) continue;
                        factions.Add(new FactionSaveState
                        {
                            FactionId = GetString(fm, "factionId", string.Empty),
                            Reputation = GetInt(fm, "reputation", 0)
                        });
                    }
                }

                ContractSaveState activeContract = null;
                var activeContractMap = GetObject(map, "activeContract");
                if (activeContractMap != null)
                {
                    activeContract = MapToContract(activeContractMap);
                }

                var history = new List<ContractSaveState>();
                var historyList = GetList(map, "contractHistory");
                if (historyList != null)
                {
                    for (int i = 0; i < historyList.Count; i++)
                    {
                        var cm = historyList[i] as Dictionary<string, object>;
                        if (cm != null)
                        {
                            history.Add(MapToContract(cm));
                        }
                    }
                }

                var events = new List<DomainEvent>();
                var eventsList = GetList(map, "events");
                if (eventsList != null)
                {
                    for (int i = 0; i < eventsList.Count; i++)
                    {
                        var em = eventsList[i] as Dictionary<string, object>;
                        if (em == null) continue;
                        events.Add(MapToEvent(em));
                    }
                }

                snapshot = new GameSaveSnapshot
                {
                    SlotIndex = slotIndex,
                    Label = GetString(map, "label", string.Empty),
                    SavedAtUtc = string.IsNullOrEmpty(savedAtUtc) ? GetString(map, "savedAtUtc", string.Empty) : savedAtUtc,
                    InitialEconomy = initialEconomy,
                    Accounts = accounts,
                    Player = player,
                    Vehicles = vehicles,
                    Factions = factions,
                    ActiveContract = activeContract,
                    ContractHistory = history,
                    Events = events
                };
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static ContractSaveState MapToContract(Dictionary<string, object> cm)
        {
            ContractStage stage;
            if (!Enum.TryParse(GetString(cm, "stage", "Inactive"), true, out stage))
            {
                throw new FormatException("Invalid contract stage.");
            }
            ContractApproach approach;
            if (!Enum.TryParse(GetString(cm, "approach", "None"), true, out approach))
            {
                approach = ContractApproach.None;
            }
            AccountType depositAccount;
            if (!Enum.TryParse(GetString(cm, "depositAccount", "Cash"), true, out depositAccount))
            {
                depositAccount = AccountType.Cash;
            }

            return new ContractSaveState
            {
                RunId = GetString(cm, "runId", string.Empty),
                ContractId = GetString(cm, "contractId", string.Empty),
                Stage = stage,
                Approach = approach,
                DepositAccount = depositAccount,
                LockedDeposit = GetLong(cm, "lockedDeposit", 0),
                InvolvedVehicleId = GetString(cm, "involvedVehicleId", string.Empty),
                RewardClaimed = GetBool(cm, "rewardClaimed", false),
                EscrowSettled = GetBool(cm, "escrowSettled", false),
                DirtyRewardPaid = GetLong(cm, "dirtyRewardPaid", 0),
                CleanRewardPaid = GetLong(cm, "cleanRewardPaid", 0),
                DepositForfeited = GetLong(cm, "depositForfeited", 0),
                DepositRefunded = GetLong(cm, "depositRefunded", 0)
            };
        }

        private static DomainEvent MapToEvent(Dictionary<string, object> em)
        {
            DomainEventType eventType;
            if (!Enum.TryParse(GetString(em, "eventType", "Custom"), true, out eventType))
            {
                throw new FormatException("Invalid DomainEventType.");
            }
            TransactionPurpose purpose;
            if (!Enum.TryParse(GetString(em, "purpose", "General"), true, out purpose))
            {
                purpose = TransactionPurpose.General;
            }

            AccountType? fromAcc = null;
            string fromStr = GetString(em, "fromAccount", string.Empty);
            if (!string.IsNullOrEmpty(fromStr))
            {
                AccountType parsed;
                if (Enum.TryParse(fromStr, true, out parsed)) fromAcc = parsed;
            }

            AccountType? toAcc = null;
            string toStr = GetString(em, "toAccount", string.Empty);
            if (!string.IsNullOrEmpty(toStr))
            {
                AccountType parsed;
                if (Enum.TryParse(toStr, true, out parsed)) toAcc = parsed;
            }

            var meta = new Dictionary<string, string>(StringComparer.Ordinal);
            var metaObj = GetObject(em, "metadata");
            if (metaObj != null)
            {
                foreach (var kv in metaObj)
                {
                    meta[kv.Key] = kv.Value != null ? Convert.ToString(kv.Value, CultureInfo.InvariantCulture) : string.Empty;
                }
            }

            return new DomainEvent
            {
                SequenceNumber = GetLong(em, "sequenceNumber", 0),
                EventId = GetString(em, "eventId", string.Empty),
                EventType = eventType,
                TimestampUtc = GetString(em, "timestampUtc", string.Empty),
                AggregateId = GetString(em, "aggregateId", string.Empty),
                IdempotencyKey = GetString(em, "idempotencyKey", string.Empty),
                FromAccount = fromAcc,
                ToAccount = toAcc,
                Purpose = purpose,
                Amount = GetLong(em, "amount", 0),
                FeeAmount = GetLong(em, "feeAmount", 0),
                WantedLevel = GetInt(em, "wantedLevel", 0),
                ChannelId = GetString(em, "channelId", string.Empty),
                Reason = GetString(em, "reason", string.Empty),
                Metadata = meta
            };
        }

        private static SaveEnvelopeParseResult Fail(string message)
        {
            return new SaveEnvelopeParseResult
            {
                Ok = false,
                Envelope = null,
                Snapshot = null,
                MigratedFromVersion = 0,
                ErrorMessage = message ?? string.Empty
            };
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> obj, string key)
        {
            object val;
            return obj.TryGetValue(key, out val) ? val as Dictionary<string, object> : null;
        }

        private static List<object> GetList(Dictionary<string, object> obj, string key)
        {
            object val;
            return obj.TryGetValue(key, out val) ? val as List<object> : null;
        }

        private static string GetString(Dictionary<string, object> obj, string key, string fallback)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return fallback;
            return Convert.ToString(val, CultureInfo.InvariantCulture);
        }

        private static bool TryGetInt(Dictionary<string, object> obj, string key, out int value)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null)
            {
                value = 0;
                return false;
            }
            try
            {
                value = Convert.ToInt32(val, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                value = 0;
                return false;
            }
        }

        private static int GetInt(Dictionary<string, object> obj, string key, int fallback)
        {
            int val;
            return TryGetInt(obj, key, out val) ? val : fallback;
        }

        private static long GetLong(Dictionary<string, object> obj, string key, long fallback)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return fallback;
            return Convert.ToInt64(val, CultureInfo.InvariantCulture);
        }

        private static double GetDouble(Dictionary<string, object> obj, string key, double fallback)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return fallback;
            return Convert.ToDouble(val, CultureInfo.InvariantCulture);
        }

        private static bool GetBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return fallback;
            return Convert.ToBoolean(val, CultureInfo.InvariantCulture);
        }

        internal static class CanonicalJson
        {
            public static string Serialize(object value)
            {
                var sb = new StringBuilder(256);
                WriteValue(sb, value);
                return sb.ToString();
            }

            public static object Parse(string json)
            {
                var parser = new Parser(json);
                object val = parser.ParseValue();
                parser.SkipWhitespace();
                if (!parser.IsAtEnd)
                {
                    throw new FormatException("Unexpected trailing JSON content.");
                }
                return val;
            }

            private static void WriteValue(StringBuilder sb, object value)
            {
                if (value == null)
                {
                    sb.Append("null");
                    return;
                }

                string s = value as string;
                if (s != null)
                {
                    WriteString(sb, s);
                    return;
                }

                if (value is bool)
                {
                    sb.Append((bool)value ? "true" : "false");
                    return;
                }

                if (value is int || value is long || value is short || value is byte)
                {
                    sb.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                    return;
                }

                if (value is double || value is float || value is decimal)
                {
                    double d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    if (double.IsNaN(d) || double.IsInfinity(d))
                    {
                        throw new InvalidOperationException("Cannot serialize non-finite floating point value.");
                    }
                    sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                    return;
                }

                var dict = value as IDictionary<string, object>;
                if (dict != null)
                {
                    sb.Append('{');
                    var keys = new List<string>(dict.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        WriteString(sb, keys[i]);
                        sb.Append(':');
                        WriteValue(sb, dict[keys[i]]);
                    }
                    sb.Append('}');
                    return;
                }

                var list = value as IList;
                if (list != null)
                {
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        WriteValue(sb, list[i]);
                    }
                    sb.Append(']');
                    return;
                }

                throw new InvalidOperationException("Unsupported JSON value type: " + value.GetType().FullName);
            }

            private static void WriteString(StringBuilder sb, string str)
            {
                sb.Append('"');
                for (int i = 0; i < str.Length; i++)
                {
                    char c = str[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                sb.Append("\\u");
                                sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
                sb.Append('"');
            }

            private sealed class Parser
            {
                private readonly string _json;
                private int _pos;

                public bool IsAtEnd { get { return _pos >= _json.Length; } }

                public Parser(string json)
                {
                    _json = json;
                    _pos = (_json.Length > 0 && _json[0] == '\uFEFF') ? 1 : 0;
                }

                public object ParseValue()
                {
                    SkipWhitespace();
                    if (_pos >= _json.Length) throw new FormatException("Unexpected end of JSON.");

                    char c = _json[_pos];
                    if (c == '{') return ParseObject();
                    if (c == '[') return ParseArray();
                    if (c == '"') return ParseString();
                    if (c == 't') return ParseLiteral("true", true);
                    if (c == 'f') return ParseLiteral("false", false);
                    if (c == 'n') return ParseLiteral("null", null);
                    if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();

                    throw new FormatException("Unexpected character '" + c + "' at position " + _pos);
                }

                public void SkipWhitespace()
                {
                    while (_pos < _json.Length && char.IsWhiteSpace(_json[_pos])) _pos++;
                }

                private Dictionary<string, object> ParseObject()
                {
                    Expect('{');
                    var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                    SkipWhitespace();
                    if (Peek('}')) { _pos++; return dict; }

                    while (true)
                    {
                        SkipWhitespace();
                        string key = ParseString();
                        SkipWhitespace();
                        Expect(':');
                        dict[key] = ParseValue();
                        SkipWhitespace();
                        if (Peek(',')) { _pos++; continue; }
                        if (Peek('}')) { _pos++; return dict; }
                        throw new FormatException("Expected ',' or '}' at position " + _pos);
                    }
                }

                private List<object> ParseArray()
                {
                    Expect('[');
                    var list = new List<object>();
                    SkipWhitespace();
                    if (Peek(']')) { _pos++; return list; }

                    while (true)
                    {
                        list.Add(ParseValue());
                        SkipWhitespace();
                        if (Peek(',')) { _pos++; continue; }
                        if (Peek(']')) { _pos++; return list; }
                        throw new FormatException("Expected ',' or ']' at position " + _pos);
                    }
                }

                private string ParseString()
                {
                    Expect('"');
                    var sb = new StringBuilder();
                    while (_pos < _json.Length)
                    {
                        char c = _json[_pos++];
                        if (c == '"') return sb.ToString();
                        if (c == '\\')
                        {
                            if (_pos >= _json.Length) throw new FormatException("Unterminated escape.");
                            char esc = _json[_pos++];
                            switch (esc)
                            {
                                case '"': sb.Append('"'); break;
                                case '\\': sb.Append('\\'); break;
                                case '/': sb.Append('/'); break;
                                case 'b': sb.Append('\b'); break;
                                case 'f': sb.Append('\f'); break;
                                case 'n': sb.Append('\n'); break;
                                case 'r': sb.Append('\r'); break;
                                case 't': sb.Append('\t'); break;
                                case 'u':
                                    if (_pos + 4 > _json.Length) throw new FormatException("Incomplete unicode escape.");
                                    sb.Append((char)Convert.ToInt32(_json.Substring(_pos, 4), 16));
                                    _pos += 4;
                                    break;
                                default:
                                    throw new FormatException("Invalid escape '\\" + esc + "'.");
                            }
                        }
                        else
                        {
                            sb.Append(c);
                        }
                    }
                    throw new FormatException("Unterminated string.");
                }

                private object ParseNumber()
                {
                    int start = _pos;
                    bool isFloat = false;
                    if (_json[_pos] == '-') _pos++;
                    while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;
                    if (_pos < _json.Length && _json[_pos] == '.')
                    {
                        isFloat = true;
                        _pos++;
                        while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;
                    }
                    if (_pos < _json.Length && (_json[_pos] == 'e' || _json[_pos] == 'E'))
                    {
                        isFloat = true;
                        _pos++;
                        if (_pos < _json.Length && (_json[_pos] == '+' || _json[_pos] == '-')) _pos++;
                        while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;
                    }

                    string token = _json.Substring(start, _pos - start);
                    if (isFloat)
                    {
                        return double.Parse(token, CultureInfo.InvariantCulture);
                    }
                    long longVal;
                    if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out longVal))
                    {
                        return longVal;
                    }
                    return double.Parse(token, CultureInfo.InvariantCulture);
                }

                private object ParseLiteral(string literal, object value)
                {
                    if (_pos + literal.Length > _json.Length ||
                        string.CompareOrdinal(_json, _pos, literal, 0, literal.Length) != 0)
                    {
                        throw new FormatException("Expected '" + literal + "' at position " + _pos);
                    }
                    _pos += literal.Length;
                    return value;
                }

                private bool Peek(char expected)
                {
                    return _pos < _json.Length && _json[_pos] == expected;
                }

                private void Expect(char expected)
                {
                    if (_pos >= _json.Length || _json[_pos] != expected)
                    {
                        throw new FormatException("Expected '" + expected + "' at position " + _pos);
                    }
                    _pos++;
                }
            }
        }
    }
}
