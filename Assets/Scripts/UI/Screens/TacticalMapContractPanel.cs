using System;
using System.Collections.Generic;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class TacticalMapContractPanel : MonoBehaviour, IUiScreenPanel
    {
        public readonly struct DistrictMapEntry
        {
            public readonly string DistrictId;
            public readonly string DisplayName;
            public readonly string FactionId;
            public readonly Vector3 Coordinates;
            public readonly string FacilitiesSummary;

            public DistrictMapEntry(string id, string name, string factionId, Vector3 coords, string facilities)
            {
                DistrictId = id;
                DisplayName = name;
                FactionId = factionId;
                Coordinates = coords;
                FacilitiesSummary = facilities;
            }
        }

        private sealed class ContractRowView
        {
            public string ContractId;
            public Text TitleText;
            public Text MetaText;
            public Text RewardText;
            public Button AcceptButton;
            public Button TrackButton;
        }

        private static readonly DistrictMapEntry[] DefaultDistricts =
        {
            new DistrictMapEntry("CommercialPlaza", "商业中心广场 (NE)", "street_guild", new Vector3(45f, 0f, 45f), "商会总部 · ATM终端 · 主干道十字口"),
            new DistrictMapEntry("ResidentialAlleys", "公寓住宅巷道区 (NW)", "underground_crew", new Vector3(-45f, 0f, 45f), "地下车队联络点 · 隐蔽撤离巷道"),
            new DistrictMapEntry("IndustrialDock", "工业码头仓库区 (SW)", "industrial_syndicate", new Vector3(-45f, 0f, -45f), "高危军工据点 · 集装箱警报区"),
            new DistrictMapEntry("SafehouseGarage", "室内安全屋 / 地下车库 (SE)", string.Empty, new Vector3(34f, 0f, -30f), "洗钱终端 · 配装台 · 载具展厅 · 存档点")
        };

        private readonly List<Text> _districtTexts = new List<Text>();
        private readonly List<ContractRowView> _contractRows = new List<ContractRowView>();

        private GameDomainSession _session;
        private UiStateMachineController _uiController;
        private Transform _contractListRoot;
        private Text _accountsHeaderText;
        private Text _activeContractText;
        private Text _lastSettlementText;
        private Text _statusText;
        private Button _depositBankButton;
        private Button _depositCashButton;
        private Button _beginStealthButton;
        private Button _beginAssaultButton;
        private Button _abortContractButton;
        private GameObject _shadowTrailChoiceBox;
        private Text _employerOptionText;
        private Text _rivalOptionText;
        private Button _deliverEmployerButton;
        private Button _sellRivalButton;
        private bool _built;

        private string _lastRequestSignature = string.Empty;
        private string _lastRequestKey = string.Empty;
        private float _lastRequestTime = -10f;
        private int _requestSeq;

        public UiScreenState ScreenState => UiScreenState.TacticalMapAndContracts;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;

        public AccountType SelectedDepositAccount { get; private set; } = AccountType.Bank;
        public string TrackedContractId { get; private set; } = string.Empty;
        public string StatusMessage => _statusText != null ? _statusText.text : string.Empty;
        public string ActiveContractSummary => _activeContractText != null ? _activeContractText.text : string.Empty;
        public string DisplayedLastSettlementSummary => _lastSettlementText != null ? _lastSettlementText.text : string.Empty;
        public int DistrictCount => _districtTexts.Count;
        public int ContractRowCount => _contractRows.Count;
        public string LastIdempotencyKey => _lastRequestKey;
        public bool LastOperationWasReplay { get; private set; }

        public Button BeginStealthButton => _beginStealthButton;
        public Button BeginAssaultButton => _beginAssaultButton;
        public Button AbortActiveContractButton => _abortContractButton;
        public GameObject ShadowTrailChoicePanelRoot => _shadowTrailChoiceBox;
        public Button DeliverToEmployerButton => _deliverEmployerButton;
        public Button SellToRivalButton => _sellRivalButton;
        public string EmployerChoiceComparisonText => _employerOptionText != null ? _employerOptionText.text : string.Empty;
        public string RivalChoiceComparisonText => _rivalOptionText != null ? _rivalOptionText.text : string.Empty;

        public event Action<string> OnContractTracked;
        public event Action<ContractOperationResult> OnContractAccepted;
        public event Action<ContractOperationResult> OnContractExecutionStarted;
        public event Action<ContractOperationResult> OnContractAborted;
        public event Action<ContractOperationResult> OnContractFailed;
        public event Action<ContractOperationResult> OnShadowTrailChoiceSelected;

        public void Initialize(Transform parent, GameDomainSession session, UiStateMachineController uiController = null)
        {
            _session = session;
            _uiController = uiController;

            if (!_built)
            {
                BuildUi(parent);
                _built = true;
            }

            RebuildContractRows();
            Refresh();
        }

        public void BindSession(GameDomainSession session)
        {
            _session = session;
            if (_built)
            {
                RebuildContractRows();
                Refresh();
            }
        }

        public void SetDepositAccount(AccountType account)
        {
            if (account != AccountType.Bank && account != AccountType.Cash) return;
            SelectedDepositAccount = account;
            Refresh();
        }

        public Button GetAcceptButton(string contractId)
        {
            for (int i = 0; i < _contractRows.Count; i++)
            {
                if (string.Equals(_contractRows[i].ContractId, contractId, StringComparison.Ordinal))
                {
                    return _contractRows[i].AcceptButton;
                }
            }
            return null;
        }

        public Button GetTrackButton(string contractId)
        {
            for (int i = 0; i < _contractRows.Count; i++)
            {
                if (string.Equals(_contractRows[i].ContractId, contractId, StringComparison.Ordinal))
                {
                    return _contractRows[i].TrackButton;
                }
            }
            return null;
        }

        public string ResolveActiveInvolvedVehicleId()
        {
            if (_session == null || _session.Vehicles == null)
            {
                return string.Empty;
            }

            PlayerVehicleMountController mount = GameRuntimeCoordinator.Instance != null
                ? GameRuntimeCoordinator.Instance.VehicleMount
                : FindFirstObjectByType<PlayerVehicleMountController>();
            if (mount != null && mount.IsMounted && mount.CurrentVehicle != null)
            {
                string mountedId = mount.CurrentVehicle.VehicleId;
                if (!string.IsNullOrEmpty(mountedId) && _session.Vehicles.CanDrive(mountedId))
                {
                    return mountedId;
                }
            }

            var owned = _session.Vehicles.GetAllOwnedVehicles();
            string garageFallback = string.Empty;
            for (int i = 0; i < owned.Count; i++)
            {
                var v = owned[i];
                if (v == null || !v.CanDrive) continue;
                if (v.State == VehicleState.StreetInUse)
                {
                    return v.VehicleId;
                }
                if (string.IsNullOrEmpty(garageFallback) && v.State == VehicleState.GarageParked)
                {
                    garageFallback = v.VehicleId;
                }
            }

            return garageFallback;
        }

        public ContractOperationResult AcceptContract(string contractId, string idempotencyKey = null, string involvedVehicleId = "")
        {
            if (_session == null)
            {
                SetStatus("领域会话未绑定，无法接取合约。", ChineseUiStyleFactory.AccentCrimson);
                return ContractOperationResult.Failure("NO_SESSION", "Session not bound.");
            }

            string resolvedVehicleId = string.IsNullOrWhiteSpace(involvedVehicleId)
                ? ResolveActiveInvolvedVehicleId()
                : involvedVehicleId.Trim();

            int historyCount = _session.Contracts.History != null ? _session.Contracts.History.Count : 0;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"accept:{contractId}:{SelectedDepositAccount}:{historyCount}")
                : idempotencyKey;

            var res = _session.Contracts.AcceptContract(contractId, SelectedDepositAccount, key, resolvedVehicleId);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                TrackedContractId = res.Contract != null ? res.Contract.ContractId : contractId;
                string replayTag = res.IsIdempotentReplay ? "（幂等防重命中）" : string.Empty;
                string vehicleTag = res.Contract != null && !string.IsNullOrEmpty(res.Contract.InvolvedVehicleId)
                    ? $"，已绑定涉案载具 [{res.Contract.InvolvedVehicleId}]"
                    : string.Empty;
                SetStatus($"已接取合约 [{res.Contract?.Title}]，保证金 ¥{res.Contract?.LockedDeposit:N0} 已托管锁定{vehicleTag}{replayTag}", ChineseUiStyleFactory.AccentEmerald);
                OnContractAccepted?.Invoke(res);
                OnContractTracked?.Invoke(TrackedContractId);
            }
            else
            {
                SetStatus($"接取失败：{FormatContractError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public ContractOperationResult TriggerExecutionApproach(ContractApproach approach)
        {
            if (_session == null || !_session.Contracts.HasActiveContract)
            {
                SetStatus("当前没有正在执行的合约。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            var active = _session.Contracts.ActiveContract;
            if (active.Stage != ContractStage.Preparation)
            {
                SetStatus("仅在「准备/踩点」阶段可选择潜入或强攻分支。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.InvalidStageTransition, "Contract is not in Preparation stage.");
            }

            if (approach != ContractApproach.Stealth && approach != ContractApproach.Assault)
            {
                SetStatus("无效的执行分支。", ChineseUiStyleFactory.AccentCrimson);
                return ContractOperationResult.Failure(ContractErrors.InvalidApproach, "Approach must be Stealth or Assault.");
            }

            string reason = approach == ContractApproach.Assault ? "UiAssaultBranchSelected" : "UiStealthBranchSelected";
            ContractWorldOrchestrator orchestrator = GameRuntimeCoordinator.Instance != null
                ? GameRuntimeCoordinator.Instance.ContractOrchestrator
                : FindFirstObjectByType<ContractWorldOrchestrator>();

            ContractOperationResult res = orchestrator != null && orchestrator.HasActiveWorldContract
                ? orchestrator.BeginContractExecution(approach, reason)
                : _session.Contracts.BeginExecution(active.ContractId, approach, reason);

            if (res.Ok)
            {
                if (approach == ContractApproach.Assault)
                {
                    SetStatus("已选择「强攻」分支：安保警报已拉响，完成后按强攻高收益结算。", ChineseUiStyleFactory.AccentAmber);
                }
                else
                {
                    SetStatus("已选择「潜入」分支：保持低警报渗透，完成后按潜入奖励结算。", ChineseUiStyleFactory.AccentEmerald);
                }
                OnContractExecutionStarted?.Invoke(res);
            }
            else
            {
                SetStatus($"切换执行分支失败：{FormatContractError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public ContractOperationResult ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice choice, string idempotencyKey = null)
        {
            if (_session == null || !_session.Contracts.HasActiveContract)
            {
                SetStatus("当前没有进行中的「暗线追踪」合约。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            var active = _session.Contracts.ActiveContract;
            if (!IsShadowTrailContract(active))
            {
                SetStatus("当前合约不支持情报双分支交付选择。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.ContractMismatch, "Active contract is not ShadowTrail.");
            }

            if (choice != ShadowTrailDeliveryChoice.DeliverToEmployer && choice != ShadowTrailDeliveryChoice.SellToRival)
            {
                SetStatus("请选择有效的交付对象：交给雇主或出售给敌对势力。", ChineseUiStyleFactory.AccentCrimson);
                return ContractOperationResult.Failure(ContractErrors.InvalidApproach, "Invalid ShadowTrail delivery choice.");
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"shadow_choice:{active.RunId}:{choice}")
                : idempotencyKey;

            ContractWorldOrchestrator orchestrator = GameRuntimeCoordinator.Instance != null
                ? GameRuntimeCoordinator.Instance.ContractOrchestrator
                : FindFirstObjectByType<ContractWorldOrchestrator>();

            ContractOperationResult res;
            if (orchestrator != null && orchestrator.IsShadowTrailActive)
            {
                res = orchestrator.SelectShadowTrailDelivery(choice, key);
            }
            else
            {
                if (active.ShadowTrailStage == ShadowTrailStage.IntelAcquired)
                {
                    _session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, key + "_pending");
                }
                res = _session.ChooseShadowTrailDelivery(choice, key);
            }

            LastOperationWasReplay = res.IsIdempotentReplay;
            if (res.Ok)
            {
                string targetMsg = choice == ShadowTrailDeliveryChoice.DeliverToEmployer
                    ? "已选择「交给雇主（街区商会）」：前往雇主交付点撤离结算，将获得更高合法奖金、商会声望与后续交易折扣。"
                    : "已选择「出售给敌对势力（工业武装）」：前往黑市收购点撤离结算，将获得高额黑钱、敌对势力声望与折扣（商会声望下降并溢价）。";
                SetStatus(targetMsg, choice == ShadowTrailDeliveryChoice.DeliverToEmployer
                    ? ChineseUiStyleFactory.AccentEmerald
                    : ChineseUiStyleFactory.AccentAmber);
                OnShadowTrailChoiceSelected?.Invoke(res);
            }
            else
            {
                SetStatus($"选择交付对象失败：{FormatContractError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public void TrackContract(string contractId)
        {
            TrackedContractId = contractId ?? string.Empty;
            string label = contractId;
            if (_session != null && _session.Catalog.TryGetContract(contractId, out var cfg))
            {
                label = cfg.Title;
            }
            SetStatus($"已切换追踪合约：{label}", ChineseUiStyleFactory.AccentCyan);
            OnContractTracked?.Invoke(TrackedContractId);
            Refresh();
        }

        public ContractOperationResult AbortActiveContract(string idempotencyKey = null)
        {
            if (_session == null || !_session.Contracts.HasActiveContract)
            {
                SetStatus("当前没有正在执行的合约。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            var active = _session.Contracts.ActiveContract;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"abort:{active.RunId}")
                : idempotencyKey;

            var res = _session.Contracts.AbortOrFailContract(active.ContractId, "玩家在战术终端主动中止", key, isAbort: true);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                if (string.Equals(TrackedContractId, active.ContractId, StringComparison.Ordinal))
                {
                    TrackedContractId = string.Empty;
                }
                string vehiclePenalty = !string.IsNullOrEmpty(active.InvolvedVehicleId)
                    ? $"，涉案载具 [{active.InvolvedVehicleId}] 已按规则进入待修/扣押结算"
                    : string.Empty;
                SetStatus(
                    $"合约已中止并一次性清算：没收保证金 ¥{res.DepositForfeited:N0}，退还 ¥{res.DepositRefunded:N0}{vehiclePenalty}，相关势力声望已下调。",
                    ChineseUiStyleFactory.AccentAmber);
                OnContractAborted?.Invoke(res);
            }
            else
            {
                SetStatus($"中止失败：{FormatContractError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public ContractOperationResult FailActiveContractVehicleDestroyed(string targetVehicleId = "", string idempotencyKey = null)
        {
            if (_session == null || !_session.Contracts.HasActiveContract)
            {
                SetStatus("当前没有正在执行的合约。", ChineseUiStyleFactory.AccentAmber);
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            var active = _session.Contracts.ActiveContract;
            string vehicleId = string.IsNullOrWhiteSpace(targetVehicleId) ? active.InvolvedVehicleId : targetVehicleId;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"fail_veh:{active.RunId}:{vehicleId}")
                : idempotencyKey;

            var res = _session.FailGarageHeistVehicleDestroyed(vehicleId, key);
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                if (string.Equals(TrackedContractId, active.ContractId, StringComparison.Ordinal))
                {
                    TrackedContractId = string.Empty;
                }
                SetStatus(
                    $"目标载具损毁，合约失败清算：没收保证金 ¥{res.DepositForfeited:N0}，退还 ¥{res.DepositRefunded:N0}，载具已进入待修/扣押并下调势力声望。",
                    ChineseUiStyleFactory.AccentCrimson);
                OnContractFailed?.Invoke(res);
            }
            else
            {
                SetStatus($"失败清算异常：{FormatContractError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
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
            _accountsHeaderText.text =
                $"现金 ¥{acc.Cash:N0}   |   银行 ¥{acc.Bank:N0}   |   黑钱 ¥{acc.Dirty:N0}   |   托管保证金 ¥{acc.Escrow:N0}";

            ChineseUiStyleFactory.UpdateToggleVisual(_depositBankButton, SelectedDepositAccount == AccountType.Bank);
            ChineseUiStyleFactory.UpdateToggleVisual(_depositCashButton, SelectedDepositAccount == AccountType.Cash);

            // Refresh 4 districts & faction standing
            for (int i = 0; i < DefaultDistricts.Length && i < _districtTexts.Count; i++)
            {
                var d = DefaultDistricts[i];
                string factionInfo = "中立安全据点";
                if (!string.IsNullOrEmpty(d.FactionId) && _session.Factions.TryGetStanding(d.FactionId, out var st))
                {
                    factionInfo = $"{st.DisplayName} · 声望 {st.Reputation:+#;-#;0} ({FormatHostility(st.HostilityLevel)}) · 折扣 {Mathf.RoundToInt((float)(st.DiscountRate * 100.0))}%";
                }
                _districtTexts[i].text =
                    $"<b>{d.DisplayName}</b>  坐标 ({d.Coordinates.x:F0}, {d.Coordinates.z:F0})\n" +
                    $"<color=#9BD5E8>{factionInfo}</color>\n<color=#94A3B8>{d.FacilitiesSummary}</color>";
            }

            // Refresh active contract box
            var active = _session.Contracts.ActiveContract;
            bool showShadowTrailChoice = false;
            if (active != null)
            {
                string vehicleInfo = !string.IsNullOrEmpty(active.InvolvedVehicleId)
                    ? $"  |  涉案载具：{active.InvolvedVehicleId}"
                    : string.Empty;
                bool isGarageHeist = active.GarageHeistStage != GarageHeistStage.None ||
                    string.Equals(active.ContractId, ContractStateMachine.GarageHeistContractId, StringComparison.Ordinal);
                bool isShadowTrail = IsShadowTrailContract(active);
                string stageLabel = isShadowTrail
                    ? FormatShadowTrailStage(active.ShadowTrailStage)
                    : (isGarageHeist ? FormatGarageHeistStage(active.GarageHeistStage) : FormatStage(active.Stage));
                string approachHint = isShadowTrail
                    ? FormatShadowTrailChoice(active.ShadowTrailChoice)
                    : (active.Stage == ContractStage.Preparation ? "待选择（[E]潜入 / [F]强攻）" : FormatApproach(active.Approach));
                string extraLine = isShadowTrail
                    ? "\n暗线流程：接取任务 → 驾车尾随 → 隐蔽调查 → 获取情报 → 选择交付对象 → 撤离结算"
                    : (isGarageHeist
                        ? "\n四阶段流程：断电/干扰安保 → 破拆车库卷帘门 → 冲破警方路障 → 安全屋交车结算"
                        : string.Empty);
                _activeContractText.text =
                    $"<b>当前执行中：{active.Title}</b>  [{stageLabel}]\n" +
                    $"托管保证金：¥{active.LockedDeposit:N0} ({(active.DepositAccount == AccountType.Bank ? "银行" : "现金")})  |  方式：{approachHint}{vehicleInfo}{extraLine}";
                bool canChooseApproach = !isShadowTrail && active.Stage == ContractStage.Preparation;
                if (_beginStealthButton != null) _beginStealthButton.interactable = canChooseApproach;
                if (_beginAssaultButton != null) _beginAssaultButton.interactable = canChooseApproach;
                _abortContractButton.interactable = true;

                showShadowTrailChoice = isShadowTrail &&
                    (active.ShadowTrailStage == ShadowTrailStage.IntelAcquired ||
                     active.ShadowTrailStage == ShadowTrailStage.ChoicePending);
            }
            else
            {
                _activeContractText.text = "当前无进行中合约。可从右侧选择已解锁合约（含「暗线追踪」与「黑市车库劫案」）缴纳保证金接取。";
                if (_beginStealthButton != null) _beginStealthButton.interactable = false;
                if (_beginAssaultButton != null) _beginAssaultButton.interactable = false;
                _abortContractButton.interactable = false;
            }

            RefreshShadowTrailChoicePanel(active, showShadowTrailChoice);

            RefreshLastSettlementSummary();

            // Refresh contract rows
            for (int i = 0; i < _contractRows.Count; i++)
            {
                var row = _contractRows[i];
                if (!_session.Catalog.TryGetContract(row.ContractId, out var cfg)) continue;

                string factionName = cfg.FactionId;
                int currentRep = 0;
                if (_session.Factions.TryGetStanding(cfg.FactionId, out var st))
                {
                    factionName = st.DisplayName;
                    currentRep = st.Reputation;
                }

                bool repUnlocked = currentRep >= cfg.MinReputation;
                bool isTracked = string.Equals(TrackedContractId, cfg.Id, StringComparison.Ordinal);
                bool isActive = active != null && string.Equals(active.ContractId, cfg.Id, StringComparison.Ordinal);

                string badge = isActive ? " <color=#10B981>[执行中]</color>"
                    : (isTracked ? " <color=#22D3EE>[追踪中]</color>"
                    : (!repUnlocked ? " <color=#EF4444>[声望不足]</color>" : string.Empty));

                row.TitleText.text = $"<b>{cfg.Title}</b>{badge}";
                row.MetaText.text =
                    $"委托势力：{factionName} (需求≥{cfg.MinReputation} / 当前{currentRep})  |  保证金 ¥{cfg.DepositAmount:N0}  |  时限 {cfg.TimeLimitSeconds}s";
                if (string.Equals(cfg.Id, ContractStateMachine.ShadowTrailContractId, StringComparison.Ordinal))
                {
                    var stCfg = _session.Catalog.Data?.ShadowTrail ?? new ShadowTrailConfig();
                    row.RewardText.text =
                        $"双分支交付：交给雇主(合法¥{stCfg.EmployerCleanReward:N0}+黑钱¥{stCfg.EmployerDirtyReward:N0}/折扣) ｜ 售予敌对(合法¥{stCfg.RivalCleanReward:N0}+黑钱¥{stCfg.RivalDirtyReward:N0}/高黑钱)";
                }
                else
                {
                    row.RewardText.text =
                        $"预期黑钱 ¥{cfg.BaseDirtyReward:N0} (+潜入¥{cfg.StealthBonusDirty:N0} / +强攻¥{cfg.AssaultBonusDirty:N0})  |  合法奖金 ¥{cfg.CleanBonusCash:N0}  |  声望 +{cfg.RepGainOnSuccess}/-{cfg.RepLossOnFail}";
                }

                row.AcceptButton.interactable = active == null && repUnlocked;
                row.TrackButton.interactable = true;
            }
        }

        private void BuildUi(Transform parent)
        {
            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var backdrop = ChineseUiStyleFactory.CreatePanel("TacticalBackdrop", transform, new Color(0.02f, 0.04f, 0.08f, 0.86f));
            ChineseUiStyleFactory.StretchFull(backdrop);

            var modal = ChineseUiStyleFactory.CreatePanel("TacticalModal", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            modal.anchorMin = new Vector2(0.05f, 0.05f);
            modal.anchorMax = new Vector2(0.95f, 0.95f);
            modal.offsetMin = Vector2.zero;
            modal.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddPanelLayout(modal.gameObject, 20, 12f);

            // Header
            var headerRow = new GameObject("HeaderRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            headerRow.transform.SetParent(modal, false);
            headerRow.AddComponent<LayoutElement>().minHeight = 40f;
            var hLayout = headerRow.GetComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 12f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;

            var title = ChineseUiStyleFactory.CreateText("Title", headerRow.transform, "战术大地图与多阶段合约板  //  200m × 200m 四大街区态势", 23, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var closeBtn = ChineseUiStyleFactory.CreateButton("Btn_CloseTactical", headerRow.transform, "返回游戏 (ESC)", () => _uiController?.TransitionTo(UiScreenState.GameplayHud), ChineseUiStyleFactory.ButtonNormal, 15, 38f);
            closeBtn.gameObject.GetComponent<LayoutElement>().preferredWidth = 190f;

            _accountsHeaderText = ChineseUiStyleFactory.CreateText("AccountsHeader", modal, "现金 ¥0 | 银行 ¥0 | 黑钱 ¥0 | 托管保证金 ¥0", 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _accountsHeaderText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            // Body two columns
            var body = new GameObject("Body", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            body.transform.SetParent(modal, false);
            var bodyLe = body.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.minHeight = 440f;
            var bLayout = body.GetComponent<HorizontalLayoutGroup>();
            bLayout.spacing = 16f;
            bLayout.childControlWidth = true;
            bLayout.childControlHeight = true;
            bLayout.childForceExpandWidth = false;
            bLayout.childForceExpandHeight = true;

            // Left: 200x200 District Map & Factions
            var mapCol = ChineseUiStyleFactory.CreatePanel("DistrictMapColumn", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(mapCol, 0.44f);

            var mapTitle = ChineseUiStyleFactory.CreateText("MapTitle", mapCol, "街区势力态势与设施坐标 (200m × 200m)", 17, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            mapTitle.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _districtTexts.Clear();
            for (int i = 0; i < DefaultDistricts.Length; i++)
            {
                var card = ChineseUiStyleFactory.CreatePanel($"District_{DefaultDistricts[i].DistrictId}", mapCol, new Color(0.07f, 0.11f, 0.18f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 82f;
                ChineseUiStyleFactory.AddPanelLayout(card.gameObject, 10, 4f);
                var txt = ChineseUiStyleFactory.CreateText("DistrictInfo", card, DefaultDistricts[i].DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
                txt.gameObject.AddComponent<LayoutElement>().minHeight = 62f;
                _districtTexts.Add(txt);
            }

            // Right: Contracts & Active Contract
            var contractCol = ChineseUiStyleFactory.CreatePanel("ContractsColumn", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(contractCol, 0.56f);

            var topBar = new GameObject("DepositAccountBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            topBar.transform.SetParent(contractCol, false);
            topBar.AddComponent<LayoutElement>().minHeight = 36f;
            var tLayout = topBar.GetComponent<HorizontalLayoutGroup>();
            tLayout.spacing = 10f;
            tLayout.childControlWidth = true;
            tLayout.childControlHeight = true;
            tLayout.childForceExpandWidth = true;

            var cTitle = ChineseUiStyleFactory.CreateText("ContractsTitle", topBar.transform, "多阶段分支合约列表（保证金托管）", 17, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            cTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            _depositBankButton = ChineseUiStyleFactory.CreateButton("Btn_DepositBank", topBar.transform, "银行托管", () => SetDepositAccount(AccountType.Bank), ChineseUiStyleFactory.ButtonAccent, 14, 34f);
            _depositBankButton.GetComponent<LayoutElement>().preferredWidth = 110f;
            _depositCashButton = ChineseUiStyleFactory.CreateButton("Btn_DepositCash", topBar.transform, "现金托管", () => SetDepositAccount(AccountType.Cash), ChineseUiStyleFactory.ButtonNormal, 14, 34f);
            _depositCashButton.GetComponent<LayoutElement>().preferredWidth = 110f;

            // Active contract banner
            var activeBox = ChineseUiStyleFactory.CreatePanel("ActiveContractBox", contractCol, new Color(0.06f, 0.14f, 0.20f, 0.94f), ChineseUiStyleFactory.AccentAmber);
            activeBox.gameObject.AddComponent<LayoutElement>().minHeight = 88f;
            var aLayout = activeBox.gameObject.AddComponent<HorizontalLayoutGroup>();
            aLayout.padding = new RectOffset(12, 12, 8, 8);
            aLayout.spacing = 12f;
            aLayout.childControlWidth = true;
            aLayout.childControlHeight = true;
            aLayout.childForceExpandWidth = true;

            _activeContractText = ChineseUiStyleFactory.CreateText("ActiveContractInfo", activeBox, "当前无进行中合约。", 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _activeContractText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var actionsCol = new GameObject("ActiveContractActions", typeof(RectTransform));
            actionsCol.transform.SetParent(activeBox, false);
            var actionsLe = actionsCol.AddComponent<LayoutElement>();
            actionsLe.preferredWidth = 240f;
            actionsLe.flexibleWidth = 0f;
            ChineseUiStyleFactory.AddPanelLayout(actionsCol, 0, 6f);

            var approachRow = new GameObject("ApproachButtonsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            approachRow.transform.SetParent(actionsCol.transform, false);
            approachRow.AddComponent<LayoutElement>().minHeight = 32f;
            var apLayout = approachRow.GetComponent<HorizontalLayoutGroup>();
            apLayout.spacing = 6f;
            apLayout.childControlWidth = true;
            apLayout.childControlHeight = true;
            apLayout.childForceExpandWidth = true;

            _beginStealthButton = ChineseUiStyleFactory.CreateButton("Btn_BeginStealth", approachRow.transform, "潜入执行 [E]", () => TriggerExecutionApproach(ContractApproach.Stealth), ChineseUiStyleFactory.ButtonNormal, 13, 32f);
            _beginAssaultButton = ChineseUiStyleFactory.CreateButton("Btn_BeginAssault", approachRow.transform, "强攻突破 [F]", () => TriggerExecutionApproach(ContractApproach.Assault), ChineseUiStyleFactory.ButtonAccent, 13, 32f);

            _abortContractButton = ChineseUiStyleFactory.CreateButton("Btn_AbortActiveContract", actionsCol.transform, "中止并清算合约", () => AbortActiveContract(), ChineseUiStyleFactory.ButtonDanger, 14, 34f);

            // Shadow Trail Dual-Branch Delivery Choice Panel (visible after intel acquired)
            var choiceBox = ChineseUiStyleFactory.CreatePanel("ShadowTrailChoiceBox", contractCol, new Color(0.08f, 0.11f, 0.19f, 0.96f), ChineseUiStyleFactory.AccentCyan);
            choiceBox.gameObject.AddComponent<LayoutElement>().minHeight = 142f;
            ChineseUiStyleFactory.AddPanelLayout(choiceBox.gameObject, 10, 6f);

            var choiceHeader = ChineseUiStyleFactory.CreateText("ShadowTrailChoiceHeader", choiceBox, "暗线情报交付抉择：对比报酬、势力声望与后续交易价格影响", 15, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            choiceHeader.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            var branchRow = new GameObject("ShadowTrailBranchesRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            branchRow.transform.SetParent(choiceBox, false);
            branchRow.AddComponent<LayoutElement>().minHeight = 104f;
            var brLayout = branchRow.GetComponent<HorizontalLayoutGroup>();
            brLayout.spacing = 10f;
            brLayout.childControlWidth = true;
            brLayout.childControlHeight = true;
            brLayout.childForceExpandWidth = true;

            var employerCard = ChineseUiStyleFactory.CreatePanel("Branch_Employer", branchRow.transform, new Color(0.05f, 0.14f, 0.16f, 0.95f), ChineseUiStyleFactory.AccentEmerald);
            ChineseUiStyleFactory.AddPanelLayout(employerCard.gameObject, 8, 4f);
            _employerOptionText = ChineseUiStyleFactory.CreateText("EmployerOptionText", employerCard, string.Empty, 13, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            _employerOptionText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            _deliverEmployerButton = ChineseUiStyleFactory.CreateButton("Btn_DeliverToEmployer", employerCard, "交给雇主（稳健合法收益）", () => ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.DeliverToEmployer), ChineseUiStyleFactory.ButtonAccent, 13, 30f);

            var rivalCard = ChineseUiStyleFactory.CreatePanel("Branch_Rival", branchRow.transform, new Color(0.16f, 0.08f, 0.11f, 0.95f), ChineseUiStyleFactory.AccentAmber);
            ChineseUiStyleFactory.AddPanelLayout(rivalCard.gameObject, 8, 4f);
            _rivalOptionText = ChineseUiStyleFactory.CreateText("RivalOptionText", rivalCard, string.Empty, 13, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            _rivalOptionText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            _sellRivalButton = ChineseUiStyleFactory.CreateButton("Btn_SellToRival", rivalCard, "出售给敌对势力（高额黑钱）", () => ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.SellToRival), ChineseUiStyleFactory.ButtonDanger, 13, 30f);

            _shadowTrailChoiceBox = choiceBox.gameObject;
            _shadowTrailChoiceBox.SetActive(false);

            // Last settlement summary banner (Success / Abort / Vehicle Destroyed)
            var settlementBox = ChineseUiStyleFactory.CreatePanel("LastSettlementBox", contractCol, new Color(0.05f, 0.10f, 0.16f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
            settlementBox.gameObject.AddComponent<LayoutElement>().minHeight = 40f;
            ChineseUiStyleFactory.AddPanelLayout(settlementBox.gameObject, 8, 2f);
            _lastSettlementText = ChineseUiStyleFactory.CreateText("LastSettlementInfo", settlementBox, "最近合约结算摘要：暂无已完结或中止记录。", 16, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            _lastSettlementText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            // List container
            var list = ChineseUiStyleFactory.CreatePanel("ContractList", contractCol, Color.clear);
            list.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            _contractListRoot = ChineseUiStyleFactory.AddScrollContent(list, 2, 8f);

            _statusText = ChineseUiStyleFactory.CreateText("TacticalStatus", modal, "准备就绪：接取合约需缴纳保证金（银行/现金），严禁使用未清洗黑钱。", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;
        }

        private void RebuildContractRows()
        {
            if (_contractListRoot == null) return;
            for (int i = _contractListRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_contractListRoot.GetChild(i).gameObject);
            }
            _contractRows.Clear();

            if (_session == null || _session.Catalog?.Data?.Contracts == null) return;

            var contracts = _session.Catalog.Data.Contracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                var cfg = contracts[i];
                var card = ChineseUiStyleFactory.CreatePanel($"ContractCard_{cfg.Id}", _contractListRoot, new Color(0.08f, 0.12f, 0.20f, 0.94f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 92f;
                ChineseUiStyleFactory.AddPanelLayout(card.gameObject, 8, 3f);

                var titleTxt = ChineseUiStyleFactory.CreateText("Title", card, cfg.Title, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
                titleTxt.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

                var metaTxt = ChineseUiStyleFactory.CreateText("Meta", card, string.Empty, 16, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
                metaTxt.gameObject.AddComponent<LayoutElement>().minHeight = 18f;

                var rewardTxt = ChineseUiStyleFactory.CreateText("Reward", card, string.Empty, 16, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft);
                rewardTxt.gameObject.AddComponent<LayoutElement>().minHeight = 18f;

                var btnRow = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                btnRow.transform.SetParent(card, false);
                btnRow.AddComponent<LayoutElement>().minHeight = 32f;
                var h = btnRow.GetComponent<HorizontalLayoutGroup>();
                h.spacing = 10f;
                h.childControlWidth = true;
                h.childControlHeight = true;
                h.childForceExpandWidth = true;

                string cid = cfg.Id;
                var acceptBtn = ChineseUiStyleFactory.CreateButton($"Btn_Accept_{cid}", btnRow.transform, "接取合约 (托管保证金)", () => AcceptContract(cid), ChineseUiStyleFactory.ButtonAccent, 14, 30f);
                var trackBtn = ChineseUiStyleFactory.CreateButton($"Btn_Track_{cid}", btnRow.transform, "设为追踪", () => TrackContract(cid), ChineseUiStyleFactory.ButtonNormal, 14, 30f);

                _contractRows.Add(new ContractRowView
                {
                    ContractId = cid,
                    TitleText = titleTxt,
                    MetaText = metaTxt,
                    RewardText = rewardTxt,
                    AcceptButton = acceptBtn,
                    TrackButton = trackBtn
                });
            }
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
            _lastRequestKey = $"ui_contract_{_requestSeq}_{signature}";
            return _lastRequestKey;
        }

        private void SetStatus(string msg, Color color)
        {
            if (_statusText == null) return;
            _statusText.text = msg ?? string.Empty;
            _statusText.color = color;
        }

        private static string FormatHostility(FactionHostilityLevel level)
        {
            switch (level)
            {
                case FactionHostilityLevel.Allied: return "盟友";
                case FactionHostilityLevel.Friendly: return "友好";
                case FactionHostilityLevel.Neutral: return "中立";
                case FactionHostilityLevel.Unfriendly: return "冷淡";
                case FactionHostilityLevel.Hostile: return "敌对";
                default: return level.ToString();
            }
        }

        private void RefreshLastSettlementSummary()
        {
            if (_lastSettlementText == null || _session == null) return;
            var history = _session.Contracts.History;
            if (history == null || history.Count == 0)
            {
                _lastSettlementText.text = "最近合约结算摘要：暂无已完结、放弃或载具损毁记录。";
                _lastSettlementText.color = ChineseUiStyleFactory.TextSecondary;
                return;
            }

            var latest = history[history.Count - 1];
            string vehPart = !string.IsNullOrEmpty(latest.InvolvedVehicleId) ? $" · 载具[{latest.InvolvedVehicleId}]" : string.Empty;
            if (latest.Stage == ContractStage.Completed)
            {
                _lastSettlementText.text =
                    $"最近结算【成功】{latest.Title}｜退还保证金 ¥{latest.DepositRefunded:N0} · 黑钱 ¥{latest.DirtyRewardPaid:N0} · 合法奖金 ¥{latest.CleanRewardPaid:N0}{vehPart}";
                _lastSettlementText.color = ChineseUiStyleFactory.AccentEmerald;
            }
            else if (latest.Stage == ContractStage.Aborted)
            {
                _lastSettlementText.text =
                    $"最近结算【中途放弃】{latest.Title}｜没收保证金 ¥{latest.DepositForfeited:N0} · 退还 ¥{latest.DepositRefunded:N0}{vehPart} · 声望已清算";
                _lastSettlementText.color = ChineseUiStyleFactory.AccentAmber;
            }
            else
            {
                _lastSettlementText.text =
                    $"最近结算【载具损毁/失败】{latest.Title}｜没收保证金 ¥{latest.DepositForfeited:N0} · 退还 ¥{latest.DepositRefunded:N0}{vehPart} · 载具与声望已联动惩罚";
                _lastSettlementText.color = ChineseUiStyleFactory.AccentCrimson;
            }
        }

        private void RefreshShadowTrailChoicePanel(ActiveContractState active, bool visible)
        {
            if (_shadowTrailChoiceBox == null) return;
            _shadowTrailChoiceBox.SetActive(visible);
            if (!visible || _session == null) return;

            var stCfg = _session.Catalog?.Data?.ShadowTrail ?? new ShadowTrailConfig();
            string employerName = ResolveFactionDisplayName(active?.FactionId, "街区商会");
            string rivalName = ResolveFactionDisplayName(active?.RivalFactionId, "工业武装");

            int empDiscPct = Mathf.RoundToInt((float)(stCfg.EmployerTradePriceDelta * 100.0));
            int empRivalPct = Mathf.RoundToInt((float)(stCfg.EmployerRivalTradePriceDelta * 100.0));
            _employerOptionText.text =
                $"<b>交给雇主（{employerName}）</b>\n" +
                $"报酬：合法奖金 ¥{stCfg.EmployerCleanReward:N0} + 黑钱 ¥{stCfg.EmployerDirtyReward:N0}\n" +
                $"声望：{employerName} {stCfg.EmployerRepDelta:+#;-#;0} / {rivalName} {stCfg.EmployerRivalRepDelta:+#;-#;0}\n" +
                $"后续交易价格：{employerName} {FormatPriceDeltaZh(empDiscPct)} / {rivalName} {FormatPriceDeltaZh(empRivalPct)}";

            int rivalDiscPct = Mathf.RoundToInt((float)(stCfg.RivalTradePriceDelta * 100.0));
            int rivalEmpPct = Mathf.RoundToInt((float)(stCfg.RivalEmployerTradePriceDelta * 100.0));
            _rivalOptionText.text =
                $"<b>出售给敌对势力（{rivalName}）</b>\n" +
                $"报酬：合法奖金 ¥{stCfg.RivalCleanReward:N0} + 黑钱 ¥{stCfg.RivalDirtyReward:N0}\n" +
                $"声望：{rivalName} {stCfg.RivalRepDelta:+#;-#;0} / {employerName} {stCfg.RivalEmployerRepDelta:+#;-#;0}\n" +
                $"后续交易价格：{rivalName} {FormatPriceDeltaZh(rivalDiscPct)} / {employerName} {FormatPriceDeltaZh(rivalEmpPct)}";

            if (_deliverEmployerButton != null) _deliverEmployerButton.interactable = true;
            if (_sellRivalButton != null) _sellRivalButton.interactable = true;
        }

        private string ResolveFactionDisplayName(string factionId, string fallback)
        {
            if (_session != null && !string.IsNullOrWhiteSpace(factionId) &&
                _session.Factions.TryGetStanding(factionId, out var st) && !string.IsNullOrWhiteSpace(st.DisplayName))
            {
                return st.DisplayName;
            }
            return fallback;
        }

        private static bool IsShadowTrailContract(ActiveContractState active)
        {
            return active != null &&
                   (string.Equals(active.ContractId, ContractStateMachine.ShadowTrailContractId, StringComparison.Ordinal) ||
                    active.ShadowTrailStage != ShadowTrailStage.Available);
        }

        private static string FormatPriceDeltaZh(int pct)
        {
            if (pct < 0) return $"{pct}% 折扣";
            if (pct > 0) return $"+{pct}% 溢价";
            return "无变化";
        }

        private static string FormatShadowTrailStage(ShadowTrailStage stage)
        {
            switch (stage)
            {
                case ShadowTrailStage.Accepted: return "1/6 已接取任务";
                case ShadowTrailStage.Tailing: return "2/6 驾车尾随目标";
                case ShadowTrailStage.StealthInvestigate: return "3/6 隐蔽调查交易";
                case ShadowTrailStage.IntelAcquired: return "4/6 已获取情报";
                case ShadowTrailStage.ChoicePending: return "5/6 选择交付对象";
                case ShadowTrailStage.Extracting: return "6/6 撤离交付结算";
                case ShadowTrailStage.Completed: return "已完成结算";
                case ShadowTrailStage.Aborted: return "已中途放弃";
                case ShadowTrailStage.Failed: return "追踪失败";
                default: return "可接取";
            }
        }

        private static string FormatShadowTrailChoice(ShadowTrailDeliveryChoice choice)
        {
            switch (choice)
            {
                case ShadowTrailDeliveryChoice.DeliverToEmployer: return "交给雇主（稳健折扣）";
                case ShadowTrailDeliveryChoice.SellToRival: return "出售给敌对势力（高黑钱）";
                default: return "待获取情报后抉择";
            }
        }

        private static string FormatGarageHeistStage(GarageHeistStage stage)
        {
            switch (stage)
            {
                case GarageHeistStage.PowerSabotage: return "1/4 断电/干扰安保";
                case GarageHeistStage.BreachRollerDoor: return "2/4 破拆车库卷帘门";
                case GarageHeistStage.BreakoutRoadblock: return "3/4 冲破警方路障";
                case GarageHeistStage.SafehouseDelivery: return "4/4 安全屋交车结算";
                case GarageHeistStage.Completed: return "已完成交车结算";
                case GarageHeistStage.Aborted: return "已中途放弃";
                case GarageHeistStage.Failed: return "目标载具损毁/失败";
                default: return "准备中";
            }
        }

        private static string FormatStage(ContractStage stage)
        {
            switch (stage)
            {
                case ContractStage.Preparation: return "准备/踩点";
                case ContractStage.Execution: return "现场执行";
                case ContractStage.Escape: return "逃逸撤离";
                case ContractStage.Settlement: return "结算销赃";
                case ContractStage.Completed: return "已完成";
                case ContractStage.Aborted: return "已中止";
                case ContractStage.Failed: return "已失败";
                default: return "空闲";
            }
        }

        private static string FormatApproach(ContractApproach approach)
        {
            switch (approach)
            {
                case ContractApproach.Stealth: return "潜入低警报";
                case ContractApproach.Assault: return "强攻高收益";
                default: return "待选择";
            }
        }

        private static string FormatContractError(string code, string fallback)
        {
            switch (code)
            {
                case ContractErrors.ActiveContractAlreadyRunning: return "已有进行中的合约，须先完成或中止";
                case ContractErrors.InsufficientReputation: return "对应势力声望不足，尚未解锁";
                case ContractErrors.VehicleNotDrivable: return "所选涉案载具处于损毁或扣押状态，无法出勤";
                case LedgerErrors.InsufficientFunds: return "所选账户合法余额不足以支付保证金";
                case LedgerErrors.DirtyMoneyForbidden: return "未清洗黑钱禁止用于合约保证金";
                default: return string.IsNullOrEmpty(fallback) ? code : fallback;
            }
        }
    }
}
