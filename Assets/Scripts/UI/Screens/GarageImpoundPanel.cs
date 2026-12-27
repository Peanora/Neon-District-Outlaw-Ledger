using System;
using System.Collections.Generic;
using NeonDistrict.Core;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class GarageImpoundPanel : MonoBehaviour, IUiScreenPanel
    {
        private sealed class VehicleRowView
        {
            public string VehicleId;
            public Text TitleText;
            public Text StateText;
            public Text StatsText;
            public Text SettlementPreviewText;
            public Button PurchaseButton;
            public Button DeployButton;
            public Button ParkButton;
            public Button RepairButton;
            public Button RedeemButton;
            public GameObject UpgradesRowRoot;
            public Button ArmorUpgradeButton;
            public Button NitroUpgradeButton;
            public Button InsuranceUpgradeButton;
        }

        private readonly List<VehicleRowView> _rows = new List<VehicleRowView>();

        private GameDomainSession _session;
        private UiStateMachineController _uiController;
        private Transform _listRoot;
        private Text _accountsText;
        private Text _summaryText;
        private Text _weatherStatusText;
        private Text _lastSettlementText;
        private Text _statusText;
        private Button _payBankButton;
        private Button _payCashButton;
        private Button _safehouseRestButton;
        private WeatherMode _displayedWeatherMode = WeatherMode.ClearDusk;
        private bool _built;

        private string _lastRequestSignature = string.Empty;
        private string _lastRequestKey = string.Empty;
        private float _lastRequestTime = -10f;
        private int _requestSeq;

        public UiScreenState ScreenState => UiScreenState.GarageAndLoadout;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;

        public AccountType SelectedPaymentAccount { get; private set; } = AccountType.Bank;
        public string StatusMessage => _statusText != null ? _statusText.text : string.Empty;
        public string DisplayedWeatherStatus => _weatherStatusText != null ? _weatherStatusText.text : string.Empty;
        public string DisplayedLastSettlement => _lastSettlementText != null ? _lastSettlementText.text : string.Empty;
        public Button SafehouseRestButton => _safehouseRestButton;
        public int VehicleRowCount => _rows.Count;
        public string LastIdempotencyKey => _lastRequestKey;
        public bool LastOperationWasReplay { get; private set; }

        public event Action<VehicleOperationResult> OnVehiclePurchased;
        public event Action<VehicleOperationResult> OnVehicleRepaired;
        public event Action<VehicleOperationResult> OnVehicleRedeemed;
        public event Action<VehicleOperationResult> OnVehicleUpgraded;
        public event Action<string> OnVehicleDeployed;
        public event Action<string> OnVehicleParked;
        public event Action<WeatherMode> OnSafehouseRestWeatherSwitched;

        public void Initialize(Transform parent, GameDomainSession session, UiStateMachineController uiController = null)
        {
            _session = session;
            _uiController = uiController;

            if (!_built)
            {
                BuildUi(parent);
                _built = true;
            }

            RebuildVehicleRows();
            Refresh();
        }

        public void BindSession(GameDomainSession session)
        {
            _session = session;
            _lastRequestSignature = _lastRequestKey = string.Empty;
            LastOperationWasReplay = false;
            if (_built)
            {
                RebuildVehicleRows();
                Refresh();
            }
        }

        public void SetPaymentAccount(AccountType account)
        {
            if (account != AccountType.Bank && account != AccountType.Cash) return;
            SelectedPaymentAccount = account;
            Refresh();
        }

        public Button GetPurchaseButton(string vehicleId) => FindRow(vehicleId)?.PurchaseButton;
        public Button GetDeployButton(string vehicleId) => FindRow(vehicleId)?.DeployButton;
        public Button GetParkButton(string vehicleId) => FindRow(vehicleId)?.ParkButton;
        public Button GetRepairButton(string vehicleId) => FindRow(vehicleId)?.RepairButton;
        public Button GetRedeemButton(string vehicleId) => FindRow(vehicleId)?.RedeemButton;
        public Button GetArmorUpgradeButton(string vehicleId) => FindRow(vehicleId)?.ArmorUpgradeButton;
        public Button GetNitroUpgradeButton(string vehicleId) => FindRow(vehicleId)?.NitroUpgradeButton;
        public Button GetInsuranceUpgradeButton(string vehicleId) => FindRow(vehicleId)?.InsuranceUpgradeButton;
        public string GetSettlementPreviewDisplay(string vehicleId) => FindRow(vehicleId)?.SettlementPreviewText?.text ?? string.Empty;

        public void SyncWeatherModeDisplay(WeatherMode mode)
        {
            _displayedWeatherMode = mode;
            UpdateWeatherHeaderVisuals();
        }

        public WeatherMode TriggerSafehouseRestWeatherToggle()
        {
            WeatherMode current = ResolveCurrentWeatherMode();
            WeatherMode next = current == WeatherMode.ClearDusk
                ? WeatherMode.NeonRainyNight
                : WeatherMode.ClearDusk;

            _displayedWeatherMode = next;
            if (_session != null)
            {
                _requestSeq++;
                _session.SetWeatherLightingState(next, $"ui_garage_rest_{_requestSeq}", "SafehouseRestWeatherToggle");
            }

            if (_uiController != null)
            {
                _uiController.RequestWeatherMode(next);
            }
            else if (DynamicWeatherLightingController.Instance != null)
            {
                DynamicWeatherLightingController.Instance.SetWeather(next);
            }

            UpdateWeatherHeaderVisuals();
            SetStatus($"已在安全屋休息调整作息，当前大气天气已切换为【{FormatWeatherMode(next)}】。", ChineseUiStyleFactory.AccentCyan);
            OnSafehouseRestWeatherSwitched?.Invoke(next);
            return next;
        }

        public VehicleOperationResult PurchaseVehicleUpgrade(
            string vehicleId,
            VehicleUpgradeType upgradeType,
            string idempotencyKey = null)
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定。", ChineseUiStyleFactory.AccentCrimson);
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"upgrade:{vehicleId}:{upgradeType}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.PurchaseVehicleUpgrade(vehicleId, upgradeType, SelectedPaymentAccount, key);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                string tag = res.IsIdempotentReplay ? "（幂等防重命中）" : string.Empty;
                string upgradeLabel = FormatUpgradeName(upgradeType);
                string detail = upgradeType == VehicleUpgradeType.VehicleInsurance
                    ? "投保生效：修车与扣押赎回将按条款自动理赔减免，保费已记入复式总账"
                    : $"改装生效：最大耐久 {res.Vehicle?.MaxDurability} / 氮气容量 {res.Vehicle?.NitroCapacity:F0}";
                SetStatus($"已为 [{res.Vehicle?.DisplayName}] 购入【{upgradeLabel}】（实付 ¥{res.NetPaid:N0}），{detail}{tag}", ChineseUiStyleFactory.AccentEmerald);
                OnVehicleUpgraded?.Invoke(res);
            }
            else
            {
                SetStatus($"改装/投保失败：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public VehicleOperationResult PurchaseVehicle(string vehicleId, string idempotencyKey = null)
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定。", ChineseUiStyleFactory.AccentCrimson);
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            if (_session.IsStoreEquipmentRestricted(vehicleId))
            {
                SetStatus("当前处于高警戒/戒严状态，该高危载具已被高警戒临时限购，无法购置。", ChineseUiStyleFactory.AccentCrimson);
                Refresh();
                return VehicleOperationResult.Failure(GameDomainSession.StoreEquipmentRestrictedError, "Restricted under high alert.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"buy:{vehicleId}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.PurchaseVehicle(vehicleId, SelectedPaymentAccount, key);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                string tag = res.IsIdempotentReplay ? "（幂等防重命中）" : string.Empty;
                SetStatus($"已使用合法资金购入 [{res.Vehicle?.DisplayName}]，已停放至地下车库{tag}", ChineseUiStyleFactory.AccentEmerald);
                OnVehiclePurchased?.Invoke(res);
            }
            else
            {
                SetStatus($"购车失败：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public VehicleOperationResult RepairVehicle(string vehicleId, string idempotencyKey = null)
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定。", ChineseUiStyleFactory.AccentCrimson);
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"repair:{vehicleId}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.Vehicles.RepairVehicle(vehicleId, SelectedPaymentAccount, key);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                string tag = res.IsIdempotentReplay ? "（幂等防重命中）" : string.Empty;
                string settlementSummary = res.InsuranceClaimDiscount > 0
                    ? $"修车理赔结算 [{res.Vehicle?.DisplayName}]：原价 ¥{res.GrossCost:N0} · 保险理赔减免 ¥{res.InsuranceClaimDiscount:N0} · 实付净额 ¥{res.NetPaid:N0}"
                    : $"修车结算 [{res.Vehicle?.DisplayName}]：原价 ¥{res.GrossCost:N0} · 保险理赔减免 ¥0 · 实付净额 ¥{res.NetPaid:N0}";
                if (_lastSettlementText != null) _lastSettlementText.text = settlementSummary;
                SetStatus($"{settlementSummary}，耐久恢复满值{tag}", ChineseUiStyleFactory.AccentEmerald);
                OnVehicleRepaired?.Invoke(res);
            }
            else
            {
                SetStatus($"修车失败：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public VehicleOperationResult RedeemVehicle(string vehicleId, string idempotencyKey = null)
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定。", ChineseUiStyleFactory.AccentCrimson);
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"redeem:{vehicleId}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.Vehicles.RedeemImpoundedVehicle(vehicleId, SelectedPaymentAccount, key);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                string tag = res.IsIdempotentReplay ? "（幂等防重命中）" : string.Empty;
                string settlementSummary = res.InsuranceClaimDiscount > 0
                    ? $"扣押赎回理赔结算 [{res.Vehicle?.DisplayName}]：原价 ¥{res.GrossCost:N0} · 保险理赔减免 ¥{res.InsuranceClaimDiscount:N0} · 实付净额 ¥{res.NetPaid:N0}"
                    : $"扣押赎回结算 [{res.Vehicle?.DisplayName}]：原价 ¥{res.GrossCost:N0} · 保险理赔减免 ¥0 · 实付净额 ¥{res.NetPaid:N0}";
                if (_lastSettlementText != null) _lastSettlementText.text = settlementSummary;
                SetStatus($"{settlementSummary}，当前状态：{FormatState(res.Vehicle.State)}{tag}", ChineseUiStyleFactory.AccentEmerald);
                OnVehicleRedeemed?.Invoke(res);
            }
            else
            {
                SetStatus($"赎车失败：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public VehicleOperationResult DeployVehicle(string vehicleId)
        {
            if (_session == null)
            {
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            var res = _session.Vehicles.DeployToStreet(vehicleId, "GarageTerminalDeploy");
            LastOperationWasReplay = false;
            if (res.Ok)
            {
                SetStatus($"已将 [{res.Vehicle?.DisplayName}] 调度出库至街区。", ChineseUiStyleFactory.AccentCyan);
                OnVehicleDeployed?.Invoke(vehicleId);
            }
            else
            {
                SetStatus($"出库被拦截：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public VehicleOperationResult ParkVehicle(string vehicleId)
        {
            if (_session == null)
            {
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            var res = _session.Vehicles.ParkInGarage(vehicleId, "GarageTerminalPark");
            LastOperationWasReplay = false;
            if (res.Ok)
            {
                SetStatus($"[{res.Vehicle?.DisplayName}] 已回收停放至地下车库。", ChineseUiStyleFactory.AccentCyan);
                OnVehicleParked?.Invoke(vehicleId);
            }
            else
            {
                SetStatus($"入库失败：{FormatVehicleError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (visible) Refresh();
        }

        public void Refresh()
        {
            if (!_built || _session == null) return;

            var acc = _session.Ledger.GetSnapshot();
            _accountsText.text =
                $"合法可用资金：银行 ¥{acc.Bank:N0}  |  现金 ¥{acc.Cash:N0}   （未清洗黑钱 ¥{acc.Dirty:N0} 不可用于正规购车/修车/赎车）";

            UpdateToggleVisual(_payBankButton, SelectedPaymentAccount == AccountType.Bank);
            UpdateToggleVisual(_payCashButton, SelectedPaymentAccount == AccountType.Cash);

            int parked = 0, street = 0, damaged = 0, impounded = 0;
            var owned = _session.Vehicles.GetAllOwnedVehicles();
            for (int i = 0; i < owned.Count; i++)
            {
                switch (owned[i].State)
                {
                    case VehicleState.GarageParked: parked++; break;
                    case VehicleState.StreetInUse: street++; break;
                    case VehicleState.DamagedNeedsRepair: damaged++; break;
                    case VehicleState.PoliceImpounded: impounded++; break;
                }
            }
            _summaryText.text = $"名下载具总计：{owned.Count} 辆   |   车库停放 {parked} · 街头使用 {street} · 损毁待修 {damaged} · 警方扣押 {impounded}";

            _displayedWeatherMode = ResolveCurrentWeatherMode();
            UpdateWeatherHeaderVisuals();

            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (!_session.Catalog.TryGetVehicle(row.VehicleId, out var cfg)) continue;

                bool isOwned = _session.Vehicles.TryGetVehicle(cfg.Id, out var rec);
                bool restricted = _session.IsStoreEquipmentRestricted(cfg.Id);
                long effectivePrice = !string.IsNullOrEmpty(cfg.RequiredFactionId)
                    ? _session.Factions.CalculateAdjustedPrice(cfg.RequiredFactionId, cfg.Price)
                    : cfg.Price;

                string titleSuffix = !isOwned && restricted ? " <color=#EF4444>[高警戒临时限购]</color>" : string.Empty;
                row.TitleText.text = $"<b>{cfg.DisplayName}</b>  [{cfg.VehicleClass}]{titleSuffix}";

                if (!isOwned)
                {
                    row.StateText.text = restricted
                        ? "<color=#EF4444>状态：高警戒临时限购</color>"
                        : "<color=#94A3B8>状态：未购置</color>";
                    row.StatsText.text =
                        $"售价 ¥{effectivePrice:N0} (基础 ¥{cfg.Price:N0})  |  最高速 {cfg.TopSpeed:F0}  |  耐久 {cfg.MaxDurability}  |  赎车罚金 ¥{cfg.ImpoundFine:N0}";
                    if (row.SettlementPreviewText != null)
                    {
                        row.SettlementPreviewText.text = "购入后可在车库终端安装【强化装甲 / 氮气扩容 / 车辆保险】。";
                    }
                    row.PurchaseButton.gameObject.SetActive(true);
                    row.PurchaseButton.interactable = !restricted;
                    SetButtonLabel(row.PurchaseButton, restricted ? "高警戒临时限购" : "合法资金购车");
                    row.DeployButton.gameObject.SetActive(false);
                    row.ParkButton.gameObject.SetActive(false);
                    row.RepairButton.gameObject.SetActive(false);
                    row.RedeemButton.gameObject.SetActive(false);
                    if (row.UpgradesRowRoot != null) row.UpgradesRowRoot.SetActive(false);
                }
                else
                {
                    var up = rec.Upgrades ?? new VehicleUpgradeAndInsuranceState();
                    string colorHex = GetStateColorHex(rec.State);
                    string insTag = up.HasVehicleInsurance ? "  |  <color=#10B981>[已投保]</color>" : string.Empty;
                    row.StateText.text = $"<color={colorHex}><b>状态：{FormatState(rec.State)}</b></color>  |  耐久：{rec.Durability} / {rec.MaxDurability}  |  氮气：{rec.NitroCapacity:F0}{insTag}";

                    long repairGross = _session.Vehicles.CalculateRepairCost(rec);
                    long repairDiscount = EstimateInsuranceDiscount(rec, repairGross, isRepair: true);
                    long repairNet = Math.Max(0, repairGross - repairDiscount);

                    long redeemGross = rec.ImpoundFine;
                    long redeemDiscount = EstimateInsuranceDiscount(rec, redeemGross, isRepair: false);
                    long redeemNet = Math.Max(0, redeemGross - redeemDiscount);

                    row.StatsText.text =
                        $"购入价 ¥{rec.PurchasePrice:N0}  |  维修原价 ¥{repairGross:N0}  |  扣押罚金原价 ¥{redeemGross:N0}  |  可驾驶：{(rec.CanDrive ? "是" : "否")}";

                    if (row.SettlementPreviewText != null)
                    {
                        if (rec.State == VehicleState.PoliceImpounded)
                        {
                            row.SettlementPreviewText.text =
                                $"扣押赎回结算预览：原价 ¥{redeemGross:N0}  -  保险理赔减免 ¥{redeemDiscount:N0}  =  实付净额 ¥{redeemNet:N0}";
                        }
                        else if (rec.State == VehicleState.DamagedNeedsRepair || rec.Durability < rec.MaxDurability)
                        {
                            row.SettlementPreviewText.text =
                                $"修车结算预览：原价 ¥{repairGross:N0}  -  保险理赔减免 ¥{repairDiscount:N0}  =  实付净额 ¥{repairNet:N0}";
                        }
                        else if (up.HasVehicleInsurance)
                        {
                            int maxClaims = GetMaxInsuranceClaims();
                            int remainingClaims = maxClaims > 0 ? Math.Max(0, maxClaims - up.InsuranceClaimsUsed) : 0;
                            row.SettlementPreviewText.text =
                                $"车辆保险生效中：剩余理赔 {remainingClaims}/{maxClaims} 次  |  累计理赔减免 ¥{up.TotalInsuranceSaved:N0}  |  修车减免 60% · 赎回减免 50%";
                        }
                        else
                        {
                            row.SettlementPreviewText.text = "尚未投保：修车与扣押赎回均按原价结算（购入车辆保险可享理赔减免）。";
                        }
                    }

                    row.PurchaseButton.gameObject.SetActive(false);

                    row.DeployButton.gameObject.SetActive(true);
                    row.DeployButton.interactable = rec.State == VehicleState.GarageParked && rec.CanDrive;

                    row.ParkButton.gameObject.SetActive(rec.State == VehicleState.StreetInUse);
                    row.ParkButton.interactable = rec.State == VehicleState.StreetInUse;

                    bool needsRepair = rec.State == VehicleState.DamagedNeedsRepair || (rec.State != VehicleState.PoliceImpounded && rec.Durability < rec.MaxDurability);
                    row.RepairButton.gameObject.SetActive(true);
                    row.RepairButton.interactable = needsRepair && rec.State != VehicleState.PoliceImpounded;
                    SetButtonLabel(row.RepairButton, repairDiscount > 0
                        ? $"付费修复 (实付 ¥{repairNet:N0} / 减¥{repairDiscount:N0})"
                        : $"付费修复 (¥{repairGross:N0})");

                    row.RedeemButton.gameObject.SetActive(true);
                    row.RedeemButton.interactable = rec.State == VehicleState.PoliceImpounded;
                    SetButtonLabel(row.RedeemButton, redeemDiscount > 0
                        ? $"缴纳罚金赎回 (实付 ¥{redeemNet:N0} / 减¥{redeemDiscount:N0})"
                        : $"缴纳罚金赎回 (¥{redeemGross:N0})");

                    if (row.UpgradesRowRoot != null)
                    {
                        row.UpgradesRowRoot.SetActive(true);
                        ConfigureUpgradeButton(row.ArmorUpgradeButton, VehicleUpgradeType.ArmorReinforcement, up.HasArmorReinforcement, "强化装甲");
                        ConfigureUpgradeButton(row.NitroUpgradeButton, VehicleUpgradeType.NitroExpansion, up.HasNitroExpansion, "氮气扩容");
                        ConfigureUpgradeButton(row.InsuranceUpgradeButton, VehicleUpgradeType.VehicleInsurance, up.HasVehicleInsurance, "车辆保险");
                    }
                }
            }
        }

        private void BuildUi(Transform parent)
        {
            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var backdrop = ChineseUiStyleFactory.CreatePanel("GarageBackdrop", transform, new Color(0.02f, 0.04f, 0.08f, 0.86f));
            ChineseUiStyleFactory.StretchFull(backdrop);

            var modal = ChineseUiStyleFactory.CreatePanel("GarageModal", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            modal.anchorMin = new Vector2(0.06f, 0.06f);
            modal.anchorMax = new Vector2(0.94f, 0.94f);
            modal.offsetMin = Vector2.zero;
            modal.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddVerticalLayout(modal.gameObject, 20, 12f);

            var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            header.transform.SetParent(modal, false);
            header.AddComponent<LayoutElement>().minHeight = 40f;
            var hLayout = header.GetComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 12f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;

            var title = ChineseUiStyleFactory.CreateText("Title", header.transform, "安全屋车库终端  //  改装 · 保险理赔 · 扣押赎回 · 休息切换天气", 20, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.GetComponent<LayoutElement>().flexibleWidth = 1f;

            _safehouseRestButton = ChineseUiStyleFactory.CreateButton("Btn_SafehouseRest", header.transform, "安全屋休息 (切换霓虹雨夜)", () => TriggerSafehouseRestWeatherToggle(), ChineseUiStyleFactory.ButtonAccent, 13, 36f);
            _safehouseRestButton.GetComponent<LayoutElement>().preferredWidth = 210f;

            _payBankButton = ChineseUiStyleFactory.CreateButton("Btn_GaragePayBank", header.transform, "银行付款", () => SetPaymentAccount(AccountType.Bank), ChineseUiStyleFactory.ButtonAccent, 14, 36f);
            _payBankButton.GetComponent<LayoutElement>().preferredWidth = 96f;
            _payCashButton = ChineseUiStyleFactory.CreateButton("Btn_GaragePayCash", header.transform, "现金付款", () => SetPaymentAccount(AccountType.Cash), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            _payCashButton.GetComponent<LayoutElement>().preferredWidth = 96f;

            var closeBtn = ChineseUiStyleFactory.CreateButton("Btn_CloseGarage", header.transform, "返回实机 HUD (ESC)", () => _uiController?.TransitionTo(UiScreenState.GameplayHud), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            closeBtn.GetComponent<LayoutElement>().preferredWidth = 170f;

            _accountsText = ChineseUiStyleFactory.CreateText("Accounts", modal, string.Empty, 14, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _accountsText.GetComponent<LayoutElement>().minHeight = 22f;

            var summaryRow = new GameObject("SummaryWeatherRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            summaryRow.transform.SetParent(modal, false);
            summaryRow.AddComponent<LayoutElement>().minHeight = 22f;
            var sr = summaryRow.GetComponent<HorizontalLayoutGroup>();
            sr.spacing = 12f;
            sr.childControlWidth = true;
            sr.childControlHeight = true;
            sr.childForceExpandWidth = true;

            _summaryText = ChineseUiStyleFactory.CreateText("Summary", summaryRow.transform, string.Empty, 14, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            _summaryText.GetComponent<LayoutElement>().flexibleWidth = 1f;

            _weatherStatusText = ChineseUiStyleFactory.CreateText("WeatherStatus", summaryRow.transform, "当前大气天气：晴朗黄昏", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight, FontStyle.Bold);
            _weatherStatusText.GetComponent<LayoutElement>().preferredWidth = 260f;

            _lastSettlementText = ChineseUiStyleFactory.CreateText("LastSettlement", modal, "理赔结算摘要：尚未发生修车或扣押赎回结算。", 13, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleLeft);
            _lastSettlementText.GetComponent<LayoutElement>().minHeight = 20f;

            var listPanel = ChineseUiStyleFactory.CreatePanel("VehicleListPanel", modal, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            listPanel.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            ChineseUiStyleFactory.AddVerticalLayout(listPanel.gameObject, 0, 0f);
            _listRoot = ChineseUiStyleFactory.CreateScrollList("Vehicles", listPanel, 14, 10f);

            _statusText = ChineseUiStyleFactory.CreateText("GarageStatus", modal, "提示：损毁待修或警方扣押载具解除异常前禁止调度出库；高频连点已接入请求级幂等防重。", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.GetComponent<LayoutElement>().minHeight = 24f;
        }

        private void RebuildVehicleRows()
        {
            if (_listRoot == null) return;
            for (int i = _listRoot.childCount - 1; i >= 0; i--)
            {
                var oldRow = _listRoot.GetChild(i).gameObject;
                oldRow.SetActive(false);
                Destroy(oldRow);
            }
            _rows.Clear();

            if (_session == null || _session.Catalog?.Data?.Vehicles == null) return;

            var vehicles = _session.Catalog.Data.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                var cfg = vehicles[i];
                var card = ChineseUiStyleFactory.CreatePanel($"VehicleCard_{cfg.Id}", _listRoot, new Color(0.08f, 0.12f, 0.20f, 0.94f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 164f;
                ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 10, 5f);

                var topLine = new GameObject("TopLine", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                topLine.transform.SetParent(card, false);
                topLine.AddComponent<LayoutElement>().minHeight = 22f;
                var tl = topLine.GetComponent<HorizontalLayoutGroup>();
                tl.childControlWidth = true;
                tl.childControlHeight = true;
                tl.childForceExpandWidth = true;

                var titleTxt = ChineseUiStyleFactory.CreateText("Title", topLine.transform, cfg.DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
                var stateTxt = ChineseUiStyleFactory.CreateText("State", topLine.transform, string.Empty, 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight);

                var statsTxt = ChineseUiStyleFactory.CreateText("Stats", card, string.Empty, 13, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
                statsTxt.GetComponent<LayoutElement>().minHeight = 18f;

                var settlementPreviewTxt = ChineseUiStyleFactory.CreateText("SettlementPreview", card, string.Empty, 12, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleLeft);
                settlementPreviewTxt.GetComponent<LayoutElement>().minHeight = 18f;

                var btnRow = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                btnRow.transform.SetParent(card, false);
                btnRow.AddComponent<LayoutElement>().minHeight = 32f;
                var bh = btnRow.GetComponent<HorizontalLayoutGroup>();
                bh.spacing = 8f;
                bh.childControlWidth = true;
                bh.childControlHeight = true;
                bh.childForceExpandWidth = true;

                string vid = cfg.Id;
                var buyBtn = ChineseUiStyleFactory.CreateButton($"Btn_Buy_{vid}", btnRow.transform, "合法资金购车", () => PurchaseVehicle(vid), ChineseUiStyleFactory.ButtonAccent, 13, 30f);
                var deployBtn = ChineseUiStyleFactory.CreateButton($"Btn_Deploy_{vid}", btnRow.transform, "选定出库驾驶", () => DeployVehicle(vid), ChineseUiStyleFactory.ButtonAccent, 13, 30f);
                var parkBtn = ChineseUiStyleFactory.CreateButton($"Btn_Park_{vid}", btnRow.transform, "回收至车库", () => ParkVehicle(vid), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
                var repairBtn = ChineseUiStyleFactory.CreateButton($"Btn_Repair_{vid}", btnRow.transform, "付费修复", () => RepairVehicle(vid), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
                var redeemBtn = ChineseUiStyleFactory.CreateButton($"Btn_Redeem_{vid}", btnRow.transform, "缴纳罚金赎回", () => RedeemVehicle(vid), ChineseUiStyleFactory.ButtonDanger, 13, 30f);

                var upgradesRow = new GameObject("UpgradesRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                upgradesRow.transform.SetParent(card, false);
                upgradesRow.AddComponent<LayoutElement>().minHeight = 32f;
                var uh = upgradesRow.GetComponent<HorizontalLayoutGroup>();
                uh.spacing = 8f;
                uh.childControlWidth = true;
                uh.childControlHeight = true;
                uh.childForceExpandWidth = true;

                var armorBtn = ChineseUiStyleFactory.CreateButton($"Btn_UpgradeArmor_{vid}", upgradesRow.transform, "强化装甲", () => PurchaseVehicleUpgrade(vid, VehicleUpgradeType.ArmorReinforcement), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
                var nitroBtn = ChineseUiStyleFactory.CreateButton($"Btn_UpgradeNitro_{vid}", upgradesRow.transform, "氮气扩容", () => PurchaseVehicleUpgrade(vid, VehicleUpgradeType.NitroExpansion), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
                var insuranceBtn = ChineseUiStyleFactory.CreateButton($"Btn_UpgradeInsurance_{vid}", upgradesRow.transform, "车辆保险", () => PurchaseVehicleUpgrade(vid, VehicleUpgradeType.VehicleInsurance), ChineseUiStyleFactory.ButtonAccent, 13, 30f);

                _rows.Add(new VehicleRowView
                {
                    VehicleId = vid,
                    TitleText = titleTxt,
                    StateText = stateTxt,
                    StatsText = statsTxt,
                    SettlementPreviewText = settlementPreviewTxt,
                    PurchaseButton = buyBtn,
                    DeployButton = deployBtn,
                    ParkButton = parkBtn,
                    RepairButton = repairBtn,
                    RedeemButton = redeemBtn,
                    UpgradesRowRoot = upgradesRow,
                    ArmorUpgradeButton = armorBtn,
                    NitroUpgradeButton = nitroBtn,
                    InsuranceUpgradeButton = insuranceBtn
                });
            }
        }

        private VehicleRowView FindRow(string vehicleId)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (string.Equals(_rows[i].VehicleId, vehicleId, StringComparison.Ordinal)) return _rows[i];
            }
            return null;
        }

        private string ResolveBurstIdempotencyKey(string signature)
        {
            float now = Time.unscaledTime;
            if (string.Equals(_lastRequestSignature, signature, StringComparison.Ordinal) && (now - _lastRequestTime) <= 0.35f)
            {
                return _lastRequestKey;
            }

            _requestSeq++;
            _lastRequestSignature = signature;
            _lastRequestTime = now;
            _lastRequestKey = $"ui_garage_{_requestSeq}_{signature}";
            return _lastRequestKey;
        }

        private void SetStatus(string msg, Color color)
        {
            if (_statusText == null) return;
            _statusText.text = msg ?? string.Empty;
            _statusText.color = color;
        }

        private static void SetButtonLabel(Button btn, string label)
        {
            if (btn == null) return;
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null) txt.text = label;
        }

        private static void UpdateToggleVisual(Button btn, bool active)
        {
            if (btn == null) return;
            var img = btn.GetComponent<Image>();
            if (img != null) img.color = active ? ChineseUiStyleFactory.ButtonAccent : ChineseUiStyleFactory.ButtonNormal;
        }

        public static string FormatState(VehicleState state)
        {
            switch (state)
            {
                case VehicleState.GarageParked: return "车库停放";
                case VehicleState.StreetInUse: return "街头使用";
                case VehicleState.DamagedNeedsRepair: return "损毁待修";
                case VehicleState.PoliceImpounded: return "警方扣押";
                default: return state.ToString();
            }
        }

        private static string GetStateColorHex(VehicleState state)
        {
            switch (state)
            {
                case VehicleState.GarageParked: return "#10B981";
                case VehicleState.StreetInUse: return "#22D3EE";
                case VehicleState.DamagedNeedsRepair: return "#F59E0B";
                case VehicleState.PoliceImpounded: return "#EF4444";
                default: return "#F8FAFC";
            }
        }

        private WeatherMode ResolveCurrentWeatherMode()
        {
            if (_session != null)
            {
                var ws = _session.GetWeatherLightingState();
                if (ws != null) return ws.Mode;
            }
            if (_uiController != null) return _uiController.CurrentWeatherMode;
            if (DynamicWeatherLightingController.Instance != null) return DynamicWeatherLightingController.Instance.TargetMode;
            return _displayedWeatherMode;
        }

        private void UpdateWeatherHeaderVisuals()
        {
            string curLabel = FormatWeatherMode(_displayedWeatherMode);
            string nextLabel = _displayedWeatherMode == WeatherMode.ClearDusk ? "霓虹雨夜" : "晴朗黄昏";
            if (_weatherStatusText != null)
            {
                _weatherStatusText.text = $"当前大气天气：【{curLabel}】";
            }
            if (_safehouseRestButton != null)
            {
                SetButtonLabel(_safehouseRestButton, $"安全屋休息 (切换{nextLabel})");
            }
        }

        private void ConfigureUpgradeButton(Button btn, VehicleUpgradeType type, bool owned, string fallbackName)
        {
            if (btn == null) return;
            long cost = 0;
            string label = fallbackName;
            if (_session != null && _session.Catalog.TryGetVehicleUpgradeByType(type, out var cfg))
            {
                cost = cfg.Cost;
                if (!string.IsNullOrWhiteSpace(cfg.DisplayName)) label = cfg.DisplayName;
            }

            btn.interactable = !owned;
            SetButtonLabel(btn, owned ? $"{label} [已生效]" : $"{label} (¥{cost:N0})");
        }

        private long EstimateInsuranceDiscount(VehicleRecord rec, long grossCost, bool isRepair)
        {
            if (_session == null || rec == null || grossCost <= 0 || rec.Upgrades == null || !rec.Upgrades.HasVehicleInsurance)
            {
                return 0;
            }
            if (!_session.Catalog.TryGetVehicleUpgradeByType(VehicleUpgradeType.VehicleInsurance, out var insCfg))
            {
                return 0;
            }
            if (insCfg.MaxClaimsPerPolicy > 0 && rec.Upgrades.InsuranceClaimsUsed >= insCfg.MaxClaimsPerPolicy)
            {
                return 0;
            }
            double rate = isRepair ? insCfg.RepairDiscountRate : insCfg.ImpoundDiscountRate;
            if (rate <= 0.0) return 0;
            if (rate > 1.0) rate = 1.0;
            long discount = (long)Math.Round(grossCost * rate, MidpointRounding.AwayFromZero);
            return Math.Max(0, Math.Min(grossCost, discount));
        }

        private int GetMaxInsuranceClaims()
        {
            if (_session != null && _session.Catalog.TryGetVehicleUpgradeByType(VehicleUpgradeType.VehicleInsurance, out var insCfg))
            {
                return insCfg.MaxClaimsPerPolicy;
            }
            return 3;
        }

        private static string FormatUpgradeName(VehicleUpgradeType type)
        {
            switch (type)
            {
                case VehicleUpgradeType.ArmorReinforcement: return "强化装甲";
                case VehicleUpgradeType.NitroExpansion: return "氮气扩容";
                case VehicleUpgradeType.VehicleInsurance: return "车辆保险";
                default: return type.ToString();
            }
        }

        private static string FormatWeatherMode(WeatherMode mode)
        {
            return mode == WeatherMode.NeonRainyNight ? "霓虹雨夜" : "晴朗黄昏";
        }

        private static string FormatVehicleError(string code, string fallback)
        {
            switch (code)
            {
                case VehicleErrors.AlreadyOwned: return "该载具已在名下，不可重复购买";
                case VehicleErrors.InsufficientReputation: return "对应势力声望不足，无法购置";
                case VehicleErrors.VehicleNotDrivable: return "载具处于损毁或扣押状态，禁止驾驶出库";
                case VehicleErrors.DuplicateSpawnBlocked: return "该载具已在街头激活，禁止重复刷出";
                case VehicleErrors.UpgradeAlreadyPurchased: return "该改装或保险项目已购买生效，不可重复购置";
                case GameDomainSession.StoreEquipmentRestrictedError: return "高警戒/戒严期间该高危载具已被临时限购";
                case LedgerErrors.InsufficientFunds: return "所选合法账户余额不足";
                case LedgerErrors.DirtyMoneyForbidden: return "未清洗黑钱禁止用于正规购车、改装、投保、修车或赎车";
                default: return string.IsNullOrEmpty(fallback) ? code : fallback;
            }
        }
    }
}
