using System;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Contracts
{
    public enum ShadowTrailStage
    {
        Available = 0,
        Accepted = 1,
        Tailing = 2,
        StealthInvestigate = 3,
        IntelAcquired = 4,
        ChoicePending = 5,
        Extracting = 6,
        Completed = 7,
        Failed = 8,
        Aborted = 9
    }

    public enum ShadowTrailDeliveryChoice
    {
        None = 0,
        DeliverToEmployer = 1,
        SellToRival = 2
    }

    public enum ShadowTrailTargetBehavior
    {
        Normal = 0,
        Suspicious = 1,
        Rerouting = 2,
        Fleeing = 3
    }

    public sealed class ShadowTrailTailingStepResult
    {
        public double Suspicion { get; set; }
        public double TargetLostSeconds { get; set; }
        public ShadowTrailTargetBehavior TargetBehavior { get; set; }
        public bool TooClose { get; set; }
        public bool TooFar { get; set; }
        public bool TargetAlerted { get; set; }
        public bool FailedBySuspicion { get; set; }
        public bool FailedByLostTarget { get; set; }
    }

    public sealed class ShadowTrailContractState
    {
        public ShadowTrailStage Stage { get; set; }
        public ShadowTrailDeliveryChoice DeliveryChoice { get; set; }
        public ShadowTrailTargetBehavior TargetBehavior { get; set; }
        public double Suspicion { get; set; }
        public double TargetLostSeconds { get; set; }
        public double InvestigationProgress { get; set; }
        public bool IntelAcquired { get; set; }
        public bool TargetAlerted { get; set; }
        public string EmployerFactionId { get; set; }
        public string RivalFactionId { get; set; }
        public string FailReason { get; set; }

        public ShadowTrailContractState()
        {
            Stage = ShadowTrailStage.Available;
            DeliveryChoice = ShadowTrailDeliveryChoice.None;
            TargetBehavior = ShadowTrailTargetBehavior.Normal;
            EmployerFactionId = string.Empty;
            RivalFactionId = string.Empty;
            FailReason = string.Empty;
        }

        public ShadowTrailContractState Clone()
        {
            return new ShadowTrailContractState
            {
                Stage = Stage,
                DeliveryChoice = DeliveryChoice,
                TargetBehavior = TargetBehavior,
                Suspicion = Suspicion,
                TargetLostSeconds = TargetLostSeconds,
                InvestigationProgress = InvestigationProgress,
                IntelAcquired = IntelAcquired,
                TargetAlerted = TargetAlerted,
                EmployerFactionId = EmployerFactionId ?? string.Empty,
                RivalFactionId = RivalFactionId ?? string.Empty,
                FailReason = FailReason ?? string.Empty
            };
        }
    }

    public static class ShadowTrailContractModel
    {
        public static bool IsLegalTransition(ShadowTrailStage from, ShadowTrailStage to)
        {
            switch (from)
            {
                case ShadowTrailStage.Available:
                    return to == ShadowTrailStage.Accepted;
                case ShadowTrailStage.Accepted:
                    return to == ShadowTrailStage.Tailing || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                case ShadowTrailStage.Tailing:
                    return to == ShadowTrailStage.StealthInvestigate || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                case ShadowTrailStage.StealthInvestigate:
                    return to == ShadowTrailStage.IntelAcquired || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                case ShadowTrailStage.IntelAcquired:
                    return to == ShadowTrailStage.ChoicePending || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                case ShadowTrailStage.ChoicePending:
                    return to == ShadowTrailStage.Extracting || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                case ShadowTrailStage.Extracting:
                    return to == ShadowTrailStage.Completed || to == ShadowTrailStage.Failed || to == ShadowTrailStage.Aborted;
                default:
                    return false;
            }
        }

        public static ShadowTrailTailingStepResult EvaluateTailingStep(
            ShadowTrailContractState state,
            double distanceMeters,
            double deltaSeconds,
            ShadowTrailConfig config = null)
        {
            if (state == null) throw new ArgumentNullException("state");
            ShadowTrailConfig cfg = config ?? new ShadowTrailConfig();

            double dt = deltaSeconds > 0.0 && !double.IsNaN(deltaSeconds) && !double.IsInfinity(deltaSeconds)
                ? deltaSeconds
                : 0.0;

            bool tooClose = distanceMeters < cfg.TooCloseDistance;
            bool tooFar = distanceMeters > cfg.TooFarDistance;

            if (tooClose)
            {
                double proximityFactor = cfg.TooCloseDistance > 0.0
                    ? 1.0 + Math.Max(0.0, (cfg.TooCloseDistance - distanceMeters) / cfg.TooCloseDistance)
                    : 1.0;
                state.Suspicion = Clamp(state.Suspicion + cfg.SuspicionGainPerSecond * proximityFactor * dt, 0.0, cfg.AlertFailSuspicionThreshold);
                state.TargetLostSeconds = Math.Max(0.0, state.TargetLostSeconds - dt * 2.0);
            }
            else if (tooFar)
            {
                state.TargetLostSeconds = Math.Min(cfg.LoseTargetSeconds, state.TargetLostSeconds + dt);
                state.Suspicion = Clamp(state.Suspicion - cfg.SuspicionDecayPerSecond * dt, 0.0, cfg.AlertFailSuspicionThreshold);
            }
            else
            {
                state.Suspicion = Clamp(state.Suspicion - cfg.SuspicionDecayPerSecond * dt, 0.0, cfg.AlertFailSuspicionThreshold);
                state.TargetLostSeconds = Math.Max(0.0, state.TargetLostSeconds - dt * 2.0);
            }

            if (state.Suspicion >= cfg.AlertFailSuspicionThreshold)
            {
                state.TargetBehavior = ShadowTrailTargetBehavior.Fleeing;
                state.TargetAlerted = true;
            }
            else if (state.Suspicion >= cfg.EvasiveSuspicionThreshold)
            {
                state.TargetBehavior = ShadowTrailTargetBehavior.Rerouting;
                state.TargetAlerted = true;
            }
            else if (state.Suspicion >= cfg.EvasiveSuspicionThreshold * 0.45)
            {
                state.TargetBehavior = ShadowTrailTargetBehavior.Suspicious;
            }
            else
            {
                state.TargetBehavior = ShadowTrailTargetBehavior.Normal;
            }

            bool failedBySuspicion = state.Suspicion >= cfg.AlertFailSuspicionThreshold;
            bool failedByLostTarget = state.TargetLostSeconds >= cfg.LoseTargetSeconds;
            if (failedBySuspicion)
            {
                state.FailReason = "TargetAlertedAndEscaped";
            }
            else if (failedByLostTarget)
            {
                state.FailReason = "TargetLost";
            }

            return new ShadowTrailTailingStepResult
            {
                Suspicion = state.Suspicion,
                TargetLostSeconds = state.TargetLostSeconds,
                TargetBehavior = state.TargetBehavior,
                TooClose = tooClose,
                TooFar = tooFar,
                TargetAlerted = state.TargetAlerted,
                FailedBySuspicion = failedBySuspicion,
                FailedByLostTarget = failedByLostTarget
            };
        }

        public static bool EvaluateInvestigationStep(
            ShadowTrailContractState state,
            bool isStealthInRange,
            double deltaSeconds,
            ShadowTrailConfig config = null)
        {
            if (state == null) throw new ArgumentNullException("state");
            ShadowTrailConfig cfg = config ?? new ShadowTrailConfig();

            double dt = deltaSeconds > 0.0 && !double.IsNaN(deltaSeconds) && !double.IsInfinity(deltaSeconds)
                ? deltaSeconds
                : 0.0;
            double duration = cfg.InvestigationDurationSeconds > 0.0 ? cfg.InvestigationDurationSeconds : 8.0;

            if (isStealthInRange)
            {
                state.InvestigationProgress = Clamp(state.InvestigationProgress + dt / duration, 0.0, 1.0);
                if (state.InvestigationProgress >= 1.0)
                {
                    state.IntelAcquired = true;
                }
            }

            return state.IntelAcquired;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
