using System;
using System.Collections.Generic;
using NeonDistrict.Core;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.UI.Core;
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
            public Button PurchaseButton;
            public Button DeployButton;
            public Button ParkButton;
            public Button RepairButton;
            public Button RedeemButton;
        }

        private readonly List<VehicleRowView> _rows = new List<VehicleRowView>();

        private GameDomainSession _session;
        private UiStateMachineController _uiController;
        private Transform _listRoot;
        private Text _accountsText;
        private Text _summaryText;
        private Text _statusText;
        private Button _payBankButton;
        private Button _payCashButton;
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
        public int VehicleRowCount => _rows.Count;
        public string LastIdempotencyKey => _lastRequestKey;
        public bool LastOperationWasReplay { get; private set; }

        public event Action<VehicleOperationResult> OnVehiclePurchased;
        public event Action<VehicleOperationResult> OnVehicleRepaired;
        public event Action<VehicleOperationResult> OnVehicleRedeemed;
        public event Action<string> OnVehicleDeployed;
        public event Action<string> OnVehicleParked;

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

        public VehicleOperationResult PurchaseVehicle(string vehicleId, string idempotencyKey = null)
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定。", ChineseUiStyleFactory.AccentCrimson);
                return VehicleOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"buy:{vehicleId}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.Vehicles.PurchaseVehicle(vehicleId, SelectedPaymentAccount, key);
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
                SetStatus($"已完成 [{res.Vehicle?.DisplayName}] 维修，耐久恢复至满值并转入车库停放{tag}", ChineseUiStyleFactory.AccentEmerald);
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
                SetStatus($"已缴纳罚金赎回 [{res.Vehicle?.DisplayName}]，当前状态：{FormatState(res.Vehicle.State)}{tag}", ChineseUiStyleFactory.AccentEmerald);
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

            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (!_session.Catalog.TryGetVehicle(row.VehicleId, out var cfg)) continue;

                bool isOwned = _session.Vehicles.TryGetVehicle(cfg.Id, out var rec);
                long effectivePrice = !string.IsNullOrEmpty(cfg.RequiredFactionId)
                    ? _session.Factions.CalculateAdjustedPrice(cfg.RequiredFactionId, cfg.Price)
                    : cfg.Price;

                row.TitleText.text = $"<b>{cfg.DisplayName}</b>  [{cfg.VehicleClass}]";

                if (!isOwned)
                {
                    row.StateText.text = "<color=#94A3B8>状态：未购置</color>";
                    row.StatsText.text =
                        $"售价 ¥{effectivePrice:N0} (基础 ¥{cfg.Price:N0})  |  最高速 {cfg.TopSpeed:F0}  |  耐久 {cfg.MaxDurability}  |  赎车罚金 ¥{cfg.ImpoundFine:N0}";
                    row.PurchaseButton.gameObject.SetActive(true);
                    row.PurchaseButton.interactable = true;
                    row.DeployButton.gameObject.SetActive(false);
                    row.ParkButton.gameObject.SetActive(false);
                    row.RepairButton.gameObject.SetActive(false);
                    row.RedeemButton.gameObject.SetActive(false);
                }
                else
                {
                    string colorHex = GetStateColorHex(rec.State);
                    row.StateText.text = $"<color={colorHex}><b>状态：{FormatState(rec.State)}</b></color>  |  耐久：{rec.Durability} / {rec.MaxDurability}";
                    long repairCost = _session.Vehicles.CalculateRepairCost(rec);
                    row.StatsText.text =
                        $"购入价 ¥{rec.PurchasePrice:N0}  |  维修费 ¥{repairCost:N0}  |  扣押罚金 ¥{rec.ImpoundFine:N0}  |  可驾驶：{(rec.CanDrive ? "是" : "否")}";

                    row.PurchaseButton.gameObject.SetActive(false);

                    row.DeployButton.gameObject.SetActive(true);
                    row.DeployButton.interactable = rec.State == VehicleState.GarageParked && rec.CanDrive;

                    row.ParkButton.gameObject.SetActive(rec.State == VehicleState.StreetInUse);
                    row.ParkButton.interactable = rec.State == VehicleState.StreetInUse;

                    bool needsRepair = rec.State == VehicleState.DamagedNeedsRepair || (rec.State != VehicleState.PoliceImpounded && rec.Durability < rec.MaxDurability);
                    row.RepairButton.gameObject.SetActive(true);
                    row.RepairButton.interactable = needsRepair && rec.State != VehicleState.PoliceImpounded;
                    SetButtonLabel(row.RepairButton, $"付费修复 (¥{repairCost:N0})");

                    row.RedeemButton.gameObject.SetActive(true);
                    row.RedeemButton.interactable = rec.State == VehicleState.PoliceImpounded;
                    SetButtonLabel(row.RedeemButton, $"缴纳罚金赎回 (¥{rec.ImpoundFine:N0})");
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

            var title = ChineseUiStyleFactory.CreateText("Title", header.transform, "地下车库展厅与警方扣押赎回终端  //  载具四态管理", 23, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            _payBankButton = ChineseUiStyleFactory.CreateButton("Btn_GaragePayBank", header.transform, "银行付款", () => SetPaymentAccount(AccountType.Bank), ChineseUiStyleFactory.ButtonAccent, 14, 36f);
            _payBankButton.GetComponent<LayoutElement>().preferredWidth = 110f;
            _payCashButton = ChineseUiStyleFactory.CreateButton("Btn_GaragePayCash", header.transform, "现金付款", () => SetPaymentAccount(AccountType.Cash), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            _payCashButton.GetComponent<LayoutElement>().preferredWidth = 110f;

            var closeBtn = ChineseUiStyleFactory.CreateButton("Btn_CloseGarage", header.transform, "返回实机 HUD (ESC)", () => _uiController?.TransitionTo(UiScreenState.GameplayHud), ChineseUiStyleFactory.ButtonNormal, 15, 36f);
            closeBtn.GetComponent<LayoutElement>().preferredWidth = 180f;

            _accountsText = ChineseUiStyleFactory.CreateText("Accounts", modal, string.Empty, 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _accountsText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _summaryText = ChineseUiStyleFactory.CreateText("Summary", modal, string.Empty, 15, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            _summaryText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var listPanel = ChineseUiStyleFactory.CreatePanel("VehicleListPanel", modal, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            listPanel.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            ChineseUiStyleFactory.AddVerticalLayout(listPanel.gameObject, 14, 10f);
            _listRoot = listPanel;

            _statusText = ChineseUiStyleFactory.CreateText("GarageStatus", modal, "提示：损毁待修或警方扣押载具解除异常前禁止调度出库；高频连点已接入请求级幂等防重。", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;
        }

        private void RebuildVehicleRows()
        {
            if (_listRoot == null) return;
            for (int i = _listRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_listRoot.GetChild(i).gameObject);
            }
            _rows.Clear();

            if (_session == null || _session.Catalog?.Data?.Vehicles == null) return;

            var vehicles = _session.Catalog.Data.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                var cfg = vehicles[i];
                var card = ChineseUiStyleFactory.CreatePanel($"VehicleCard_{cfg.Id}", _listRoot, new Color(0.08f, 0.12f, 0.20f, 0.94f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 116f;
                ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 12, 6f);

                var topLine = new GameObject("TopLine", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                topLine.transform.SetParent(card, false);
                topLine.AddComponent<LayoutElement>().minHeight = 24f;
                var tl = topLine.GetComponent<HorizontalLayoutGroup>();
                tl.childControlWidth = true;
                tl.childControlHeight = true;
                tl.childForceExpandWidth = true;

                var titleTxt = ChineseUiStyleFactory.CreateText("Title", topLine.transform, cfg.DisplayName, 17, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
                var stateTxt = ChineseUiStyleFactory.CreateText("State", topLine.transform, string.Empty, 15, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleRight);

                var statsTxt = ChineseUiStyleFactory.CreateText("Stats", card, string.Empty, 13, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
                statsTxt.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

                var btnRow = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                btnRow.transform.SetParent(card, false);
                btnRow.AddComponent<LayoutElement>().minHeight = 36f;
                var bh = btnRow.GetComponent<HorizontalLayoutGroup>();
                bh.spacing = 10f;
                bh.childControlWidth = true;
                bh.childControlHeight = true;
                bh.childForceExpandWidth = true;

                string vid = cfg.Id;
                var buyBtn = ChineseUiStyleFactory.CreateButton($"Btn_Buy_{vid}", btnRow.transform, "合法资金购车", () => PurchaseVehicle(vid), ChineseUiStyleFactory.ButtonAccent, 14, 34f);
                var deployBtn = ChineseUiStyleFactory.CreateButton($"Btn_Deploy_{vid}", btnRow.transform, "选定出库驾驶", () => DeployVehicle(vid), ChineseUiStyleFactory.ButtonAccent, 14, 34f);
                var parkBtn = ChineseUiStyleFactory.CreateButton($"Btn_Park_{vid}", btnRow.transform, "回收至车库", () => ParkVehicle(vid), ChineseUiStyleFactory.ButtonNormal, 14, 34f);
                var repairBtn = ChineseUiStyleFactory.CreateButton($"Btn_Repair_{vid}", btnRow.transform, "付费修复", () => RepairVehicle(vid), ChineseUiStyleFactory.ButtonNormal, 14, 34f);
                var redeemBtn = ChineseUiStyleFactory.CreateButton($"Btn_Redeem_{vid}", btnRow.transform, "缴纳罚金赎回", () => RedeemVehicle(vid), ChineseUiStyleFactory.ButtonDanger, 14, 34f);

                _rows.Add(new VehicleRowView
                {
                    VehicleId = vid,
                    TitleText = titleTxt,
                    StateText = stateTxt,
                    StatsText = statsTxt,
                    PurchaseButton = buyBtn,
                    DeployButton = deployBtn,
                    ParkButton = parkBtn,
                    RepairButton = repairBtn,
                    RedeemButton = redeemBtn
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

        private static string FormatVehicleError(string code, string fallback)
        {
            switch (code)
            {
                case VehicleErrors.AlreadyOwned: return "该载具已在名下，不可重复购买";
                case VehicleErrors.InsufficientReputation: return "对应势力声望不足，无法购置";
                case VehicleErrors.VehicleNotDrivable: return "载具处于损毁或扣押状态，禁止驾驶出库";
                case VehicleErrors.DuplicateSpawnBlocked: return "该载具已在街头激活，禁止重复刷出";
                case LedgerErrors.InsufficientFunds: return "所选合法账户余额不足";
                case LedgerErrors.DirtyMoneyForbidden: return "未清洗黑钱禁止用于正规购车、修车或赎车";
                default: return string.IsNullOrEmpty(fallback) ? code : fallback;
            }
        }
    }
}
