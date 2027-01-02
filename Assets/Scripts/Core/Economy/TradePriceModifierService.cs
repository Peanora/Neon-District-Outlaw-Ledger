using System;
using System.Collections.Generic;
using System.Globalization;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Economy
{
    public sealed class TradePriceModifierEntry
    {
        public string FactionId { get; set; }
        public double RateDelta { get; set; }
        public string SourceReason { get; set; }
        public string LastUpdatedRunId { get; set; }

        public TradePriceModifierEntry()
        {
            FactionId = string.Empty;
            SourceReason = string.Empty;
            LastUpdatedRunId = string.Empty;
        }

        public TradePriceModifierEntry Clone()
        {
            return new TradePriceModifierEntry
            {
                FactionId = FactionId ?? string.Empty,
                RateDelta = RateDelta,
                SourceReason = SourceReason ?? string.Empty,
                LastUpdatedRunId = LastUpdatedRunId ?? string.Empty
            };
        }
    }

    public sealed class TradePriceModifierService
    {
        public const double MinRateDelta = -0.35;
        public const double MaxRateDelta = 0.50;
        public const double MinEffectiveMultiplier = 0.50;
        public const double MaxEffectiveMultiplier = 2.00;

        private readonly FactionReputationService _factionService;
        private readonly DomainEventLog _eventLog;
        private readonly Dictionary<string, TradePriceModifierEntry> _modifiers =
            new Dictionary<string, TradePriceModifierEntry>(StringComparer.Ordinal);
        private readonly HashSet<string> _processedKeys =
            new HashSet<string>(StringComparer.Ordinal);

        public TradePriceModifierService(
            FactionReputationService factionService = null,
            DomainEventLog eventLog = null)
        {
            _factionService = factionService;
            _eventLog = eventLog;
        }

        public TradePriceModifierEntry ApplyModifier(
            string factionId,
            double rateDelta,
            string reason = "",
            string runId = "",
            string idempotencyKey = "")
        {
            string resolved = ResolveFactionId(factionId);
            if (string.IsNullOrEmpty(resolved))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(idempotencyKey) && _processedKeys.Contains(idempotencyKey))
            {
                TradePriceModifierEntry existing;
                return _modifiers.TryGetValue(resolved, out existing) ? existing.Clone() : new TradePriceModifierEntry { FactionId = resolved };
            }

            if (double.IsNaN(rateDelta) || double.IsInfinity(rateDelta))
            {
                rateDelta = 0.0;
            }

            TradePriceModifierEntry entry;
            if (!_modifiers.TryGetValue(resolved, out entry))
            {
                entry = new TradePriceModifierEntry { FactionId = resolved };
                _modifiers[resolved] = entry;
            }

            double previous = entry.RateDelta;
            double updated = Clamp(Math.Round(previous + rateDelta, 4), MinRateDelta, MaxRateDelta);
            entry.RateDelta = updated;
            entry.SourceReason = reason ?? string.Empty;
            entry.LastUpdatedRunId = runId ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                _processedKeys.Add(idempotencyKey);
            }

            if (_eventLog != null)
            {
                var meta = new Dictionary<string, string>
                {
                    { "factionId", resolved },
                    { "requestedDelta", rateDelta.ToString("R", CultureInfo.InvariantCulture) },
                    { "previousDelta", previous.ToString("R", CultureInfo.InvariantCulture) },
                    { "newDelta", updated.ToString("R", CultureInfo.InvariantCulture) },
                    { "runId", entry.LastUpdatedRunId }
                };
                _eventLog.Append(
                    DomainEventType.TradePriceModifierChanged,
                    resolved,
                    idempotencyKey ?? string.Empty,
                    null,
                    null,
                    TransactionPurpose.General,
                    0,
                    0,
                    0,
                    string.Empty,
                    entry.SourceReason,
                    meta);
            }

            return entry.Clone();
        }

        public double GetModifierDelta(string factionId)
        {
            string resolved = ResolveFactionId(factionId);
            TradePriceModifierEntry entry;
            if (!string.IsNullOrEmpty(resolved) && _modifiers.TryGetValue(resolved, out entry))
            {
                return entry.RateDelta;
            }
            return 0.0;
        }

        public double GetEffectiveMultiplier(string factionId)
        {
            string resolved = ResolveFactionId(factionId);
            double baseMultiplier = 1.0;
            if (_factionService != null && !string.IsNullOrEmpty(resolved))
            {
                FactionStanding standing;
                if (_factionService.TryGetStanding(resolved, out standing))
                {
                    baseMultiplier = standing.BlackMarketPriceMultiplier;
                }
            }

            double delta = GetModifierDelta(resolved);
            return Math.Round(Clamp(baseMultiplier + delta, MinEffectiveMultiplier, MaxEffectiveMultiplier), 4);
        }

        public long CalculateFinalPrice(string factionId, long basePrice)
        {
            if (basePrice <= 0)
            {
                return 0;
            }

            double multiplier = GetEffectiveMultiplier(factionId);
            long adjusted = (long)Math.Round(basePrice * multiplier, MidpointRounding.AwayFromZero);
            return adjusted < 1 ? 1 : adjusted;
        }

        public IReadOnlyList<TradePriceModifierEntry> GetAllModifiers()
        {
            var list = new List<TradePriceModifierEntry>(_modifiers.Count);
            foreach (var kv in _modifiers)
            {
                list.Add(kv.Value.Clone());
            }
            list.Sort((a, b) => string.CompareOrdinal(a.FactionId, b.FactionId));
            return list.AsReadOnly();
        }

        public void RestoreModifiers(IEnumerable<TradePriceModifierEntry> entries)
        {
            _modifiers.Clear();
            _processedKeys.Clear();
            if (entries == null)
            {
                return;
            }

            foreach (TradePriceModifierEntry item in entries)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.FactionId))
                {
                    continue;
                }
                string resolved = ResolveFactionId(item.FactionId);
                if (string.IsNullOrEmpty(resolved))
                {
                    resolved = item.FactionId.Trim();
                }

                double delta = double.IsNaN(item.RateDelta) || double.IsInfinity(item.RateDelta)
                    ? 0.0
                    : Clamp(Math.Round(item.RateDelta, 4), MinRateDelta, MaxRateDelta);

                _modifiers[resolved] = new TradePriceModifierEntry
                {
                    FactionId = resolved,
                    RateDelta = delta,
                    SourceReason = item.SourceReason ?? string.Empty,
                    LastUpdatedRunId = item.LastUpdatedRunId ?? string.Empty
                };
            }
        }

        private string ResolveFactionId(string factionId)
        {
            if (string.IsNullOrWhiteSpace(factionId))
            {
                return string.Empty;
            }
            if (_factionService != null)
            {
                string resolved = _factionService.ResolveFactionId(factionId);
                if (!string.IsNullOrEmpty(resolved))
                {
                    return resolved;
                }
            }
            return factionId.Trim();
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
