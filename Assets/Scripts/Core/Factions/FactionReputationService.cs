using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Factions
{
    public enum FactionHostilityLevel
    {
        Allied = 0,
        Friendly = 1,
        Neutral = 2,
        Unfriendly = 3,
        Hostile = 4
    }

    public static class FactionErrors
    {
        public const string None = "";
        public const string UnknownFaction = "UNKNOWN_FACTION";
    }

    public sealed class FactionStanding
    {
        public string FactionId { get; internal set; }
        public string DisplayName { get; internal set; }
        public int Reputation { get; internal set; }
        public double DiscountRate { get; internal set; }
        public double BlackMarketPriceMultiplier { get; internal set; }
        public FactionHostilityLevel HostilityLevel { get; internal set; }
        public IReadOnlyList<string> UnlockedContractIds { get; internal set; }

        public FactionStanding Clone()
        {
            var unlocks = new List<string>();
            if (UnlockedContractIds != null)
            {
                for (int i = 0; i < UnlockedContractIds.Count; i++)
                {
                    unlocks.Add(UnlockedContractIds[i]);
                }
            }

            return new FactionStanding
            {
                FactionId = FactionId,
                DisplayName = DisplayName,
                Reputation = Reputation,
                DiscountRate = DiscountRate,
                BlackMarketPriceMultiplier = BlackMarketPriceMultiplier,
                HostilityLevel = HostilityLevel,
                UnlockedContractIds = unlocks.AsReadOnly()
            };
        }
    }

    public sealed class ReputationChangeResult
    {
        public bool Ok { get; set; }
        public string FactionId { get; set; }
        public int PreviousReputation { get; set; }
        public int NewReputation { get; set; }
        public int RequestedDelta { get; set; }
        public int AppliedDelta { get; set; }
        public FactionStanding Standing { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class FactionReputationService
    {
        private static readonly Dictionary<string, string> FactionAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "DistrictChamber", "street_guild" },
                { "street_guild", "street_guild" },
                { "UndergroundCrew", "underground_crew" },
                { "underground_crew", "underground_crew" },
                { "IndustrialSyndicate", "industrial_syndicate" },
                { "industrial_syndicate", "industrial_syndicate" }
            };

        private readonly ExternalConfigCatalog _catalog;
        private readonly DomainEventLog _eventLog;
        private readonly Dictionary<string, FactionConfig> _configs = new Dictionary<string, FactionConfig>(StringComparer.Ordinal);
        private readonly Dictionary<string, FactionStanding> _standings = new Dictionary<string, FactionStanding>(StringComparer.Ordinal);

        public int MinReputation { get; private set; }
        public int MaxReputation { get; private set; }

        public FactionReputationService(ExternalConfigCatalog catalog = null, DomainEventLog eventLog = null)
        {
            _catalog = catalog;
            _eventLog = eventLog;

            if (catalog != null && catalog.Data != null && catalog.Data.Limits != null)
            {
                MinReputation = catalog.Data.Limits.MinReputation;
                MaxReputation = catalog.Data.Limits.MaxReputation;
            }
            else
            {
                MinReputation = -100;
                MaxReputation = 100;
            }

            List<FactionConfig> sourceFactions = catalog != null && catalog.Data != null && catalog.Data.Factions.Count > 0
                ? catalog.Data.Factions
                : CreateDefaultFactions();

            for (int i = 0; i < sourceFactions.Count; i++)
            {
                FactionConfig cfg = sourceFactions[i];
                _configs[cfg.Id] = cfg;
                var standing = new FactionStanding
                {
                    FactionId = cfg.Id,
                    DisplayName = cfg.DisplayName,
                    Reputation = ClampReputation(cfg.InitialReputation)
                };
                RecalculateStanding(standing, cfg);
                _standings[cfg.Id] = standing;
            }
        }

        public string ResolveFactionId(string factionId)
        {
            if (string.IsNullOrWhiteSpace(factionId))
            {
                return string.Empty;
            }

            if (_standings.ContainsKey(factionId))
            {
                return factionId;
            }

            string mapped;
            if (FactionAliases.TryGetValue(factionId.Trim(), out mapped) && _standings.ContainsKey(mapped))
            {
                return mapped;
            }

            foreach (var key in _standings.Keys)
            {
                if (string.Equals(key, factionId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return key;
                }
            }

            return string.Empty;
        }

        public bool TryGetStanding(string factionId, out FactionStanding standing)
        {
            string resolved = ResolveFactionId(factionId);
            FactionStanding internalStanding;
            if (!string.IsNullOrEmpty(resolved) && _standings.TryGetValue(resolved, out internalStanding))
            {
                standing = internalStanding.Clone();
                return true;
            }

            standing = null;
            return false;
        }

        public FactionStanding GetStanding(string factionId)
        {
            FactionStanding standing;
            if (!TryGetStanding(factionId, out standing))
            {
                throw new KeyNotFoundException("Unknown faction id: " + factionId);
            }
            return standing;
        }

        public int GetReputation(string factionId)
        {
            return GetStanding(factionId).Reputation;
        }

        public IReadOnlyList<FactionStanding> GetAllStandings()
        {
            var result = new List<FactionStanding>(_standings.Count);
            foreach (var kv in _standings)
            {
                result.Add(kv.Value.Clone());
            }
            return result.AsReadOnly();
        }

        public IReadOnlyList<string> GetAllUnlockedContractIds()
        {
            var unlocked = new List<string>();
            if (_catalog == null || _catalog.Data == null)
            {
                return unlocked.AsReadOnly();
            }

            for (int i = 0; i < _catalog.Data.Contracts.Count; i++)
            {
                ContractConfig contract = _catalog.Data.Contracts[i];
                string resolved = ResolveFactionId(contract.FactionId);
                FactionStanding standing;
                if (!string.IsNullOrEmpty(resolved) &&
                    _standings.TryGetValue(resolved, out standing) &&
                    standing.Reputation >= contract.MinReputation)
                {
                    unlocked.Add(contract.Id);
                }
            }

            return unlocked.AsReadOnly();
        }

        public long CalculateAdjustedPrice(string factionId, long basePrice)
        {
            return CalculateAdjustedPrice(factionId, basePrice, 0.0);
        }

        public long CalculateAdjustedPrice(string factionId, long basePrice, double extraPriceDelta)
        {
            if (basePrice <= 0)
            {
                return 0;
            }

            string resolved = ResolveFactionId(factionId);
            FactionStanding standing;
            double baseMultiplier = (!string.IsNullOrEmpty(resolved) && _standings.TryGetValue(resolved, out standing))
                ? standing.BlackMarketPriceMultiplier
                : 1.0;

            double effective = baseMultiplier + extraPriceDelta;
            if (effective < 0.5) effective = 0.5;
            if (effective > 2.0) effective = 2.0;

            long adjusted = (long)Math.Round(basePrice * effective, MidpointRounding.AwayFromZero);
            return adjusted < 1 ? 1 : adjusted;
        }

        public ReputationChangeResult ApplyReputationDelta(string factionId, int delta, string reason = "")
        {
            string resolved = ResolveFactionId(factionId);
            FactionStanding standing;
            if (string.IsNullOrEmpty(resolved) || !_standings.TryGetValue(resolved, out standing))
            {
                return new ReputationChangeResult
                {
                    Ok = false,
                    FactionId = factionId ?? string.Empty,
                    RequestedDelta = delta,
                    ErrorCode = FactionErrors.UnknownFaction,
                    ErrorMessage = "Unknown faction: " + factionId
                };
            }

            int previous = standing.Reputation;
            int updated = ClampReputation(previous + delta);
            int applied = updated - previous;

            standing.Reputation = updated;
            RecalculateStanding(standing, _configs[resolved]);

            if (_eventLog != null)
            {
                var meta = new Dictionary<string, string>
                {
                    { "factionId", resolved },
                    { "requestedDelta", delta.ToString() },
                    { "appliedDelta", applied.ToString() },
                    { "previousReputation", previous.ToString() },
                    { "newReputation", updated.ToString() },
                    { "hostilityLevel", standing.HostilityLevel.ToString() },
                    { "discountRate", standing.DiscountRate.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) },
                    { "priceMultiplier", standing.BlackMarketPriceMultiplier.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) }
                };
                _eventLog.Append(
                    DomainEventType.FactionReputationChanged,
                    resolved,
                    string.Empty,
                    null,
                    null,
                    TransactionPurpose.General,
                    applied,
                    0,
                    0,
                    string.Empty,
                    reason ?? string.Empty,
                    meta);
            }

            return new ReputationChangeResult
            {
                Ok = true,
                FactionId = resolved,
                PreviousReputation = previous,
                NewReputation = updated,
                RequestedDelta = delta,
                AppliedDelta = applied,
                Standing = standing.Clone(),
                ErrorCode = FactionErrors.None,
                ErrorMessage = string.Empty
            };
        }

        public void RefreshUnlocks()
        {
            foreach (var kv in _standings)
            {
                RecalculateStanding(kv.Value, _configs[kv.Key]);
            }
        }

        public bool VerifyBounds()
        {
            foreach (var kv in _standings)
            {
                int rep = kv.Value.Reputation;
                if (rep < MinReputation || rep > MaxReputation)
                {
                    return false;
                }
            }
            return true;
        }

        public static FactionReputationService ReplayFromEvents(
            ExternalConfigCatalog catalog,
            IEnumerable<DomainEvent> events)
        {
            var service = new FactionReputationService(catalog, null);
            if (events == null)
            {
                return service;
            }

            foreach (DomainEvent evt in events)
            {
                if (evt == null || evt.EventType != DomainEventType.FactionReputationChanged)
                {
                    continue;
                }

                string factionId = evt.AggregateId;
                if (evt.Metadata != null && evt.Metadata.ContainsKey("factionId"))
                {
                    factionId = evt.Metadata["factionId"];
                }

                int delta = (int)evt.Amount;
                if (evt.Metadata != null && evt.Metadata.ContainsKey("requestedDelta"))
                {
                    int parsed;
                    if (int.TryParse(evt.Metadata["requestedDelta"], out parsed))
                    {
                        delta = parsed;
                    }
                }

                service.ApplyReputationDelta(factionId, delta, evt.Reason);
            }

            return service;
        }

        private int ClampReputation(int value)
        {
            if (value < MinReputation) return MinReputation;
            if (value > MaxReputation) return MaxReputation;
            return value;
        }

        private void RecalculateStanding(FactionStanding standing, FactionConfig cfg)
        {
            int rep = standing.Reputation;

            if (rep > 0 && MaxReputation > 0)
            {
                double ratio = Math.Min(1.0, (double)rep / MaxReputation);
                standing.DiscountRate = Math.Round(ratio * cfg.MaxDiscountRate, 4);
                standing.BlackMarketPriceMultiplier = Math.Round(1.0 - standing.DiscountRate, 4);
            }
            else if (rep < 0 && MinReputation < 0)
            {
                double ratio = Math.Min(1.0, (double)Math.Abs(rep) / Math.Abs(MinReputation));
                standing.DiscountRate = 0.0;
                standing.BlackMarketPriceMultiplier = Math.Round(1.0 + ratio * cfg.MaxMarkupRate, 4);
            }
            else
            {
                standing.DiscountRate = 0.0;
                standing.BlackMarketPriceMultiplier = 1.0;
            }

            int alliedThreshold = (int)Math.Round(MaxReputation * 0.75, MidpointRounding.AwayFromZero);
            if (rep <= cfg.HostileThreshold)
            {
                standing.HostilityLevel = FactionHostilityLevel.Hostile;
            }
            else if (rep < 0)
            {
                standing.HostilityLevel = FactionHostilityLevel.Unfriendly;
            }
            else if (rep < cfg.FriendlyThreshold)
            {
                standing.HostilityLevel = FactionHostilityLevel.Neutral;
            }
            else if (rep < alliedThreshold)
            {
                standing.HostilityLevel = FactionHostilityLevel.Friendly;
            }
            else
            {
                standing.HostilityLevel = FactionHostilityLevel.Allied;
            }

            var unlocked = new List<string>();
            if (_catalog != null && _catalog.Data != null)
            {
                for (int i = 0; i < _catalog.Data.Contracts.Count; i++)
                {
                    ContractConfig contract = _catalog.Data.Contracts[i];
                    string contractFaction = ResolveFactionId(contract.FactionId);
                    if (string.Equals(contractFaction, standing.FactionId, StringComparison.Ordinal) &&
                        rep >= contract.MinReputation)
                    {
                        unlocked.Add(contract.Id);
                    }
                }
            }
            standing.UnlockedContractIds = unlocked.AsReadOnly();
        }

        private static List<FactionConfig> CreateDefaultFactions()
        {
            return new List<FactionConfig>
            {
                new FactionConfig
                {
                    Id = "street_guild",
                    DisplayName = "街区商会",
                    InitialReputation = 10,
                    HostileThreshold = -40,
                    FriendlyThreshold = 30,
                    MaxDiscountRate = 0.20,
                    MaxMarkupRate = 0.35
                },
                new FactionConfig
                {
                    Id = "underground_crew",
                    DisplayName = "地下车队",
                    InitialReputation = 5,
                    HostileThreshold = -35,
                    FriendlyThreshold = 25,
                    MaxDiscountRate = 0.25,
                    MaxMarkupRate = 0.30
                },
                new FactionConfig
                {
                    Id = "industrial_syndicate",
                    DisplayName = "工业武装",
                    InitialReputation = 0,
                    HostileThreshold = -30,
                    FriendlyThreshold = 35,
                    MaxDiscountRate = 0.22,
                    MaxMarkupRate = 0.40
                }
            };
        }
    }
}
