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
        public static readonly Color TextSecondary = new Color(0.68f, 0.76f, 0.86f, 1f);
        public static readonly Color ButtonNormal = new Color(0.11f, 0.17f, 0.27f, 0.96f);
        public static readonly Color ButtonHover = new Color(0.16f, 0.26f, 0.40f, 0.98f);
        public static readonly Color ButtonAccent = new Color(0.08f, 0.45f, 0.58f, 0.98f);
        public static readonly Color ButtonDanger = new Color(0.55f, 0.14f, 0.18f, 0.96f);

        private static readonly string[] PreferredChineseOsFonts =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "SimHei",
            "DengXian",
            "PingFang SC",
            "Noto Sans CJK SC",
            "Source Han Sans SC",
            "Arial"
        };

        private static Font _cachedChineseFont;
        private static Sprite _cachedWhiteSprite;
        private static readonly Dictionary<string, Texture2D> KeycapTextureCache =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        public static Font GetChineseFont()
        {
            if (_cachedChineseFont != null)
            {
                return _cachedChineseFont;
            }

            try
            {
                string[] installed = Font.GetOSInstalledFontNames();
                var chosen = new List<string>();
                if (installed != null && installed.Length > 0)
                {
                    var installedSet = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
                    foreach (string candidate in PreferredChineseOsFonts)
                    {
                        if (installedSet.Contains(candidate))
                        {
                            chosen.Add(candidate);
                        }
                    }
                }

                if (chosen.Count > 0)
                {
                    _cachedChineseFont = Font.CreateDynamicFontFromOSFont(chosen.ToArray(), 20);
                }
            }
            catch
            {
                _cachedChineseFont = null;
            }

            if (_cachedChineseFont == null)
            {
                _cachedChineseFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            return _cachedChineseFont;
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

        private static GameObject CreateUiNode(string name, Transform parent)
        {
            var go = new GameObject(name);
#if UNITY_EDITOR
            // Move the empty object before RectTransform or UI callbacks can affect the active scene.
            if (!Application.isPlaying && parent != null && go.scene != parent.gameObject.scene)
            {
                try
                {
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
                }
                catch
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    throw;
                }
            }
#endif
            go.AddComponent<RectTransform>().SetParent(parent, false);
            return go;
        }

        public static Canvas CreateRootCanvas(string name, Transform parent = null, int sortingOrder = 20)
        {
            var go = CreateUiNode(name, parent);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            canvas.pixelPerfect = false;

            var scaler = go.AddComponent<CanvasScaler>();
            go.AddComponent<GraphicRaycaster>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            // Keep the full design area available on both narrow and ultrawide screens.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            return canvas;
        }

        public static EventSystem EnsureEventSystem()
        {
            var existing = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            if (existing != null)
            {
#if ENABLE_INPUT_SYSTEM
                if (existing.GetComponent<InputSystemUIInputModule>() == null)
                {
                    var legacy = existing.GetComponent<StandaloneInputModule>();
                    if (legacy != null) UnityEngine.Object.Destroy(legacy);
                    existing.gameObject.AddComponent<InputSystemUIInputModule>();
                }
#endif
                return existing;
            }

            var go = new GameObject("NeonDistrict_EventSystem", typeof(EventSystem));
            var es = go.GetComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
            return es;
        }

        public static RectTransform CreatePanel(
            string name,
            Transform parent,
            Color backgroundColor,
            Color? borderColor = null)
        {
            var go = CreateUiNode(name, parent);
            var rt = go.GetComponent<RectTransform>();
            var img = go.AddComponent<Image>();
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
            var go = CreateUiNode(name, parent);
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
            var go = CreateUiNode(name, parent);
            var text = go.AddComponent<Text>();
            text.font = GetChineseFont();
            text.text = content ?? string.Empty;
            if (parent != null && parent.TryGetComponent<LayoutGroup>(out _))
                fontSize = Mathf.Max(16, fontSize);
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.fontStyle = style;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = true;
            text.raycastTarget = false;
            // Equal priority lets Text's measured, wrapped height exceed the line minimum.
            var metrics = go.AddComponent<LayoutElement>();
            metrics.layoutPriority = 0;
            metrics.minHeight = Mathf.Ceil(fontSize * 1.4f);
            metrics.preferredHeight = metrics.minHeight;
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
            var go = CreateUiNode(name, parent);
            go.AddComponent<Image>();
            go.AddComponent<Button>();

            var rt = go.GetComponent<RectTransform>();
            if (parent != null && parent.TryGetComponent<LayoutGroup>(out _))
                fontSize = Mathf.Max(16, fontSize);
            height = Mathf.Max(height, Mathf.Ceil(fontSize * 1.4f) + 4f);
            rt.sizeDelta = new Vector2(180f, height);

            var le = go.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            var img = go.GetComponent<Image>();
            img.sprite = GetWhiteSprite();
            Color baseColor = normalColor ?? ButtonNormal;
            img.color = baseColor;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = BorderSubtle;
            outline.effectDistance = new Vector2(1f, -1f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            colors.pressedColor = new Color(0.82f, 0.88f, 0.95f, 1f);
            colors.disabledColor = new Color(0.45f, 0.48f, 0.52f, 0.7f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            btn.colors = colors;

            if (onClick != null)
            {
                btn.onClick.AddListener(() => onClick());
            }

            var txt = CreateText("Label", go.transform, label, fontSize, TextPrimary, TextAnchor.MiddleCenter, FontStyle.Bold);
            float labelWidth = Mathf.Ceil(txt.preferredWidth) + 10f;
            if (parent != null && parent.TryGetComponent<LayoutGroup>(out var layout) &&
                layout is HorizontalOrVerticalLayoutGroup row && row.childControlHeight && row.childControlWidth)
            {
                // Let narrow action rows wrap the caption and report its height to the card.
                var caption = AddVerticalLayout(go, 2, 0f);
                caption.padding = new RectOffset(5, 5, 2, 2);
                caption.childForceExpandHeight = true;
                le.layoutPriority = caption.layoutPriority;
                le.minWidth = Mathf.Min(labelWidth, fontSize * 4f + 10f);
            }
            else
            {
                StretchFull(txt.rectTransform, 2f);
                le.minWidth = labelWidth;
            }
            return btn;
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

            var fillGo = CreateUiNode("Fill", bg);
            var fillRt = fillGo.GetComponent<RectTransform>();
            StretchFull(fillRt, 1f);

            fillImage = fillGo.AddComponent<Image>();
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

            var header = CreateUiNode("Header", row);
            var hLayout = header.AddComponent<HorizontalLayoutGroup>();
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = false;

            var title = CreateText("Title", header.transform, label, 16, TextPrimary, TextAnchor.MiddleLeft);
            title.GetComponent<LayoutElement>().minHeight = 22f;

            string formatted = valueFormatter != null ? valueFormatter(initialValue) : initialValue.ToString("F2");
            valueText = CreateText("Value", header.transform, formatted, 16, AccentCyan, TextAnchor.MiddleRight, FontStyle.Bold);
            valueText.GetComponent<LayoutElement>().minHeight = 22f;

            var sliderGo = CreateUiNode("Slider", row);
            var sliderLe = sliderGo.AddComponent<LayoutElement>();
            sliderLe.minHeight = 24f;
            sliderLe.preferredHeight = 24f;

            var bg = CreatePanel("Background", sliderGo.transform, new Color(0.16f, 0.22f, 0.32f, 1f));
            bg.anchorMin = new Vector2(0f, 0.3f);
            bg.anchorMax = new Vector2(1f, 0.7f);
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;

            var fillAreaRt = CreateStretchContainer("FillArea", sliderGo.transform);
            fillAreaRt.anchorMin = new Vector2(0f, 0.3f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.7f);
            fillAreaRt.offsetMin = Vector2.zero;
            fillAreaRt.offsetMax = Vector2.zero;

            var fill = CreatePanel("Fill", fillAreaRt, AccentCyan);
            StretchFull(fill);

            var handleAreaRt = CreateStretchContainer("HandleSlideArea", sliderGo.transform);

            var handle = CreatePanel("Handle", handleAreaRt, TextPrimary, AccentCyan);
            handle.sizeDelta = new Vector2(16f, 22f);

            var slider = sliderGo.AddComponent<Slider>();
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

            var rawGo = CreateUiNode("KeyIcon", keyCap);
            var rawRt = rawGo.GetComponent<RectTransform>();
            StretchFull(rawRt, 1f);
            var raw = rawGo.AddComponent<RawImage>();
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

        public static RectTransform CreateScrollList(string name, Transform parent, int padding = 4, float spacing = 8f)
        {
            var viewport = CreatePanel(name + "Viewport", parent, Color.clear);
            var size = viewport.gameObject.AddComponent<LayoutElement>();
            size.minHeight = 80f;
            size.flexibleHeight = 1f;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = CreateStretchContainer(name, viewport);
            content.anchorMin = Vector2.up;
            content.pivot = new Vector2(0.5f, 1f);
            AddVerticalLayout(content.gameObject, padding, spacing);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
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
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }
    }
}
