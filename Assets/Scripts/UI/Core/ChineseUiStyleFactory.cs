using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace NeonDistrict.UI.Core
{
    public static class ChineseUiStyleFactory
    {
        public static readonly Color BackdropDark = new Color(0.03f, 0.05f, 0.09f, 0.90f);
        public static readonly Color PanelBg = new Color(0.06f, 0.09f, 0.15f, 0.92f);
        public static readonly Color PanelCardBg = new Color(0.09f, 0.13f, 0.21f, 0.94f);
        public static readonly Color BorderSubtle = new Color(0.22f, 0.34f, 0.48f, 0.72f);
        public static readonly Color AccentCyan = new Color(0.13f, 0.83f, 0.93f, 1f);
        public static readonly Color AccentAmber = new Color(0.96f, 0.62f, 0.07f, 1f);
        public static readonly Color AccentCrimson = new Color(0.94f, 0.27f, 0.27f, 1f);
        public static readonly Color AccentEmerald = new Color(0.06f, 0.73f, 0.51f, 1f);
        public static readonly Color TextPrimary = new Color(0.95f, 0.97f, 1.0f, 1f);
        public static readonly Color TextSecondary = new Color(0.77f, 0.83f, 0.92f, 1f);
        public static readonly Color ButtonNormal = new Color(0.11f, 0.17f, 0.27f, 0.96f);
        public static readonly Color ButtonHover = new Color(0.15f, 0.32f, 0.46f, 1f);
        public static readonly Color ButtonAccent = new Color(0.02f, 0.39f, 0.50f, 1f);
        public static readonly Color ButtonDanger = new Color(0.55f, 0.14f, 0.18f, 0.96f);

        private static readonly string[] PreferredChineseOsFonts =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "微软雅黑",
            "SimHei",
            "黑体",
            "DengXian",
            "PingFang SC",
            "Noto Sans CJK SC",
            "Noto Sans SC",
            "Source Han Sans SC",
            "SimSun",
            "宋体"
        };

        private const string RequiredGlyphs =
            "霓虹街区法外账本主菜单新建游戏基础设置退出读取保存删除档槽位暂停继续返回完成" +
            "鼠标灵敏度音量画质新手引导开启关闭移动跳跃瞄准射击驾驶车辆上下刹转向加速" +
            "安全屋终端现金银行黑钱洗钱战术地图合约军械配装武器弹药护甲生命通缉星级车库购入出修复" +
            "天气晴朗黄昏雨夜总核查刷新收起系统一致性0123456789WASDEF";
        private static Font _cachedChineseFont;
        private static bool _fontUnavailable;
        private static Sprite _cachedWhiteSprite;
        private static readonly Dictionary<string, Texture2D> KeycapTextureCache =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        private static bool SupportsUi(Font font)
        {
            if (!font || !font.dynamic) return false;
            foreach (char glyph in RequiredGlyphs)
                if (!font.HasCharacter(glyph)) return false;
            return true;
        }

        public static bool TryResolveReadableFont(out Font font)
        {
            font = _cachedChineseFont;
            if (font) return true;
            font = null;
            if (_fontUnavailable) return false;

            foreach (var bundled in Resources.LoadAll<Font>("Fonts"))
                if (SupportsUi(bundled))
                {
                    font = _cachedChineseFont = bundled;
                    return true;
                }

            try
            {
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames() ?? Array.Empty<string>(),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var name in PreferredChineseOsFonts)
                {
                    if (!installed.Contains(name)) continue;
                    var candidate = Font.CreateDynamicFontFromOSFont(name, 20);
                    if (SupportsUi(candidate))
                    {
                        font = _cachedChineseFont = candidate;
                        return true;
                    }
                    if (!candidate) continue;
                    if (Application.isPlaying) UnityEngine.Object.Destroy(candidate);
                    else UnityEngine.Object.DestroyImmediate(candidate);
                }
            }
            catch (UnityException ex)
            {
                Debug.LogWarning($"无法访问系统字体：{ex.Message}");
            }

            _fontUnavailable = true;
            Debug.LogWarning("缺少可显示简体中文的动态字体。请安装微软雅黑或将中文字体放入 Resources/Fonts。");
            return false;
        }

        public static Font GetChineseFont()
        {
            TryResolveReadableFont(out var font);
            return font;
        }

        public static Sprite GetWhiteSprite()
        {
            if (_cachedWhiteSprite != null)
            {
                return _cachedWhiteSprite;
            }

            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = "NeonDistrict_UI_White",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[16];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(255, 255, 255, 255);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);

            _cachedWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            _cachedWhiteSprite.name = "NeonDistrict_UI_WhiteSprite";
            return _cachedWhiteSprite;
        }

        public static Texture2D TryLoadKeycapTexture(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName)) return null;
            string normalized = keyName.Trim().ToLowerInvariant();
            if (normalized == "esc") normalized = "escape";

            if (KeycapTextureCache.TryGetValue(normalized, out var cached))
            {
                return cached;
            }

            Texture2D tex = null;
