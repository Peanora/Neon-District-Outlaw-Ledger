using System;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class ChineseUiStyleEditModeTests
    {
        [Test]
        public void ReadableFontIsReusableAndCoversMenuAndTerminalLabels()
        {
            // This EditMode assembly has no direct reference to NeonDistrict.UI.
            var factory = Type.GetType("NeonDistrict.UI.Core.ChineseUiStyleFactory, NeonDistrict.UI", true);
            var resolve = factory.GetMethod("TryResolveReadableFont", new[] { typeof(Font).MakeByRefType() });
            Assert.IsNotNull(resolve);
            Assert.IsTrue(resolve.IsStatic && resolve.GetParameters()[0].IsOut);
            var args = new object[] { null };
            bool resolved = (bool)resolve.Invoke(null, args);
            var font = (Font)args[0];
            Assert.AreSame(font, factory.GetMethod("GetChineseFont").Invoke(null, null));
            if (!resolved)
            {
                Assert.IsNull(font, "缺字时禁止回退到不支持中文的字体");
                return;
            }

            Assert.IsTrue(font && font.dynamic);
            foreach (char glyph in "霓虹街区法外账本新建游戏基础设置暂停继续存档车库驾驶银行合约军械核查")
                Assert.IsTrue(font.HasCharacter(glyph), $"{font.name} 缺少 {glyph}");
        }
    }
}
