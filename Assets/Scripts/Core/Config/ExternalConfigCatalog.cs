using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Config
{
    public sealed class ConfigValidationException : Exception
    {
        public ConfigValidationException(string message) : base(message) { }
        public ConfigValidationException(string message, Exception inner) : base(message, inner) { }
    }

    public sealed class ExternalConfigCatalog
    {
        private readonly Dictionary<string, FactionConfig> _factions = new Dictionary<string, FactionConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, VehicleConfig> _vehicles = new Dictionary<string, VehicleConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, WeaponConfig> _weapons = new Dictionary<string, WeaponConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, ArmorItemConfig> _armorItems = new Dictionary<string, ArmorItemConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, ContractConfig> _contracts = new Dictionary<string, ContractConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, LaunderChannelConfig> _launderChannels = new Dictionary<string, LaunderChannelConfig>(StringComparer.Ordinal);

        public GameCatalogData Data { get; private set; }
        public string SourcePath { get; private set; }
        public int LoadCount { get; private set; }

        public static ExternalConfigCatalog LoadFromFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ConfigValidationException("Config file path cannot be empty.");
            }
            if (!File.Exists(filePath))
            {
                throw new ConfigValidationException("Config file not found: " + filePath);
            }

            string json = File.ReadAllText(filePath, Encoding.UTF8);
            var catalog = new ExternalConfigCatalog();
            catalog.SourcePath = filePath;
            catalog.ApplyJson(json);
            return catalog;
        }

        public static ExternalConfigCatalog LoadFromJson(string json)
        {
            var catalog = new ExternalConfigCatalog();
            catalog.ApplyJson(json);
            return catalog;
        }

        public static bool TryLoadFromFile(string filePath, out ExternalConfigCatalog catalog, out string error)
        {
            try
            {
                catalog = LoadFromFile(filePath);
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                catalog = null;
                error = ex.Message;
                return false;
            }
        }

        public static bool TryLoadFromJson(string json, out ExternalConfigCatalog catalog, out string error)
        {
            try
            {
                catalog = LoadFromJson(json);
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                catalog = null;
                error = ex.Message;
                return false;
            }
        }

        public void Reload()
        {
            if (string.IsNullOrEmpty(SourcePath))
            {
                throw new ConfigValidationException("Cannot reload catalog without a SourcePath.");
            }
            if (!File.Exists(SourcePath))
            {
                throw new ConfigValidationException("Config file not found during reload: " + SourcePath);
            }

            string json = File.ReadAllText(SourcePath, Encoding.UTF8);
            ApplyJson(json);
        }

        public bool TryGetFaction(string id, out FactionConfig config)
        {
            return _factions.TryGetValue(id ?? string.Empty, out config);
        }

        public FactionConfig GetFaction(string id)
        {
            FactionConfig config;
            if (!TryGetFaction(id, out config))
            {
                throw new KeyNotFoundException("Unknown faction id: " + id);
            }
            return config;
        }

        public bool TryGetVehicle(string id, out VehicleConfig config)
        {
            return _vehicles.TryGetValue(id ?? string.Empty, out config);
        }

        public VehicleConfig GetVehicle(string id)
        {
            VehicleConfig config;
            if (!TryGetVehicle(id, out config))
            {
                throw new KeyNotFoundException("Unknown vehicle id: " + id);
            }
            return config;
        }

        public bool TryGetWeapon(string id, out WeaponConfig config)
        {
            return _weapons.TryGetValue(id ?? string.Empty, out config);
        }

        public WeaponConfig GetWeapon(string id)
        {
            WeaponConfig config;
            if (!TryGetWeapon(id, out config))
            {
                throw new KeyNotFoundException("Unknown weapon id: " + id);
            }
            return config;
        }

        public bool TryGetArmorItem(string id, out ArmorItemConfig config)
        {
            return _armorItems.TryGetValue(id ?? string.Empty, out config);
        }

        public bool TryGetContract(string id, out ContractConfig config)
        {
            return _contracts.TryGetValue(id ?? string.Empty, out config);
        }

        public ContractConfig GetContract(string id)
        {
            ContractConfig config;
            if (!TryGetContract(id, out config))
            {
                throw new KeyNotFoundException("Unknown contract id: " + id);
            }
            return config;
        }

        public bool TryGetLaunderChannel(string id, out LaunderChannelConfig config)
        {
            return _launderChannels.TryGetValue(id ?? string.Empty, out config);
        }

        public LaunderChannelConfig GetLaunderChannel(string id)
        {
            LaunderChannelConfig config;
            if (!TryGetLaunderChannel(id, out config))
            {
                throw new KeyNotFoundException("Unknown launder channel id: " + id);
            }
            return config;
        }

        private void ApplyJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ConfigValidationException("Config JSON cannot be empty.");
            }

            object parsed;
            try
            {
                parsed = SimpleJsonParser.Parse(json);
            }
            catch (Exception ex)
            {
                throw new ConfigValidationException("Malformed config JSON: " + ex.Message, ex);
            }

            var root = parsed as Dictionary<string, object>;
            if (root == null)
            {
                throw new ConfigValidationException("Config JSON root must be an object.");
            }

            GameCatalogData data = ParseCatalog(root);
            ValidateCatalog(data);

            var factions = IndexUnique(data.Factions, x => x.Id, "faction");
            var vehicles = IndexUnique(data.Vehicles, x => x.Id, "vehicle");
            var weapons = IndexUnique(data.Weapons, x => x.Id, "weapon");
            var armors = IndexUnique(data.ArmorItems, x => x.Id, "armorItem");
            var contracts = IndexUnique(data.Contracts, x => x.Id, "contract");
            var channels = IndexUnique(data.LaunderChannels, x => x.Id, "launderChannel");

            _factions.Clear();
            foreach (var kv in factions) _factions[kv.Key] = kv.Value;
            _vehicles.Clear();
            foreach (var kv in vehicles) _vehicles[kv.Key] = kv.Value;
            _weapons.Clear();
            foreach (var kv in weapons) _weapons[kv.Key] = kv.Value;
            _armorItems.Clear();
            foreach (var kv in armors) _armorItems[kv.Key] = kv.Value;
            _contracts.Clear();
            foreach (var kv in contracts) _contracts[kv.Key] = kv.Value;
            _launderChannels.Clear();
            foreach (var kv in channels) _launderChannels[kv.Key] = kv.Value;

            Data = data;
            LoadCount++;
        }

        private static Dictionary<string, T> IndexUnique<T>(List<T> items, Func<T, string> keySelector, string label)
        {
            var dict = new Dictionary<string, T>(StringComparer.Ordinal);
            for (int i = 0; i < items.Count; i++)
            {
                string id = keySelector(items[i]);
                if (string.IsNullOrWhiteSpace(id))
                {
                    throw new ConfigValidationException("Empty id in " + label + " list.");
                }
                if (dict.ContainsKey(id))
                {
                    throw new ConfigValidationException("Duplicate " + label + " id: " + id);
                }
                dict[id] = items[i];
            }
            return dict;
        }

        private static GameCatalogData ParseCatalog(Dictionary<string, object> root)
        {
            var data = new GameCatalogData
            {
                ConfigVersion = GetInt(root, "configVersion", 1),
                InitialEconomy = ParseInitialEconomy(GetRequiredObject(root, "initialEconomy")),
                Limits = ParseLimits(GetRequiredObject(root, "limits"))
            };

            foreach (var item in GetRequiredList(root, "factions"))
            {
                var obj = RequireObject(item, "factions[]");
                data.Factions.Add(new FactionConfig
                {
                    Id = GetRequiredString(obj, "id"),
                    DisplayName = GetRequiredString(obj, "displayName"),
                    InitialReputation = GetInt(obj, "initialReputation", 0),
                    HostileThreshold = GetInt(obj, "hostileThreshold", -30),
                    FriendlyThreshold = GetInt(obj, "friendlyThreshold", 30),
                    MaxDiscountRate = GetDouble(obj, "maxDiscountRate", 0.2),
                    MaxMarkupRate = GetDouble(obj, "maxMarkupRate", 0.3)
                });
            }

            foreach (var item in GetRequiredList(root, "vehicles"))
            {
                var obj = RequireObject(item, "vehicles[]");
                data.Vehicles.Add(new VehicleConfig
                {
                    Id = GetRequiredString(obj, "id"),
                    DisplayName = GetRequiredString(obj, "displayName"),
                    VehicleClass = GetRequiredString(obj, "vehicleClass"),
                    Price = GetLong(obj, "price", 0),
                    RepairCostBase = GetLong(obj, "repairCostBase", 0),
                    ImpoundFine = GetLong(obj, "impoundFine", 0),
                    MaxDurability = GetInt(obj, "maxDurability", 100),
                    TopSpeed = GetDouble(obj, "topSpeed", 30.0),
                    Acceleration = GetDouble(obj, "acceleration", 10.0),
                    Handling = GetDouble(obj, "handling", 1.0),
                    NitroCapacity = GetDouble(obj, "nitroCapacity", 50.0),
                    RequiredFactionId = GetString(obj, "requiredFactionId", string.Empty),
                    MinReputation = GetInt(obj, "minReputation", -100),
                    AssetPath = GetString(obj, "assetPath", string.Empty)
                });
            }

            foreach (var item in GetRequiredList(root, "weapons"))
            {
                var obj = RequireObject(item, "weapons[]");
                data.Weapons.Add(new WeaponConfig
                {
                    Id = GetRequiredString(obj, "id"),
                    DisplayName = GetRequiredString(obj, "displayName"),
                    WeaponType = GetRequiredString(obj, "weaponType"),
                    Price = GetLong(obj, "price", 0),
                    AmmoPricePerMag = GetLong(obj, "ammoPricePerMag", 0),
                    MagazineSize = GetInt(obj, "magazineSize", 0),
                    MaxReserveAmmo = GetInt(obj, "maxReserveAmmo", 0),
                    Damage = GetInt(obj, "damage", 10),
                    FireRate = GetDouble(obj, "fireRate", 1.0),
                    Recoil = GetDouble(obj, "recoil", 0.0),
                    Spread = GetDouble(obj, "spread", 0.0),
                    Range = GetDouble(obj, "range", 10.0),
                    AssetPath = GetString(obj, "assetPath", string.Empty)
                });
            }

            List<object> armors = GetOptionalList(root, "armorItems");
            if (armors != null)
            {
                foreach (var item in armors)
                {
                    var obj = RequireObject(item, "armorItems[]");
                    data.ArmorItems.Add(new ArmorItemConfig
                    {
                        Id = GetRequiredString(obj, "id"),
                        DisplayName = GetRequiredString(obj, "displayName"),
                        Price = GetLong(obj, "price", 0),
                        ArmorRestore = GetInt(obj, "armorRestore", 0)
                    });
                }
            }

            foreach (var item in GetRequiredList(root, "contracts"))
            {
                var obj = RequireObject(item, "contracts[]");
                var contract = new ContractConfig
                {
                    Id = GetRequiredString(obj, "id"),
                    Title = GetRequiredString(obj, "title"),
                    Description = GetString(obj, "description", string.Empty),
                    FactionId = GetRequiredString(obj, "factionId"),
                    RivalFactionId = GetString(obj, "rivalFactionId", string.Empty),
                    MinReputation = GetInt(obj, "minReputation", -100),
                    DepositAmount = GetLong(obj, "depositAmount", 0),
                    BaseDirtyReward = GetLong(obj, "baseDirtyReward", 0),
                    StealthBonusDirty = GetLong(obj, "stealthBonusDirty", 0),
                    AssaultBonusDirty = GetLong(obj, "assaultBonusDirty", 0),
                    CleanBonusCash = GetLong(obj, "cleanBonusCash", 0),
                    TimeLimitSeconds = GetInt(obj, "timeLimitSeconds", 300),
                    RepGainOnSuccess = GetInt(obj, "repGainOnSuccess", 10),
                    RepLossOnFail = GetInt(obj, "repLossOnFail", 10),
                    RivalRepDelta = GetInt(obj, "rivalRepDelta", 0),
                    ForfeitRatioOnAbort = GetDouble(obj, "forfeitRatioOnAbort", 0.5)
                };

                List<object> stages = GetOptionalList(obj, "stages");
                if (stages != null)
                {
                    for (int i = 0; i < stages.Count; i++)
                    {
                        contract.Stages.Add(Convert.ToString(stages[i], CultureInfo.InvariantCulture));
                    }
                }
                data.Contracts.Add(contract);
            }

            foreach (var item in GetRequiredList(root, "launderChannels"))
            {
                var obj = RequireObject(item, "launderChannels[]");
                string targetStr = GetRequiredString(obj, "targetAccount");
                AccountType targetAccount;
                if (!Enum.TryParse(targetStr, true, out targetAccount) ||
                    (targetAccount != AccountType.Cash && targetAccount != AccountType.Bank))
                {
                    throw new ConfigValidationException("Launder channel targetAccount must be Cash or Bank, got: " + targetStr);
                }

                data.LaunderChannels.Add(new LaunderChannelConfig
                {
                    Id = GetRequiredString(obj, "id"),
                    DisplayName = GetRequiredString(obj, "displayName"),
                    BaseFeeRate = GetDouble(obj, "baseFeeRate", 0.15),
                    WantedSurchargePerStar = GetDouble(obj, "wantedSurchargePerStar", 0.04),
                    MaxFeeRate = GetDouble(obj, "maxFeeRate", 0.6),
                    CooldownSeconds = GetInt(obj, "cooldownSeconds", 0),
                    MinAmount = GetLong(obj, "minAmount", 1),
                    MaxAmount = GetLong(obj, "maxAmount", 1000000),
                    TargetAccount = targetAccount,
                    RequiredFactionId = GetString(obj, "requiredFactionId", string.Empty),
                    MinReputation = GetInt(obj, "minReputation", -100)
                });
            }

            return data;
        }

        private static InitialEconomyConfig ParseInitialEconomy(Dictionary<string, object> obj)
        {
            return new InitialEconomyConfig
            {
                Cash = GetLong(obj, "cash", 0),
                Bank = GetLong(obj, "bank", 0),
                Dirty = GetLong(obj, "dirty", 0),
                Escrow = GetLong(obj, "escrow", 0)
            };
        }

        private static NumericLimitsConfig ParseLimits(Dictionary<string, object> obj)
        {
            return new NumericLimitsConfig
            {
                MaxHealth = GetInt(obj, "maxHealth", 100),
                MaxArmor = GetInt(obj, "maxArmor", 100),
                MinWantedLevel = GetInt(obj, "minWantedLevel", 0),
                MaxWantedLevel = GetInt(obj, "maxWantedLevel", 5),
                MinReputation = GetInt(obj, "minReputation", -100),
                MaxReputation = GetInt(obj, "maxReputation", 100),
                WantedDecaySecondsPerStar = GetInt(obj, "wantedDecaySecondsPerStar", 25)
            };
        }

        private static void ValidateCatalog(GameCatalogData data)
        {
            if (data.ConfigVersion <= 0)
            {
                throw new ConfigValidationException("configVersion must be > 0.");
            }
            if (data.InitialEconomy.Cash < 0 || data.InitialEconomy.Bank < 0 ||
                data.InitialEconomy.Dirty < 0 || data.InitialEconomy.Escrow < 0)
            {
                throw new ConfigValidationException("Initial economy balances cannot be negative.");
            }
            if (data.Limits.MaxHealth <= 0 || data.Limits.MaxArmor < 0 ||
                data.Limits.MinWantedLevel < 0 || data.Limits.MaxWantedLevel < 5 ||
                data.Limits.MinReputation >= data.Limits.MaxReputation)
            {
                throw new ConfigValidationException("Invalid numeric limits in catalog.");
            }
            if (data.Factions.Count < 3)
            {
                throw new ConfigValidationException("At least 3 factions are required.");
            }
            if (data.Vehicles.Count < 3)
            {
                throw new ConfigValidationException("At least 3 vehicles are required.");
            }
            if (data.Weapons.Count < 3)
            {
                throw new ConfigValidationException("At least 3 weapons are required.");
            }
            if (data.Contracts.Count < 3)
            {
                throw new ConfigValidationException("At least 3 contracts are required.");
            }
            if (data.LaunderChannels.Count < 1)
            {
                throw new ConfigValidationException("At least 1 launder channel is required.");
            }

            foreach (var v in data.Vehicles)
            {
                if (v.Price <= 0 || v.RepairCostBase < 0 || v.ImpoundFine < 0 || v.MaxDurability <= 0)
                {
                    throw new ConfigValidationException("Invalid vehicle config: " + v.Id);
                }
            }

            foreach (var c in data.Contracts)
            {
                if (c.DepositAmount < 0 || c.BaseDirtyReward < 0 || c.TimeLimitSeconds <= 0 ||
                    c.ForfeitRatioOnAbort < 0.0 || c.ForfeitRatioOnAbort > 1.0)
                {
                    throw new ConfigValidationException("Invalid contract config: " + c.Id);
                }
            }

            foreach (var ch in data.LaunderChannels)
            {
                if (ch.BaseFeeRate < 0.0 || ch.BaseFeeRate > 1.0 ||
                    ch.WantedSurchargePerStar < 0.0 ||
                    ch.MaxFeeRate < ch.BaseFeeRate || ch.MaxFeeRate > 1.0 ||
                    ch.MinAmount <= 0 || ch.MaxAmount < ch.MinAmount)
                {
                    throw new ConfigValidationException("Invalid launder channel config: " + ch.Id);
                }
            }
        }

        private static Dictionary<string, object> GetRequiredObject(Dictionary<string, object> obj, string key)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || !(val is Dictionary<string, object>))
            {
                throw new ConfigValidationException("Missing required object field: " + key);
            }
            return (Dictionary<string, object>)val;
        }

        private static List<object> GetRequiredList(Dictionary<string, object> obj, string key)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || !(val is List<object>))
            {
                throw new ConfigValidationException("Missing required array field: " + key);
            }
            return (List<object>)val;
        }

        private static List<object> GetOptionalList(Dictionary<string, object> obj, string key)
        {
            object val;
            if (obj.TryGetValue(key, out val) && val is List<object>)
            {
                return (List<object>)val;
            }
            return null;
        }

        private static Dictionary<string, object> RequireObject(object item, string context)
        {
            var dict = item as Dictionary<string, object>;
            if (dict == null)
            {
                throw new ConfigValidationException("Expected object in " + context);
            }
            return dict;
        }

        private static string GetRequiredString(Dictionary<string, object> obj, string key)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null || string.IsNullOrWhiteSpace(val.ToString()))
            {
                throw new ConfigValidationException("Missing required string field: " + key);
            }
            return val.ToString();
        }

        private static string GetString(Dictionary<string, object> obj, string key, string defaultValue)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null)
            {
                return defaultValue;
            }
            return val.ToString();
        }

        private static int GetInt(Dictionary<string, object> obj, string key, int defaultValue)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null)
            {
                return defaultValue;
            }
            return Convert.ToInt32(val, CultureInfo.InvariantCulture);
        }

        private static long GetLong(Dictionary<string, object> obj, string key, long defaultValue)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null)
            {
                return defaultValue;
            }
            return Convert.ToInt64(val, CultureInfo.InvariantCulture);
        }

        private static double GetDouble(Dictionary<string, object> obj, string key, double defaultValue)
        {
            object val;
            if (!obj.TryGetValue(key, out val) || val == null)
            {
                return defaultValue;
            }
            return Convert.ToDouble(val, CultureInfo.InvariantCulture);
        }

        private sealed class SimpleJsonParser
        {
            private readonly string _json;
            private int _pos;

            private SimpleJsonParser(string json)
            {
                _json = json;
                _pos = 0;
                if (_json.Length > 0 && _json[0] == '\uFEFF')
                {
                    _pos = 1;
                }
            }

            public static object Parse(string json)
            {
                var parser = new SimpleJsonParser(json);
                object value = parser.ParseValue();
                parser.SkipWhitespace();
                if (parser._pos != parser._json.Length)
                {
                    throw new FormatException("Unexpected trailing characters at position " + parser._pos);
                }
                return value;
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _json.Length)
                {
                    throw new FormatException("Unexpected end of JSON input.");
                }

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

            private Dictionary<string, object> ParseObject()
            {
                Expect('{');
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWhitespace();
                if (Peek('}'))
                {
                    _pos++;
                    return dict;
                }

                while (true)
                {
                    SkipWhitespace();
                    string key = ParseString();
                    SkipWhitespace();
                    Expect(':');
                    object val = ParseValue();
                    dict[key] = val;
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _pos++;
                        continue;
                    }
                    if (Peek('}'))
                    {
                        _pos++;
                        return dict;
                    }
                    throw new FormatException("Expected ',' or '}' in object at position " + _pos);
                }
            }

            private List<object> ParseArray()
            {
                Expect('[');
                var list = new List<object>();
                SkipWhitespace();
                if (Peek(']'))
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _pos++;
                        continue;
                    }
                    if (Peek(']'))
                    {
                        _pos++;
                        return list;
                    }
                    throw new FormatException("Expected ',' or ']' in array at position " + _pos);
                }
            }

            private string ParseString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (_pos < _json.Length)
                {
                    char c = _json[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _json.Length)
                        {
                            throw new FormatException("Unterminated escape sequence.");
                        }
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
                                if (_pos + 4 > _json.Length)
                                {
                                    throw new FormatException("Incomplete unicode escape.");
                                }
                                string hex = _json.Substring(_pos, 4);
                                sb.Append((char)Convert.ToInt32(hex, 16));
                                _pos += 4;
                                break;
                            default:
                                throw new FormatException("Invalid escape character '\\" + esc + "'.");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated string literal.");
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

            private void SkipWhitespace()
            {
                while (_pos < _json.Length && char.IsWhiteSpace(_json[_pos]))
                {
                    _pos++;
                }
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
