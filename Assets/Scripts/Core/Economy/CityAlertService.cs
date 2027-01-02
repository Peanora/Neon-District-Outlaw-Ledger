using System;
using System.Collections.Generic;
using System.Globalization;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Economy
{
    public sealed class CityAlertState
    {
        public CityAlertLevel Level { get; set; }
        public string DisplayName { get; set; }
        public int RecentCrimeScore { get; set; }
        public int PeakWantedLevel { get; set; }
        public int RecentCrimeCount { get; set; }
        public double DecayAccumulatorSeconds { get; set; }
        public double BlackMarketFeeSurcharge { get; set; }
        public int RoadblockCount { get; set; }
        public double PatrolDensityMultiplier { get; set; }
        public double PedestrianDensityMultiplier { get; set; }
        public double TrafficDensityMultiplier { get; set; }
        public List<string> RestrictedItemIds { get; set; }

        public CityAlertState()
        {
            DisplayName = string.Empty;
            PatrolDensityMultiplier = 1.0;
            PedestrianDensityMultiplier = 1.0;
            TrafficDensityMultiplier = 1.0;
            RestrictedItemIds = new List<string>();
        }

        public CityAlertState Clone()
        {
            return new CityAlertState
            {
                Level = Level,
                DisplayName = DisplayName ?? string.Empty,
                RecentCrimeScore = RecentCrimeScore,
                PeakWantedLevel = PeakWantedLevel,
                RecentCrimeCount = RecentCrimeCount,
                DecayAccumulatorSeconds = DecayAccumulatorSeconds,
                BlackMarketFeeSurcharge = BlackMarketFeeSurcharge,
                RoadblockCount = RoadblockCount,
                PatrolDensityMultiplier = PatrolDensityMultiplier,
                PedestrianDensityMultiplier = PedestrianDensityMultiplier,
                TrafficDensityMultiplier = TrafficDensityMultiplier,
                RestrictedItemIds = RestrictedItemIds != null
                    ? new List<string>(RestrictedItemIds)
                    : new List<string>()
            };
        }
    }

    public sealed class CityEcologyProfile
    {
        public CityAlertLevel AlertLevel { get; set; }
        public double PedestrianDensityMultiplier { get; set; }
        public double TrafficDensityMultiplier { get; set; }
        public double PatrolDensityMultiplier { get; set; }
        public int RoadblockCount { get; set; }
    }

    public sealed class CityAlertService
    {
        private readonly ExternalConfigCatalog _catalog;
        private readonly DomainEventLog _eventLog;
        private readonly HashSet<string> _processedKeys = new HashSet<string>(StringComparer.Ordinal);

        private CityAlertLevel _currentLevel = CityAlertLevel.Low;
        private int _recentCrimeScore;
        private int _peakWantedLevel;
        private int _recentCrimeCount;
        private double _decayAccumulatorSeconds;

        public CityAlertLevel CurrentLevel
        {
            get { return _currentLevel; }
        }

        public CityAlertService(ExternalConfigCatalog catalog, DomainEventLog eventLog = null)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            _catalog = catalog;
            _eventLog = eventLog;
        }

        public CityAlertState RecordCrimeEvent(int crimeWeight, int currentWantedLevel, string idempotencyKey = "")
        {
            if (!string.IsNullOrWhiteSpace(idempotencyKey) && _processedKeys.Contains(idempotencyKey))
            {
                return GetState();
            }

            CityAlertConfig cfg = GetAlertConfig();
            int minWanted = _catalog.Data != null && _catalog.Data.Limits != null ? _catalog.Data.Limits.MinWantedLevel : 0;
            int maxWanted = _catalog.Data != null && _catalog.Data.Limits != null ? _catalog.Data.Limits.MaxWantedLevel : 5;
            int clampedWanted = Math.Max(minWanted, Math.Min(maxWanted, currentWantedLevel));
            int weight = Math.Max(0, crimeWeight);

            if (weight > 0)
            {
                int scorePerEvent = Math.Max(1, cfg.ScorePerCrimeEvent);
                _recentCrimeScore += weight * scorePerEvent;
                _recentCrimeCount++;
            }

            if (clampedWanted > _peakWantedLevel)
            {
                _peakWantedLevel = clampedWanted;
            }

            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                _processedKeys.Add(idempotencyKey);
            }

            CityAlertLevel previous = _currentLevel;
            _currentLevel = EvaluateLevel(_recentCrimeScore, _peakWantedLevel);
            if (_currentLevel != previous)
            {
                LogAlertChanged(previous, _currentLevel, idempotencyKey, "CrimeEvent");
            }

            return GetState();
        }

        public CityAlertState DecayAlert(double elapsedSeconds)
        {
            if (elapsedSeconds <= 0.0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
            {
                return GetState();
            }

            if (_recentCrimeScore == 0 && _peakWantedLevel == 0 && _currentLevel == CityAlertLevel.Low)
            {
                _decayAccumulatorSeconds = 0.0;
                return GetState();
            }

            CityAlertConfig cfg = GetAlertConfig();
            double decayInterval = cfg.CrimeDecaySeconds > 0 ? cfg.CrimeDecaySeconds : 90.0;
            int scoreStep = Math.Max(1, cfg.ScorePerCrimeEvent);

            _decayAccumulatorSeconds += elapsedSeconds;
            while (_decayAccumulatorSeconds >= decayInterval)
            {
                _decayAccumulatorSeconds -= decayInterval;
                if (_recentCrimeScore > 0)
                {
                    _recentCrimeScore = Math.Max(0, _recentCrimeScore - scoreStep);
                }
                if (_peakWantedLevel > 0)
                {
                    _peakWantedLevel = Math.Max(0, _peakWantedLevel - 1);
                }
                if (_recentCrimeScore == 0 && _peakWantedLevel == 0)
                {
                    _decayAccumulatorSeconds = 0.0;
                    break;
                }
            }

            CityAlertLevel previous = _currentLevel;
            _currentLevel = EvaluateLevel(_recentCrimeScore, _peakWantedLevel);
            if (_currentLevel != previous)
            {
                LogAlertChanged(previous, _currentLevel, string.Empty, "AlertDecay");
            }

            return GetState();
        }

        public CityAlertState GetState()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return new CityAlertState
            {
                Level = _currentLevel,
                DisplayName = tier != null ? tier.DisplayName : _currentLevel.ToString(),
                RecentCrimeScore = _recentCrimeScore,
                PeakWantedLevel = _peakWantedLevel,
                RecentCrimeCount = _recentCrimeCount,
                DecayAccumulatorSeconds = _decayAccumulatorSeconds,
                BlackMarketFeeSurcharge = tier != null ? tier.LaunderFeeSurcharge : 0.0,
                RoadblockCount = tier != null ? tier.RoadblockCount : 0,
                PatrolDensityMultiplier = tier != null ? tier.PatrolDensityMultiplier : 1.0,
                PedestrianDensityMultiplier = tier != null ? tier.PedestrianDensityMultiplier : 1.0,
                TrafficDensityMultiplier = tier != null ? tier.TrafficDensityMultiplier : 1.0,
                RestrictedItemIds = tier != null && tier.RestrictedItemIds != null
                    ? new List<string>(tier.RestrictedItemIds)
                    : new List<string>()
            };
        }

        public double GetBlackMarketFeeSurcharge()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return tier != null ? tier.LaunderFeeSurcharge : 0.0;
        }

        public bool IsEquipmentRestricted(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                return false;
            }

            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            if (tier == null || tier.RestrictedItemIds == null || tier.RestrictedItemIds.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < tier.RestrictedItemIds.Count; i++)
            {
                if (string.Equals(tier.RestrictedItemIds[i], itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public int GetRoadblockDensity()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return tier != null ? tier.RoadblockCount : 0;
        }

        public double GetPatrolDensity()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return tier != null ? tier.PatrolDensityMultiplier : 1.0;
        }

        public double GetPedestrianDensity()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return tier != null ? tier.PedestrianDensityMultiplier : 1.0;
        }

        public double GetTrafficDensity()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return tier != null ? tier.TrafficDensityMultiplier : 1.0;
        }

        public CityEcologyProfile GetEcologyProfile()
        {
            CityAlertTierConfig tier = GetTierConfig(_currentLevel);
            return new CityEcologyProfile
            {
                AlertLevel = _currentLevel,
                PedestrianDensityMultiplier = tier != null ? tier.PedestrianDensityMultiplier : 1.0,
                TrafficDensityMultiplier = tier != null ? tier.TrafficDensityMultiplier : 1.0,
                PatrolDensityMultiplier = tier != null ? tier.PatrolDensityMultiplier : 1.0,
                RoadblockCount = tier != null ? tier.RoadblockCount : 0
            };
        }

        public void RestoreState(CityAlertState state)
        {
            _processedKeys.Clear();
            if (state == null)
            {
                _currentLevel = CityAlertLevel.Low;
                _recentCrimeScore = 0;
                _peakWantedLevel = 0;
                _recentCrimeCount = 0;
                _decayAccumulatorSeconds = 0.0;
                return;
            }

            int minWanted = _catalog.Data != null && _catalog.Data.Limits != null ? _catalog.Data.Limits.MinWantedLevel : 0;
            int maxWanted = _catalog.Data != null && _catalog.Data.Limits != null ? _catalog.Data.Limits.MaxWantedLevel : 5;

            _recentCrimeScore = Math.Max(0, state.RecentCrimeScore);
            _peakWantedLevel = Math.Max(minWanted, Math.Min(maxWanted, state.PeakWantedLevel));
            _recentCrimeCount = Math.Max(0, state.RecentCrimeCount);
            _decayAccumulatorSeconds = double.IsNaN(state.DecayAccumulatorSeconds) || double.IsInfinity(state.DecayAccumulatorSeconds)
                ? 0.0
                : Math.Max(0.0, state.DecayAccumulatorSeconds);

            CityAlertLevel evaluated = EvaluateLevel(_recentCrimeScore, _peakWantedLevel);
            if (state.Level > evaluated)
            {
                CityAlertTierConfig targetTier = GetTierConfig(state.Level);
                if (targetTier != null)
                {
                    _recentCrimeScore = Math.Max(_recentCrimeScore, targetTier.MinCrimeScore);
                    _peakWantedLevel = Math.Max(_peakWantedLevel, targetTier.MinPeakWanted);
                }
                _currentLevel = state.Level;
            }
            else
            {
                _currentLevel = evaluated;
            }
        }

        private CityAlertConfig GetAlertConfig()
        {
            if (_catalog.Data != null && _catalog.Data.CityAlert != null)
            {
                return _catalog.Data.CityAlert;
            }
            return new CityAlertConfig
            {
                CrimeDecaySeconds = 90,
                ScorePerCrimeEvent = 2,
                ScorePerWantedStar = 2
            };
        }

        private CityAlertTierConfig GetTierConfig(CityAlertLevel level)
        {
            CityAlertTierConfig tier;
            if (_catalog.TryGetCityAlertTier(level, out tier))
            {
                return tier;
            }
            return null;
        }

        private CityAlertLevel EvaluateLevel(int crimeScore, int peakWanted)
        {
            CityAlertLevel resolved = CityAlertLevel.Low;
            CityAlertConfig cfg = GetAlertConfig();
            if (cfg.Tiers == null || cfg.Tiers.Count == 0)
            {
                return resolved;
            }

            for (int i = 0; i < cfg.Tiers.Count; i++)
            {
                CityAlertTierConfig tier = cfg.Tiers[i];
                if (tier == null) continue;
                bool meetsScore = crimeScore >= tier.MinCrimeScore;
                bool meetsWanted = tier.MinPeakWanted > 0 && peakWanted >= tier.MinPeakWanted;
                if ((tier.Level == CityAlertLevel.Low || meetsScore || meetsWanted) && tier.Level > resolved)
                {
                    resolved = tier.Level;
                }
            }
            return resolved;
        }

        private void LogAlertChanged(CityAlertLevel fromLevel, CityAlertLevel toLevel, string idempotencyKey, string reason)
        {
            if (_eventLog == null)
            {
                return;
            }

            CityAlertTierConfig tier = GetTierConfig(toLevel);
            var meta = new Dictionary<string, string>
            {
                { "fromLevel", fromLevel.ToString() },
                { "toLevel", toLevel.ToString() },
                { "crimeScore", _recentCrimeScore.ToString(CultureInfo.InvariantCulture) },
                { "peakWanted", _peakWantedLevel.ToString(CultureInfo.InvariantCulture) },
                { "feeSurcharge", (tier != null ? tier.LaunderFeeSurcharge : 0.0).ToString("R", CultureInfo.InvariantCulture) },
                { "roadblockCount", (tier != null ? tier.RoadblockCount : 0).ToString(CultureInfo.InvariantCulture) },
                { "patrolDensity", (tier != null ? tier.PatrolDensityMultiplier : 1.0).ToString("R", CultureInfo.InvariantCulture) }
            };

            _eventLog.Append(
                DomainEventType.CityAlertChanged,
                "city_alert",
                idempotencyKey ?? string.Empty,
                null,
                null,
                TransactionPurpose.General,
                _recentCrimeScore,
                0,
                _peakWantedLevel,
                string.Empty,
                reason ?? string.Empty,
                meta);
        }
    }
}
