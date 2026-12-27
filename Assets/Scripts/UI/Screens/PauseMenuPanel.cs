using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    public sealed class PauseMenuPanel : MonoBehaviour, IUiScreenPanel
    {
        private sealed class PauseSlotRow
        {
            public int SlotIndex;
            public Text InfoText;
            public Button SaveButton;
            public Button LoadButton;
        }

        private readonly List<PauseSlotRow> _slotRows = new List<PauseSlotRow>();
        private readonly List<Button> _qualityButtons = new List<Button>();
        private List<SaveSlotSummary> _slots = SaveSlotSummary.CreateDefaultSlots(3);
        private UserSettingsData _settings = new UserSettingsData();

        private Slider _sensitivitySlider;
        private Slider _volumeSlider;
        private Text _sensitivityValueText;
        private Text _volumeValueText;
        private Text _weatherStatusText;
        private Text _statusText;
        private bool _built;

        public UiScreenState ScreenState => UiScreenState.PauseMenu;
        public GameObject RootObject => gameObject;
        public bool IsVisible => gameObject.activeSelf;
        public UserSettingsData CurrentSettings => _settings;
        public WeatherMode CurrentWeatherMode { get; private set; } = WeatherMode.ClearDusk;

        public Button ResumeButton { get; private set; }
        public Button ReturnToMainMenuButton { get; private set; }
        public Button ClearDuskButton { get; private set; }
        public Button NeonRainyNightButton { get; private set; }
        public string DisplayedWeatherStatus => _weatherStatusText != null ? _weatherStatusText.text : string.Empty;

        public event Action OnResumeRequested;
        public event Action OnReturnToMainMenuRequested;
        public event Action<int> OnSaveSlotRequested;
        public event Action<int> OnLoadSlotRequested;
        public event Action<UserSettingsData> OnSettingsChanged;
        public event Action<WeatherMode> OnWeatherModeRequested;

        public void Initialize(Transform parent, UserSettingsData initialSettings = null, IReadOnlyList<SaveSlotSummary> initialSlots = null)
        {
            if (initialSettings != null) _settings = initialSettings.Clone();
            if (initialSlots != null && initialSlots.Count > 0) _slots = new List<SaveSlotSummary>(initialSlots);
            if (_built) return;

            var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            ChineseUiStyleFactory.StretchFull(rt);

            var backdrop = ChineseUiStyleFactory.CreatePanel("PauseBackdrop", transform, new Color(0.02f, 0.04f, 0.08f, 0.80f));
            ChineseUiStyleFactory.StretchFull(backdrop);

            var modal = ChineseUiStyleFactory.CreatePanel("PauseModal", transform, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
            modal.anchorMin = new Vector2(0.14f, 0.12f);
            modal.anchorMax = new Vector2(0.86f, 0.88f);
            modal.offsetMin = Vector2.zero;
            modal.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddVerticalLayout(modal.gameObject, 24, 14f);

            var header = ChineseUiStyleFactory.CreateText("PauseTitle", modal, "游戏已暂停  //  系统设置与多槽位存读档", 24, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft, FontStyle.Bold);
            header.gameObject.AddComponent<LayoutElement>().minHeight = 34f;

            // Body two columns
            var body = new GameObject("BodyColumns", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            body.transform.SetParent(modal, false);
            var bodyLe = body.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.minHeight = 360f;
            var bodyLayout = body.GetComponent<HorizontalLayoutGroup>();
            bodyLayout.spacing = 18f;
            bodyLayout.childControlWidth = true;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandWidth = true;
            bodyLayout.childForceExpandHeight = true;

            // Left column: Settings
            var settingsCol = ChineseUiStyleFactory.CreatePanel("SettingsColumn", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddVerticalLayout(settingsCol.gameObject, 16, 12f);

            var setTitle = ChineseUiStyleFactory.CreateText("SettingsHeader", settingsCol, "操控与音画设置", 18, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
            setTitle.gameObject.AddComponent<LayoutElement>().minHeight = 26f;

            _sensitivitySlider = ChineseUiStyleFactory.CreateSliderRow(
                "PauseSensitivity", settingsCol, "镜头灵敏度", 0.2f, 3.0f, _settings.MouseSensitivity,
                v => $"{v:F2}x",
                v =>
                {
                    _settings.MouseSensitivity = v;
                    EmitSettingsChanged();
                },
                out _sensitivityValueText);

            _volumeSlider = ChineseUiStyleFactory.CreateSliderRow(
                "PauseVolume", settingsCol, "主音量", 0f, 1f, _settings.MasterVolume,
                v => $"{Mathf.RoundToInt(v * 100f)}%",
                v =>
                {
                    _settings.MasterVolume = v;
                    AudioListener.volume = v;
                    EmitSettingsChanged();
                },
                out _volumeValueText);

            var qualTitle = ChineseUiStyleFactory.CreateText("QualityTitle", settingsCol, "画质预设", 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            qualTitle.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var qualBar = new GameObject("QualityButtons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            qualBar.transform.SetParent(settingsCol, false);
            qualBar.AddComponent<LayoutElement>().minHeight = 38f;
            var qLayout = qualBar.GetComponent<HorizontalLayoutGroup>();
            qLayout.spacing = 8f;
            qLayout.childControlWidth = true;
            qLayout.childControlHeight = true;
            qLayout.childForceExpandWidth = true;

            string[] qualLabels = { "低", "中", "高" };
            _qualityButtons.Clear();
            for (int i = 0; i < qualLabels.Length; i++)
            {
                int idx = i;
                var btn = ChineseUiStyleFactory.CreateButton(
                    $"Btn_PauseQuality_{i}", qualBar.transform, qualLabels[i], () => SetQualityLevel(idx), ChineseUiStyleFactory.ButtonNormal, 15, 36f);
                _qualityButtons.Add(btn);
            }

            _weatherStatusText = ChineseUiStyleFactory.CreateText(
                "WeatherModeStatus", settingsCol, "大气天气模式：当前【晴朗黄昏】  (实机按 F6 切换)", 14, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            _weatherStatusText.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var weatherBar = new GameObject("WeatherButtons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            weatherBar.transform.SetParent(settingsCol, false);
            weatherBar.AddComponent<LayoutElement>().minHeight = 38f;
            var wLayout = weatherBar.GetComponent<HorizontalLayoutGroup>();
            wLayout.spacing = 8f;
            wLayout.childControlWidth = true;
            wLayout.childControlHeight = true;
            wLayout.childForceExpandWidth = true;

            ClearDuskButton = ChineseUiStyleFactory.CreateButton(
                "Btn_PauseWeather_ClearDusk", weatherBar.transform, "晴朗黄昏", () => SetWeatherMode(WeatherMode.ClearDusk, notify: true), ChineseUiStyleFactory.ButtonAccent, 15, 36f);
            NeonRainyNightButton = ChineseUiStyleFactory.CreateButton(
                "Btn_PauseWeather_NeonRainyNight", weatherBar.transform, "霓虹雨夜", () => SetWeatherMode(WeatherMode.NeonRainyNight, notify: true), ChineseUiStyleFactory.ButtonNormal, 15, 36f);

            // Right column: Manual Multi-slot Save / Load
            var saveCol = ChineseUiStyleFactory.CreatePanel("SaveLoadColumn", body.transform, ChineseUiStyleFactory.PanelCardBg, ChineseUiStyleFactory.BorderSubtle);
            ChineseUiStyleFactory.AddVerticalLayout(saveCol.gameObject, 16, 10f);

            var saveTitle = ChineseUiStyleFactory.CreateText("SaveHeader", saveCol, "手动多槽位存读档", 18, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            saveTitle.gameObject.AddComponent<LayoutElement>().minHeight = 26f;

            for (int i = 0; i < 3; i++)
            {
                int slotIndex = i + 1;
                _slotRows.Add(BuildSaveSlotRow(saveCol, slotIndex));
            }

            _statusText = ChineseUiStyleFactory.CreateText("PauseStatus", modal, "按 ESC 可随时恢复游玩", 14, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _statusText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            // Footer buttons
            var footer = new GameObject("FooterActions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            footer.transform.SetParent(modal, false);
            footer.AddComponent<LayoutElement>().minHeight = 48f;
            var fLayout = footer.GetComponent<HorizontalLayoutGroup>();
            fLayout.spacing = 16f;
            fLayout.childControlWidth = true;
            fLayout.childControlHeight = true;
            fLayout.childForceExpandWidth = true;

            ResumeButton = ChineseUiStyleFactory.CreateButton(
                "Btn_Resume", footer.transform, "继续游戏 (ESC)", () => OnResumeRequested?.Invoke(), ChineseUiStyleFactory.ButtonAccent, 18, 46f);

            ReturnToMainMenuButton = ChineseUiStyleFactory.CreateButton(
                "Btn_ReturnMainMenu", footer.transform, "返回主菜单", () => OnReturnToMainMenuRequested?.Invoke(), ChineseUiStyleFactory.ButtonDanger, 18, 46f);

            _built = true;
            Refresh();
        }

        private PauseSlotRow BuildSaveSlotRow(Transform parent, int slotIndex)
        {
            var row = ChineseUiStyleFactory.CreatePanel($"PauseSlot_{slotIndex}", parent, new Color(0.07f, 0.11f, 0.18f, 0.92f), ChineseUiStyleFactory.BorderSubtle);
            row.gameObject.AddComponent<LayoutElement>().minHeight = 88f;
            ChineseUiStyleFactory.AddVerticalLayout(row.gameObject, 10, 6f);

            var info = ChineseUiStyleFactory.CreateText("SlotInfo", row, $"存档槽位 {slotIndex} · 空槽位", 14, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            info.rectTransform.sizeDelta = new Vector2(0f, 22f);

            var btns = new GameObject("SlotBtns", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            btns.transform.SetParent(row, false);
            btns.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
            var h = btns.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 10f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;

            int captured = slotIndex;
            var saveBtn = ChineseUiStyleFactory.CreateButton(
                $"Btn_SaveSlot_{slotIndex}", btns.transform, "保存至此槽位", () => HandleSaveSlot(captured), ChineseUiStyleFactory.ButtonAccent, 14, 32f);
            var loadBtn = ChineseUiStyleFactory.CreateButton(
                $"Btn_PauseLoadSlot_{slotIndex}", btns.transform, "读取此槽位", () => HandleLoadSlot(captured), ChineseUiStyleFactory.ButtonNormal, 14, 32f);

            return new PauseSlotRow
            {
                SlotIndex = slotIndex,
                InfoText = info,
                SaveButton = saveBtn,
                LoadButton = loadBtn
            };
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
            RefreshQualityVisuals();
            RefreshWeatherVisuals();
        }

        private void RefreshWeatherVisuals()
        {
            if (_weatherStatusText != null)
            {
                _weatherStatusText.text = $"大气天气模式：当前【{FormatWeatherMode(CurrentWeatherMode)}】  (实机按 F6 切换)";
            }

            if (ClearDuskButton != null)
            {
                var img = ClearDuskButton.GetComponent<Image>();
                if (img != null)
                {
                    img.color = CurrentWeatherMode == WeatherMode.ClearDusk
                        ? ChineseUiStyleFactory.ButtonAccent
                        : ChineseUiStyleFactory.ButtonNormal;
                }
            }

            if (NeonRainyNightButton != null)
            {
                var img = NeonRainyNightButton.GetComponent<Image>();
                if (img != null)
                {
                    img.color = CurrentWeatherMode == WeatherMode.NeonRainyNight
                        ? ChineseUiStyleFactory.ButtonAccent
                        : ChineseUiStyleFactory.ButtonNormal;
                }
            }
        }

        private static string FormatWeatherMode(WeatherMode mode)
        {
            return mode == WeatherMode.NeonRainyNight ? "霓虹雨夜" : "晴朗黄昏";
        }

        public void SetStatusMessage(string message)
        {
            if (_statusText != null) _statusText.text = message ?? string.Empty;
        }

        public Button GetSaveSlotButton(int slotIndex)
        {
            foreach (var r in _slotRows) if (r.SlotIndex == slotIndex) return r.SaveButton;
            return null;
        }

        public Button GetLoadSlotButton(int slotIndex)
        {
            foreach (var r in _slotRows) if (r.SlotIndex == slotIndex) return r.LoadButton;
            return null;
        }

        public void SetQualityLevel(int index)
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
            RefreshQualityVisuals();
            EmitSettingsChanged();
        }

        public void SetWeatherMode(WeatherMode mode, bool notify = true)
        {
            CurrentWeatherMode = mode;
            RefreshWeatherVisuals();
            if (notify)
            {
                SetStatusMessage($"大气光照与天气模式已切换为【{FormatWeatherMode(mode)}】");
                OnWeatherModeRequested?.Invoke(mode);
            }
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (visible) Refresh();
        }

        public void Refresh()
        {
            for (int i = 0; i < _slotRows.Count; i++)
            {
                var row = _slotRows[i];
                var data = i < _slots.Count ? _slots[i] : null;
                if (data == null || !data.Exists)
                {
                    row.InfoText.text = $"存档槽位 {row.SlotIndex}  [空槽位]";
                    row.LoadButton.interactable = false;
                }
                else
                {
                    string state = data.IsCorrupted ? "[损坏]" : "[正常]";
                    row.InfoText.text = $"{data.Label} {state} {data.TimestampText} · {data.SummaryText}";
                    row.LoadButton.interactable = !data.IsCorrupted || data.HasHealthyBackup;
                }
            }
            RefreshQualityVisuals();
            RefreshWeatherVisuals();
        }

        private void RefreshQualityVisuals()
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
        }

        private void HandleSaveSlot(int slotIndex)
        {
            SetStatusMessage($"已保存当前进度至存档槽位 {slotIndex}");
            OnSaveSlotRequested?.Invoke(slotIndex);
        }

        private void HandleLoadSlot(int slotIndex)
        {
            SetStatusMessage($"正在从存档槽位 {slotIndex} 恢复进度...");
            OnLoadSlotRequested?.Invoke(slotIndex);
        }

        private void EmitSettingsChanged()
        {
            OnSettingsChanged?.Invoke(_settings.Clone());
        }
    }
}
