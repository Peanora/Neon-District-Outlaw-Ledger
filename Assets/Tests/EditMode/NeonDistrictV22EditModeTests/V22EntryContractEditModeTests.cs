using System.Reflection;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.EditMode
{
    public class V22EntryContractEditModeTests
    {
        [Test]
        public void BothEntryPointsRunEvenWithoutSceneReload()
        {
            foreach (var entry in new System.Action[] {
                NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad,
                GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad })
            {
                var hook = entry.Method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
                Assert.IsNotNull(hook, entry.Method.Name);
                Assert.AreEqual(RuntimeInitializeLoadType.AfterSceneLoad, hook.loadType, entry.Method.Name);
            }
        }

        [Test]
        public void OnlyGameplayOwnsInputAndRunsTime()
        {
            foreach (UiScreenState state in System.Enum.GetValues(typeof(UiScreenState)))
            {
                var screen = UiScreenCatalog.Get(state);
                Assert.AreEqual(state, screen.State);
                bool playing = state == UiScreenState.GameplayHud;
                Assert.AreEqual(playing, screen.LocksCursor, screen.PanelId);
                Assert.AreEqual(!playing, screen.BlocksGameplayInput, screen.PanelId);
                Assert.AreEqual(!playing, screen.PausesTime, screen.PanelId);
                StringAssert.IsMatch("[一-龥]", screen.DisplayNameZh);
            }
        }
    }
}
