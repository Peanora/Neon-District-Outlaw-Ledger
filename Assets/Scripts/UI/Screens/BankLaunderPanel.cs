using System;
using System.Collections.Generic;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Models;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public readonly struct LaunderQuote
    {
        public readonly string ChannelId;
        public readonly string ChannelName;
        public readonly long GrossAmount;
        public readonly int WantedLevel;
        public readonly double EffectiveFeeRate;
        public readonly long EstimatedFee;
        public readonly long EstimatedNet;
        public readonly AccountType TargetAccount;
        public readonly int BaseCooldownSeconds;
        public readonly float CooldownRemainingSeconds;
        public readonly bool IsFactionUnlocked;
        public readonly CityAlertLevel AlertLevel;
        public readonly string AlertDisplayName;
        public readonly double AlertFeeSurcharge;

        public LaunderQuote(
            string channelId,
            string channelName,
            long grossAmount,
            int wantedLevel,
            double effectiveFeeRate,
            long estimatedFee,
            long estimatedNet,
            AccountType targetAccount,
            int baseCooldownSeconds,
            float cooldownRemainingSeconds,
            bool isFactionUnlocked,
            CityAlertLevel alertLevel = CityAlertLevel.Low,
            string alertDisplayName = "低警戒",
            double alertFeeSurcharge = 0.0)
        {
            ChannelId = channelId;
            ChannelName = channelName;
            GrossAmount = grossAmount;
            WantedLevel = wantedLevel;
            EffectiveFeeRate = effectiveFeeRate;
            EstimatedFee = estimatedFee;
            EstimatedNet = estimatedNet;
            TargetAccount = targetAccount;
            BaseCooldownSeconds = baseCooldownSeconds;
            CooldownRemainingSeconds = cooldownRemainingSeconds;
            IsFactionUnlocked = isFactionUnlocked;
            AlertLevel = alertLevel;
            AlertDisplayName = string.IsNullOrWhiteSpace(alertDisplayName) ? "低警戒" : alertDisplayName;
            AlertFeeSurcharge = alertFeeSurcharge;
        }
    }

    public sealed class BankLaunderPanel : MonoBehaviour, IUiScreenPanel
    {
        private sealed class ChannelRowView
        {
            public string ChannelId;
            public Button SelectButton;
            public Text DescText;
        }

        public const int DefaultPageSize = 6;

        private readonly List<ChannelRowView> _channelRows = new List<ChannelRowView>();
        private readonly Dictionary<string, float> _channelReadyUnscaledTime = new Dictionary<string, float>(StringComparer.Ordinal);

        private GameDomainSession _session;
        private UiStateMachineController _uiController;
        private Transform _channelsRoot;
        private Text _accountsText;
        private Text _alertTaxBannerText;
        private Text _tradePriceModifierBannerText;
        private Text _transferAmountText;
        private Text _launderQuoteText;
        private Text _ledgerBodyText;
        private Text _pageIndicatorText;
        private Text _statusText;
        private Button _depositBtn;
        private Button _withdrawBtn;
        private Button _submitLaunderBtn;
        private Button _prevPageBtn;
        private Button _nextPageBtn;
        private bool _built;

        private string _lastRequestSignature = string.Empty;
        private string _lastRequestKey = string.Empty;
        private float _lastRequestTime = -10f;
        private int _requestSeq;

        public UiScreenState ScreenState => UiScreenState.SafehouseTerminal;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;

        public long SelectedTransferAmount { get; private set; } = 1000;
        public long SelectedLaunderAmount { get; private set; } = 1000;
        public string SelectedChannelId { get; private set; } = "safehouse_terminal";
        public int CurrentPage { get; private set; }
        public int PageSize => DefaultPageSize;
        public int TotalPages { get; private set; } = 1;

        public string StatusMessage => _statusText != null ? _statusText.text : string.Empty;
        public string DisplayedAlertTaxNotice => _alertTaxBannerText != null ? _alertTaxBannerText.text : string.Empty;
        public string DisplayedTradePriceModifierSummary => _tradePriceModifierBannerText != null ? _tradePriceModifierBannerText.text : string.Empty;
        public string DisplayedQuoteText => _launderQuoteText != null ? _launderQuoteText.text : string.Empty;
        public string DisplayedLedgerPageText => _ledgerBodyText != null ? _ledgerBodyText.text : string.Empty;
        public string DisplayedPageIndicator => _pageIndicatorText != null ? _pageIndicatorText.text : string.Empty;
        public bool LastOperationWasReplay { get; private set; }

        public Button DepositToBankButton => _depositBtn;
        public Button WithdrawToCashButton => _withdrawBtn;
        public Button SubmitLaunderButton => _submitLaunderBtn;
        public Button PrevPageButton => _prevPageBtn;
        public Button NextPageButton => _nextPageBtn;

        public event Action<LedgerResult> OnTransferCompleted;
        public event Action<LedgerResult> OnLaunderCompleted;

        public void Initialize(Transform parent, GameDomainSession session, UiStateMachineController uiController = null)
        {
            _session = session;
            _uiController = uiController;

            if (_session != null && _session.Catalog?.Data?.LaunderChannels != null && _session.Catalog.Data.LaunderChannels.Count > 0)
            {
                SelectedChannelId = _session.Catalog.Data.LaunderChannels[0].Id;
            }

            if (!_built)
            {
                BuildUi(parent);
                _built = true;
            }

            RebuildChannelRows();
            Refresh();
        }

        public void BindSession(GameDomainSession session)
        {
            _session = session;
            CurrentPage = 0;
            if (_built)
            {
                RebuildChannelRows();
                Refresh();
            }
        }

        public void SetTransferAmount(long amount)
        {
            SelectedTransferAmount = Math.Max(100, amount);
            Refresh();
        }

        public void SetLaunderAmount(long amount)
        {
            SelectedLaunderAmount = Math.Max(100, amount);
            Refresh();
        }

        public void SelectChannel(string channelId)
        {
            if (string.IsNullOrWhiteSpace(channelId)) return;
            SelectedChannelId = channelId;
            Refresh();
        }

        public Button GetChannelSelectButton(string channelId)
        {
            for (int i = 0; i < _channelRows.Count; i++)
            {
                if (string.Equals(_channelRows[i].ChannelId, channelId, StringComparison.Ordinal))
                {
                    return _channelRows[i].SelectButton;
                }
            }
            return null;
        }

        public float GetChannelCooldownRemaining(string channelId)
        {
            if (string.IsNullOrEmpty(channelId)) return 0f;
            if (_channelReadyUnscaledTime.TryGetValue(channelId, out float readyAt))
            {
                return Mathf.Max(0f, readyAt - Time.unscaledTime);
            }
            return 0f;
        }

        public void ResetChannelCooldownsForTesting()
        {
            _channelReadyUnscaledTime.Clear();
            Refresh();
        }

        public IReadOnlyList<TradePriceModifierState> GetFactionTradePriceModifiers()
        {
            var list = new List<TradePriceModifierState>();
            if (_session == null || _session.Catalog?.Data?.Factions == null) return list;

            var factions = _session.Catalog.Data.Factions;
            for (int i = 0; i < factions.Count; i++)
            {
                string fid = factions[i].Id;
                string name = factions[i].DisplayName;
                int rep = 0;
                double baseMult = 1.0;
                if (_session.Factions.TryGetStanding(fid, out var st))
                {
                    name = st.DisplayName;
                    rep = st.Reputation;
                    baseMult = st.BlackMarketPriceMultiplier;
                }
                double delta = _session.TradePrices != null ? _session.TradePrices.GetModifierDelta(fid) : 0.0;
                double eff = _session.TradePrices != null ? _session.TradePrices.GetEffectiveMultiplier(fid) : baseMult;
                list.Add(new TradePriceModifierState(fid, name, rep, baseMult, delta, eff));
            }
            return list;
        }

        public LaunderQuote GetCurrentLaunderQuote()
        {
            if (_session == null || !_session.Catalog.TryGetLaunderChannel(SelectedChannelId, out var ch))
            {
                return default;
            }

            int wanted = _session.Combat.WantedLevel;
            long gross = Math.Max(0, SelectedLaunderAmount);
            var alertState = _session.GetCityAlertState();
            CityAlertLevel alertLevel = alertState != null ? alertState.Level : CityAlertLevel.Low;
            string alertName = alertState != null && !string.IsNullOrWhiteSpace(alertState.DisplayName)
                ? alertState.DisplayName
                : FormatAlertLevel(alertLevel);
            double alertSurcharge = alertState != null ? alertState.BlackMarketFeeSurcharge : 0.0;
            double effRate = _session.GetEffectiveBlackMarketFeeRate(ch.Id);
            long fee = gross > 0 ? _session.Ledger.CalculateLaunderFee(gross, wanted, ch.Id, alertSurcharge) : 0;
            long net = Math.Max(0, gross - fee);
            float cdRem = GetChannelCooldownRemaining(ch.Id);
            bool unlocked = IsChannelFactionUnlocked(ch);

            return new LaunderQuote(
                ch.Id,
                ch.DisplayName,
                gross,
                wanted,
                effRate,
                fee,
                net,
                ch.TargetAccount,
                ch.CooldownSeconds,
                cdRem,
                unlocked,
                alertLevel,
                alertName,
                alertSurcharge);
        }

        public LedgerResult DepositCashToBank(long? overrideAmount = null, string idempotencyKey = null)
        {
            if (_session == null)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Session not bound.");
            }

            long amt = overrideAmount ?? SelectedTransferAmount;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"atm_dep:{amt}:{_session.Ledger.Cash}")
                : idempotencyKey;

            var res = _session.Ledger.Transfer(AccountType.Cash, AccountType.Bank, amt, TransactionPurpose.AtmDeposit, key, "安全屋 ATM 现金存入银行");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                SetStatus($"已将现金 ¥{amt:N0} 存入合法银行账户。", ChineseUiStyleFactory.AccentEmerald);
                CurrentPage = 0;
                OnTransferCompleted?.Invoke(res);
            }
            else
            {
                SetStatus($"存入失败：{FormatLedgerError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public LedgerResult WithdrawBankToCash(long? overrideAmount = null, string idempotencyKey = null)
        {
            if (_session == null)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Session not bound.");
            }

            long amt = overrideAmount ?? SelectedTransferAmount;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"atm_wd:{amt}:{_session.Ledger.Bank}")
                : idempotencyKey;

            var res = _session.Ledger.Transfer(AccountType.Bank, AccountType.Cash, amt, TransactionPurpose.AtmWithdraw, key, "安全屋 ATM 银行提取现金");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                SetStatus($"已从合法银行账户提取现金 ¥{amt:N0}。", ChineseUiStyleFactory.AccentEmerald);
                CurrentPage = 0;
                OnTransferCompleted?.Invoke(res);
            }
            else
            {
                SetStatus($"取现失败：{FormatLedgerError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public LedgerResult SubmitLaunder(long? overrideAmount = null, string idempotencyKey = null)
        {
            if (_session == null || !_session.Catalog.TryGetLaunderChannel(SelectedChannelId, out var ch))
            {
                SetStatus("未选择有效洗钱渠道。", ChineseUiStyleFactory.AccentCrimson);
                return LedgerResult.Failure(LedgerErrors.InvalidChannel, "Invalid channel.");
            }

            if (!IsChannelFactionUnlocked(ch))
            {
                SetStatus($"[{ch.DisplayName}] 需先提升对应势力声望至 ≥{ch.MinReputation}。", ChineseUiStyleFactory.AccentCrimson);
                return LedgerResult.Failure("INSUFFICIENT_REPUTATION", "Faction reputation too low for channel.");
            }

            float cdRem = GetChannelCooldownRemaining(ch.Id);
            if (cdRem > 0.01f)
            {
                SetStatus($"[{ch.DisplayName}] 通道冷却中，剩余 {cdRem:F1}s。", ChineseUiStyleFactory.AccentAmber);
                return LedgerResult.Failure("CHANNEL_COOLDOWN", "Channel is on cooldown.");
            }

            long amt = overrideAmount ?? SelectedLaunderAmount;
            if (amt < ch.MinAmount || amt > ch.MaxAmount)
            {
                SetStatus($"单笔洗钱金额须在 ¥{ch.MinAmount:N0} ~ ¥{ch.MaxAmount:N0} 之间。", ChineseUiStyleFactory.AccentAmber);
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Amount out of channel bounds.");
            }

            int wanted = _session.Combat.WantedLevel;
            var alertState = _session.GetCityAlertState();
            CityAlertLevel alertLevel = alertState != null ? alertState.Level : CityAlertLevel.Low;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"launder:{ch.Id}:{amt}:{wanted}:{alertLevel}:{_session.Ledger.Dirty}")
                : idempotencyKey;

            var res = _session.LaunderDirtyMoney(amt, wanted, ch.Id, key, $"通过 {ch.DisplayName} 洗钱结算");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                if (!res.IsIdempotentReplay && ch.CooldownSeconds > 0)
                {
                    _channelReadyUnscaledTime[ch.Id] = Time.unscaledTime + ch.CooldownSeconds;
                }
                string targetZh = ch.TargetAccount == AccountType.Bank ? "合法银行" : "随身现金";
                SetStatus(
                    $"洗钱完成：黑钱 ¥{res.Transaction.Amount:N0} → 手续费 ¥{res.Transaction.FeeAmount:N0} → 净入账 {targetZh} ¥{res.Transaction.NetAmount:N0}",
                    ChineseUiStyleFactory.AccentEmerald);
                CurrentPage = 0;
                OnLaunderCompleted?.Invoke(res);
            }
            else
            {
                SetStatus($"洗钱失败：{FormatLedgerError(res.ErrorCode, res.ErrorMessage)}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public void PrevPage()
        {
            if (CurrentPage > 0)
            {
                CurrentPage--;
                Refresh();
            }
        }

        public void NextPage()
        {
            if (CurrentPage + 1 < TotalPages)
            {
                CurrentPage++;
                Refresh();
            }
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (visible) Refresh();
        }

        private void Update()
        {
            if (!_built || !gameObject.activeInHierarchy || _session == null) return;
            if (_channelReadyUnscaledTime.Count > 0)
            {
                RefreshQuoteDisplay();
            }
        }

        public void Refresh()
        {
            if (!_built || _session == null) return;

            var acc = _session.Ledger.GetSnapshot();
            _accountsText.text =
                $"现金 ¥{acc.Cash:N0}   |   合法银行 ¥{acc.Bank:N0}   |   未清洗黑钱 ¥{acc.Dirty:N0}   |   托管保证金 ¥{acc.Escrow:N0}   |   总资产 ¥{acc.TotalAssets:N0}";

            RefreshAlertTaxBanner();
            RefreshTradePriceModifierBanner();

            _transferAmountText.text = $"当前互转金额：¥{SelectedTransferAmount:N0}";
            _depositBtn.interactable = acc.Cash >= SelectedTransferAmount;
            _withdrawBtn.interactable = acc.Bank >= SelectedTransferAmount;

            for (int i = 0; i < _channelRows.Count; i++)
            {
                var row = _channelRows[i];
                if (!_session.Catalog.TryGetLaunderChannel(row.ChannelId, out var ch)) continue;
                bool selected = string.Equals(SelectedChannelId, ch.Id, StringComparison.Ordinal);
                ChineseUiStyleFactory.UpdateToggleVisual(row.SelectButton, selected);

                bool unlocked = IsChannelFactionUnlocked(ch);
                float cd = GetChannelCooldownRemaining(ch.Id);
                string statusTag = !unlocked ? "<color=#EF4444>[声望未解锁]</color>"
                    : (cd > 0.01f ? $"<color=#F59E0B>[冷却 {cd:F0}s]</color>" : "<color=#10B981>[就绪]</color>");
                string targetZh = ch.TargetAccount == AccountType.Bank ? "银行" : "现金";

                row.DescText.text =
                    $"<b>{ch.DisplayName}</b> {statusTag}  → 入账{targetZh}\n" +
                    $"基础费率 {ch.BaseFeeRate * 100.0:F0}% (+{ch.WantedSurchargePerStar * 100.0:F0}%/星, 上限 {ch.MaxFeeRate * 100.0:F0}%)  |  冷却 {ch.CooldownSeconds}s";
            }

            RefreshQuoteDisplay();
            RefreshLedgerPage();
        }

        private void RefreshAlertTaxBanner()
        {
            if (_alertTaxBannerText == null || _session == null) return;
            var alert = _session.GetCityAlertState();
            CityAlertLevel level = alert != null ? alert.Level : CityAlertLevel.Low;
            string alertName = alert != null && !string.IsNullOrWhiteSpace(alert.DisplayName)
                ? alert.DisplayName
                : FormatAlertLevel(level);
            double surchargePct = (alert != null ? alert.BlackMarketFeeSurcharge : 0.0) * 100.0;
            int crimeScore = alert != null ? alert.RecentCrimeScore : 0;
            int peakWanted = alert != null ? alert.PeakWantedLevel : 0;

            if (surchargePct > 0.01)
            {
                _alertTaxBannerText.text =
                    $"街区警戒：【{alertName}】 | 黑市动态税率上浮 +{surchargePct:F0}%（原因：近期犯罪热度 {crimeScore} / 通缉峰值 ★{peakWanted}，警方严查地下资金通道）";
                _alertTaxBannerText.color = level == CityAlertLevel.Lockdown
                    ? ChineseUiStyleFactory.AccentCrimson
                    : ChineseUiStyleFactory.AccentAmber;
            }
            else
            {
                _alertTaxBannerText.text =
                    $"街区警戒：【{alertName}】 | 黑市动态税率附加 +0%（当前街区治安平稳，按渠道基础费率与通缉星级计费）";
                _alertTaxBannerText.color = ChineseUiStyleFactory.AccentEmerald;
            }
        }

        private void RefreshTradePriceModifierBanner()
        {
            if (_tradePriceModifierBannerText == null || _session == null) return;
            var mods = GetFactionTradePriceModifiers();
            if (mods.Count == 0)
            {
                _tradePriceModifierBannerText.text = "势力交易价格倍率：平价 1.00x";
                _tradePriceModifierBannerText.color = ChineseUiStyleFactory.TextSecondary;
                return;
            }

            var sb = new StringBuilder("势力交易价格倍率：");
            bool anyMarkup = false;
            bool anyDiscount = false;
            for (int i = 0; i < mods.Count; i++)
            {
                if (i > 0) sb.Append("  |  ");
                sb.Append(mods[i].FormatCompactZh());
                if (mods[i].IsMarkup) anyMarkup = true;
                if (mods[i].IsDiscount) anyDiscount = true;
            }

            _tradePriceModifierBannerText.text = sb.ToString();
            _tradePriceModifierBannerText.color = anyMarkup
                ? ChineseUiStyleFactory.AccentAmber
                : (anyDiscount ? ChineseUiStyleFactory.AccentEmerald : ChineseUiStyleFactory.AccentCyan);
        }

        private void RefreshQuoteDisplay()
        {
            var q = GetCurrentLaunderQuote();
            var acc = _session.Ledger.GetSnapshot();
            string targetZh = q.TargetAccount == AccountType.Bank ? "合法银行" : "随身现金";
            string cdStr = q.CooldownRemainingSeconds > 0.01f ? $"冷却中 ({q.CooldownRemainingSeconds:F1}s)" : $"就绪 (单次冷却 {q.BaseCooldownSeconds}s)";
            string alertPart = q.AlertFeeSurcharge > 0.0001
                ? $"  |  警戒【{q.AlertDisplayName}】附加 +{q.AlertFeeSurcharge * 100.0:F0}%"
                : $"  |  警戒【{q.AlertDisplayName}】(+0%)";

            _launderQuoteText.text =
                $"<b>洗钱试算 [{q.ChannelName}]</b>  |  当前通缉：★{q.WantedLevel}{alertPart}\n" +
                $"转换黑钱 ¥{q.GrossAmount:N0}  |  实时费率 {q.EffectiveFeeRate * 100.0:F1}%  |  手续费 ¥{q.EstimatedFee:N0}  |  预计净入账 {targetZh} ¥{q.EstimatedNet:N0}\n" +
                $"通道状态：{cdStr}";

            _submitLaunderBtn.interactable = q.IsFactionUnlocked
                && q.CooldownRemainingSeconds <= 0.01f
                && q.GrossAmount > 0
                && acc.Dirty >= q.GrossAmount;
        }

        private void RefreshLedgerPage()
        {
            var txs = _session.Ledger.Transactions;
            int total = txs.Count;
            TotalPages = Math.Max(1, (total + DefaultPageSize - 1) / DefaultPageSize);
            CurrentPage = Mathf.Clamp(CurrentPage, 0, TotalPages - 1);

            _pageIndicatorText.text = $"第 {CurrentPage + 1} / {TotalPages} 页  (共 {total} 笔原子流水)";
            _prevPageBtn.interactable = CurrentPage > 0;
            _nextPageBtn.interactable = CurrentPage + 1 < TotalPages;

            if (total == 0)
            {
                _ledgerBodyText.text = "暂无交易流水记录。";
                return;
            }

            var sb = new StringBuilder();
            int startNewestIdx = total - 1 - (CurrentPage * DefaultPageSize);
            int endNewestIdx = Math.Max(0, startNewestIdx - DefaultPageSize + 1);

            for (int idx = startNewestIdx; idx >= endNewestIdx; idx--)
            {
                var tx = txs[idx];
                string feePart = tx.FeeAmount > 0 ? $" (费¥{tx.FeeAmount:N0}/净¥{tx.NetAmount:N0})" : string.Empty;
                string notePart = !string.IsNullOrWhiteSpace(tx.Note) ? $" · {tx.Note}" : string.Empty;
                sb.AppendLine(
                    $"#{tx.SequenceNumber:D3} [{FormatTxType(tx.Type)}·{FormatPurpose(tx.Purpose)}] ¥{tx.Amount:N0}{feePart}{notePart}  |  余:现¥{tx.CashAfter:N0} 银¥{tx.BankAfter:N0} 黑¥{tx.DirtyAfter:N0}");
            }

            _ledgerBodyText.text = sb.ToString().TrimEnd();
        }

        private void BuildUi(Transform parent)
        {
            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var backdrop = ChineseUiStyleFactory.CreatePanel("BankBackdrop", transform, new Color(0.02f, 0.04f, 0.08f, 0.86f));
            ChineseUiStyleFactory.StretchFull(backdrop);

            var modal = ChineseUiStyleFactory.CreatePanel("BankModal", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            modal.anchorMin = new Vector2(0.05f, 0.05f);
            modal.anchorMax = new Vector2(0.95f, 0.95f);
            modal.offsetMin = Vector2.zero;
            modal.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddPanelLayout(modal.gameObject, 20, 12f);

            var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            header.transform.SetParent(modal, false);
            header.AddComponent<LayoutElement>().minHeight = 40f;
            var hl = header.GetComponent<HorizontalLayoutGroup>();
            hl.spacing = 12f;
            hl.childControlWidth = true;
            hl.childControlHeight = true;
            hl.childForceExpandWidth = true;

            var title = ChineseUiStyleFactory.CreateText("Title", header.transform, "安全屋财务与洗钱终端  //  ATM 互转 · 黑钱折算 · 原子流水账本", 22, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var closeBtn = ChineseUiStyleFactory.CreateButton("Btn_CloseBank", header.transform, "返回游戏 (ESC)", () => _uiController?.TransitionTo(UiScreenState.GameplayHud), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            closeBtn.GetComponent<LayoutElement>().preferredWidth = 175f;

            _accountsText = ChineseUiStyleFactory.CreateText("Accounts", modal, string.Empty, 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            _accountsText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _alertTaxBannerText = ChineseUiStyleFactory.CreateText("AlertTaxBanner", modal, string.Empty, 16, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleLeft, FontStyle.Bold);
            _alertTaxBannerText.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            _tradePriceModifierBannerText = ChineseUiStyleFactory.CreateText("TradePriceModifierBanner", modal, string.Empty, 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            _tradePriceModifierBannerText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            var body = new GameObject("Body", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            body.transform.SetParent(modal, false);
            body.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var bl = body.GetComponent<HorizontalLayoutGroup>();
            bl.spacing = 16f;
            bl.childControlWidth = true;
            bl.childControlHeight = true;
            bl.childForceExpandWidth = false;
            bl.childForceExpandHeight = true;

            // Left: ATM + Launder Channels
            var leftCol = ChineseUiStyleFactory.CreatePanel("BankOperationsCol", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(leftCol, 0.52f);

            var atmTitle = ChineseUiStyleFactory.CreateText("AtmTitle", leftCol, "一、ATM 现金与银行余额互转", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            atmTitle.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            _transferAmountText = ChineseUiStyleFactory.CreateText("TransferAmount", leftCol, "当前互转金额：¥1,000", 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _transferAmountText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            var atmPresetRow = new GameObject("AtmPresets", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            atmPresetRow.transform.SetParent(leftCol, false);
            atmPresetRow.AddComponent<LayoutElement>().minHeight = 32f;
            var ap = atmPresetRow.GetComponent<HorizontalLayoutGroup>();
            ap.spacing = 8f;
            ap.childControlWidth = true;
            ap.childControlHeight = true;
            ap.childForceExpandWidth = true;
            ChineseUiStyleFactory.CreateButton("Btn_Atm500", atmPresetRow.transform, "¥500", () => SetTransferAmount(500), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
            ChineseUiStyleFactory.CreateButton("Btn_Atm1000", atmPresetRow.transform, "¥1,000", () => SetTransferAmount(1000), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
            ChineseUiStyleFactory.CreateButton("Btn_Atm5000", atmPresetRow.transform, "¥5,000", () => SetTransferAmount(5000), ChineseUiStyleFactory.ButtonNormal, 13, 30f);

            var atmActionRow = new GameObject("AtmActions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            atmActionRow.transform.SetParent(leftCol, false);
            atmActionRow.AddComponent<LayoutElement>().minHeight = 36f;
            var aa = atmActionRow.GetComponent<HorizontalLayoutGroup>();
            aa.spacing = 10f;
            aa.childControlWidth = true;
            aa.childControlHeight = true;
            aa.childForceExpandWidth = true;
            _depositBtn = ChineseUiStyleFactory.CreateButton("Btn_DepositCashToBank", atmActionRow.transform, "现金存入银行", () => DepositCashToBank(), ChineseUiStyleFactory.ButtonAccent, 14, 34f);
            _withdrawBtn = ChineseUiStyleFactory.CreateButton("Btn_WithdrawBankToCash", atmActionRow.transform, "银行提取现金", () => WithdrawBankToCash(), ChineseUiStyleFactory.ButtonNormal, 14, 34f);

            var launderTitle = ChineseUiStyleFactory.CreateText("LaunderTitle", leftCol, "二、黑钱洗钱渠道与实时费率试算", 16, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            launderTitle.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var chList = new GameObject("ChannelList", typeof(RectTransform));
            chList.transform.SetParent(leftCol, false);
            ChineseUiStyleFactory.AddPanelLayout(chList, 0, 6f);
            _channelsRoot = chList.transform;

            var launderPresets = new GameObject("LaunderPresets", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            launderPresets.transform.SetParent(leftCol, false);
            launderPresets.AddComponent<LayoutElement>().minHeight = 32f;
            var lp = launderPresets.GetComponent<HorizontalLayoutGroup>();
            lp.spacing = 8f;
            lp.childControlWidth = true;
            lp.childControlHeight = true;
            lp.childForceExpandWidth = true;
            ChineseUiStyleFactory.CreateButton("Btn_Launder1000", launderPresets.transform, "洗 ¥1,000", () => SetLaunderAmount(1000), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
            ChineseUiStyleFactory.CreateButton("Btn_Launder5000", launderPresets.transform, "洗 ¥5,000", () => SetLaunderAmount(5000), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
            ChineseUiStyleFactory.CreateButton("Btn_LaunderAll", launderPresets.transform, "全部黑钱", () =>
            {
                if (_session != null && _session.Ledger.Dirty > 0) SetLaunderAmount(_session.Ledger.Dirty);
            }, ChineseUiStyleFactory.ButtonNormal, 13, 30f);

            _launderQuoteText = ChineseUiStyleFactory.CreateText("LaunderQuote", leftCol, string.Empty, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            _launderQuoteText.gameObject.AddComponent<LayoutElement>().minHeight = 58f;

            _submitLaunderBtn = ChineseUiStyleFactory.CreateButton("Btn_SubmitLaunder", leftCol, "提交洗钱转换", () => SubmitLaunder(), ChineseUiStyleFactory.ButtonAccent, 15, 38f);

            // Right: Paginated Atomic Transaction Ledger
            var rightCol = ChineseUiStyleFactory.CreatePanel("LedgerHistoryCol", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(rightCol, 0.48f);

            var ledgerTitle = ChineseUiStyleFactory.CreateText("LedgerTitle", rightCol, "原子交易流水明细（最新优先）", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            ledgerTitle.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var ledgerBox = ChineseUiStyleFactory.CreatePanel("LedgerBox", rightCol, new Color(0.05f, 0.08f, 0.14f, 0.94f), ChineseUiStyleFactory.BorderSubtle);
            ledgerBox.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            ChineseUiStyleFactory.AddPanelLayout(ledgerBox.gameObject, 12, 6f);

            _ledgerBodyText = ChineseUiStyleFactory.CreateText("LedgerBody", ledgerBox, "暂无交易流水记录。", 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.UpperLeft);
            _ledgerBodyText.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            var pagerRow = new GameObject("PagerRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pagerRow.transform.SetParent(rightCol, false);
            pagerRow.AddComponent<LayoutElement>().minHeight = 36f;
            var pr = pagerRow.GetComponent<HorizontalLayoutGroup>();
            pr.spacing = 10f;
            pr.childControlWidth = true;
            pr.childControlHeight = true;
            pr.childForceExpandWidth = true;

            _prevPageBtn = ChineseUiStyleFactory.CreateButton("Btn_LedgerPrev", pagerRow.transform, "上一页", PrevPage, ChineseUiStyleFactory.ButtonNormal, 14, 34f);
            _pageIndicatorText = ChineseUiStyleFactory.CreateText("PageIndicator", pagerRow.transform, "第 1 / 1 页", 16, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleCenter);
            _nextPageBtn = ChineseUiStyleFactory.CreateButton("Btn_LedgerNext", pagerRow.transform, "下一页", NextPage, ChineseUiStyleFactory.ButtonNormal, 14, 34f);

            _statusText = ChineseUiStyleFactory.CreateText("BankStatus", modal, "通缉星级越高，洗钱通道附加手续费越高；所有流水均记入复式总账。", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;
        }

        private void RebuildChannelRows()
        {
            if (_channelsRoot == null) return;
            for (int i = _channelsRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_channelsRoot.GetChild(i).gameObject);
            }
            _channelRows.Clear();

            if (_session == null || _session.Catalog?.Data?.LaunderChannels == null) return;

            var channels = _session.Catalog.Data.LaunderChannels;
            for (int i = 0; i < channels.Count; i++)
            {
                string cid = channels[i].Id;
                var card = ChineseUiStyleFactory.CreatePanel($"Channel_{cid}", _channelsRoot, new Color(0.08f, 0.12f, 0.20f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 56f;
                var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hl.padding = new RectOffset(10, 10, 6, 6);
                hl.spacing = 8f;
                hl.childControlWidth = true;
                hl.childControlHeight = true;
                hl.childForceExpandWidth = true;

                var desc = ChineseUiStyleFactory.CreateText("Desc", card, channels[i].DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
                desc.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                var btn = ChineseUiStyleFactory.CreateButton($"Btn_Channel_{cid}", card, "选择", () => SelectChannel(cid), ChineseUiStyleFactory.ButtonNormal, 13, 30f);
                btn.GetComponent<LayoutElement>().preferredWidth = 72f;

                _channelRows.Add(new ChannelRowView { ChannelId = cid, SelectButton = btn, DescText = desc });
            }
        }

        private bool IsChannelFactionUnlocked(LaunderChannelConfig ch)
        {
            if (ch == null || string.IsNullOrEmpty(ch.RequiredFactionId) || _session == null) return true;
            return _session.Factions.TryGetStanding(ch.RequiredFactionId, out var st) && st.Reputation >= ch.MinReputation;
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
            _lastRequestKey = $"ui_bank_{_requestSeq}_{signature}";
            return _lastRequestKey;
        }

        private void SetStatus(string msg, Color color)
        {
            if (_statusText == null) return;
            _statusText.text = msg ?? string.Empty;
            _statusText.color = color;
        }

        private static string FormatTxType(TransactionType type)
        {
            switch (type)
            {
                case TransactionType.Income: return "收入";
                case TransactionType.Expense: return "支出";
                case TransactionType.Transfer: return "互转";
                case TransactionType.EscrowLock: return "托管";
                case TransactionType.EscrowRefund: return "退还";
                case TransactionType.EscrowForfeit: return "没收";
                case TransactionType.Launder: return "洗钱";
                default: return type.ToString();
            }
        }

        private static string FormatPurpose(TransactionPurpose purpose)
        {
            switch (purpose)
            {
                case TransactionPurpose.ContractReward: return "合约赏金";
                case TransactionPurpose.ContractDeposit: return "合约保证金";
                case TransactionPurpose.ContractDepositRefund: return "保证金退还";
                case TransactionPurpose.ContractDepositForfeit: return "保证金没收";
                case TransactionPurpose.VehiclePurchase: return "购车";
                case TransactionPurpose.VehicleSale: return "售车";
                case TransactionPurpose.VehicleRepair: return "修车";
                case TransactionPurpose.VehicleImpoundRedeem: return "赎车";
                case TransactionPurpose.WeaponPurchase: return "购枪";
                case TransactionPurpose.AmmoPurchase: return "买弹药";
                case TransactionPurpose.ArmorPurchase: return "买护甲";
                case TransactionPurpose.AtmDeposit: return "ATM存入";
                case TransactionPurpose.AtmWithdraw: return "ATM取现";
                case TransactionPurpose.Launder: return "黑钱清洗";
                case TransactionPurpose.VehicleUpgrade: return "载具改装";
                case TransactionPurpose.VehicleInsurancePremium: return "车辆保费";
                case TransactionPurpose.VehicleInsuranceClaim: return "保险理赔";
                default: return "通用";
            }
        }

        private static string FormatAlertLevel(CityAlertLevel level)
        {
            switch (level)
            {
                case CityAlertLevel.Medium: return "中警戒";
                case CityAlertLevel.High: return "高警戒";
                case CityAlertLevel.Lockdown: return "戒严";
                default: return "低警戒";
            }
        }

        private static string FormatLedgerError(string code, string fallback)
        {
            switch (code)
            {
                case LedgerErrors.InsufficientFunds: return "账户余额不足";
                case LedgerErrors.DirtyMoneyForbidden: return "黑钱须先清洗后方可进入合法账户";
                case LedgerErrors.InvalidAmount: return "交易金额无效";
                default: return string.IsNullOrEmpty(fallback) ? code : fallback;
            }
        }
    }
}
