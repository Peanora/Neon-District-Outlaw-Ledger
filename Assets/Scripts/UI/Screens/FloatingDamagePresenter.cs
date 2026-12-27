using System.Collections.Generic;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.UI.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.UI.Screens
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class FloatingDamagePresenter : MonoBehaviour
    {
        private const float Lifetime = .8f;
        private sealed class Entry
        {
            public Text Label;
            public Outline Border;
            public Vector2 Origin;
            public float Start;
        }

        private readonly List<Entry> _pool = new List<Entry>();
        public int ActiveCount { get; private set; }

        public bool TryShow(CombatFeedback feedback, Camera worldCamera)
        {
            if (!isActiveAndEnabled || !feedback.Fired || !feedback.HitEnemy ||
                feedback.ActualDamage <= 0 || !worldCamera) return false;

            var screen = worldCamera.WorldToScreenPoint(feedback.HitPoint);
            if (!(screen.z > 0 && screen.z >= worldCamera.nearClipPlane && screen.z <= worldCamera.farClipPlane) ||
                !worldCamera.pixelRect.Contains(screen)) return false;

            var rect = (RectTransform)transform;
            var canvas = GetComponentInParent<Canvas>();
            var uiCamera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, uiCamera, out var local) ||
                !float.IsFinite(local.x) || !float.IsFinite(local.y))
                return false;

            if (ActiveCount == _pool.Count)
            {
                var label = ChineseUiStyleFactory.CreateText("FloatingDamage", rect, "", 26,
                    Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                label.rectTransform.sizeDelta = new Vector2(260, 54);
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = rect.pivot;
                var shadow = label.gameObject.AddComponent<Shadow>();
                shadow.effectDistance = new Vector2(2, -3);
                _pool.Add(new Entry { Label = label, Border = label.gameObject.AddComponent<Outline>() });
            }

            var entry = _pool[ActiveCount++];
            entry.Start = Time.unscaledTime;
            entry.Origin = local;
            entry.Label.rectTransform.anchoredPosition = local;
            entry.Label.text = $"-{feedback.ActualDamage}";
            entry.Label.fontSize = feedback.KnockedDown ? 34 : 26;
            entry.Label.color = feedback.KnockedDown ? new Color(1, .82f, .15f) : Color.white;
            entry.Border.effectColor = feedback.KnockedDown ? new Color(.85f, .04f, .04f) : Color.black;
            entry.Label.gameObject.SetActive(true);
            return true;
        }

        private void Update()
        {
            for (int i = ActiveCount - 1; i >= 0; i--)
            {
                var entry = _pool[i];
                float t = (Time.unscaledTime - entry.Start) / Lifetime;
                if (t >= 1)
                {
                    entry.Label.gameObject.SetActive(false);
                    _pool[i] = _pool[--ActiveCount];
                    _pool[ActiveCount] = entry;
                    continue;
                }
                entry.Label.rectTransform.anchoredPosition = entry.Origin + Vector2.up * (88 * t);
                var color = entry.Label.color;
                color.a = 1 - t * t;
                entry.Label.color = color;
            }
        }

        public void Clear()
        {
            while (ActiveCount > 0)
                _pool[--ActiveCount].Label.gameObject.SetActive(false);
        }

        private void OnDisable() => Clear();
    }
}
