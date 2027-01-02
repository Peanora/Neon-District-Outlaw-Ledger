using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class V23TacticalMapAndHudEditModeTests
    {
        private readonly List<Object> _createdObjects = new List<Object>();
        private string _tempSaveDir;

        [SetUp]
        public void SetUp()
        {
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_V23UiEditTests_" + System.Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();

            if (!string.IsNullOrEmpty(_tempSaveDir) && Directory.Exists(_tempSaveDir))
            {
                try { Directory.Delete(_tempSaveDir, true); } catch { }
            }
        }

        [Test]
        public void MinimapZoom_SwitchesSmoothlyBetweenOnFootAndDriving_AndRecalculatesBlips()
        {
            Canvas canvas = CreateTestCanvas();
            var hudGo = new GameObject("TestGameplayHud", typeof(RectTransform));
            _createdObjects.Add(hudGo);
            var hud = hudGo.AddComponent<GameplayHudPanel>();
            hud.Initialize(canvas.transform);

            var snap = new HudSnapshot
            {
                IsDriving = false,
                PlayerWorldPosition = Vector3.zero,
                PlayerYawDegrees = 45f,
                Blips = new List<RadarBlipData>
                {
                    new RadarBlipData(RadarBlipKind.ContractObjective, "神秘交易点", new Vector3(30f, 0f, 0f))
                }
            };
            hud.ApplySnapshot(snap);
            hud.StepMinimapZoom(0f, immediate: true);

            Assert.AreEqual(GameplayHudPanel.OnFootZoomRange, hud.CurrentZoomRange, 0.01f);
            Assert.IsTrue(hud.TryGetBlipRadarPosition(RadarBlipKind.ContractObjective, out Vector2 onFootBlipPos));
            Assert.Greater(onFootBlipPos.x, 30f, "OnFoot zoom should place 30m target further from radar center.");
            StringAssert.Contains("步行", hud.DisplayedZoomRangeText);

            // Switch to Driving -> smooth interpolation toward larger DrivingZoomRange
            snap.IsDriving = true;
            snap.SpeedKmh = 68f;
            hud.ApplySnapshot(snap);

            hud.StepMinimapZoom(0.15f);
            Assert.Greater(hud.CurrentZoomRange, GameplayHudPanel.OnFootZoomRange, "Zoom should smoothly expand on driving.");
            Assert.Less(hud.CurrentZoomRange, GameplayHudPanel.DrivingZoomRange, "Small dt should interpolate rather than snap.");

            hud.StepMinimapZoom(2.0f);
            Assert.AreEqual(GameplayHudPanel.DrivingZoomRange, hud.CurrentZoomRange, 0.1f);
            Assert.Greater(GameplayHudPanel.DrivingZoomRange, GameplayHudPanel.OnFootZoomRange);
            StringAssert.Contains("驾驶", hud.DisplayedZoomRangeText);

            Assert.IsTrue(hud.TryGetBlipRadarPosition(RadarBlipKind.ContractObjective, out Vector2 drivingBlipPos));
            Assert.Less(drivingBlipPos.x, onFootBlipPos.x, "Wider driving zoom range must pull the same world blip closer to radar center.");

            // Switch back to OnFoot
            snap.IsDriving = false;
            hud.ApplySnapshot(snap);
            hud.StepMinimapZoom(2.0f);
            Assert.AreEqual(GameplayHudPanel.OnFootZoomRange, hud.CurrentZoomRange, 0.1f);
        }

        [Test]
        public void MinimapPoliceLayersAndAlerts_RenderPoliceSearchZoneRoadblocksNavAndTailingWarnings()
        {
            Canvas canvas = CreateTestCanvas();
            var hudGo = new GameObject("TestGameplayHudLayers", typeof(RectTransform));
            _createdObjects.Add(hudGo);
            var hud = hudGo.AddComponent<GameplayHudPanel>();
            hud.Initialize(canvas.transform);

            var snap = new HudSnapshot
            {
                IsDriving = true,
                PlayerWorldPosition = new Vector3(0f, 0f, 0f),
                PlayerYawDegrees = 90f,
                WaypointWorldPosition = new Vector3(40f, 0f, 35f),
                NavigationPathWorldPoints = new List<Vector3>
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(0f, 0f, 35f),
                    new Vector3(40f, 0f, 35f)
                },
                DiscoveredPolicePositions = new List<Vector3>
                {
                    new Vector3(18f, 0f, 12f),
                    new Vector3(-22f, 0f, 15f)
                },
                RoadblockPositions = new List<Vector3>
                {
                    new Vector3(36f, 0f, 0f),
                    new Vector3(0f, 0f, -36f)
                },
                HasPoliceSearchZone = true,
                PoliceSearchCenter = new Vector3(10f, 0f, -8f),
                PoliceSearchRadius = 28f,
                PoliceSearchRemainingSeconds = 14.2f,
                PursuitPhaseLabel = "区域搜索",
                IsPlayerInCover = true,
                IsShadowTrailActive = true,
                ShadowTrailStage = ShadowTrailStage.Tailing,
                ShadowTrailTargetBehavior = ShadowTrailTargetBehavior.Rerouting,
                ShadowTrailDistanceMeters = 9f,
                ShadowTrailSuspicionNormalized = 0.72f,
                ShadowTrailTooCloseWarning = true
            };

            hud.ApplySnapshot(snap);
            hud.StepMinimapZoom(0f, immediate: true);

            Assert.AreEqual(2, hud.ActivePoliceBlipCount);
            Assert.AreEqual(2, hud.ActiveRoadblockBlipCount);
            Assert.IsTrue(hud.IsSearchZoneHighlighted);
            Assert.Greater(hud.SearchZoneRadarDiameterPx, 10f);
            Assert.GreaterOrEqual(hud.ActiveNavSegmentCount, 2, "Dynamic navigation polyline should render multi-segment route.");
            Assert.IsTrue(hud.TacticalAlertRoot.activeSelf);
            StringAssert.Contains("尾随过近预警", hud.DisplayedTailingAlert);
            StringAssert.Contains("变道反跟踪", hud.DisplayedTailingAlert);
            StringAssert.Contains("区域搜索", hud.DisplayedPursuitAlert);
            StringAssert.Contains("掩体隐蔽", hud.DisplayedPursuitAlert);
        }

        [Test]
        public void TacticalMapContractPanel_AcceptsShadowTrailAndDisplaysDualBranchComparison()
        {
            GameDomainSession session = CreateSession();
            Canvas canvas = CreateTestCanvas();

            var panelGo = new GameObject("TestTacticalPanel", typeof(RectTransform));
            _createdObjects.Add(panelGo);
            var panel = panelGo.AddComponent<TacticalMapContractPanel>();
            panel.Initialize(canvas.transform, session);

            ContractOperationResult acceptRes = panel.AcceptContract(ContractStateMachine.ShadowTrailContractId, "v23_test_accept_st");
            Assert.IsTrue(acceptRes.Ok, acceptRes.ErrorMessage);
            Assert.IsFalse(panel.ShadowTrailChoicePanelRoot.activeSelf, "Choice panel should stay hidden before intel is acquired.");

            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.Tailing, "v23_st_tail").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, "v23_st_inv").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "v23_st_intel").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "v23_st_choice").Ok);
            panel.Refresh();

            Assert.IsTrue(panel.ShadowTrailChoicePanelRoot.activeSelf, "Dual-branch choice UI must appear once intel is acquired.");
            StringAssert.Contains("交给雇主", panel.EmployerChoiceComparisonText);
            StringAssert.Contains("声望", panel.EmployerChoiceComparisonText);
            StringAssert.Contains("后续交易价格", panel.EmployerChoiceComparisonText);
            StringAssert.Contains("折扣", panel.EmployerChoiceComparisonText);

            StringAssert.Contains("出售给敌对势力", panel.RivalChoiceComparisonText);
            StringAssert.Contains("声望", panel.RivalChoiceComparisonText);
            StringAssert.Contains("后续交易价格", panel.RivalChoiceComparisonText);

            ContractOperationResult choiceRes = panel.ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.DeliverToEmployer, "v23_st_pick_emp");
            Assert.IsTrue(choiceRes.Ok, choiceRes.ErrorMessage);
            Assert.AreEqual(ShadowTrailStage.Extracting, session.Contracts.ActiveContract.ShadowTrailStage);
            Assert.AreEqual(ShadowTrailDeliveryChoice.DeliverToEmployer, session.Contracts.ActiveContract.ShadowTrailChoice);
            Assert.IsFalse(panel.ShadowTrailChoicePanelRoot.activeSelf, "Choice panel should hide after choice is confirmed.");
        }

        [Test]
        public void ArmoryAndBankPanels_DisplayTradePriceModifierStateAndRecordModifiedPurchaseInLedger()
        {
            GameDomainSession session = CreateSession();

            // Complete Shadow Trail choosing Employer -> street_guild discount (-8%), industrial_syndicate markup (+10%)
            var accept = session.Contracts.AcceptContract(ContractStateMachine.ShadowTrailContractId, AccountType.Bank, "v23_mod_accept");
            Assert.IsTrue(accept.Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.Tailing, "v23_mod_tail").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, "v23_mod_inv").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "v23_mod_intel").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "v23_mod_choice").Ok);
            Assert.IsTrue(session.ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.DeliverToEmployer, "v23_mod_pick").Ok);
            Assert.IsTrue(session.SettleShadowTrailContract(accept.Contract.RunId, "v23_mod_settle").Ok);

            Canvas canvas = CreateTestCanvas();

            var armoryGo = new GameObject("TestArmoryPanel", typeof(RectTransform));
            _createdObjects.Add(armoryGo);
            var armory = armoryGo.AddComponent<ArmoryLoadoutPanel>();
            armory.Initialize(canvas.transform, session);

            armory.SelectFaction("street_guild");
            TradePriceModifierState guildMod = armory.GetCurrentTradePriceModifierState("street_guild");
            Assert.IsTrue(guildMod.IsDiscount, $"Expected street_guild discount, got {guildMod.EffectiveMultiplier}");
            long guildArmorPrice = armory.GetAdjustedArmorPrice("armor_light");
            StringAssert.Contains("折扣", armory.DisplayedTradePriceModifierSummary);

            armory.SelectFaction("industrial_syndicate");
            TradePriceModifierState rivalMod = armory.GetCurrentTradePriceModifierState("industrial_syndicate");
            Assert.IsTrue(rivalMod.IsMarkup, $"Expected industrial_syndicate markup, got {rivalMod.EffectiveMultiplier}");
            long rivalArmorPrice = armory.GetAdjustedArmorPrice("armor_light");
            StringAssert.Contains("溢价", armory.DisplayedTradePriceModifierSummary);
            Assert.Greater(rivalArmorPrice, guildArmorPrice, "Markup faction price must exceed discount faction price.");

            // Buy light armor from discounted street_guild and verify exact deduction & ledger presentation
            armory.SelectFaction("street_guild");
            armory.SetPaymentAccount(AccountType.Cash);
            session.Combat.SetArmor(10);
            long cashBefore = session.Ledger.Cash;
            LedgerResult buyRes = armory.PurchaseArmor("armor_light", "v23_mod_buy_armor");
            Assert.IsTrue(buyRes.Ok, buyRes.ErrorMessage);
            Assert.AreEqual(guildArmorPrice, cashBefore - session.Ledger.Cash, "Ledger must deduct modified trade price.");

            var bankGo = new GameObject("TestBankPanel", typeof(RectTransform));
            _createdObjects.Add(bankGo);
            var bank = bankGo.AddComponent<BankLaunderPanel>();
            bank.Initialize(canvas.transform, session);

            StringAssert.Contains("街区商会", bank.DisplayedTradePriceModifierSummary);
            StringAssert.Contains("折扣", bank.DisplayedTradePriceModifierSummary);
            StringAssert.Contains("溢价", bank.DisplayedTradePriceModifierSummary);
            StringAssert.Contains("黑市购甲", bank.DisplayedLedgerPageText);
            StringAssert.Contains($"{guildMod.EffectiveMultiplier:F2}x", bank.DisplayedLedgerPageText);
        }

        private GameDomainSession CreateSession()
        {
            string catalogPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            return new GameDomainSession(catalog, _tempSaveDir, equipDefaultWeapons: true);
        }

        private Canvas CreateTestCanvas()
        {
            var go = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas));
            _createdObjects.Add(go);
            return go.GetComponent<Canvas>();
        }
    }
}
