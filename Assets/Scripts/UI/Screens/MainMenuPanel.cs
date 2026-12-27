using System;
using System.Collections.Generic;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class MainMenuPanel : MonoBehaviour, IUiScreenPanel
    {
        private sealed class SlotRowView
        {
            public int SlotIndex;
            public Text TitleText;
            public Text MetaText;
            public Button LoadButton;
            public Button DeleteButton;
        }

        private readonly List<SlotRowView> _slotRows = new List<SlotRowView>();
        private readonly List<Button> _qualityButtons = new List<Button>();
        private List<SaveSlotSummary> _slots = SaveSlotSummary.CreateDefaultSlots(3);
        private UserSettingsData _settings = new UserSettingsData();

        private GameObject _settingsSubPanel;
        private Text _statusBannerText;
        private Slider _sensitivitySlider;
        private Slider _volumeSlider;
        private Text _sensitivityValueText;
        private Text _volumeValueText;
        private Text _onboardingToggleLabel;
        private bool _built;

        public UiScreenState ScreenState => UiScreenState.MainMenu;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;
        public bool IsSettingsSubPanelOpen => _settingsSubPanel != null && _settingsSubPanel.activeSelf;
        public UserSettingsData CurrentSettings => _settings;

        public Button NewGameButton { get; private set; }
        public Button SettingsToggleButton { get; private set; }
        public Button QuitButton { get; private set; }

        public event Action OnNewGameRequested;
        public event Action<int> OnLoadSlotRequested;
        public event Action<int> OnDeleteSlotRequested;
        public event Action<UserSettingsData> OnSettingsChanged;
        public event Action OnQuitRequested;

        public void Initialize(Transform parent, UserSettingsData initialSettings = null, IReadOnlyList<SaveSlotSummary> initialSlots = null)
        {
            if (initialSettings != null) _settings = initialSettings.Clone();
            if (initialSlots != null && initialSlots.Count > 0) _slots = new List<SaveSlotSummary>(initialSlots);
            if (_built) return;

            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var bg = ChineseUiStyleFactory.CreatePanel("Backdrop", transform, ChineseUiStyleFactory.BackdropDark);
            ChineseUiStyleFactory.StretchFull(bg);

            // Left column: Title + Main Actions
            var leftCard = ChineseUiStyleFactory.CreatePanel("LeftMenuCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            leftCard.anchorMin = new Vector2(0.06f, 0.14f);
            leftCard.anchorMax = new Vector2(0.40f, 0.86f);
            leftCard.offsetMin = Vector2.zero;
            leftCard.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddVerticalLayout(leftCard.gameObject, 28, 14f);

            var badge = ChineseUiStyleFactory.CreateText("SubtitleEn", leftCard, "NEON DISTRICT // OUTLAW LEDGER", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            badge.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var title = ChineseUiStyleFactory.CreateText("TitleZh", leftCard, "霓虹街区：法外账本", 36, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().minHeight = 50f;

            var desc = ChineseUiStyleFactory.CreateText("DescZh", leftCard, "现代都市动作驾驶与双轨黑市经营\n安全屋筹备 · 多阶段合约 · 1~5星通缉 · 复式总账", 15, ChineseUiStyleFactory.TextSecondary, TextAnchor.UpperLeft);
            desc.gameObject.AddComponent<LayoutElement>().minHeight = 48f;

            NewGameButton = ChineseUiStyleFactory.CreateButton(
                "Btn_NewGame", leftCard, "新建游戏", HandleNewGameClicked, ChineseUiStyleFactory.ButtonAccent, 20, 48f);

            SettingsToggleButton = ChineseUiStyleFactory.CreateButton(
                "Btn_Settings", leftCard, "基础设置", ToggleSettingsSubPanel, ChineseUiStyleFactory.ButtonNormal, 18, 44f);

            QuitButton = ChineseUiStyleFactory.CreateButton(
                "Btn_Quit", leftCard, "退出游戏", HandleQuitClicked, ChineseUiStyleFactory.ButtonDanger, 18, 44f);

            _statusBannerText = ChineseUiStyleFactory.CreateText("StatusBanner", leftCard, "就绪：选择新建游戏或从右侧槽位读取存档", 14, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft);
            _statusBannerText.gameObject.AddComponent<LayoutElement>().minHeight = 32f;

            // Right column: Multi-slot Load / Delete
            var rightCard = ChineseUiStyleFactory.CreatePanel("SaveSlotsCard", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.BorderSubtle);
            rightCard.anchorMin = new Vector2(0.44f, 0.14f);
            rightCard.anchorMax = new Vector2(0.94f, 0.86f);
            rightCard.offsetMin = Vector2.zero;
            rightCard.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddVerticalLayout(rightCard.gameObject, 24, 14f);

            var slotsHeader = ChineseUiStyleFactory.CreateText("SlotsHeader", rightCard, "多槽位存档管理（读档 / 删档）", 22, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            slotsHeader.gameObject.AddComponent<LayoutElement>().minHeight = 34f;

            for (int i = 0; i < 3; i++)
            {
                int slotIndex = i + 1;
                var row = BuildSlotRow(rightCard, slotIndex);
                _slotRows.Add(row);
            }

            // Basic Settings Sub-panel (overlay inside rightCard)
            BuildSettingsSubPanel(rightCard);

            _built = true;
            Refresh();
        }

        private SlotRowView BuildSlotRow(Transform parent, int slotIndex)
        {
            var card = ChineseUiStyleFactory.CreatePanel($"SlotCard_{slotIndex}", parent, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            card.gameObject.AddComponent<LayoutElement>().minHeight = 112f;
            var vLayout = ChineseUiStyleFactory.AddVerticalLayout(card.gameObject, 14, 8f);
            vLayout.childControlHeight = false;

            var titleText = ChineseUiStyleFactory.CreateText("SlotTitle", card, $"存档槽位 {slotIndex}", 18, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            titleText.rectTransform.sizeDelta = new Vector2(0f, 24f);

            var metaText = ChineseUiStyleFactory.CreateText("SlotMeta", card, "空槽位 · 暂无记录", 14, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            metaText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            var btnBar = new GameObject("Actions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            btnBar.transform.SetParent(card, false);
            btnBar.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 36f);
            var hLayout = btnBar.GetComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 10f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;

            int capturedSlot = slotIndex;
            var loadBtn = ChineseUiStyleFactory.CreateButton(
                $"Btn_LoadSlot_{slotIndex}", btnBar.transform, "读取存档", () => HandleLoadSlot(capturedSlot), ChineseUiStyleFactory.ButtonAccent, 15, 34f);
            var deleteBtn = ChineseUiStyleFactory.CreateButton(
                $"Btn_DeleteSlot_{slotIndex}", btnBar.transform, "删除存档", () => HandleDeleteSlot(capturedSlot), ChineseUiStyleFactory.ButtonDanger, 15, 34f);

            return new SlotRowView
            {
                SlotIndex = slotIndex,
                TitleText = titleText,
                MetaText = metaText,
                LoadButton = loadBtn,
                DeleteButton = deleteBtn
            };
        }

        private void BuildSettingsSubPanel(Transform parent)
        {
            var panel = ChineseUiStyleFactory.CreatePanel("SettingsSubPanel", parent, new Color(0.05f, 0.08f, 0.14f, 0.98f), ChineseUiStyleFactory.AccentCyan);
            panel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            ChineseUiStyleFactory.StretchFull(panel, 12f);
            ChineseUiStyleFactory.AddVerticalLayout(panel.gameObject, 20, 12f);

            var header = ChineseUiStyleFactory.CreateText("SettingsTitle", panel, "基础设置", 22, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            header.gameObject.AddComponent<LayoutElement>().minHeight = 30f;

            _sensitivitySlider = ChineseUiStyleFactory.CreateSliderRow(
                "SensitivityRow", panel, "鼠标灵敏度", 0.2f, 3.0f, _settings.MouseSensitivity,
                v => $"{v:F2}x",
                v =>
                {
                    _settings.MouseSensitivity = v;
                    EmitSettingsChanged();
                },
                out _sensitivityValueText);

            _volumeSlider = ChineseUiStyleFactory.CreateSliderRow(
                "VolumeRow", panel, "主音量", 0f, 1f, _settings.MasterVolume,
                v => $"{Mathf.RoundToInt(v * 100f)}%",
                v =>
                {
                    _settings.MasterVolume = v;
                    AudioListener.volume = v;
                    EmitSettingsChanged();
                },
                out _volumeValueText);

            var qualHeader = ChineseUiStyleFactory.CreateText("QualityLabel", panel, "画质预设", 16, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            qualHeader.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var qualRow = new GameObject("QualityRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            qualRow.transform.SetParent(panel, false);
            qualRow.AddComponent<LayoutElement>().minHeight = 38f;
            var qh = qualRow.GetComponent<HorizontalLayoutGroup>();
            qh.spacing = 10f;
            qh.childControlWidth = true;
            qh.childControlHeight = true;
            qh.childForceExpandWidth = true;

            string[] qualityNames = { "低画质", "中画质", "高画质" };
            _qualityButtons.Clear();
            for (int i = 0; i < qualityNames.Length; i++)
            {
                int level = i;
                var qBtn = ChineseUiStyleFactory.CreateButton(
                    $"Btn_Quality_{i}", qualRow.transform, qualityNames[i], () => SetQualityLevel(level), ChineseUiStyleFactory.ButtonNormal, 15, 36f);
                _qualityButtons.Add(qBtn);
            }

            var onboardingBtn = ChineseUiStyleFactory.CreateButton(
                "Btn_ToggleOnboarding", panel, "新手引导：开启", ToggleOnboardingSetting, ChineseUiStyleFactory.ButtonNormal, 16, 38f);
            _onboardingToggleLabel = onboardingBtn.GetComponentInChildren<Text>();

            ChineseUiStyleFactory.CreateButton(
                "Btn_CloseSettings", panel, "完成并返回", () => CloseSubPanels(), ChineseUiStyleFactory.ButtonAccent, 16, 40f);

            _settingsSubPanel = panel.gameObject;
            _settingsSubPanel.SetActive(false);
        }

        public void SetSaveSlots(IReadOnlyList<SaveSlotSummary> slots)
        {
            _slots = slots != null && slots.Count > 0
                ? new List<SaveSlotSummary>(slots)
                : SaveSlotSummary.CreateDefaultSlots(3);
            Refresh();
        }

        public void SetSettings(UserSettingsData settings)
        {
            if (settings == null) return;
            _settings = settings.Clone();
            if (_sensitivitySlider != null) _sensitivitySlider.SetValueWithoutNotify(_settings.MouseSensitivity);
            if (_volumeSlider != null) _volumeSlider.SetValueWithoutNotify(_settings.MasterVolume);
            if (_sensitivityValueText != null) _sensitivityValueText.text = $"{_settings.MouseSensitivity:F2}x";
            if (_volumeValueText != null) _volumeValueText.text = $"{Mathf.RoundToInt(_settings.MasterVolume * 100f)}%";
            RefreshSettingsVisuals();
        }

        public void SetStatusMessage(string message)
        {
            if (_statusBannerText != null)
            {
                _statusBannerText.text = message ?? string.Empty;
            }
        }

        public void ToggleSettingsSubPanel()
        {
            if (_settingsSubPanel == null) return;
            _settingsSubPanel.SetActive(!_settingsSubPanel.activeSelf);
            RefreshSettingsVisuals();
        }

        public void CloseSubPanels()
        {
            if (_settingsSubPanel != null)
            {
                _settingsSubPanel.SetActive(false);
            }
        }

        public Button GetLoadSlotButton(int slotIndex)
        {
            foreach (var row in _slotRows)
            {
                if (row.SlotIndex == slotIndex) return row.LoadButton;
            }
            return null;
        }

        public Button GetDeleteSlotButton(int slotIndex)
        {
            foreach (var row in _slotRows)
            {
                if (row.SlotIndex == slotIndex) return row.DeleteButton;
            }
            return null;
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (!visible)
            {
                CloseSubPanels();
            }
            else
            {
                Refresh();
            }
        }

        public void Refresh()
        {
            for (int i = 0; i < _slotRows.Count; i++)
            {
                var row = _slotRows[i];
                SaveSlotSummary data = i < _slots.Count ? _slots[i] : null;
                if (data == null || !data.Exists)
                {
                    row.TitleText.text = $"存档槽位 {row.SlotIndex}  [空]";
                    row.MetaText.text = "暂无存档记录";
                    row.LoadButton.interactable = false;
                    row.DeleteButton.interactable = false;
                }
                else
                {
                    string healthTag = data.IsCorrupted
                        ? (data.HasHealthyBackup ? "[已损坏·可回退备份]" : "[已损坏]")
                        : "[正常]";
                    row.TitleText.text = $"{data.Label}  {healthTag}  {data.TimestampText}";
                    row.MetaText.text = data.SummaryText;
                    row.LoadButton.interactable = !data.IsCorrupted || data.HasHealthyBackup;
                    row.DeleteButton.interactable = true;
                }
            }

            RefreshSettingsVisuals();
        }

        private void RefreshSettingsVisuals()
        {
            for (int i = 0; i < _qualityButtons.Count; i++)
            {
                var img = _qualityButtons[i].GetComponent<Image>();
                if (img != null)
                {
                    img.color = i == _settings.QualityLevelIndex
                        ? ChineseUiStyleFactory.ButtonAccent
                        : ChineseUiStyleFactory.ButtonNormal;
                }
            }

            if (_onboardingToggleLabel != null)
            {
                _onboardingToggleLabel.text = _settings.ShowOnboardingHints ? "新手引导：开启" : "新手引导：关闭";
            }
        }

        private void SetQualityLevel(int index)
        {
            _settings.QualityLevelIndex = Mathf.Clamp(index, 0, 2);
            int maxLevel = QualitySettings.names != null && QualitySettings.names.Length > 0
                ? QualitySettings.names.Length - 1
                : 0;
            if (maxLevel > 0)
            {
                int mapped = Mathf.Clamp(Mathf.RoundToInt((_settings.QualityLevelIndex / 2f) * maxLevel), 0, maxLevel);
                QualitySettings.SetQualityLevel(mapped, false);
            }
            RefreshSettingsVisuals();
            EmitSettingsChanged();
        }

        private void ToggleOnboardingSetting()
        {
            _settings.ShowOnboardingHints = !_settings.ShowOnboardingHints;
            RefreshSettingsVisuals();
            EmitSettingsChanged();
        }

        private void EmitSettingsChanged()
        {
            OnSettingsChanged?.Invoke(_settings.Clone());
        }

        private void HandleNewGameClicked()
        {
            SetStatusMessage("正在开启新档...");
            OnNewGameRequested?.Invoke();
        }

        private void HandleLoadSlot(int slotIndex)
        {
            SetStatusMessage($"正在读取存档槽位 {slotIndex}...");
            OnLoadSlotRequested?.Invoke(slotIndex);
        }

        private void HandleDeleteSlot(int slotIndex)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].SlotIndex == slotIndex)
                {
                    _slots[i].Exists = false;
                    _slots[i].IsCorrupted = false;
                    _slots[i].HasHealthyBackup = false;
                    _slots[i].TimestampText = "空槽位";
                    _slots[i].SummaryText = "已删除";
                }
            }
            SetStatusMessage($"已删除存档槽位 {slotIndex}");
            Refresh();
            OnDeleteSlotRequested?.Invoke(slotIndex);
        }

        private void HandleQuitClicked()
        {
            SetStatusMessage("正在退出游戏...");
            if (OnQuitRequested != null)
            {
                OnQuitRequested.Invoke();
                return;
            }
#if !UNITY_EDITOR
            Application.Quit();
#endif
        }
    }
}