#if UNITY_EDITOR
            string path = $"Assets/ExternalAssets/Realistic/UI_InputPrompts/Keyboard & Mouse/Default/keyboard_{normalized}.png";
            tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
#endif
            KeycapTextureCache[normalized] = tex;
            return tex;
        }

        public static Canvas CreateRootCanvas(string name, Transform parent = null, int sortingOrder = 20)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            canvas.pixelPerfect = true;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.75f;

            return canvas;
        }

        public static EventSystem EnsureEventSystem()
        {
            var es = EventSystem.current;
            if (!es) es = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            if (es == null) es = new GameObject("NeonDistrict_EventSystem").AddComponent<EventSystem>();
            var go = es.gameObject;
            es.enabled = true;
#if ENABLE_INPUT_SYSTEM
            var legacy = go.GetComponent<StandaloneInputModule>();
            if (legacy) legacy.enabled = false;
            if (!go.TryGetComponent(out InputSystemUIInputModule module)) module = go.AddComponent<InputSystemUIInputModule>();
            if (module.actionsAsset == null) module.AssignDefaultActions();
#else
            if (!go.TryGetComponent(out StandaloneInputModule module)) module = go.AddComponent<StandaloneInputModule>();
#endif
            module.enabled = true;
            return es;
        }

        public static RectTransform CreatePanel(
            string name,
            Transform parent,
            Color backgroundColor,
            Color? borderColor = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            var img = go.GetComponent<Image>();
            img.sprite = GetWhiteSprite();
            img.type = Image.Type.Simple;
            img.color = backgroundColor;

            if (borderColor.HasValue)
            {
                var outline = go.AddComponent<Outline>();
                outline.effectColor = borderColor.Value;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }

            return rt;
        }

        public static RectTransform CreateStretchContainer(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            StretchFull(rt);
            return rt;
        }

        public static void StretchFull(RectTransform rt, float padding = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padding, padding);
            rt.offsetMax = new Vector2(-padding, -padding);
        }

        public static Text CreateText(
            string name,
            Transform parent,
            string content,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.MiddleLeft,
            FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = GetChineseFont();
            text.text = content ?? string.Empty;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.fontStyle = style;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = true;
            text.raycastTarget = false;
            return text;
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            string label,
            Action onClick,
            Color? normalColor = null,
            int fontSize = 18,
            float height = 42f)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(180f, height);

            var le = go.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            var img = go.GetComponent<Image>();
            img.sprite = GetWhiteSprite();
            img.color = Color.white;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = BorderSubtle;
            outline.effectDistance = new Vector2(1f, -1f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            ApplyButtonColors(btn, normalColor ?? ButtonNormal);

            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            var txt = CreateText("Label", go.transform, label, Mathf.Max(16, fontSize), TextPrimary, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(txt.rectTransform, 3f);
            return btn;
        }

        public static void UpdateToggleVisual(Button button, bool active)
        {
            if (button) ApplyButtonColors(button, active ? ButtonAccent : ButtonNormal);
        }

        private static void ApplyButtonColors(Button button, Color normal)
        {
            var colors = button.colors;
            colors.normalColor = normal;
            colors.highlightedColor = normal == ButtonNormal ? ButtonHover : Color.Lerp(normal, Color.white, 0.09f);
            colors.selectedColor = Color.Lerp(normal, colors.highlightedColor, 0.65f);
            colors.pressedColor = Color.Lerp(normal, Color.black, 0.5f);
            colors.disabledColor = new Color(0.18f, 0.20f, 0.24f, 0.65f);
            colors.fadeDuration = 0.055f;
            button.colors = colors;
        }

        public static RectTransform CreateProgressBar(
            string name,
            Transform parent,
            Color fillColor,
            Color backgroundColor,
            out Image fillImage,
            float height = 14f)
        {
            var bg = CreatePanel(name, parent, backgroundColor, BorderSubtle);
            bg.sizeDelta = new Vector2(200f, height);
            var le = bg.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(bg, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            StretchFull(fillRt, 1f);

            fillImage = fillGo.GetComponent<Image>();
            fillImage.sprite = GetWhiteSprite();
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            fillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImage.fillAmount = 1f;
            fillImage.color = fillColor;
            fillImage.raycastTarget = false;
            return bg;
        }

        public static Slider CreateSliderRow(
            string name,
            Transform parent,
            string label,
            float minValue,
            float maxValue,
            float initialValue,
            Func<float, string> valueFormatter,
            Action<float> onChanged,
            out Text valueText)
        {
            var row = CreatePanel(name, parent, new Color(0.08f, 0.12f, 0.19f, 0.75f));
            var rowLayout = row.gameObject.AddComponent<VerticalLayoutGroup>();
            rowLayout.padding = new RectOffset(12, 12, 8, 8);
            rowLayout.spacing = 6f;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = true;
            rowLayout.childForceExpandHeight = false;

            var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            header.transform.SetParent(row, false);
            var hLayout = header.GetComponent<HorizontalLayoutGroup>();
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = false;

            var title = CreateText("Title", header.transform, label, 16, TextPrimary, TextAnchor.MiddleLeft);
            title.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            string formatted = valueFormatter != null ? valueFormatter(initialValue) : initialValue.ToString("F2");
            valueText = CreateText("Value", header.transform, formatted, 16, AccentCyan, TextAnchor.MiddleRight, FontStyle.Bold);
            valueText.gameObject.AddComponent<LayoutElement>().minHeight = 22f;

            var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(Image), typeof(Slider));
            sliderGo.transform.SetParent(row, false);
            sliderGo.GetComponent<Image>().color = Color.clear;
            var sliderLe = sliderGo.AddComponent<LayoutElement>();
            sliderLe.minHeight = 24f;
            sliderLe.preferredHeight = 24f;

            var bg = CreatePanel("Background", sliderGo.transform, new Color(0.16f, 0.22f, 0.32f, 1f));
            bg.anchorMin = new Vector2(0f, 0.3f);
            bg.anchorMax = new Vector2(1f, 0.7f);
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;

            var fillArea = new GameObject("FillArea", typeof(RectTransform));
            fillArea.transform.SetParent(sliderGo.transform, false);
            var fillAreaRt = fillArea.GetComponent<RectTransform>();
            fillAreaRt.anchorMin = new Vector2(0f, 0.3f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.7f);
            fillAreaRt.offsetMin = Vector2.zero;
            fillAreaRt.offsetMax = Vector2.zero;

            var fill = CreatePanel("Fill", fillAreaRt, AccentCyan);
            StretchFull(fill);

            var handleArea = new GameObject("HandleSlideArea", typeof(RectTransform));
            handleArea.transform.SetParent(sliderGo.transform, false);
            var handleAreaRt = handleArea.GetComponent<RectTransform>();
            StretchFull(handleAreaRt);

            var handle = CreatePanel("Handle", handleAreaRt, TextPrimary, AccentCyan);
            handle.sizeDelta = new Vector2(16f, 0f);

            var slider = sliderGo.GetComponent<Slider>();
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.value = Mathf.Clamp(initialValue, minValue, maxValue);
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();

            Text capturedValueText = valueText;
            slider.onValueChanged.AddListener(v =>
            {
                if (capturedValueText != null)
                {
                    capturedValueText.text = valueFormatter != null ? valueFormatter(v) : v.ToString("F2");
                }
                onChanged?.Invoke(v);
            });

            return slider;
        }

        public static RectTransform CreateKeycapBadge(
            string name,
            Transform parent,
            string keyLabel,
            string actionLabel,
            out Text keyText,
            out Text actionText)
        {
            var container = CreatePanel(name, parent, new Color(0.05f, 0.08f, 0.14f, 0.88f), BorderSubtle);
            var hLayout = container.gameObject.AddComponent<HorizontalLayoutGroup>();
            hLayout.padding = new RectOffset(8, 10, 4, 4);
            hLayout.spacing = 6f;
            hLayout.childAlignment = TextAnchor.MiddleLeft;
            hLayout.childControlWidth = false;
            hLayout.childControlHeight = false;

            var keyCap = CreatePanel("KeyCap", container, new Color(0.15f, 0.22f, 0.34f, 1f), AccentCyan);
            keyCap.sizeDelta = new Vector2(28f, 26f);

            var rawGo = new GameObject("KeyIcon", typeof(RectTransform), typeof(RawImage));
            rawGo.transform.SetParent(keyCap, false);
            var rawRt = rawGo.GetComponent<RectTransform>();
            StretchFull(rawRt, 1f);
            var raw = rawGo.GetComponent<RawImage>();
            raw.raycastTarget = false;
            rawGo.SetActive(false);

            keyText = CreateText("KeyLabel", keyCap, keyLabel, 13, TextPrimary, TextAnchor.MiddleCenter, FontStyle.Bold);
            keyText.horizontalOverflow = HorizontalWrapMode.Overflow;
            StretchFull(keyText.rectTransform);

            actionText = CreateText("ActionLabel", container, actionLabel, 14, TextPrimary, TextAnchor.MiddleLeft);
            actionText.horizontalOverflow = HorizontalWrapMode.Overflow;
            actionText.rectTransform.sizeDelta = new Vector2(56f, 24f);

            UpdateKeycapBadge(container, keyText, actionText, keyLabel, actionLabel);
            return container;
        }

        public static void UpdateKeycapBadge(
            RectTransform container,
            Text keyText,
            Text actionText,
            string keyLabel,
            string actionLabel,
            float minContainerWidth = 0f)
        {
            if (container == null) return;

            string safeKey = string.IsNullOrWhiteSpace(keyLabel) ? "E" : keyLabel.Trim();
            string safeAction = actionLabel ?? string.Empty;

            var keyCap = container.Find("KeyCap") as RectTransform;
            var keyIconTransform = keyCap != null ? keyCap.Find("KeyIcon") : null;
            var keyIcon = keyIconTransform != null ? keyIconTransform.GetComponent<RawImage>() : null;

            var iconTex = TryLoadKeycapTexture(safeKey);
            bool hasIcon = iconTex != null;

            if (keyIcon != null)
            {
                keyIcon.texture = iconTex;
                keyIcon.gameObject.SetActive(hasIcon);
            }

            float keyWidth = 28f;
            if (keyText != null)
            {
                keyText.text = safeKey;
                keyText.horizontalOverflow = HorizontalWrapMode.Overflow;
                keyText.color = hasIcon ? new Color(1f, 1f, 1f, 0.01f) : TextPrimary;
                float estimatedKeyWidth = EstimateTextWidth(safeKey, keyText.fontSize);
                float preferredKeyWidth = keyText.preferredWidth;
                keyWidth = hasIcon
                    ? Mathf.Max(28f, safeKey.Length * 11f + 12f)
                    : Mathf.Max(28f, Mathf.Max(estimatedKeyWidth, preferredKeyWidth) + 14f);
            }

            if (keyCap != null)
            {
                float keyHeight = keyCap.sizeDelta.y > 0f ? keyCap.sizeDelta.y : 26f;
                keyCap.sizeDelta = new Vector2(Mathf.Ceil(keyWidth), keyHeight);
            }

            float actionWidth = 56f;
            if (actionText != null)
            {
                actionText.text = safeAction;
                actionText.horizontalOverflow = HorizontalWrapMode.Overflow;
                float estimatedActionWidth = EstimateTextWidth(safeAction, actionText.fontSize);
                float preferredActionWidth = actionText.preferredWidth;
                actionWidth = Mathf.Max(56f, Mathf.Max(estimatedActionWidth, preferredActionWidth) + 12f);
                float actionHeight = actionText.rectTransform.sizeDelta.y > 0f ? actionText.rectTransform.sizeDelta.y : 24f;
                actionText.rectTransform.sizeDelta = new Vector2(Mathf.Ceil(actionWidth), actionHeight);
            }

            var hLayout = container.GetComponent<HorizontalLayoutGroup>();
            float padLeft = hLayout != null ? hLayout.padding.left : 8f;
            float padRight = hLayout != null ? hLayout.padding.right : 10f;
            float spacing = hLayout != null ? hLayout.spacing : 6f;
            float computedWidth = Mathf.Ceil(padLeft + keyWidth + spacing + actionWidth + padRight);
            float containerHeight = container.sizeDelta.y > 0f ? container.sizeDelta.y : 38f;
            container.sizeDelta = new Vector2(Mathf.Max(minContainerWidth, computedWidth), containerHeight);

            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
        }

        private static float EstimateTextWidth(string text, int fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float width = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c > 127)
                {
                    width += fontSize * 1.05f;
                }
                else if (char.IsWhiteSpace(c))
                {
                    width += fontSize * 0.35f;
                }
                else
                {
                    width += fontSize * 0.62f;
                }
            }
            return width;
        }

        // HUD widgets use explicit RectTransform heights. Menus and terminal rows use LayoutElement.
        public static VerticalLayoutGroup AddPanelLayout(GameObject target, int padding, float spacing)
        {
            var layout = AddVerticalLayout(target, padding, spacing);
            layout.childControlHeight = true;
            return layout;
        }

        public static void AddPanelColumn(RectTransform column, float weight)
        {
            // Keep long, changing ledger lines from resizing the adjacent controls.
            var size = column.gameObject.AddComponent<LayoutElement>();
            size.preferredWidth = 0f;
            size.flexibleWidth = weight;
            AddPanelLayout(column.gameObject, 14, 10f);
        }

        public static RectTransform AddScrollContent(RectTransform viewport, int padding, float spacing)
        {
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = CreateStretchContainer("Content", viewport);
            content.anchorMin = Vector2.up;
            content.pivot = new Vector2(0.5f, 1f);
            AddPanelLayout(content.gameObject, padding, spacing);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 42f;
            return content;
        }

        public static VerticalLayoutGroup AddVerticalLayout(GameObject target, int padding = 14, float spacing = 10f)
        {
            var layout = target.GetComponent<VerticalLayoutGroup>() ?? target.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }
    }
}
