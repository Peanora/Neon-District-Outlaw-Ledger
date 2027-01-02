using System;
using System.Collections.Generic;
using NeonDistrict.Core;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class ArmoryLoadoutPanel : MonoBehaviour, IUiScreenPanel
    {
        private sealed class FactionRowView
        {
            public string FactionId;
            public Button SelectButton;
            public Text InfoText;
        }

        private sealed class WeaponRowView
        {
            public string WeaponId;
            public Text TitleText;
            public Text StatsText;
            public Button BuyButton;
            public Button EquipButton;
            public Button BuyAmmoButton;
        }

        private sealed class ArmorRowView
        {
            public string ArmorId;
            public Text TitleText;
            public Text PriceText;
            public Button BuyButton;
        }

        private readonly List<FactionRowView> _factionRows = new List<FactionRowView>();
        private readonly List<WeaponRowView> _weaponRows = new List<WeaponRowView>();
        private readonly List<ArmorRowView> _armorRows = new List<ArmorRowView>();

        private GameDomainSession _session;
        private UiStateMachineController _uiController;
        private Transform _factionsRoot;
        private Transform _weaponsRoot;
        private Transform _armorsRoot;
        private Text _headerSummaryText;
        private Text _alertRestrictionBannerText;
        private Text _tradePriceBannerText;
        private Text _statusText;
        private Button _payCashButton;
        private Button _payBankButton;
        private Button _payDirtyButton;
        private bool _built;

        private string _lastRequestSignature = string.Empty;
        private string _lastRequestKey = string.Empty;
        private float _lastRequestTime = -10f;
        private int _requestSeq;

        public UiScreenState ScreenState => UiScreenState.BlackMarketAndFactions;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;

        public string SelectedFactionId { get; private set; } = "street_guild";
        public AccountType SelectedPaymentAccount { get; private set; } = AccountType.Cash;
        public string StatusMessage => _statusText != null ? _statusText.text : string.Empty;
        public string DisplayedAlertRestrictionNotice => _alertRestrictionBannerText != null ? _alertRestrictionBannerText.text : string.Empty;
        public string DisplayedTradePriceModifierSummary => _tradePriceBannerText != null ? _tradePriceBannerText.text : string.Empty;
        public bool LastOperationWasReplay { get; private set; }

        public event Action<string> OnWeaponEquipped;
        public event Action<string, long> OnItemPurchased;

        public void Initialize(Transform parent, GameDomainSession session, UiStateMachineController uiController = null)
        {
            _session = session;
            _uiController = uiController;

            if (_session != null && _session.Catalog?.Data?.Factions != null && _session.Catalog.Data.Factions.Count > 0)
            {
                SelectedFactionId = _session.Catalog.Data.Factions[0].Id;
            }

            if (!_built)
            {
                BuildUi(parent);
                _built = true;
            }

            RebuildCatalogViews();
            Refresh();
        }

        public void BindSession(GameDomainSession session)
        {
            _session = session;
            if (_built)
            {
                RebuildCatalogViews();
                Refresh();
            }
        }

        public void SelectFaction(string factionId)
        {
            if (string.IsNullOrWhiteSpace(factionId)) return;
            SelectedFactionId = factionId;
            Refresh();
        }

        public void SetPaymentAccount(AccountType account)
        {
            if (account != AccountType.Cash && account != AccountType.Bank && account != AccountType.Dirty) return;
            SelectedPaymentAccount = account;
            Refresh();
        }

        public TradePriceModifierState GetCurrentTradePriceModifierState(string factionId = null)
        {
            string targetId = string.IsNullOrWhiteSpace(factionId) ? SelectedFactionId : factionId;
            if (_session == null || string.IsNullOrWhiteSpace(targetId))
            {
                return new TradePriceModifierState(targetId, targetId, 0, 1.0, 0.0, 1.0);
            }

            string displayName = targetId;
            int rep = 0;
            double baseMult = 1.0;
            if (_session.Factions.TryGetStanding(targetId, out var st))
            {
                displayName = st.DisplayName;
                rep = st.Reputation;
                baseMult = st.BlackMarketPriceMultiplier;
            }

            double delta = _session.TradePrices != null ? _session.TradePrices.GetModifierDelta(targetId) : 0.0;
            double eff = _session.TradePrices != null ? _session.TradePrices.GetEffectiveMultiplier(targetId) : baseMult;
            string reason = string.Empty;
            if (_session.TradePrices != null)
            {
                var mods = _session.TradePrices.GetAllModifiers();
                for (int i = 0; i < mods.Count; i++)
                {
                    if (string.Equals(mods[i].FactionId, targetId, StringComparison.Ordinal))
                    {
                        reason = mods[i].SourceReason;
                        break;
                    }
                }
            }

            return new TradePriceModifierState(targetId, displayName, rep, baseMult, delta, eff, reason);
        }

        public long GetAdjustedWeaponPrice(string weaponId)
        {
            if (_session == null || !_session.Catalog.TryGetWeapon(weaponId, out var cfg)) return 0;
            return _session.CalculateTradePrice(SelectedFactionId, cfg.Price);
        }

        public long GetAdjustedAmmoPrice(string weaponId)
        {
            if (_session == null || !_session.Catalog.TryGetWeapon(weaponId, out var cfg)) return 0;
            return _session.CalculateTradePrice(SelectedFactionId, cfg.AmmoPricePerMag);
        }

        public long GetAdjustedArmorPrice(string armorId)
        {
            if (_session == null || !_session.Catalog.TryGetArmorItem(armorId, out var cfg)) return 0;
            return _session.CalculateTradePrice(SelectedFactionId, cfg.Price);
        }

        public Button GetWeaponBuyButton(string weaponId) => FindWeaponRow(weaponId)?.BuyButton;
        public Button GetWeaponEquipButton(string weaponId) => FindWeaponRow(weaponId)?.EquipButton;
        public Button GetWeaponAmmoButton(string weaponId) => FindWeaponRow(weaponId)?.BuyAmmoButton;
        public Button GetArmorBuyButton(string armorId) => FindArmorRow(armorId)?.BuyButton;
        public string GetWeaponStatsDisplay(string weaponId) => FindWeaponRow(weaponId)?.StatsText?.text ?? string.Empty;
        public string GetWeaponTitleDisplay(string weaponId) => FindWeaponRow(weaponId)?.TitleText?.text ?? string.Empty;
        public string GetArmorPriceDisplay(string armorId) => FindArmorRow(armorId)?.PriceText?.text ?? string.Empty;
        public string GetArmorTitleDisplay(string armorId) => FindArmorRow(armorId)?.TitleText?.text ?? string.Empty;

        public LedgerResult PurchaseWeapon(string weaponId, string idempotencyKey = null)
        {
            if (_session == null || !_session.Catalog.TryGetWeapon(weaponId, out var cfg))
            {
                SetStatus("未知武器配置。", ChineseUiStyleFactory.AccentCrimson);
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Unknown weapon.");
            }

            if (TryFindWeaponSlot(weaponId, out _))
            {
                SetStatus($"[{cfg.DisplayName}] 已解锁，可直接切换配装。", ChineseUiStyleFactory.AccentAmber);
                return LedgerResult.Failure("ALREADY_OWNED", "Weapon already owned.");
            }

            if (_session.IsStoreEquipmentRestricted(weaponId))
            {
                string alertName = GetCurrentAlertDisplayName();
                SetStatus($"当前处于【{alertName}】，[{cfg.DisplayName}] 已被高警戒临时限购，无法购买。", ChineseUiStyleFactory.AccentCrimson);
                Refresh();
                return LedgerResult.Failure(GameDomainSession.StoreEquipmentRestrictedError, "High alert temporary restriction.");
            }

            long price = GetAdjustedWeaponPrice(weaponId);
            var priceState = GetCurrentTradePriceModifierState(SelectedFactionId);
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"buy_wpn:{weaponId}:{SelectedFactionId}:{SelectedPaymentAccount}")
                : idempotencyKey;

            var res = _session.Ledger.RecordExpense(
                SelectedPaymentAccount,
                price,
                TransactionPurpose.WeaponPurchase,
                key,
                $"黑市购枪 {cfg.DisplayName} [{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x/{priceState.FormatDeltaTagZh()}]");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                if (!res.IsIdempotentReplay)
                {
                    int initReserve = cfg.MagazineSize > 0 ? Math.Min(cfg.MagazineSize * 2, cfg.MaxReserveAmmo) : 0;
                    _session.Combat.EquipWeapon(cfg, cfg.MagazineSize, initReserve);
                }
                SetStatus($"已解锁武器 [{cfg.DisplayName}]，实付 ¥{price:N0}（{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x）。", ChineseUiStyleFactory.AccentEmerald);
                OnItemPurchased?.Invoke(weaponId, price);
            }
            else
            {
                SetStatus($"购买武器失败：{res.ErrorMessage}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public bool EquipWeapon(string weaponId)
        {
            if (_session == null) return false;
            bool ok = _session.Combat.SwitchWeaponById(weaponId);
            if (ok)
            {
                string name = _session.Combat.ActiveWeapon?.DisplayName ?? weaponId;
                SetStatus($"已切换主手配装至 [{name}]。", ChineseUiStyleFactory.AccentCyan);
                OnWeaponEquipped?.Invoke(weaponId);
            }
            else
            {
                SetStatus("请先购买解锁该武器后再装备。", ChineseUiStyleFactory.AccentAmber);
            }
            Refresh();
            return ok;
        }

        public LedgerResult PurchaseAmmoMagazine(string weaponId, string idempotencyKey = null)
        {
            if (_session == null || !_session.Catalog.TryGetWeapon(weaponId, out var cfg))
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Unknown weapon.");
            }
            if (!TryFindWeaponSlot(weaponId, out var slot) || slot.IsMelee)
            {
                SetStatus("仅已拥有的枪械可补充弹匣。", ChineseUiStyleFactory.AccentAmber);
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Weapon not owned or melee.");
            }
            if (slot.ReserveAmmo >= slot.MaxReserveAmmo)
            {
                SetStatus($"[{cfg.DisplayName}] 备弹已达上限 ({slot.MaxReserveAmmo})。", ChineseUiStyleFactory.AccentAmber);
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Reserve ammo full.");
            }

            long price = GetAdjustedAmmoPrice(weaponId);
            var priceState = GetCurrentTradePriceModifierState(SelectedFactionId);
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"buy_ammo:{weaponId}:{slot.ReserveAmmo}:{SelectedFactionId}")
                : idempotencyKey;

            var res = _session.Ledger.RecordExpense(
                SelectedPaymentAccount,
                price,
                TransactionPurpose.AmmoPurchase,
                key,
                $"黑市购弹 {cfg.DisplayName} [{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x/{priceState.FormatDeltaTagZh()}]");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                int added = 0;
                if (!res.IsIdempotentReplay)
                {
                    added = _session.Combat.AddReserveAmmo(slot.SlotIndex, cfg.MagazineSize);
                }
                SetStatus($"已补充 [{cfg.DisplayName}] 备弹 +{added} 发，实付 ¥{price:N0}（{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x）。", ChineseUiStyleFactory.AccentEmerald);
                OnItemPurchased?.Invoke(weaponId + ":ammo", price);
            }
            else
            {
                SetStatus($"弹药补给失败：{res.ErrorMessage}", ChineseUiStyleFactory.AccentCrimson);
            }

            Refresh();
            return res;
        }

        public LedgerResult PurchaseArmor(string armorId, string idempotencyKey = null)
        {
            if (_session == null || !_session.Catalog.TryGetArmorItem(armorId, out var cfg))
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Unknown armor item.");
            }

            if (_session.IsStoreEquipmentRestricted(armorId))
            {
                string alertName = GetCurrentAlertDisplayName();
                SetStatus($"当前处于【{alertName}】，[{cfg.DisplayName}] 已被高警戒临时限购，无法购买。", ChineseUiStyleFactory.AccentCrimson);
                Refresh();
                return LedgerResult.Failure(GameDomainSession.StoreEquipmentRestrictedError, "High alert temporary restriction.");
            }

            long price = GetAdjustedArmorPrice(armorId);
            var priceState = GetCurrentTradePriceModifierState(SelectedFactionId);
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? ResolveBurstIdempotencyKey($"buy_armor:{armorId}:{_session.Combat.Armor}:{SelectedFactionId}")
                : idempotencyKey;

            var res = _session.Ledger.RecordExpense(
                SelectedPaymentAccount,
                price,
                TransactionPurpose.ArmorPurchase,
                key,
                $"黑市购甲 {cfg.DisplayName} [{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x/{priceState.FormatDeltaTagZh()}]");
            LastOperationWasReplay = res.IsIdempotentReplay;

            if (res.Ok)
            {
                if (!res.IsIdempotentReplay)
                {
                    _session.Combat.RestoreArmor(cfg.ArmorRestore);
                }
                SetStatus($"已购入 [{cfg.DisplayName}]，护甲恢复至 {_session.Combat.Armor}/{_session.Combat.MaxArmor}，实付 ¥{price:N0}（{priceState.FactionDisplayName} {priceState.EffectiveMultiplier:F2}x）。", ChineseUiStyleFactory.AccentEmerald);
                OnItemPurchased?.Invoke(armorId, price);
            }
            else
            {
                SetStatus($"购买护甲失败：{res.ErrorMessage}", ChineseUiStyleFactory.AccentCrimson);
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
            var activeWpn = _session.Combat.ActiveWeapon;
            string activeWpnLabel = activeWpn != null ? activeWpn.DisplayName : "无";

            _headerSummaryText.text =
                $"生命 {_session.Combat.Health}/{_session.Combat.MaxHealth}  |  护甲 {_session.Combat.Armor}/{_session.Combat.MaxArmor}  |  当前装备：{activeWpnLabel}  |  现金 ¥{acc.Cash:N0} · 银行 ¥{acc.Bank:N0} · 黑钱 ¥{acc.Dirty:N0}";

            var alertState = _session.GetCityAlertState();
            string alertName = GetCurrentAlertDisplayName();
            if (_alertRestrictionBannerText != null)
            {
                bool hasRestrictions = alertState != null && alertState.RestrictedItemIds != null && alertState.RestrictedItemIds.Count > 0;
                if (hasRestrictions)
                {
                    _alertRestrictionBannerText.text =
                        $"街区警戒：【{alertName}】 — 高警戒临时限购已生效，部分高危武器/重甲暂时禁止正规渠道购置。";
                    _alertRestrictionBannerText.color = ChineseUiStyleFactory.AccentCrimson;
                }
                else
                {
                    _alertRestrictionBannerText.text =
                        $"街区警戒：【{alertName}】 — 正规军械渠道全品类开放供应。";
                    _alertRestrictionBannerText.color = ChineseUiStyleFactory.AccentEmerald;
                }
            }

            if (_tradePriceBannerText != null)
            {
                var modState = GetCurrentTradePriceModifierState(SelectedFactionId);
                int contractPct = Mathf.RoundToInt((float)(modState.ContractModifierDelta * 100.0));
                string contractPart = contractPct != 0
                    ? $" · 合约影响 {(contractPct > 0 ? "+" : string.Empty)}{contractPct}%"
                    : string.Empty;
                _tradePriceBannerText.text =
                    $"交易价格倍率【{modState.FactionDisplayName}】：{modState.EffectiveMultiplier:F2}x（{modState.FormatDeltaTagZh()} · 声望基础 {modState.BaseFactionMultiplier:F2}x{contractPart}）";
                _tradePriceBannerText.color = modState.IsDiscount
                    ? ChineseUiStyleFactory.AccentEmerald
                    : (modState.IsMarkup ? ChineseUiStyleFactory.AccentCrimson : ChineseUiStyleFactory.AccentCyan);
            }

            ChineseUiStyleFactory.UpdateToggleVisual(_payCashButton, SelectedPaymentAccount == AccountType.Cash);
            ChineseUiStyleFactory.UpdateToggleVisual(_payBankButton, SelectedPaymentAccount == AccountType.Bank);
            ChineseUiStyleFactory.UpdateToggleVisual(_payDirtyButton, SelectedPaymentAccount == AccountType.Dirty);

            // Factions
            for (int i = 0; i < _factionRows.Count; i++)
            {
                var row = _factionRows[i];
                if (!_session.Factions.TryGetStanding(row.FactionId, out var st)) continue;
                bool selected = string.Equals(SelectedFactionId, row.FactionId, StringComparison.Ordinal);
                ChineseUiStyleFactory.UpdateToggleVisual(row.SelectButton, selected);

                var modState = GetCurrentTradePriceModifierState(row.FactionId);
                string priceTag = modState.IsDiscount
                    ? $"<color=#10B981>{modState.FormatDeltaTagZh()}</color>"
                    : (modState.IsMarkup
                        ? $"<color=#EF4444>{modState.FormatDeltaTagZh()}</color>"
                        : "平价 100%");

                row.InfoText.text =
                    $"<b>{st.DisplayName}</b>  声望 {st.Reputation:+#;-#;0}  |  {FormatHostility(st.HostilityLevel)}\n" +
                    $"实时交易倍率：{modState.EffectiveMultiplier:F2}x ({priceTag})  |  已解锁合约 {st.UnlockedContractIds.Count} 项";
            }

            // Weapons
            for (int i = 0; i < _weaponRows.Count; i++)
            {
                var row = _weaponRows[i];
                if (!_session.Catalog.TryGetWeapon(row.WeaponId, out var cfg)) continue;

                bool owned = TryFindWeaponSlot(cfg.Id, out var slot);
                bool isEquipped = owned && _session.Combat.ActiveSlot == slot.SlotIndex;
                bool restricted = _session.IsStoreEquipmentRestricted(cfg.Id);
                long adjPrice = GetAdjustedWeaponPrice(cfg.Id);
                long adjAmmo = GetAdjustedAmmoPrice(cfg.Id);

                string tag = isEquipped ? " <color=#10B981>[当前装备]</color>"
                    : (owned ? " <color=#22D3EE>[已拥有]</color>"
                    : (restricted ? " <color=#EF4444>[高警戒临时限购]</color>" : " <color=#94A3B8>[未解锁]</color>"));
                row.TitleText.text = $"<b>{cfg.DisplayName}</b> ({FormatWeaponType(cfg.WeaponType)}){tag}";

                if (!owned && restricted)
                {
                    row.StatsText.text = $"<color=#EF4444>高警戒临时限购</color> · 当前【{alertName}】暂停供应 | 现价 ¥{adjPrice:N0}";
                }
                else if (cfg.MagazineSize > 0)
                {
                    string ammoInfo = owned ? $"弹匣 {slot.MagazineAmmo}/{slot.MagazineSize} · 备弹 {slot.ReserveAmmo}/{slot.MaxReserveAmmo}" : $"弹匣容量 {cfg.MagazineSize}";
                    row.StatsText.text = $"伤害 {cfg.Damage} | 射速 {cfg.FireRate:F1} | {ammoInfo} | 现价 ¥{adjPrice:N0} (弹匣 ¥{adjAmmo:N0})";
                }
                else
                {
                    row.StatsText.text = $"近战伤害 {cfg.Damage} | 攻速 {cfg.FireRate:F1} | 无需弹药 | 现价 ¥{adjPrice:N0}";
                }

                row.BuyButton.gameObject.SetActive(!owned);
                row.BuyButton.interactable = !owned && !restricted;
                SetButtonLabel(row.BuyButton, restricted ? "高警戒临时限购" : "购买解锁");

                row.EquipButton.gameObject.SetActive(owned);
                row.EquipButton.interactable = owned && !isEquipped;

                bool canBuyAmmo = owned && cfg.MagazineSize > 0 && cfg.AmmoPricePerMag > 0;
                row.BuyAmmoButton.gameObject.SetActive(canBuyAmmo);
                row.BuyAmmoButton.interactable = canBuyAmmo && slot.ReserveAmmo < slot.MaxReserveAmmo;
                if (canBuyAmmo)
                {
                    SetButtonLabel(row.BuyAmmoButton, $"买弹匣 (¥{adjAmmo:N0})");
                }
            }

            // Armors
            for (int i = 0; i < _armorRows.Count; i++)
            {
                var row = _armorRows[i];
                if (!_session.Catalog.TryGetArmorItem(row.ArmorId, out var cfg)) continue;
                bool restricted = _session.IsStoreEquipmentRestricted(cfg.Id);
                long adjPrice = GetAdjustedArmorPrice(cfg.Id);
                string restrictTag = restricted ? " <color=#EF4444>[高警戒临时限购]</color>" : string.Empty;
                row.TitleText.text = $"<b>{cfg.DisplayName}</b>  (恢复护甲 +{cfg.ArmorRestore}){restrictTag}";
                row.PriceText.text = restricted
                    ? $"<color=#EF4444>高警戒临时限购（当前【{alertName}】暂停供应）</color>"
                    : $"现价 ¥{adjPrice:N0}  (基准 ¥{cfg.Price:N0})";
                row.BuyButton.interactable = !restricted && _session.Combat.Armor < _session.Combat.MaxArmor;
                SetButtonLabel(row.BuyButton, restricted ? "高警戒临时限购" : "购买护甲");
            }
        }

        private void BuildUi(Transform parent)
        {
            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var backdrop = ChineseUiStyleFactory.CreatePanel("ArmoryBackdrop", transform, new Color(0.02f, 0.04f, 0.08f, 0.86f));
            ChineseUiStyleFactory.StretchFull(backdrop);

            var modal = ChineseUiStyleFactory.CreatePanel("ArmoryModal", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            modal.anchorMin = new Vector2(0.05f, 0.05f);
            modal.anchorMax = new Vector2(0.95f, 0.95f);
            modal.offsetMin = Vector2.zero;
            modal.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddPanelLayout(modal.gameObject, 20, 12f);

            var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            header.transform.SetParent(modal, false);
            header.AddComponent<LayoutElement>().minHeight = 40f;
            var hl = header.GetComponent<HorizontalLayoutGroup>();
            hl.spacing = 10f;
            hl.childControlWidth = true;
            hl.childControlHeight = true;
            hl.childForceExpandWidth = true;

            var title = ChineseUiStyleFactory.CreateText("Title", header.transform, "动态黑市军械库与势力声望  //  实时折扣与配装切换", 22, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            _payCashButton = ChineseUiStyleFactory.CreateButton("Btn_ArmoryPayCash", header.transform, "现金", () => SetPaymentAccount(AccountType.Cash), ChineseUiStyleFactory.ButtonAccent, 14, 36f);
            _payCashButton.GetComponent<LayoutElement>().preferredWidth = 80f;
            _payBankButton = ChineseUiStyleFactory.CreateButton("Btn_ArmoryPayBank", header.transform, "银行", () => SetPaymentAccount(AccountType.Bank), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            _payBankButton.GetComponent<LayoutElement>().preferredWidth = 80f;
            _payDirtyButton = ChineseUiStyleFactory.CreateButton("Btn_ArmoryPayDirty", header.transform, "黑钱", () => SetPaymentAccount(AccountType.Dirty), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            _payDirtyButton.GetComponent<LayoutElement>().preferredWidth = 80f;

            var closeBtn = ChineseUiStyleFactory.CreateButton("Btn_CloseArmory", header.transform, "返回游戏 (ESC)", () => _uiController?.TransitionTo(UiScreenState.GameplayHud), ChineseUiStyleFactory.ButtonNormal, 14, 36f);
            closeBtn.GetComponent<LayoutElement>().preferredWidth = 170f;

            _headerSummaryText = ChineseUiStyleFactory.CreateText("HeaderSummary", modal, string.Empty, 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _headerSummaryText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _alertRestrictionBannerText = ChineseUiStyleFactory.CreateText("AlertRestrictionBanner", modal, string.Empty, 16, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleLeft, FontStyle.Bold);
            _alertRestrictionBannerText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            _tradePriceBannerText = ChineseUiStyleFactory.CreateText("TradePriceModifierBanner", modal, string.Empty, 15, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            _tradePriceBannerText.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

            var body = new GameObject("Body", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            body.transform.SetParent(modal, false);
            body.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var bl = body.GetComponent<HorizontalLayoutGroup>();
            bl.spacing = 16f;
            bl.childControlWidth = true;
            bl.childControlHeight = true;
            bl.childForceExpandWidth = false;
            bl.childForceExpandHeight = true;

            // Left: Factions & Armor
            var leftCol = ChineseUiStyleFactory.CreatePanel("FactionsAndArmorCol", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(leftCol, 0.42f);

            var facTitle = ChineseUiStyleFactory.CreateText("FactionsTitle", leftCol, "势力声望与黑市供货渠道", 17, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            facTitle.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var facList = new GameObject("FactionsList", typeof(RectTransform));
            facList.transform.SetParent(leftCol, false);
            ChineseUiStyleFactory.AddPanelLayout(facList, 0, 8f);
            _factionsRoot = facList.transform;

            var armorTitle = ChineseUiStyleFactory.CreateText("ArmorTitle", leftCol, "战术防弹护甲补给", 17, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            armorTitle.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var armorList = new GameObject("ArmorList", typeof(RectTransform));
            armorList.transform.SetParent(leftCol, false);
            armorList.AddComponent<LayoutElement>().flexibleHeight = 1f;
            ChineseUiStyleFactory.AddPanelLayout(armorList, 0, 8f);
            _armorsRoot = armorList.transform;

            // Right: Weapons & Ammo
            var rightCol = ChineseUiStyleFactory.CreatePanel("WeaponsCol", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddPanelColumn(rightCol, 0.58f);

            var wpnTitle = ChineseUiStyleFactory.CreateText("WeaponsTitle", rightCol, "军械配装：步枪 / 手枪 / 近战与弹药", 17, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            wpnTitle.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            var wpnList = ChineseUiStyleFactory.CreatePanel("WeaponsList", rightCol, Color.clear);
            wpnList.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            _weaponsRoot = ChineseUiStyleFactory.AddScrollContent(wpnList, 2, 10f);

            _statusText = ChineseUiStyleFactory.CreateText("ArmoryStatus", modal, "切换供货势力可实时预览声望折扣与黑市物价。", 16, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;
        }

        private void RebuildCatalogViews()
        {
            ClearChildren(_factionsRoot);
            ClearChildren(_weaponsRoot);
            ClearChildren(_armorsRoot);
            _factionRows.Clear();
            _weaponRows.Clear();
            _armorRows.Clear();

            if (_session == null || _session.Catalog?.Data == null) return;

            var factions = _session.Catalog.Data.Factions;
            for (int i = 0; i < factions.Count; i++)
            {
                string fid = factions[i].Id;
                var card = ChineseUiStyleFactory.CreatePanel($"Faction_{fid}", _factionsRoot, new Color(0.08f, 0.12f, 0.20f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 76f;
                var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hl.padding = new RectOffset(10, 10, 8, 8);
                hl.spacing = 10f;
                hl.childControlWidth = true;
                hl.childControlHeight = true;
                hl.childForceExpandWidth = true;

                var info = ChineseUiStyleFactory.CreateText("Info", card, factions[i].DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
                info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                var btn = ChineseUiStyleFactory.CreateButton($"Btn_Faction_{fid}", card, "选用渠道", () => SelectFaction(fid), ChineseUiStyleFactory.ButtonNormal, 13, 34f);
                btn.GetComponent<LayoutElement>().preferredWidth = 96f;

                _factionRows.Add(new FactionRowView { FactionId = fid, SelectButton = btn, InfoText = info });
            }

            var weapons = _session.Catalog.Data.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                string wid = weapons[i].Id;
                var card = ChineseUiStyleFactory.CreatePanel($"Weapon_{wid}", _weaponsRoot, new Color(0.08f, 0.12f, 0.20f, 0.94f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 108f;
                ChineseUiStyleFactory.AddPanelLayout(card.gameObject, 12, 6f);

                var title = ChineseUiStyleFactory.CreateText("Title", card, weapons[i].DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
                title.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

                var stats = ChineseUiStyleFactory.CreateText("Stats", card, string.Empty, 16, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
                stats.gameObject.AddComponent<LayoutElement>().minHeight = 20f;

                var btnRow = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                btnRow.transform.SetParent(card, false);
                btnRow.AddComponent<LayoutElement>().minHeight = 34f;
                var h = btnRow.GetComponent<HorizontalLayoutGroup>();
                h.spacing = 10f;
                h.childControlWidth = true;
                h.childControlHeight = true;
                h.childForceExpandWidth = true;

                var buyBtn = ChineseUiStyleFactory.CreateButton($"Btn_BuyWeapon_{wid}", btnRow.transform, "购买解锁", () => PurchaseWeapon(wid), ChineseUiStyleFactory.ButtonAccent, 14, 32f);
                var equipBtn = ChineseUiStyleFactory.CreateButton($"Btn_EquipWeapon_{wid}", btnRow.transform, "切换装备", () => EquipWeapon(wid), ChineseUiStyleFactory.ButtonAccent, 14, 32f);
                var ammoBtn = ChineseUiStyleFactory.CreateButton($"Btn_BuyAmmo_{wid}", btnRow.transform, "买弹匣", () => PurchaseAmmoMagazine(wid), ChineseUiStyleFactory.ButtonNormal, 14, 32f);

                _weaponRows.Add(new WeaponRowView
                {
                    WeaponId = wid,
                    TitleText = title,
                    StatsText = stats,
                    BuyButton = buyBtn,
                    EquipButton = equipBtn,
                    BuyAmmoButton = ammoBtn
                });
            }

            var armors = _session.Catalog.Data.ArmorItems;
            for (int i = 0; i < armors.Count; i++)
            {
                string aid = armors[i].Id;
                var card = ChineseUiStyleFactory.CreatePanel($"Armor_{aid}", _armorsRoot, new Color(0.08f, 0.12f, 0.20f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
                card.gameObject.AddComponent<LayoutElement>().minHeight = 68f;
                var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hl.padding = new RectOffset(10, 10, 8, 8);
                hl.spacing = 10f;
                hl.childControlWidth = true;
                hl.childControlHeight = true;
                hl.childForceExpandWidth = true;

                var left = new GameObject("Labels", typeof(RectTransform));
                left.transform.SetParent(card, false);
                left.AddComponent<LayoutElement>().flexibleWidth = 1f;
                ChineseUiStyleFactory.AddPanelLayout(left, 0, 2f);

                var title = ChineseUiStyleFactory.CreateText("Title", left.transform, armors[i].DisplayName, 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
                title.gameObject.AddComponent<LayoutElement>().minHeight = 20f;
                var price = ChineseUiStyleFactory.CreateText("Price", left.transform, string.Empty, 16, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft);
                price.gameObject.AddComponent<LayoutElement>().minHeight = 18f;

                var buyBtn = ChineseUiStyleFactory.CreateButton($"Btn_BuyArmor_{aid}", card, "购买护甲", () => PurchaseArmor(aid), ChineseUiStyleFactory.ButtonAccent, 14, 34f);
                buyBtn.GetComponent<LayoutElement>().preferredWidth = 104f;

                _armorRows.Add(new ArmorRowView { ArmorId = aid, TitleText = title, PriceText = price, BuyButton = buyBtn });
            }
        }

        private bool TryFindWeaponSlot(string weaponId, out WeaponSlotState slot)
        {
            slot = null;
            if (_session == null) return false;
            var weapons = _session.Combat.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                if (string.Equals(weapons[i].WeaponId, weaponId, StringComparison.Ordinal))
                {
                    slot = weapons[i];
                    return true;
                }
            }
            return false;
        }

        private WeaponRowView FindWeaponRow(string weaponId)
        {
            for (int i = 0; i < _weaponRows.Count; i++)
            {
                if (string.Equals(_weaponRows[i].WeaponId, weaponId, StringComparison.Ordinal)) return _weaponRows[i];
            }
            return null;
        }

        private ArmorRowView FindArmorRow(string armorId)
        {
            for (int i = 0; i < _armorRows.Count; i++)
            {
                if (string.Equals(_armorRows[i].ArmorId, armorId, StringComparison.Ordinal)) return _armorRows[i];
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
            _lastRequestKey = $"ui_armory_{_requestSeq}_{signature}";
            return _lastRequestKey;
        }

        private string GetCurrentAlertDisplayName()
        {
            if (_session == null) return "低警戒";
            var alert = _session.GetCityAlertState();
            if (alert != null && !string.IsNullOrWhiteSpace(alert.DisplayName))
            {
                return alert.DisplayName;
            }
            switch (alert != null ? alert.Level : CityAlertLevel.Low)
            {
                case CityAlertLevel.Medium: return "中警戒";
                case CityAlertLevel.High: return "高警戒";
                case CityAlertLevel.Lockdown: return "戒严";
                default: return "低警戒";
            }
        }

        private void SetStatus(string msg, Color color)
        {
            if (_statusText == null) return;
            _statusText.text = msg ?? string.Empty;
            _statusText.color = color;
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Destroy(parent.GetChild(i).gameObject);
            }
        }

        private static void SetButtonLabel(Button btn, string label)
        {
            if (btn == null) return;
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null) txt.text = label;
        }

        private static string FormatWeaponType(string weaponType)
        {
            if (string.Equals(weaponType, "Rifle", StringComparison.OrdinalIgnoreCase)) return "步枪";
            if (string.Equals(weaponType, "Pistol", StringComparison.OrdinalIgnoreCase)) return "手枪";
            if (string.Equals(weaponType, "Melee", StringComparison.OrdinalIgnoreCase)) return "近战";
            return weaponType ?? string.Empty;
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
    }
}
