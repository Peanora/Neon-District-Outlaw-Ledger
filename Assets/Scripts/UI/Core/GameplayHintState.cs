namespace NeonDistrict.UI.Core
{
    public readonly struct GameplayHintState
    {
        public bool Driving { get; }
        public bool CanEnter { get; }
        public bool Aiming { get; }
        public float SpeedKph { get; }
        public string PrimaryHint { get; }
        public string SecondaryHint { get; }

        private GameplayHintState(bool driving, bool canEnter, bool aiming, float speedKph,
            string primaryHint, string secondaryHint)
        {
            Driving = driving;
            CanEnter = !driving && canEnter;
            Aiming = !driving && aiming;
            SpeedKph = driving && speedKph > 0f && !float.IsInfinity(speedKph) ? speedKph : 0f;
            PrimaryHint = primaryHint?.Trim() ?? string.Empty;
            SecondaryHint = secondaryHint?.Trim() ?? string.Empty;
        }

        public static GameplayHintState Compose(bool driving, bool canEnter, bool aiming, float speedKph,
            string primaryHint, string secondaryHint) =>
            new GameplayHintState(driving, canEnter, aiming, speedKph, primaryHint, secondaryHint);
    }
}
