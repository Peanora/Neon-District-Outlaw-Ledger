using System;
using System.Collections.Generic;
using System.Globalization;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class GameplayHudPanel : MonoBehaviour, IUiScreenPanel
    {
        private const float RadarSizePx = 196f;
        private const float WorldHalfSpan = 100f;

        private readonly List<Image> _radarBlipPool = new List<Image>();
        private readonly List<Text> _wantedStarTexts = new List<Text>();

        private HudSnapshot _snapshot = new HudSnapshot();
        private ThirdPersonPlayerRig _boundPlayer;
        private WorldBuildResult _boundWorld;
        private AccountLedger _boundLedger;
        private GameDomainSession _boundSession;
        private bool _built;
        private bool _onboardingDismissed;
        private WeaponCombatController _combat;
        private Camera _worldCamera;
        private FloatingDamagePresenter _damage;
        private readonly RectTransform[] _arms = new RectTransform[4];
        private Text _hitMarker;
        private float _hitUntil;

        // Minimap
        private RectTransform _radarFieldRt;
        private RectTransform _playerMarkerRt;
        private RectTransform _routeLineRt;
        private Text _districtNameText;
        private Text _waypointDistanceText;

        // Top-right: Accounts, Wanted, City Alert & Weather
        private Text _cashText;
        private Text _bankText;
        private Text _dirtyText;
        private Text _escrowText;
        private Text _wantedStatusText;
        private Image _wantedDecayFill;
        private GameObject _wantedDecayBarRoot;
        private Text _cityAlertBadgeText;
        private Text _blackMarketTaxText;
        private Text _weatherStatusText;

        // Contract tracker
        private GameObject _contractCardRoot;
        private Text _contractTitleText;
        private Text _contractStageText;
        private Text _contractObjectiveText;
        private Text _garageHeistProgressText;
        private Text _contractTimerText;

        // Bottom-left: Vitals & Onboarding
        private Image _healthFill;
        private Text _healthText;
        private Image _armorFill;
        private Text _armorText;
        private GameObject _onboardingRoot;
        private Text _onboardingTitleText;
        private Text _onboardingBodyText;

        // Bottom-right: Weapon & Driving
        private Text _weaponNameText;
        private Text _ammoText;
        private GameObject _drivingPanelRoot;
        private Text _vehicleNameText;
        private Text _speedText;
        private Image _nitroFill;
        private Image _durabilityFill;
        private Text _vehicleStatusText;

        // Bottom-center: Context Prompt
        private GameObject _contextPromptRoot;
        private RectTransform _contextPromptRect;
        private Text _contextKeyText;
        private Text _contextActionText;

        public UiScreenState ScreenState => UiScreenState.GameplayHud;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;
        public HudSnapshot CurrentSnapshot => _snapshot;

        public GameObject DrivingPanelRoot => _drivingPanelRoot;
        public GameObject ContextPromptRoot => _contextPromptRoot;
        public GameObject OnboardingPanelRoot => _onboardingRoot;
        public int ActiveRadarBlipCount { get; private set; }
        public string DisplayedAccountsSummary => $"{_cashText?.text} | {_bankText?.text} | {_dirtyText?.text}";
        public string DisplayedWantedSummary => _wantedStatusText != null ? _wantedStatusText.text : string.Empty;
        public string DisplayedContractSummary => _contractTitleText != null ? _contractTitleText.text : string.Empty;
        public string DisplayedAmmoSummary => _ammoText != null ? _ammoText.text : string.Empty;
        public string DisplayedSpeedSummary => _speedText != null ? _speedText.text : string.Empty;
        public string DisplayedContextPrompt => _contextActionText != null ? _contextActionText.text : string.Empty;
        public string DisplayedContextKey => _contextKeyText != null ? _contextKeyText.text : string.Empty;
        public string DisplayedDistrictName => _districtNameText != null ? _districtNameText.text : string.Empty;
        public string DisplayedCityAlertBadge => _cityAlertBadgeText != null ? _cityAlertBadgeText.text : string.Empty;
        public string DisplayedBlackMarketTaxSummary => _blackMarketTaxText != null ? _blackMarketTaxText.text : string.Empty;
        public string DisplayedWeatherSummary => _weatherStatusText != null ? _weatherStatusText.text : string.Empty;
        public string DisplayedGarageHeistProgress => _garageHeistProgressText != null ? _garageHeistProgressText.text : string.Empty;

        public void Initialize(Transform parent)
        {
            if (_built) return;

            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            BuildCenterCrosshair();
            BuildRadarMinimap();
            BuildTopRightEconomyAndWanted();
            BuildContractTracker();
            BuildBottomLeftVitalsAndOnboarding();
            BuildBottomRightWeaponAndDriving();
            BuildBottomCenterPrompts();

            _built = true;
            ApplySnapshot(_snapshot);
        }

        public void BindRuntimeContext(
            ThirdPersonPlayerRig playerRig,
            WorldBuildResult worldResult,
            AccountLedger ledger = null,
            GameDomainSession session = null)
        {
            _boundPlayer = playerRig;
            _boundWorld = worldResult;
            _boundLedger = ledger;
            _boundSession = session;
        }

        public void SetWeatherMode(WeatherMode mode)
        {
            _snapshot.CurrentWeatherMode = mode;
            _snapshot.WeatherDisplayName = FormatWeatherMode(mode);
            if (_built)
            {
                ApplyWeatherAndAlertDisplay(_snapshot);
            }
        }

        public void SetOnboardingVisible(bool visible)
        {
            _onboardingDismissed = !visible;
            _snapshot.ShowOnboarding = visible;
            if (_onboardingRoot != null)
            {
                _onboardingRoot.SetActive(visible);
            }
        }

        public void ApplySnapshot(HudSnapshot snapshot)
        {
            if (snapshot == null) return;
            _snapshot = snapshot;
            if (!_built) return;

            // Vitals
            float maxHp = Mathf.Max(1f, snapshot.MaxHealth);
            float maxAp = Mathf.Max(1f, snapshot.MaxArmor);
            _healthFill.fillAmount = Mathf.Clamp01(snapshot.Health / maxHp);
            _healthText.text = $"生命 {Mathf.RoundToInt(snapshot.Health)} / {Mathf.RoundToInt(maxHp)}";
            _armorFill.fillAmount = Mathf.Clamp01(snapshot.Armor / maxAp);
            _armorText.text = $"护甲 {Mathf.RoundToInt(snapshot.Armor)} / {Mathf.RoundToInt(maxAp)}";

            // Weapon & Ammo
            _weaponNameText.text = string.IsNullOrWhiteSpace(snapshot.WeaponName) ? "未装备武器" : snapshot.WeaponName;
            _ammoText.text = snapshot.IsReloading
                ? $"换弹中... ({snapshot.MagazineAmmo}/{snapshot.ReserveAmmo})"
                : $"{snapshot.MagazineAmmo} / {snapshot.ReserveAmmo}";

            // Three Accounts (+ Escrow)
            _cashText.text = $"现金 ¥{snapshot.Cash.ToString("N0", CultureInfo.InvariantCulture)}";
            _bankText.text = $"银行 ¥{snapshot.Bank.ToString("N0", CultureInfo.InvariantCulture)}";
            _dirtyText.text = $"黑钱 ¥{snapshot.Dirty.ToString("N0", CultureInfo.InvariantCulture)}";
            _escrowText.gameObject.SetActive(snapshot.Escrow > 0);
            _escrowText.text = $"保证金托管 ¥{snapshot.Escrow.ToString("N0", CultureInfo.InvariantCulture)}";

            // Wanted 0~5 Stars & Decay Timer
            int stars = Mathf.Clamp(snapshot.WantedStars, 0, 5);
            for (int i = 0; i < _wantedStarTexts.Count; i++)
            {
                bool active = i < stars;
                _wantedStarTexts[i].text = active ? "★" : "☆";
                _wantedStarTexts[i].color = active ? ChineseUiStyleFactory.AccentCrimson : ChineseUiStyleFactory.TextSecondary;
            }

            if (stars == 0)
            {
                _wantedStatusText.text = "治安正常 · 通缉 ★0";
                _wantedStatusText.color = ChineseUiStyleFactory.TextSecondary;
                _wantedDecayBarRoot.SetActive(false);
            }
            else if (snapshot.PoliceLineOfSight)
            {
                _wantedStatusText.text = $"通缉 ★{stars} · 警方锁定视线";
                _wantedStatusText.color = ChineseUiStyleFactory.AccentCrimson;
                _wantedDecayBarRoot.SetActive(true);
                _wantedDecayFill.fillAmount = 1f;
                _wantedDecayFill.color = ChineseUiStyleFactory.AccentCrimson;
            }
            else
            {
                float decayTotal = Mathf.Max(0.1f, snapshot.WantedDecayTotalSeconds);
                float decayRem = Mathf.Max(0f, snapshot.WantedDecayRemainingSeconds);
                _wantedStatusText.text = $"通缉 ★{stars} · 消星倒计时 {decayRem.ToString("F1", CultureInfo.InvariantCulture)}s";
                _wantedStatusText.color = ChineseUiStyleFactory.AccentAmber;
                _wantedDecayBarRoot.SetActive(true);
                _wantedDecayFill.fillAmount = Mathf.Clamp01(decayRem / decayTotal);
                _wantedDecayFill.color = ChineseUiStyleFactory.AccentAmber;
            }

            // Contract Stage & Countdown
            if (snapshot.HasActiveContract)
            {
                _contractCardRoot.SetActive(true);
                _contractTitleText.text = snapshot.ContractTitle;
                _contractStageText.text = $"阶段：{snapshot.ContractStageLabel}";
                _contractObjectiveText.text = snapshot.ContractObjective;

                bool showGarageHeist = snapshot.IsGarageHeistActive || snapshot.GarageHeistStage != GarageHeistStage.None;
                if (_garageHeistProgressText != null)
                {
                    _garageHeistProgressText.gameObject.SetActive(showGarageHeist);
                    _garageHeistProgressText.text = showGarageHeist
                        ? FormatGarageHeistProgress(snapshot.GarageHeistStage)
                        : string.Empty;
                }

                int totalSec = Mathf.Max(0, Mathf.CeilToInt(snapshot.ContractRemainingSeconds));
                _contractTimerText.text = snapshot.ContractRemainingSeconds > 0f
                    ? $"剩余 {totalSec / 60:D2}:{totalSec % 60:D2}"
                    : "无时限";
            }
            else
            {
                _contractCardRoot.SetActive(true);
                _contractTitleText.text = "暂无追踪合约";
                _contractStageText.text = "待命";
                _contractObjectiveText.text = "按 [M] 打开战术地图与合约板接取行动";
                if (_garageHeistProgressText != null)
                {
                    _garageHeistProgressText.gameObject.SetActive(false);
                    _garageHeistProgressText.text = string.Empty;
                }
                _contractTimerText.text = string.Empty;
            }

            ApplyWeatherAndAlertDisplay(snapshot);

            // Driving Telemetry (auto-appear when driving)
            if (snapshot.IsDriving && !_drivingPanelRoot.activeSelf)
                ClearCombatFeedback();
            _drivingPanelRoot.SetActive(snapshot.IsDriving);
            if (snapshot.IsDriving)
            {
                _vehicleNameText.text = string.IsNullOrWhiteSpace(snapshot.VehicleName) ? "载具驾驶中" : snapshot.VehicleName;
                _speedText.text = $"{Mathf.Max(0, Mathf.RoundToInt(snapshot.SpeedKmh))} KM/H";
                _nitroFill.fillAmount = Mathf.Clamp01(snapshot.NitroNormalized);
                _durabilityFill.fillAmount = Mathf.Clamp01(snapshot.VehicleDurabilityNormalized);
                _durabilityFill.color = snapshot.VehicleDurabilityNormalized < 0.3f
                    ? ChineseUiStyleFactory.AccentCrimson
                    : ChineseUiStyleFactory.AccentEmerald;
                _vehicleStatusText.text = $"状态：{snapshot.VehicleStatusLabel}";
            }

            // Context Prompt
            bool hasPrompt = !string.IsNullOrWhiteSpace(snapshot.ContextPromptAction);
            _contextPromptRoot.SetActive(hasPrompt);
            if (!hasPrompt)
            {
                _contextKeyText.text = _contextActionText.text = string.Empty;
            }
            if (hasPrompt)
            {
                string keyLabel = string.IsNullOrWhiteSpace(snapshot.ContextPromptKey) ? "E" : snapshot.ContextPromptKey;
                ChineseUiStyleFactory.UpdateKeycapBadge(_contextPromptRect, _contextKeyText, _contextActionText, keyLabel, snapshot.ContextPromptAction, 160f);
            }

            // Onboarding
            bool showGuide = snapshot.ShowOnboarding && !_onboardingDismissed;
            _onboardingRoot.SetActive(showGuide);
            if (showGuide)
            {
                _onboardingTitleText.text = snapshot.OnboardingTitle;
                _onboardingBodyText.text = snapshot.OnboardingBody;
            }

            UpdateRadarMinimap(snapshot);
        }

        private void Update()
        {
            if (!_built || !IsVisible) return;

            bool dirty = false;
            if (_boundPlayer != null && !_snapshot.IsDriving)
            {
                _snapshot.PlayerWorldPosition = _boundPlayer.transform.position;
                _snapshot.PlayerYawDegrees = _boundPlayer.transform.eulerAngles.y;
                dirty = true;
            }

            if (_boundLedger != null)
            {
                _snapshot.Cash = _boundLedger.Cash;
                _snapshot.Bank = _boundLedger.Bank;
                _snapshot.Dirty = _boundLedger.Dirty;
                _snapshot.Escrow = _boundLedger.Escrow;
                dirty = true;
            }

            if (_boundSession != null)
            {
                var alert = _boundSession.GetCityAlertState();
                if (alert != null)
                {
                    _snapshot.CityAlertLevel = alert.Level;
                    _snapshot.CityAlertDisplayName = string.IsNullOrWhiteSpace(alert.DisplayName)
                        ? FormatCityAlertLevel(alert.Level)
                        : alert.DisplayName;
                    _snapshot.BlackMarketFeeSurcharge = alert.BlackMarketFeeSurcharge;
                    _snapshot.RoadblockCount = alert.RoadblockCount;
                }
                _snapshot.EffectiveBlackMarketFeeRate = _boundSession.GetEffectiveBlackMarketFeeRate("safehouse_terminal");

                var activeContract = _boundSession.Contracts?.ActiveContract;
                _snapshot.IsGarageHeistActive = activeContract != null &&
                    (activeContract.GarageHeistStage != GarageHeistStage.None ||
                     string.Equals(activeContract.ContractId, ContractStateMachine.GarageHeistContractId, StringComparison.Ordinal));
                _snapshot.GarageHeistStage = activeContract != null ? activeContract.GarageHeistStage : GarageHeistStage.None;

                var weather = _boundSession.GetWeatherLightingState();
                if (weather != null)
                {
                    _snapshot.CurrentWeatherMode = weather.Mode;
                    _snapshot.WeatherDisplayName = FormatWeatherMode(weather.Mode);
                }
                dirty = true;
            }

            if (dirty)
            {
                ApplySnapshot(_snapshot);
            }
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (visible) Refresh();
        }

        public void Refresh()
        {
            if (_built)
            {
                ApplySnapshot(_snapshot);
            }
        }

        public void BindCombatFeedback(WeaponCombatController source, Camera worldCamera)
        {
            if (source && source == _combat && worldCamera == _worldCamera) return;
            if (_combat) _combat.FeedbackPublished -= OnCombatFeedback;
            ClearCombatFeedback();
            _worldCamera = source ? worldCamera : null;
            _combat = source;
            if (_combat) _combat.FeedbackPublished += OnCombatFeedback;
        }

        private void OnCombatFeedback(CombatFeedback feedback)
        {
            if (!_built || !isActiveAndEnabled || _snapshot.IsDriving ||
                !feedback.Fired || !feedback.HitEnemy || feedback.ActualDamage <= 0) return;
            _hitUntil = Time.unscaledTime + .18f;
            _hitMarker.gameObject.SetActive(true);
            _damage.TryShow(feedback, _worldCamera);
        }

        private void LateUpdate()
        {
            if (!_built) return;
            SetSpread(_combat && !_snapshot.IsDriving ? _combat.CurrentRecoil : 0);
            if (_hitMarker.gameObject.activeSelf && Time.unscaledTime >= _hitUntil)
                _hitMarker.gameObject.SetActive(false);
        }

        private void ClearCombatFeedback()
        {
            if (!_built) return;
            _damage.Clear();
            _hitMarker.gameObject.SetActive(false);
            SetSpread(0);
        }

        private void OnDisable() => ClearCombatFeedback();

        private void OnDestroy()
        {
            if (_combat) _combat.FeedbackPublished -= OnCombatFeedback;
        }

        private void SetSpread(float recoil)
        {
            float radius = 12f + recoil * 3f;
            _arms[0].anchoredPosition = Vector2.left * radius;
            _arms[1].anchoredPosition = Vector2.right * radius;
            _arms[2].anchoredPosition = Vector2.up * radius;
            _arms[3].anchoredPosition = Vector2.down * radius;
        }

        private void BuildCenterCrosshair()
        {
            _damage = gameObject.GetComponent<FloatingDamagePresenter>() ?? gameObject.AddComponent<FloatingDamagePresenter>();
            for (int i = 0; i < _arms.Length; i++)
            {
                var arm = ChineseUiStyleFactory.CreatePanel($"CrosshairArm{i}", transform, Color.white);
                arm.anchorMin = arm.anchorMax = Vector2.one * .5f;
                arm.sizeDelta = i < 2 ? new Vector2(9, 2) : new Vector2(2, 9);
                arm.GetComponent<Image>().raycastTarget = false;
                arm.gameObject.AddComponent<Shadow>();
                _arms[i] = arm;
            }
            SetSpread(0);
            var dot = ChineseUiStyleFactory.CreatePanel("CrosshairDot", transform, new Color(1f, 1f, 1f, 0.72f));
            dot.anchorMin = new Vector2(0.5f, 0.5f);
            dot.anchorMax = new Vector2(0.5f, 0.5f);
            dot.sizeDelta = new Vector2(5f, 5f);
            dot.GetComponent<Image>().raycastTarget = false;
            _hitMarker = ChineseUiStyleFactory.CreateText("HitMarker", transform, "×", 38,
                ChineseUiStyleFactory.AccentCrimson, TextAnchor.MiddleCenter, FontStyle.Bold);
            _hitMarker.rectTransform.sizeDelta = new Vector2(64, 64);
            _hitMarker.gameObject.AddComponent<Outline>();
            _hitMarker.gameObject.SetActive(false);
        }

        private void BuildRadarMinimap()
        {
            var container = ChineseUiStyleFactory.CreatePanel("RadarMinimapCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            container.anchorMin = new Vector2(0f, 1f);
            container.anchorMax = new Vector2(0f, 1f);
            container.pivot = new Vector2(0f, 1f);
            container.anchoredPosition = new Vector2(20f, -20f);
            container.sizeDelta = new Vector2(RadarSizePx + 16f, RadarSizePx + 54f);

            _districtNameText = ChineseUiStyleFactory.CreateText("DistrictLabel", container, "商业中心广场", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            _districtNameText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _districtNameText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _districtNameText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _districtNameText.rectTransform.anchoredPosition = new Vector2(0f, -4f);
            _districtNameText.rectTransform.sizeDelta = new Vector2(-16f, 22f);

            _radarFieldRt = ChineseUiStyleFactory.CreatePanel("RadarField", container, new Color(0.03f, 0.06f, 0.11f, 0.96f), ChineseUiStyleFactory.BorderSubtle);
            _radarFieldRt.anchorMin = new Vector2(0.5f, 1f);
            _radarFieldRt.anchorMax = new Vector2(0.5f, 1f);
            _radarFieldRt.pivot = new Vector2(0.5f, 1f);
            _radarFieldRt.anchoredPosition = new Vector2(0f, -28f);
            _radarFieldRt.sizeDelta = new Vector2(RadarSizePx, RadarSizePx);
            _radarFieldRt.gameObject.AddComponent<RectMask2D>();

            // Crossroad lines
            var roadH = ChineseUiStyleFactory.CreatePanel("RoadH", _radarFieldRt, new Color(0.22f, 0.28f, 0.36f, 0.6f));
            roadH.anchorMin = new Vector2(0f, 0.5f);
            roadH.anchorMax = new Vector2(1f, 0.5f);
            roadH.sizeDelta = new Vector2(0f, 10f);
            roadH.GetComponent<Image>().raycastTarget = false;

            var roadV = ChineseUiStyleFactory.CreatePanel("RoadV", _radarFieldRt, new Color(0.22f, 0.28f, 0.36f, 0.6f));
            roadV.anchorMin = new Vector2(0.5f, 0f);
            roadV.anchorMax = new Vector2(0.5f, 1f);
            roadV.sizeDelta = new Vector2(10f, 0f);
            roadV.GetComponent<Image>().raycastTarget = false;

            // Route guidance line
            _routeLineRt = ChineseUiStyleFactory.CreatePanel("RouteLine", _radarFieldRt, ChineseUiStyleFactory.AccentAmber);
            _routeLineRt.anchorMin = new Vector2(0.5f, 0.5f);
            _routeLineRt.anchorMax = new Vector2(0.5f, 0.5f);
            _routeLineRt.pivot = new Vector2(0f, 0.5f);
            _routeLineRt.sizeDelta = new Vector2(0f, 2.5f);
            _routeLineRt.GetComponent<Image>().raycastTarget = false;
            _routeLineRt.gameObject.SetActive(false);

            // Player marker
            _playerMarkerRt = ChineseUiStyleFactory.CreatePanel("PlayerMarker", _radarFieldRt, ChineseUiStyleFactory.AccentCyan, Color.white);
            _playerMarkerRt.anchorMin = new Vector2(0.5f, 0.5f);
            _playerMarkerRt.anchorMax = new Vector2(0.5f, 0.5f);
            _playerMarkerRt.sizeDelta = new Vector2(9f, 9f);
            _playerMarkerRt.GetComponent<Image>().raycastTarget = false;

            _waypointDistanceText = ChineseUiStyleFactory.CreateText("WaypointDist", container, "雷达范围 200m×200m", 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            _waypointDistanceText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _waypointDistanceText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _waypointDistanceText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _waypointDistanceText.rectTransform.anchoredPosition = new Vector2(0f, 4f);
            _waypointDistanceText.rectTransform.sizeDelta = new Vector2(-16f, 20f);
        }

        private void BuildTopRightEconomyAndWanted()
        {
            var card = ChineseUiStyleFactory.CreatePanel("EconomyAndWantedCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.BorderSubtle);
            card.anchorMin = new Vector2(1f, 1f);
            card.anchorMax = new Vector2(1f, 1f);
            card.pivot = new Vector2(1f, 1f);
            card.anchoredPosition = new Vector2(-20f, -20f);
            card.sizeDelta = new Vector2(336f, 232f);
            ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 12, 4f);

            _cashText = ChineseUiStyleFactory.CreateText("CashText", card, "现金 ¥0", 16, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleRight, FontStyle.Bold);
            _cashText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            _bankText = ChineseUiStyleFactory.CreateText("BankText", card, "银行 ¥0", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight, FontStyle.Bold);
            _bankText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            _dirtyText = ChineseUiStyleFactory.CreateText("DirtyText", card, "黑钱 ¥0", 16, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleRight, FontStyle.Bold);
            _dirtyText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            _escrowText = ChineseUiStyleFactory.CreateText("EscrowText", card, string.Empty, 13, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleRight);
            _escrowText.rectTransform.sizeDelta = new Vector2(0f, 18f);

            var starsRow = new GameObject("WantedStarsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            starsRow.transform.SetParent(card, false);
            starsRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 24f);
            var hLayout = starsRow.GetComponent<HorizontalLayoutGroup>();
            hLayout.childAlignment = TextAnchor.MiddleRight;
            hLayout.spacing = 4f;
            hLayout.childControlWidth = false;
            hLayout.childControlHeight = false;

            _wantedStarTexts.Clear();
            for (int i = 0; i < 5; i++)
            {
                var star = ChineseUiStyleFactory.CreateText($"Star_{i + 1}", starsRow.transform, "☆", 20, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleCenter, FontStyle.Bold);
                star.rectTransform.sizeDelta = new Vector2(24f, 24f);
                _wantedStarTexts.Add(star);
            }

            _wantedStatusText = ChineseUiStyleFactory.CreateText("WantedStatus", card, "治安正常 · 通缉 ★0", 13, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleRight);
            _wantedStatusText.rectTransform.sizeDelta = new Vector2(0f, 18f);

            var decayBar = ChineseUiStyleFactory.CreateProgressBar("WantedDecayBar", card, ChineseUiStyleFactory.AccentAmber, new Color(0.14f, 0.16f, 0.22f, 0.9f), out _wantedDecayFill, 8f);
            _wantedDecayBarRoot = decayBar.gameObject;
            _wantedDecayBarRoot.SetActive(false);

            _cityAlertBadgeText = ChineseUiStyleFactory.CreateText("CityAlertBadge", card, "街区警戒：【低警戒】", 14, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleRight, FontStyle.Bold);
            _cityAlertBadgeText.rectTransform.sizeDelta = new Vector2(0f, 20f);

            _blackMarketTaxText = ChineseUiStyleFactory.CreateText("BlackMarketTax", card, "黑市动态税率：15% (+0% 警戒附加)", 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleRight);
            _blackMarketTaxText.rectTransform.sizeDelta = new Vector2(0f, 18f);

            _weatherStatusText = ChineseUiStyleFactory.CreateText("WeatherStatus", card, "大气模式：晴朗黄昏  [F6 切换]", 12, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight);
            _weatherStatusText.rectTransform.sizeDelta = new Vector2(0f, 18f);
        }

        private void BuildContractTracker()
        {
            var card = ChineseUiStyleFactory.CreatePanel("ContractTrackerCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentAmber);
            card.anchorMin = new Vector2(0f, 1f);
            card.anchorMax = new Vector2(0f, 1f);
            card.pivot = new Vector2(0f, 1f);
            card.anchoredPosition = new Vector2(20f, -286f);
            card.sizeDelta = new Vector2(310f, 148f);
            ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 10, 4f);

            _contractTitleText = ChineseUiStyleFactory.CreateText("ContractTitle", card, "暂无追踪合约", 15, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            _contractTitleText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            _contractStageText = ChineseUiStyleFactory.CreateText("ContractStage", card, "待命", 13, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _contractStageText.rectTransform.sizeDelta = new Vector2(0f, 18f);

            _contractObjectiveText = ChineseUiStyleFactory.CreateText("ContractObjective", card, "按 [M] 打开合约板", 13, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            _contractObjectiveText.rectTransform.sizeDelta = new Vector2(0f, 34f);

            _garageHeistProgressText = ChineseUiStyleFactory.CreateText("GarageHeistProgress", card, string.Empty, 12, ChineseUiStyleFactory.AccentEmerald, TextAnchor.UpperLeft);
            _garageHeistProgressText.rectTransform.sizeDelta = new Vector2(0f, 32f);
            _garageHeistProgressText.gameObject.SetActive(false);

            _contractTimerText = ChineseUiStyleFactory.CreateText("ContractTimer", card, string.Empty, 13, ChineseUiStyleFactory.AccentCrimson, TextAnchor.MiddleLeft, FontStyle.Bold);
            _contractTimerText.rectTransform.sizeDelta = new Vector2(0f, 18f);

            _contractCardRoot = card.gameObject;
        }

        private void BuildBottomLeftVitalsAndOnboarding()
        {
            var vitalsCard = ChineseUiStyleFactory.CreatePanel("VitalsCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.BorderSubtle);
            vitalsCard.anchorMin = new Vector2(0f, 0f);
            vitalsCard.anchorMax = new Vector2(0f, 0f);
            vitalsCard.pivot = new Vector2(0f, 0f);
            vitalsCard.anchoredPosition = new Vector2(20f, 20f);
            vitalsCard.sizeDelta = new Vector2(280f, 104f);
            ChineseUiStyleFactory.AddVerticalLayout(vitalsCard.gameObject, 12, 6f);

            _healthText = ChineseUiStyleFactory.CreateText("HealthText", vitalsCard, "生命 100 / 100", 14, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            _healthText.rectTransform.sizeDelta = new Vector2(0f, 18f);
            ChineseUiStyleFactory.CreateProgressBar("HealthBar", vitalsCard, ChineseUiStyleFactory.AccentEmerald, new Color(0.15f, 0.20f, 0.26f, 0.9f), out _healthFill, 12f);

            _armorText = ChineseUiStyleFactory.CreateText("ArmorText", vitalsCard, "护甲 50 / 100", 14, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            _armorText.rectTransform.sizeDelta = new Vector2(0f, 18f);
            ChineseUiStyleFactory.CreateProgressBar("ArmorBar", vitalsCard, ChineseUiStyleFactory.AccentCyan, new Color(0.15f, 0.20f, 0.26f, 0.9f), out _armorFill, 12f);

            // Onboarding card above vitals
            var guideCard = ChineseUiStyleFactory.CreatePanel("OnboardingCard", transform, new Color(0.06f, 0.11f, 0.18f, 0.90f), ChineseUiStyleFactory.AccentCyan);
            guideCard.anchorMin = new Vector2(0f, 0f);
            guideCard.anchorMax = new Vector2(0f, 0f);
            guideCard.pivot = new Vector2(0f, 0f);
            guideCard.anchoredPosition = new Vector2(20f, 134f);
            guideCard.sizeDelta = new Vector2(360f, 92f);
            ChineseUiStyleFactory.AddVerticalLayout(guideCard.gameObject, 10, 4f);

            _onboardingTitleText = ChineseUiStyleFactory.CreateText("GuideTitle", guideCard, "新手引导", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            _onboardingTitleText.rectTransform.sizeDelta = new Vector2(0f, 20f);
            _onboardingBodyText = ChineseUiStyleFactory.CreateText("GuideBody", guideCard, string.Empty, 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.UpperLeft);
            _onboardingBodyText.rectTransform.sizeDelta = new Vector2(0f, 48f);

            _onboardingRoot = guideCard.gameObject;
        }

        private void BuildBottomRightWeaponAndDriving()
        {
            var weaponCard = ChineseUiStyleFactory.CreatePanel("WeaponCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.BorderSubtle);
            weaponCard.anchorMin = new Vector2(1f, 0f);
            weaponCard.anchorMax = new Vector2(1f, 0f);
            weaponCard.pivot = new Vector2(1f, 0f);
            weaponCard.anchoredPosition = new Vector2(-20f, 20f);
            weaponCard.sizeDelta = new Vector2(260f, 84f);
            ChineseUiStyleFactory.AddVerticalLayout(weaponCard.gameObject, 12, 4f);

            _weaponNameText = ChineseUiStyleFactory.CreateText("WeaponName", weaponCard, "M9A1 战术手枪", 15, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleRight, FontStyle.Bold);
            _weaponNameText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            _ammoText = ChineseUiStyleFactory.CreateText("AmmoText", weaponCard, "15 / 60", 26, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleRight, FontStyle.Bold);
            _ammoText.rectTransform.sizeDelta = new Vector2(0f, 34f);

            // Driving panel (auto-appears above weapon card only when driving)
            var driveCard = ChineseUiStyleFactory.CreatePanel("DrivingTelemetryCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            driveCard.anchorMin = new Vector2(1f, 0f);
            driveCard.anchorMax = new Vector2(1f, 0f);
            driveCard.pivot = new Vector2(1f, 0f);
            driveCard.anchoredPosition = new Vector2(-20f, 114f);
            driveCard.sizeDelta = new Vector2(260f, 146f);
            ChineseUiStyleFactory.AddVerticalLayout(driveCard.gameObject, 12, 6f);

            _vehicleNameText = ChineseUiStyleFactory.CreateText("VehicleName", driveCard, "载具", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight, FontStyle.Bold);
            _vehicleNameText.rectTransform.sizeDelta = new Vector2(0f, 20f);

            _speedText = ChineseUiStyleFactory.CreateText("SpeedText", driveCard, "0 KM/H", 26, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleRight, FontStyle.Bold);
            _speedText.rectTransform.sizeDelta = new Vector2(0f, 32f);

            var nitroLabel = ChineseUiStyleFactory.CreateText("NitroLabel", driveCard, "氮气 NITRO", 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            nitroLabel.rectTransform.sizeDelta = new Vector2(0f, 14f);
            ChineseUiStyleFactory.CreateProgressBar("NitroBar", driveCard, ChineseUiStyleFactory.AccentCyan, new Color(0.14f, 0.18f, 0.26f, 0.9f), out _nitroFill, 10f);

            var dmgLabel = ChineseUiStyleFactory.CreateText("DurabilityLabel", driveCard, "车体耐久", 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            dmgLabel.rectTransform.sizeDelta = new Vector2(0f, 14f);
            ChineseUiStyleFactory.CreateProgressBar("DurabilityBar", driveCard, ChineseUiStyleFactory.AccentEmerald, new Color(0.14f, 0.18f, 0.26f, 0.9f), out _durabilityFill, 10f);

            _vehicleStatusText = ChineseUiStyleFactory.CreateText("VehicleStatus", driveCard, "状态：街头使用", 12, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleRight);
            _vehicleStatusText.rectTransform.sizeDelta = new Vector2(0f, 16f);

            _drivingPanelRoot = driveCard.gameObject;
            _drivingPanelRoot.SetActive(false);
        }

        private void BuildBottomCenterPrompts()
        {
            // Dynamic contextual prompt
            var promptRt = ChineseUiStyleFactory.CreateKeycapBadge("ContextPromptBadge", transform, "E", "交互", out _contextKeyText, out _contextActionText);
            promptRt.anchorMin = new Vector2(0.5f, 0f);
            promptRt.anchorMax = new Vector2(0.5f, 0f);
            promptRt.pivot = new Vector2(0.5f, 0f);
            promptRt.anchoredPosition = new Vector2(0f, 74f);
            promptRt.sizeDelta = new Vector2(Mathf.Max(160f, promptRt.sizeDelta.x), 38f);
            _contextPromptRect = promptRt;
            _contextPromptRoot = promptRt.gameObject;
            _contextPromptRoot.SetActive(false);

            // Compact bottom hotkey bar
            var bar = new GameObject("QuickHotkeyBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            bar.transform.SetParent(transform, false);
            var barRt = bar.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.5f, 0f);
            barRt.anchorMax = new Vector2(0.5f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.anchoredPosition = new Vector2(0f, 18f);
            barRt.sizeDelta = new Vector2(840f, 36f);

            var hLayout = bar.GetComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 8f;
            hLayout.childAlignment = TextAnchor.MiddleCenter;
            hLayout.childControlWidth = false;
            hLayout.childControlHeight = false;

            AddShortcutChip(bar.transform, "M", "地图合约");
            AddShortcutChip(bar.transform, "Tab", "洗钱终端");
            AddShortcutChip(bar.transform, "G", "车库配装");
            AddShortcutChip(bar.transform, "B", "黑市声望");
            AddShortcutChip(bar.transform, "F6", "切换天气");
            AddShortcutChip(bar.transform, "F9", "总账核查");
            AddShortcutChip(bar.transform, "ESC", "暂停");
        }

        private static void AddShortcutChip(Transform parent, string key, string label)
        {
            var chip = ChineseUiStyleFactory.CreateKeycapBadge($"Chip_{key}", parent, key, label, out _, out _);
            chip.sizeDelta = new Vector2(112f, 32f);
        }

        private void UpdateRadarMinimap(HudSnapshot snapshot)
        {
            Vector2 playerRadarPos = WorldToRadar(snapshot.PlayerWorldPosition);
            _playerMarkerRt.anchoredPosition = playerRadarPos;
            _playerMarkerRt.localRotation = Quaternion.Euler(0f, 0f, -snapshot.PlayerYawDegrees);
            _districtNameText.text = ResolveDistrictName(snapshot.PlayerWorldPosition);

            var effectiveBlips = new List<RadarBlipData>();
            if (snapshot.Blips != null && snapshot.Blips.Count > 0)
            {
                effectiveBlips.AddRange(snapshot.Blips);
            }
            else if (_boundWorld != null && _boundWorld.DistrictAnchors != null)
            {
                foreach (var kv in _boundWorld.DistrictAnchors)
                {
                    if (kv.Value == null) continue;
                    var kind = kv.Key == NeonDistrictWorldBuilder.AnchorSafehouse
                        ? RadarBlipKind.Safehouse
                        : RadarBlipKind.District;
                    effectiveBlips.Add(new RadarBlipData(kind, kv.Key, kv.Value.position));
                }
            }

            EnsureBlipPoolSize(effectiveBlips.Count);
            ActiveRadarBlipCount = effectiveBlips.Count;
            for (int i = 0; i < _radarBlipPool.Count; i++)
            {
                var blipImg = _radarBlipPool[i];
                if (i >= effectiveBlips.Count)
                {
                    blipImg.gameObject.SetActive(false);
                    continue;
                }

                var data = effectiveBlips[i];
                blipImg.gameObject.SetActive(true);
                blipImg.color = GetBlipColor(data.Kind);
                float size = data.Kind == RadarBlipKind.Police || data.Kind == RadarBlipKind.ContractObjective ? 8f : 7f;
                blipImg.rectTransform.sizeDelta = new Vector2(size, size);
                blipImg.rectTransform.anchoredPosition = WorldToRadar(data.WorldPosition);
            }

            if (snapshot.WaypointWorldPosition.HasValue)
            {
                Vector2 targetRadar = WorldToRadar(snapshot.WaypointWorldPosition.Value);
                Vector2 delta = targetRadar - playerRadarPos;
                float distPx = delta.magnitude;
                _routeLineRt.gameObject.SetActive(distPx > 2f);
                _routeLineRt.anchoredPosition = playerRadarPos;
                _routeLineRt.sizeDelta = new Vector2(distPx, 2.5f);
                float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
                _routeLineRt.localRotation = Quaternion.Euler(0f, 0f, angle);

                float worldDist = Vector3.Distance(
                    new Vector3(snapshot.PlayerWorldPosition.x, 0f, snapshot.PlayerWorldPosition.z),
                    new Vector3(snapshot.WaypointWorldPosition.Value.x, 0f, snapshot.WaypointWorldPosition.Value.z));
                _waypointDistanceText.text = $"路线指引 · 目标距离 {Mathf.RoundToInt(worldDist)}m";
            }
            else
            {
                _routeLineRt.gameObject.SetActive(false);
                _waypointDistanceText.text = $"坐标 ({Mathf.RoundToInt(snapshot.PlayerWorldPosition.x)}, {Mathf.RoundToInt(snapshot.PlayerWorldPosition.z)})";
            }
        }

        private void EnsureBlipPoolSize(int needed)
        {
            while (_radarBlipPool.Count < needed)
            {
                var blip = ChineseUiStyleFactory.CreatePanel($"Blip_{_radarBlipPool.Count}", _radarFieldRt, Color.white);
                blip.anchorMin = new Vector2(0.5f, 0.5f);
                blip.anchorMax = new Vector2(0.5f, 0.5f);
                blip.sizeDelta = new Vector2(7f, 7f);
                var img = blip.GetComponent<Image>();
                img.raycastTarget = false;
                blip.SetSiblingIndex(2); // Keep player marker on top
                _radarBlipPool.Add(img);
            }
        }

        private static Vector2 WorldToRadar(Vector3 worldPos)
        {
            float half = RadarSizePx * 0.5f - 8f;
            float nx = Mathf.Clamp(worldPos.x / WorldHalfSpan, -1f, 1f);
            float nz = Mathf.Clamp(worldPos.z / WorldHalfSpan, -1f, 1f);
            return new Vector2(nx * half, nz * half);
        }

        private static Color GetBlipColor(RadarBlipKind kind)
        {
            switch (kind)
            {
                case RadarBlipKind.Police: return ChineseUiStyleFactory.AccentCrimson;
                case RadarBlipKind.Safehouse: return ChineseUiStyleFactory.AccentAmber;
                case RadarBlipKind.Facility: return ChineseUiStyleFactory.AccentEmerald;
                case RadarBlipKind.ContractObjective: return new Color(1f, 0.85f, 0.15f, 1f);
                case RadarBlipKind.Vehicle: return new Color(0.75f, 0.85f, 1f, 1f);
                default: return ChineseUiStyleFactory.AccentCyan;
            }
        }

        private void ApplyWeatherAndAlertDisplay(HudSnapshot snapshot)
        {
            if (_cityAlertBadgeText != null)
            {
                string alertName = string.IsNullOrWhiteSpace(snapshot.CityAlertDisplayName)
                    ? FormatCityAlertLevel(snapshot.CityAlertLevel)
                    : snapshot.CityAlertDisplayName;
                string roadblockSuffix = snapshot.RoadblockCount > 0 ? $" · 路障 {snapshot.RoadblockCount}" : string.Empty;
                _cityAlertBadgeText.text = $"街区警戒：【{alertName}】{roadblockSuffix}";
                _cityAlertBadgeText.color = GetCityAlertColor(snapshot.CityAlertLevel);
            }

            if (_blackMarketTaxText != null)
            {
                double effPct = snapshot.EffectiveBlackMarketFeeRate * 100.0;
                double addPct = snapshot.BlackMarketFeeSurcharge * 100.0;
                string restrictHint = snapshot.CityAlertLevel >= CityAlertLevel.High ? " · 高危限购" : string.Empty;
                _blackMarketTaxText.text = $"黑市动态税率：{effPct:F0}% (+{addPct:F0}% 警戒附加){restrictHint}";
                _blackMarketTaxText.color = snapshot.CityAlertLevel >= CityAlertLevel.High
                    ? ChineseUiStyleFactory.AccentAmber
                    : ChineseUiStyleFactory.TextSecondary;
            }

            if (_weatherStatusText != null)
            {
                string weatherName = string.IsNullOrWhiteSpace(snapshot.WeatherDisplayName)
                    ? FormatWeatherMode(snapshot.CurrentWeatherMode)
                    : snapshot.WeatherDisplayName;
                _weatherStatusText.text = $"大气模式：{weatherName}  [F6 切换]";
                _weatherStatusText.color = snapshot.CurrentWeatherMode == WeatherMode.NeonRainyNight
                    ? ChineseUiStyleFactory.AccentCyan
                    : ChineseUiStyleFactory.AccentAmber;
            }
        }

        private static string FormatCityAlertLevel(CityAlertLevel level)
        {
            switch (level)
            {
                case CityAlertLevel.Medium: return "中警戒";
                case CityAlertLevel.High: return "高警戒";
                case CityAlertLevel.Lockdown: return "戒严";
                default: return "低警戒";
            }
        }

        private static Color GetCityAlertColor(CityAlertLevel level)
        {
            switch (level)
            {
                case CityAlertLevel.Medium: return ChineseUiStyleFactory.AccentAmber;
                case CityAlertLevel.High: return new Color(0.98f, 0.45f, 0.12f, 1f);
                case CityAlertLevel.Lockdown: return ChineseUiStyleFactory.AccentCrimson;
                default: return ChineseUiStyleFactory.AccentEmerald;
            }
        }

        private static string FormatWeatherMode(WeatherMode mode)
        {
            return mode == WeatherMode.NeonRainyNight ? "霓虹雨夜" : "晴朗黄昏";
        }

        private static string FormatGarageHeistProgress(GarageHeistStage stage)
        {
            switch (stage)
            {
                case GarageHeistStage.PowerSabotage:
                    return "劫案进度(1/4)：[1]断电/干扰安保 ▶ [2]破拆卷帘门 → [3]冲破路障 → [4]安全屋交车";
                case GarageHeistStage.BreachRollerDoor:
                    return "劫案进度(2/4)：[1]断电✓ → [2]破拆车库卷帘门 ▶ [3]冲破路障 → [4]安全屋交车";
                case GarageHeistStage.BreakoutRoadblock:
                    return "劫案进度(3/4)：[1]断电✓ → [2]破拆✓ → [3]冲破警方路障 ▶ [4]安全屋交车";
                case GarageHeistStage.SafehouseDelivery:
                    return "劫案进度(4/4)：[1]断电✓ → [2]破拆✓ → [3]冲卡✓ → [4]安全屋交车结算 ▶";
                case GarageHeistStage.Completed:
                    return "劫案进度(4/4)：黑市车库劫案已完成交车结算";
                case GarageHeistStage.Aborted:
                    return "劫案状态：已中途放弃并完成保证金/声望清算";
                case GarageHeistStage.Failed:
                    return "劫案状态：目标载具损毁或行动失败";
                default:
                    return string.Empty;
            }
        }

        private static string ResolveDistrictName(Vector3 pos)
        {
            if (pos.x >= 0f && pos.z >= 0f) return "商业中心广场";
            if (pos.x < 0f && pos.z >= 0f) return "公寓住宅巷道区";
            if (pos.x < 0f && pos.z < 0f) return "工业码头仓库区";
            return "安全屋与地下车库";
        }
    }
}
