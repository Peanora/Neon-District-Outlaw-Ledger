using NeonDistrict.UI.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NeonDistrict.Tests.EditMode
{
    public class V22ChineseLayoutEditModeTests
    {
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        public void WrappedCardsScrollWithoutDisplacingReturnButton(int width, int height)
        {
            var original = SceneManager.GetActiveScene();
            bool wasDirty = original.isDirty;
            int originalRoots = original.rootCount;
            // Preview scenes can coexist with an unsaved, untitled editor scene.
            var scratch = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                Assert.IsTrue(scratch.isLoaded);
                Assert.AreEqual(original, SceneManager.GetActiveScene());
                root = new GameObject("Layout");
                SceneManager.MoveGameObjectToScene(root, scratch);
                Assert.AreEqual(scratch, root.scene);
                var panel = root.AddComponent<RectTransform>();
                root.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                panel.sizeDelta = new Vector2(width * .35f, height * .65f);
                Assert.IsTrue(ChineseUiStyleFactory.AddVerticalLayout(root).childControlHeight);
                var slider = ChineseUiStyleFactory.CreateSliderRow("音量", panel, "主音量", 0f, 1f,
                    .5f, value => $"{value * 100f:F0}%", null, out var volume);
                slider.value = .75f;
                Assert.AreEqual("75%", volume.text);
                ChineseUiStyleFactory.CreateProgressBar("进度", panel, Color.cyan, Color.black, out var fill);
                Assert.AreEqual(scratch, fill.gameObject.scene);
                var list = ChineseUiStyleFactory.CreateScrollList("合约", panel);
                for (int i = 0; i < 16; i++)
                {
                    var card = ChineseUiStyleFactory.CreatePanel("委托", list, Color.black);
                    ChineseUiStyleFactory.AddVerticalLayout(card.gameObject);
                    ChineseUiStyleFactory.CreateText("内容", card,
                        "街区委托与势力声望\n完成多阶段合约后，请前往安全屋核对本次任务的保证金与结算流水。", 18, Color.white);
                    ChineseUiStyleFactory.CreateButton("接受", card, "接取合约", null);
                }
                var back = ChineseUiStyleFactory.CreateButton("返回", panel, "返回街区", null);
                Assert.AreEqual(scratch, list.gameObject.scene);
                Assert.AreEqual(scratch, back.gameObject.scene);
                var rowRect = ChineseUiStyleFactory.CreateStretchContainer("车库操作", panel);
                rowRect.SetAsFirstSibling();
                var row = rowRect.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.childControlWidth = row.childControlHeight = true;
                row.spacing = 8f;
                foreach (var action in new[] { "合法资金购车", "选定出库驾驶", "回收至车库", "付费修复", "缴纳罚金赎回" })
                    ChineseUiStyleFactory.CreateButton(action, rowRect, action, null, fontSize: 16, height: 30f);
                foreach (var node in root.GetComponentsInChildren<Transform>(true))
                    Assert.AreEqual(scratch, node.gameObject.scene, node.name);
                LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
                LayoutRebuilder.ForceRebuildLayoutImmediate(list);
                foreach (RectTransform button in rowRect)
                {
                    var caption = button.GetComponentInChildren<Text>();
                    Assert.LessOrEqual(button.offsetMax.x, rowRect.rect.width + 1f, button.name);
                    Assert.GreaterOrEqual(caption.rectTransform.rect.height + 1f, caption.preferredHeight, button.name);
                }
                var scroll = list.GetComponentInParent<ScrollRect>();
                Assert.IsNotNull(scroll.viewport.GetComponent<RectMask2D>());
                Assert.Greater(list.rect.height, scroll.viewport.rect.height);
                Assert.GreaterOrEqual(scroll.viewport.offsetMin.y, ((RectTransform)back.transform).offsetMax.y);
                foreach (Transform card in list)
                {
                    var label = card.GetComponentInChildren<Text>();
                    Assert.GreaterOrEqual(label.rectTransform.rect.height + 1f, label.preferredHeight);
                    Assert.GreaterOrEqual(label.rectTransform.offsetMin.y, ((RectTransform)card.GetChild(1)).offsetMax.y);
                }
            }
            finally
            {
                if (root != null && root.scene != scratch)
                    Object.DestroyImmediate(root);
                if (scratch.IsValid())
                    EditorSceneManager.ClosePreviewScene(scratch);
            }

            var restored = SceneManager.GetActiveScene();
            Assert.AreEqual(original, restored);
            Assert.AreEqual(originalRoots, restored.rootCount, "预览控件遗留在原场景");
            Assert.AreEqual(wasDirty, restored.isDirty, "布局测试改变了原场景的脏标记");
            Assert.IsFalse(scratch.isLoaded);
            Assert.IsTrue(root == null, "预览 Canvas 未清理");
        }
    }
}
