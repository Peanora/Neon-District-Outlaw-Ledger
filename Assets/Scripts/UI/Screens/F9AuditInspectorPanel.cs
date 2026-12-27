using System;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class F9AuditInspectorPanel : MonoBehaviour
    {
        private GameDomainSession _session;
        private UiStateMachineController _uiController;

        private Text _overallBadgeText;
        private Text _ledgerText;
        private Text _replayText;
        private Text _domainText;
        private Text _saveHealthText;
        private Button _refreshButton;
        private Button _closeButton;
        private bool _built;

        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;
        public DomainAuditSummary LastSummary { get; private set; }

        public bool IsAllChecksGreen => LastSummary != null && LastSummary.AllChecksPassed;
        public bool IsLedgerConservedGreen => LastSummary?.LedgerReport != null && LastSummary.LedgerReport.IsValid && LastSummary.LedgerReport.Discrepancy == 0;
        public bool IsReplayConsistentGreen => LastSummary?.ReplayReport != null && LastSummary.ReplayReport.IsConsistent;

        public string DisplayedOverallBadge => _overallBadgeText != null ? _overallBadgeText.text : string.Empty;
        public string DisplayedLedgerText => _ledgerText != null ? _ledgerText.text : string.Empty;
        public string DisplayedReplayText => _replayText != null ? _replayText.text : string.Empty;
        public string DisplayedDomainText => _domainText != null ? _domainText.text : string.Empty;
        public string DisplayedSaveHealthText => _saveHealthText != null ? _saveHealthText.text : string.Empty;

        public Button RefreshButton => _refreshButton;
        public Button CloseButton => _closeButton;

        public void Initialize(Transform parent, GameDomainSession session, UiStateMachineController uiController = null)
        {
            _session = session;
            BindUiController(uiController);

            if (!_built)
            {
                BuildUi(parent);
                _built = true;
            }

            // Default collapsed per requirement
            gameObject.SetActive(false);

            if (_uiController != null)
            {
                _uiController.RegisterAuditOverlay(gameObject);
            }

            Refresh();
        }

        public void BindSession(GameDomainSession session)
        {
            _session = session;
            if (_built) Refresh();
        }

        public void SetVisible(bool visible)
        {
            if (_uiController != null)
            {
                _uiController.SetAuditOverlayVisible(visible);
            }
            else
            {
                gameObject.SetActive(visible);
            }

            if (visible) Refresh();
        }

        public DomainAuditSummary Refresh()
        {
            if (!_built || _session == null) return null;

            LastSummary = _session.GetAuditSummary();
            RenderSummary(LastSummary);
            return LastSummary;
        }

        private void BindUiController(UiStateMachineController controller)
        {
            if (_uiController != null)
            {
                _uiController.OnAuditOverlayToggled -= HandleAuditToggled;
            }

            _uiController = controller;
            if (_uiController != null)
            {
                _uiController.OnAuditOverlayToggled += HandleAuditToggled;
            }
        }

        private void HandleAuditToggled(bool visible)
        {
            if (visible) Refresh();
        }

        private void BuildUi(Transform parent)
        {
            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            if (parent != null)
            {
                rt.SetParent(parent, false);
            }

            rt.anchorMin = new Vector2(0.46f, 0.08f);
            rt.anchorMax = new Vector2(0.98f, 0.94f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var bg = gameObject.GetComponent<Image>() ?? gameObject.AddComponent<Image>();
            bg.sprite = ChineseUiStyleFactory.GetWhiteSprite();
            bg.color = new Color(0.03f, 0.06f, 0.11f, 0.95f);

            var outline = gameObject.GetComponent<Outline>() ?? gameObject.AddComponent<Outline>();
            outline.effectColor = ChineseUiStyleFactory.AccentAmber;
            outline.effectDistance = new Vector2(2f, -2f);

            ChineseUiStyleFactory.AddVerticalLayout(gameObject, 18, 10f).childControlHeight = true;

            // Header
            var header = new GameObject("AuditHeader", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            header.transform.SetParent(transform, false);
            header.AddComponent<LayoutElement>().minHeight = 36f;
            var hl = header.GetComponent<HorizontalLayoutGroup>();
            hl.spacing = 10f;
            hl.childControlWidth = true;
            hl.childControlHeight = true;
            hl.childForceExpandWidth = true;

            var title = ChineseUiStyleFactory.CreateText("Title", header.transform, "F9 全局总账与一致性核查面板", 20, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.GetComponent<LayoutElement>().flexibleWidth = 1f;

            _overallBadgeText = ChineseUiStyleFactory.CreateText("OverallBadge", header.transform, "[待核查]", 16, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleRight, FontStyle.Bold);
            _overallBadgeText.GetComponent<LayoutElement>().preferredWidth = 180f;

            var sections = ChineseUiStyleFactory.CreateScrollList("AuditSections", transform);
            // Section 1: Double-entry ledger conservation
            _ledgerText = CreateSectionCard(sections, "LedgerCard", "复式总账守恒校验", 104f);

            // Section 2: Deterministic replay consistency
            _replayText = CreateSectionCard(sections, "ReplayCard", "DeterministicReplayEngine 事件重演一致性", 96f);

            // Section 3: Domain entities compliance
            _domainText = CreateSectionCard(sections, "DomainCard", "载具 / 合约 / 势力 / 战斗合规摘要", 116f);

            // Section 4: Save slots SHA-256 & backup health
            _saveHealthText = CreateSectionCard(sections, "SaveCard", "多槽位存档 SHA-256 完整性与备份健康", 136f);

            // Footer buttons
            var footer = new GameObject("AuditFooter", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            footer.transform.SetParent(transform, false);
            footer.AddComponent<LayoutElement>().minHeight = 40f;
            var fl = footer.GetComponent<HorizontalLayoutGroup>();
            fl.spacing = 12f;
            fl.childControlWidth = true;
            fl.childControlHeight = true;
            fl.childForceExpandWidth = true;

            _refreshButton = ChineseUiStyleFactory.CreateButton("Btn_AuditRefresh", footer.transform, "立即刷新核查", () => Refresh(), ChineseUiStyleFactory.ButtonAccent, 15, 38f);
            _closeButton = ChineseUiStyleFactory.CreateButton("Btn_AuditClose", footer.transform, "收起核查面板 (F9 / ESC)", () => SetVisible(false), ChineseUiStyleFactory.ButtonNormal, 15, 38f);
        }

        private Text CreateSectionCard(Transform parent, string name, string headerTitle, float minHeight)
        {
            var card = ChineseUiStyleFactory.CreatePanel(name, parent, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            card.gameObject.AddComponent<LayoutElement>().minHeight = minHeight;
            ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 10, 4f).childControlHeight = true;

            var hdr = ChineseUiStyleFactory.CreateText("SectionHeader", card, headerTitle, 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            hdr.GetComponent<LayoutElement>().minHeight = 20f;

            var body = ChineseUiStyleFactory.CreateText("SectionBody", card, string.Empty, 13, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            body.GetComponent<LayoutElement>().flexibleHeight = 1f;
            return body;
        }

        private void RenderSummary(DomainAuditSummary s)
        {
            if (s == null) return;

            // Overall badge
            _overallBadgeText.text = s.AllChecksPassed ? "● 全部合规 (PASS)" : "● 存在异常 (FAIL)";
            _overallBadgeText.color = s.AllChecksPassed ? ChineseUiStyleFactory.AccentEmerald : ChineseUiStyleFactory.AccentCrimson;

            // 1. Ledger conservation
            var lr = s.LedgerReport;
            var acc = _session.Ledger.GetSnapshot();
            bool ledgerGreen = lr != null && lr.IsValid && lr.Discrepancy == 0;
            string ledgerBadge = ledgerGreen ? "<color=#10B981><b>[守恒绿标 · 差额 ¥0]</b></color>" : $"<color=#EF4444><b>[守恒异常 · 差额 ¥{lr?.Discrepancy ?? 0:N0}]</b></color>";
            _ledgerText.text =
                $"{ledgerBadge}   流水笔数：{lr?.TransactionCount ?? 0}\n" +
                $"初始 ¥{lr?.InitialTotalAssets ?? 0:N0} + 收入 ¥{lr?.TotalIncome ?? 0:N0} - 支出 ¥{lr?.TotalExpense ?? 0:N0} - 手续费 ¥{lr?.TotalFees ?? 0:N0} - 没收 ¥{lr?.TotalForfeits ?? 0:N0} == 实际 ¥{lr?.ActualTotalAssets ?? 0:N0}\n" +
                $"当前四轨：现金 ¥{acc.Cash:N0} | 银行 ¥{acc.Bank:N0} | 黑钱 ¥{acc.Dirty:N0} | 托管 ¥{acc.Escrow:N0}";

            // 2. Deterministic replay
            var rr = s.ReplayReport;
            bool replayGreen = rr != null && rr.IsConsistent;
            string replayBadge = replayGreen ? "<color=#10B981><b>[重演完全一致]</b></color>" : "<color=#EF4444><b>[重演存在偏差]</b></color>";
            string mismatchInfo = rr != null && rr.MismatchDetails != null && rr.MismatchDetails.Count > 0
                ? $"\n异常明细：{string.Join(" ; ", rr.MismatchDetails)}"
                : string.Empty;
            _replayText.text =
                $"{replayBadge}   事件数：{rr?.EventCount ?? 0}  |  序列单调(1..N)：{(rr != null && rr.IsSequenceMonotonic ? "通过" : "异常")}\n" +
                $"账目一致：{(rr != null && rr.AccountsMatch ? "OK" : "FAIL")}  |  载具一致：{(rr != null && rr.VehiclesMatch ? "OK" : "FAIL")}  |  势力一致：{(rr != null && rr.FactionsMatch ? "OK" : "FAIL")}{mismatchInfo}";

            // 3. Domain compliance (Vehicles, Contracts, Factions, Combat)
            var vehicles = _session.Vehicles.GetAllOwnedVehicles();
            int vParked = 0, vStreet = 0, vDamaged = 0, vImpound = 0;
            int vArmored = 0, vNitro = 0, vInsured = 0;
            for (int i = 0; i < vehicles.Count; i++)
            {
                switch (vehicles[i].State)
                {
                    case VehicleState.GarageParked: vParked++; break;
                    case VehicleState.StreetInUse: vStreet++; break;
                    case VehicleState.DamagedNeedsRepair: vDamaged++; break;
                    case VehicleState.PoliceImpounded: vImpound++; break;
                }
                if (vehicles[i].Upgrades != null)
                {
                    if (vehicles[i].Upgrades.HasArmorReinforcement) vArmored++;
                    if (vehicles[i].Upgrades.HasNitroExpansion) vNitro++;
                    if (vehicles[i].Upgrades.HasVehicleInsurance) vInsured++;
                }
            }

            var standings = _session.Factions.GetAllStandings();
            var facSb = new StringBuilder();
            for (int i = 0; i < standings.Count; i++)
            {
                if (i > 0) facSb.Append(" / ");
                facSb.Append($"{standings[i].DisplayName}:{standings[i].Reputation:+#;-#;0}");
            }

            var alertState = _session.GetCityAlertState();
            string alertName = alertState != null && !string.IsNullOrWhiteSpace(alertState.DisplayName)
                ? alertState.DisplayName
                : s.CurrentCityAlert.ToString();
            double taxAddPct = alertState != null ? alertState.BlackMarketFeeSurcharge * 100.0 : 0.0;
            string weatherLabel = s.CurrentWeatherMode == WeatherMode.NeonRainyNight ? "霓虹雨夜" : "晴朗黄昏";

            string contractStr = s.HasActiveContract ? $"{s.ActiveContractId} [{s.ActiveContractStage}]" : "空闲（无悬挂任务）";
            _domainText.text =
                $"载具唯一四态：{(s.VehiclesCompliant ? "<color=#10B981>OK</color>" : "<color=#EF4444>FAIL</color>")} (共{s.OwnedVehicleCount}辆: 车库{vParked}/街头{vStreet}/损毁{vDamaged}/扣押{vImpound} · 装甲{vArmored}/氮气{vNitro}/投保{vInsured})\n" +
                $"多阶段合约：{contractStr}\n" +
                $"势力声望边界：{(s.FactionsInBounds ? "<color=#10B981>OK</color>" : "<color=#EF4444>FAIL</color>")} ({facSb})\n" +
                $"战斗数值边界：{(s.CombatInBounds ? "<color=#10B981>OK</color>" : "<color=#EF4444>FAIL</color>")} (HP {_session.Combat.Health}/{_session.Combat.MaxHealth} · 护甲 {_session.Combat.Armor}/{_session.Combat.MaxArmor} · 通缉 ★{_session.Combat.WantedLevel})\n" +
                $"街区警戒与天气：【{alertName}】(+{taxAddPct:F0}% 黑市附加 · 路障 {alertState?.RoadblockCount ?? 0})  |  大气模式：{weatherLabel}";

            // 4. Multi-slot Save SHA-256 & Backup Health
            string saveBadge = s.SaveHealthOk ? "<color=#10B981><b>[SHA-256 校验健康]</b></color>" : "<color=#EF4444><b>[检测到损坏/异常]</b></color>";
            var saveSb = new StringBuilder();
            saveSb.AppendLine($"{saveBadge}  当前槽位：#{s.ActiveSaveSlot}  |  最近加载：{FormatLoadStatus(s.LastLoadStatus)}");
            if (s.SlotHealthReports == null || s.SlotHealthReports.Count == 0)
            {
                saveSb.Append("磁盘槽位：尚无已写入存档槽位。");
            }
            else
            {
                for (int i = 0; i < s.SlotHealthReports.Count; i++)
                {
                    var r = s.SlotHealthReports[i];
                    string pri = r.PrimaryHealthy ? "主档SHA-256正常" : (r.PrimaryExists ? "主档篡改/损坏" : "主档缺失");
                    string bak = r.BackupHealthy ? "备份健康可用" : (r.BackupExists ? "备份损坏" : "无备份");
                    saveSb.AppendLine($"槽位 #{r.SlotIndex} [{r.Label}]：{pri} | {bak}");
                }
            }
            _saveHealthText.text = saveSb.ToString().TrimEnd();
        }

        private static string FormatLoadStatus(SaveLoadStatus status)
        {
            switch (status)
            {
                case SaveLoadStatus.LoadedPrimary: return "主档加载成功";
                case SaveLoadStatus.RolledBackToBackup: return "主档损坏已安全回滚备份";
                case SaveLoadStatus.CorruptedNoBackup: return "拒绝脏数据(无可用备份)";
                case SaveLoadStatus.NotFound: return "新会话/未加载";
                default: return status.ToString();
            }
        }

        private void OnDestroy()
        {
            if (_uiController != null)
            {
                _uiController.OnAuditOverlayToggled -= HandleAuditToggled;
                _uiController = null;
            }
        }
    }
}
