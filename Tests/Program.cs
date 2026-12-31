using System;
using System.Collections.Generic;
using System.Text;
using SimpleMap;
using UnityEngine;

namespace SimpleMap.Tests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("=== SimpleMap Offline In-Process Test Suite ===");

            // 1. WorldMapLayoutMath
            Run("LayoutMath.SanitizeNormalizedCenter handles NaN, Infinity, clamping, and fallback", TestLayoutMathSanitizeCenter);
            Run("LayoutMath.ComputeSurfaceContentSize preserves aspect, zoom, UI scale, and bottom reserve", TestLayoutMathSurfaceSize);
            Run("LayoutMath.ComputeDepthContentSize stays 1:1 square and clamps zoom 1..8", TestLayoutMathDepthSize);
            Run("LayoutMath.ComputeNextZoom & IsCursorOverWorldMapViewport boundaries", TestLayoutMathZoomAndCursor);

            // 2. WorldMapOverlayPlanner (Surface + Depth unified seam)
            Run("OverlayPlanner.Surface plans radar, waypoints, [地标] POIs, hidden skip, and death point", TestOverlayPlannerSurfaceStatic);
            Run("OverlayPlanner.Depth clips out-of-square markers and applies floor layering (>4m dim, >16m cull)", TestOverlayPlannerDepthStaticAndFloorLayering);
            Run("OverlayPlanner.Airdrops shares dash budget, ahead/behind alpha, approaching clamp, and pulse rings", TestOverlayPlannerAirdrops);

            // 3. EffectiveMapPolicy
            Run("EffectivePolicy.SingleplayerHost enables full functionality with zero locks", TestPolicySingleplayer);
            Run("EffectivePolicy.VanillaSafeFallback/Handshaking/Disabled silences all except World Map fix", TestPolicySilencedFallback);
            Run("EffectivePolicy.ServerSynced PVP_Fair enforces anti-ESP defaults and UndergroundOnly clamp", TestPolicyPvpFair);
            Run("EffectivePolicy.ServerSynced PVE_Coop & Hardcore & Custom AdminOnly/Bypass", TestPolicyPresetsAndAdmin);

            // 4. SimpleMapProtocol & Toast formatting
            Run("Protocol.POL round-trip preserves all 27 fields and Custom rules", TestProtocolPolicyRoundTrip);
            Run("Protocol.AIR round-trip preserves multi-plane & falling/landed crates", TestProtocolAirdropRoundTrip);
            Run("Protocol.POI multi-page UTF-8 chunking stays under 1750B with Chinese & tag sanitization", TestProtocolPoiChunking);
            Run("Protocol.TP/TPR round-trip and FormatTeleportToast localization", TestProtocolTeleportAndToast);

            // 5. ServerTeleportService.EvaluateTeleportRules
            Run("TeleportRules.SingleplayerSandbox allows teleport, resolves POI, and guards dead/NaN/bounds", TestTeleportRulesSingleplayer);
            Run("TeleportRules.ServerPoiOnly rejects personal/non-tp POI and overrides spoofed client coords", TestTeleportRulesServerPoiAuthority);
            Run("TeleportRules.Combat/Cooldown/Vehicle/DeathPoint/AdminBypass enforcement", TestTeleportRulesGuardsAndBypass);

            // 6. AirdropTracker.TryClipLineToUnitRect
            Run("AirdropTracker.TryClipLineToUnitRect handles approaching, inside, departed, axis, and miss", TestAirdropLineClipping);

            Console.WriteLine($"=== Summary: {passed} passed, {failed} failed ===");
            return failed == 0 ? 0 : 1;
        }

        // ---- 1. WorldMapLayoutMath ----

        private static void TestLayoutMathSanitizeCenter()
        {
            Vector2 valid = WorldMapLayoutMath.SanitizeNormalizedCenter(new Vector2(0.25f, 0.75f), new Vector2(0.5f, 0.5f));
            AssertNear(0.25f, valid.x, 1e-4f, "valid.x");
            AssertNear(0.75f, valid.y, 1e-4f, "valid.y");

            Vector2 clamped = WorldMapLayoutMath.SanitizeNormalizedCenter(new Vector2(-0.4f, 1.8f), new Vector2(0.5f, 0.5f));
            AssertNear(0f, clamped.x, 1e-4f, "clamped.x");
            AssertNear(1f, clamped.y, 1e-4f, "clamped.y");

            Vector2 fromNan = WorldMapLayoutMath.SanitizeNormalizedCenter(new Vector2(float.NaN, 0.3f), new Vector2(0.2f, 0.8f));
            AssertNear(0.2f, fromNan.x, 1e-4f, "fromNan fallback.x");
            AssertNear(0.8f, fromNan.y, 1e-4f, "fromNan fallback.y");

            Vector2 fromInf = WorldMapLayoutMath.SanitizeNormalizedCenter(new Vector2(0.3f, float.PositiveInfinity), new Vector2(1.4f, -0.2f));
            AssertNear(1f, fromInf.x, 1e-4f, "fromInf clamped fallback.x");
            AssertNear(0f, fromInf.y, 1e-4f, "fromInf clamped fallback.y");

            Vector2 doubleBad = WorldMapLayoutMath.SanitizeNormalizedCenter(new Vector2(float.NaN, float.NaN), new Vector2(float.NegativeInfinity, 0.5f));
            AssertNear(0.5f, doubleBad.x, 1e-4f, "doubleBad.x");
            AssertNear(0.5f, doubleBad.y, 1e-4f, "doubleBad.y");
        }

        private static void TestLayoutMathSurfaceSize()
        {
            Vector2 s1 = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 1.0f, 1.0f, 114f, 1);
            Vector2 s10 = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 1.0f, 1.0f, 114f, 10);
            AssertNear(s1.x, s1.y, 1e-3f, "square map 1:1");
            AssertNear(s1.x * 10f, s10.x, 1e-2f, "zoom 10x width");
            AssertNear(s1.y * 10f, s10.y, 1e-2f, "zoom 10x height");

            // Silenced mode (bottomReserve 70) yields strictly larger height than quick-bar mode (114)
            Vector2 silenced = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 1.0f, 1.0f, 70f, 1);
            Assert(silenced.y > s1.y, "silenced bottom reserve should allow taller map");

            // Non-square aspect ratio (2:1 wide map) keeps exact 2:1 ratio
            Vector2 wide = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 1.0f, 2.0f, 114f, 1);
            AssertNear(2.0f, wide.x / wide.y, 1e-3f, "2:1 aspect preserved");

            // UI scale clamp floor at 0.5 avoids explosion
            Vector2 lowScale = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 0.1f, 1.0f, 114f, 1);
            Vector2 halfScale = WorldMapLayoutMath.ComputeSurfaceContentSize(1920, 1080, 0.5f, 1.0f, 114f, 1);
            AssertNear(halfScale.x, lowScale.x, 1e-3f, "uiScale clamped at 0.5");
        }

        private static void TestLayoutMathDepthSize()
        {
            Vector2 d1 = WorldMapLayoutMath.ComputeDepthContentSize(1920, 1080, 1.0f, 114f, 1);
            AssertNear(d1.x, d1.y, 1e-3f, "depth viewport always square");

            Vector2 d8 = WorldMapLayoutMath.ComputeDepthContentSize(1920, 1080, 1.0f, 114f, 8);
            Vector2 d99 = WorldMapLayoutMath.ComputeDepthContentSize(1920, 1080, 1.0f, 114f, 99);
            AssertNear(d1.x * 8f, d8.x, 1e-2f, "depth 8x scale");
            AssertNear(d8.x, d99.x, 1e-2f, "depth zoom clamped at 8");
        }

        private static void TestLayoutMathZoomAndCursor()
        {
            AssertEqual(3, WorldMapLayoutMath.ComputeNextZoom(3, 1, 10, 0.005f), "deadzone no change");
            AssertEqual(4, WorldMapLayoutMath.ComputeNextZoom(3, 1, 10, 1.0f), "scroll up increments");
            AssertEqual(2, WorldMapLayoutMath.ComputeNextZoom(3, 1, 10, -1.0f), "scroll down decrements");
            AssertEqual(10, WorldMapLayoutMath.ComputeNextZoom(10, 1, 10, 1.0f), "clamp max");
            AssertEqual(1, WorldMapLayoutMath.ComputeNextZoom(1, 1, 10, -1.0f), "clamp min");

            Assert(WorldMapLayoutMath.IsCursorOverWorldMapViewport(new Vector2(500f, 500f), 1920, 1080), "inside left map");
            Assert(!WorldMapLayoutMath.IsCursorOverWorldMapViewport(new Vector2(1400f, 500f), 1920, 1080), "over right tab panel");
            Assert(!WorldMapLayoutMath.IsCursorOverWorldMapViewport(new Vector2(500f, 80f), 1920, 1080), "below bottom margin");
            Assert(!WorldMapLayoutMath.IsCursorOverWorldMapViewport(new Vector2(500f, 1050f), 1920, 1080), "above top margin");
        }

        // ---- 2. WorldMapOverlayPlanner ----

        private static void TestOverlayPlannerSurfaceStatic()
        {
            WorldMapProjection proj = WorldMapProjection.CreateSurface(
                1.0f,
                p => new Vector2(0.5f + (p.x / 1000f), 0.5f - (p.z / 1000f)),
                yaw => yaw + 90f);

            List<RadarEntitySample> radar = new List<RadarEntitySample>
            {
                new RadarEntitySample(RadarEntityKind.RemotePlayer, new Vector3(100f, 10f, 200f), 45f),
                new RadarEntitySample(RadarEntityKind.Vehicle, new Vector3(-200f, 10f, 0f), 10f),
                new RadarEntitySample(RadarEntityKind.Zombie, new Vector3(0f, 10f, -100f), 0f)
            };
            List<WaypointItem> waypoints = new List<WaypointItem>
            {
                new WaypointItem { Name = "基地", X = 50f, Y = 5f, Z = 50f, ColorHex = "#35CFF2", Visible = true, Favorite = true },
                new WaypointItem { Name = "隐藏点", X = 10f, Y = 5f, Z = 10f, ColorHex = "#FFFFFF", Visible = false, Favorite = false }
            };
            List<ServerWaypointItem> pois = new List<ServerWaypointItem>
            {
                new ServerWaypointItem { Id = "p1", Name = "安全区", X = -50f, Y = 5f, Z = 50f, ColorHex = "#F2C94C", CanTeleport = true }
            };
            DeathPointData dp = new DeathPointData { HasDeathPoint = true, Visible = true, X = 10f, Y = 5f, Z = -20f };

            WorldMapOverlayPlan plan = new WorldMapOverlayPlan();
            WorldMapOverlayPlanner.PlanStaticOverlays(in proj, radar, waypoints, pois, dp, showWaypoints: true, allowDeathPoint: true, plan);

            AssertEqual(3, plan.RadarMarkers.Count, "3 radar markers");
            Assert(plan.RadarMarkers[0].UseArrow, "player uses arrow");
            AssertNear(135f, plan.RadarMarkers[0].RotationDeg, 1e-3f, "player yaw mapped via WorldYawToMapYaw");
            AssertNear(16f, plan.RadarMarkers[0].Size, 1e-3f, "player marker size");
            AssertNear(10f, plan.RadarMarkers[1].Size, 1e-3f, "surface vehicle size");
            AssertNear(8f, plan.RadarMarkers[2].Size, 1e-3f, "surface zombie size");

            AssertEqual(2, plan.WaypointMarkers.Count, "1 visible personal + 1 server POI (hidden skipped)");
            AssertEqual("基地", plan.WaypointMarkers[0].Label, "personal label");
            AssertNear(16f, plan.WaypointMarkers[0].Size, 1e-3f, "favorite size");
            AssertEqual("[地标] 安全区", plan.WaypointMarkers[1].Label, "server POI prefix");
            Assert(plan.DeathMarker.Visible, "death marker visible");

            // Policy/toggle suppression check
            WorldMapOverlayPlanner.PlanStaticOverlays(in proj, radar, waypoints, pois, dp, showWaypoints: false, allowDeathPoint: false, plan);
            AssertEqual(0, plan.WaypointMarkers.Count, "waypoints hidden when showWaypoints=false");
            Assert(!plan.DeathMarker.Visible, "death marker hidden when disallowed");
        }

        private static void TestOverlayPlannerDepthStaticAndFloorLayering()
        {
            // Capture center (0, 20, 0), span 200m -> covers X,Z in [-100, +100]
            WorldMapProjection proj = WorldMapProjection.CreateDepthSquare(
                captureCenter: new Vector3(0f, 20f, 0f),
                captureSpanMeters: 200f,
                applyFloorLayering: true,
                playerY: 20f);

            List<RadarEntitySample> radar = new List<RadarEntitySample>
            {
                new RadarEntitySample(RadarEntityKind.Zombie, new Vector3(0f, 22f, 0f), 0f),     // |dy|=2 <=4 -> full
                new RadarEntitySample(RadarEntityKind.Zombie, new Vector3(10f, 28f, 0f), 0f),    // |dy|=8 in (4,16] -> dim 0.42a, 0.8x
                new RadarEntitySample(RadarEntityKind.Zombie, new Vector3(20f, 40f, 0f), 0f),    // |dy|=20 >16 -> culled
                new RadarEntitySample(RadarEntityKind.Zombie, new Vector3(150f, 20f, 0f), 0f)    // outside [-100,100] -> culled
            };
            List<WaypointItem> waypoints = new List<WaypointItem>
            {
                new WaypointItem { Name = "洞内标点", X = 50f, Y = 20f, Z = -50f, Visible = true },
                new WaypointItem { Name = "远方标点", X = 300f, Y = 20f, Z = 0f, Visible = true }
            };
            DeathPointData dpOutside = new DeathPointData { HasDeathPoint = true, Visible = true, X = -150f, Y = 20f, Z = 0f };

            WorldMapOverlayPlan plan = new WorldMapOverlayPlan();
            WorldMapOverlayPlanner.PlanStaticOverlays(in proj, radar, waypoints, null, dpOutside, true, true, plan);

            AssertEqual(2, plan.RadarMarkers.Count, "only same-floor and near-floor inside square kept");
            AssertNear(9f, plan.RadarMarkers[0].Size, 1e-3f, "depth zombie full size");
            AssertNear(9f * 0.80f, plan.RadarMarkers[1].Size, 1e-3f, "off-floor zombie scaled 0.80x");
            Assert(plan.RadarMarkers[1].Color.a < plan.RadarMarkers[0].Color.a * 0.5f, "off-floor alpha dimmed ~0.42x");
            AssertEqual(1, plan.WaypointMarkers.Count, "out-of-square waypoint clipped");
            AssertEqual("洞内标点", plan.WaypointMarkers[0].Label, "inside waypoint kept");
            Assert(!plan.DeathMarker.Visible, "out-of-square death point clipped");
        }

        private static void TestOverlayPlannerAirdrops()
        {
            // Surface projection with approaching plane (progress < 0, outside [0,1] -> clamped to startUv with 0.72 alpha)
            WorldMapProjection surfProj = WorldMapProjection.CreateSurface(
                1.0f,
                p => new Vector2(0.5f + (p.x / 1000f), 0.5f - (p.z / 1000f)),
                yaw => yaw);

            List<AirdropPlaneSample> planes = new List<AirdropPlaneSample>
            {
                new AirdropPlaneSample(
                    position: new Vector3(-600f, 150f, 0f),
                    velocity: new Vector3(40f, 0f, 0f),
                    worldYaw: 90f,
                    planeUv: new Vector2(-0.1f, 0.5f),
                    hasFlightPath: true,
                    pathStartUv: new Vector2(0f, 0.5f),
                    pathEndUv: new Vector2(1f, 0.5f),
                    pathPlaneProgress: -0.1f,
                    hasDropped: false),
                new AirdropPlaneSample(
                    position: new Vector3(0f, 150f, 0f),
                    velocity: new Vector3(0f, 0f, 40f),
                    worldYaw: 0f,
                    planeUv: new Vector2(0.5f, 0.5f),
                    hasFlightPath: true,
                    pathStartUv: new Vector2(0.5f, 1f),
                    pathEndUv: new Vector2(0.5f, 0f),
                    pathPlaneProgress: 0.5f,
                    hasDropped: true)
            };
            List<AirdropCrateSample> crates = new List<AirdropCrateSample>
            {
                new AirdropCrateSample(new Vector3(0f, 40f, 0f), isFalling: true),
                new AirdropCrateSample(new Vector3(250f, 10f, 0f), isFalling: false)
            };

            WorldMapOverlayPlan plan = new WorldMapOverlayPlan();
            WorldMapOverlayPlanner.PlanAirdropOverlays(in surfProj, planes, crates, showAirdrops: true, nowTime: 1.25f, plan);

            Assert(plan.AirdropDashes.Count > 12 && plan.AirdropDashes.Count <= WorldMapOverlayPlanner.MaxAirdropDashes, "dashes within budget");
            AssertEqual(2, plan.AirdropPlanes.Count, "both approaching and in-bounds planes drawn on Surface");
            AssertNear(0f, plan.AirdropPlanes[0].UV.x, 1e-4f, "approaching plane clamped to startUv.x");
            AssertNear(0.72f, plan.AirdropPlanes[0].Color.a, 1e-3f, "approaching plane faded alpha");
            AssertEqual(2, plan.AirdropCrates.Count, "both crates planned");
            AssertEqual(4, plan.AirdropPulses.Count, "2 dual pulse rings per crate");
            AssertEqual("空投 (降落中)", plan.AirdropCrates[0].Label, "falling label");
            AssertEqual("空投", plan.AirdropCrates[1].Label, "landed label");

            // Depth projection (span 200m around origin): crate at X=250 is outside and clipped; approaching plane outside square is NOT clamped
            WorldMapProjection depthProj = WorldMapProjection.CreateDepthSquare(Vector3.zero, 200f, false, 0f);
            WorldMapOverlayPlanner.PlanAirdropOverlays(in depthProj, planes, crates, showAirdrops: true, nowTime: 1.25f, plan);
            AssertEqual(1, plan.AirdropPlanes.Count, "depth view does not clamp out-of-square approaching plane");
            AssertEqual(1, plan.AirdropCrates.Count, "depth view clips out-of-square landed crate");
            AssertEqual(2, plan.AirdropPulses.Count, "depth view emits 2 pulse rings for the 1 inside crate");

            // Disabled clears everything
            WorldMapOverlayPlanner.PlanAirdropOverlays(in surfProj, planes, crates, showAirdrops: false, nowTime: 1.25f, plan);
            AssertEqual(0, plan.AirdropDashes.Count, "disabled clears dashes");
            AssertEqual(0, plan.AirdropPlanes.Count, "disabled clears planes");
            AssertEqual(0, plan.AirdropCrates.Count, "disabled clears crates");
            AssertEqual(0, plan.AirdropPulses.Count, "disabled clears pulses");
        }

        // ---- 3. EffectiveMapPolicy ----

        private static void TestPolicySingleplayer()
        {
            SimpleMapConfig cfg = new SimpleMapConfig();
            EffectiveMapPolicy policy = new EffectiveMapPolicy();
            policy.EvaluateCore(cfg, EMapRuntimeMode.SingleplayerHost, null, isLocalAdmin: false, hasVanillaChart: false, hasVanillaSatellite: false, isLocalServerHost: true);

            Assert(!policy.IsSilencedNoServer, "not silenced");
            Assert(policy.MinimapEnabled, "minimap enabled");
            Assert(policy.DepthWorldMapAllowed, "depth world map allowed");
            Assert(policy.WaypointsFeatureAllowed, "waypoints allowed");
            Assert(policy.ShowQuickToggleBar, "quick toggle bar shown");
            Assert(policy.CanTeleportPersonalWaypoint && policy.CanTeleportDeathPoint && policy.CanTeleportServerPoi, "all teleports allowed in SP");
            Assert(!policy.MinimapLocked && !policy.ZombiesLocked && !policy.AirdropsLocked, "zero locks in SP");
        }

        private static void TestPolicySilencedFallback()
        {
            SimpleMapConfig cfg = new SimpleMapConfig
            {
                OptimizeWorldMapLayout = true,
                WorldMapScrollWheelZoom = true,
                MinimapEnabled = true,
                ShowZombies = true,
                ShowAirdrops = true,
                ShowWorldWaypointBeacons = true,
                UnlockMapWithoutItem = true
            };

            EffectiveMapPolicy policy = new EffectiveMapPolicy();
            EMapRuntimeMode[] silencedModes = { EMapRuntimeMode.Handshaking, EMapRuntimeMode.VanillaSafeFallback };
            foreach (EMapRuntimeMode mode in silencedModes)
            {
                policy.EvaluateCore(cfg, mode, null, isLocalAdmin: true, hasVanillaChart: false, hasVanillaSatellite: false, isLocalServerHost: false);
                Assert(policy.IsSilencedNoServer, $"{mode} marks silenced");
                Assert(policy.OptimizeWorldMapLayout && policy.WorldMapScrollWheelZoom, $"{mode} keeps world map fix");
                Assert(!policy.UnlockMapWithoutItem, $"{mode} blocks free unlock");
                Assert(!policy.MinimapEnabled, $"{mode} silences minimap");
                Assert(!policy.ShowZombies && !policy.ShowVehicles && !policy.ShowAirdrops, $"{mode} silences radar & airdrops");
                Assert(!policy.WaypointsFeatureAllowed && !policy.DeathPointAllowed && !policy.ShowWorldWaypointBeacons, $"{mode} silences waypoints");
                Assert(!policy.DepthMinimapAllowed && !policy.DepthWorldMapAllowed, $"{mode} silences depth views");
                Assert(!policy.ShowQuickToggleBar, $"{mode} hides quick toggle bar");
                Assert(!policy.CanTeleportPersonalWaypoint && !policy.CanTeleportServerPoi, $"{mode} blocks teleport");
            }

            // Server explicitly Enabled=false behaves identically fail-closed
            ServerMapPolicyConfig disabledSrv = new ServerMapPolicyConfig { Enabled = false };
            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, disabledSrv, isLocalAdmin: true, hasVanillaChart: false, hasVanillaSatellite: false, isLocalServerHost: false);
            Assert(policy.IsSilencedNoServer && policy.IsServerPolicyActive, "ServerDisabled silenced");
            Assert(policy.OptimizeWorldMapLayout && !policy.MinimapEnabled && !policy.ShowQuickToggleBar, "ServerDisabled keeps only World Map fix");
        }

        private static void TestPolicyPvpFair()
        {
            SimpleMapConfig cfg = new SimpleMapConfig
            {
                DepthMapMode = "Always",
                RadarRangeMeters = 450,
                DepthRangeMeters = 300,
                ShowZombies = true,
                ShowPlayersAndNpcs = true,
                ShowAirdrops = true,
                UnlockMapWithoutItem = true
            };
            ServerMapPolicyConfig srv = new ServerMapPolicyConfig { PolicyPreset = "PVP_Fair", Enabled = true };

            EffectiveMapPolicy policy = new EffectiveMapPolicy();
            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, srv, isLocalAdmin: false, hasVanillaChart: true, hasVanillaSatellite: false, isLocalServerHost: false);

            AssertEqual("PVP_Fair", policy.ActivePresetName, "preset name");
            Assert(!policy.UnlockMapWithoutItem && policy.UnlockMapLocked, "PVP respects vanilla GPS/Chart");
            Assert(policy.MinimapHasChartPermission && !policy.MinimapHasSatellitePermission, "minimap mirrors inventory permission");
            AssertEqual(EPlayersRadarPolicy.GroupOnly, policy.EffectivePlayersRadarMode, "PVP players radar GroupOnly");
            Assert(!policy.ShowZombies && policy.ZombiesLocked, "PVP locks zombies off");
            AssertEqual(80, policy.RadarRangeMeters, "radar range capped at 80m");
            AssertEqual(60, policy.DepthRangeMeters, "depth range capped at 60m");
            AssertEqual("Auto", policy.DepthMinimapMode, "UndergroundOnly clamps client Always -> Auto");
            Assert(!policy.DepthWorldMapAllowed, "PVP disables world depth view");
            AssertEqual(EAirdropSyncPolicy.PlaneOnly, policy.AllowedAirdropSync, "PVP PlaneOnly airdrops");
            Assert(!policy.CanTeleportPersonalWaypoint && !policy.CanTeleportServerPoi, "PVP blocks non-admin teleport");
        }

        private static void TestPolicyPresetsAndAdmin()
        {
            SimpleMapConfig cfg = new SimpleMapConfig { RadarRangeMeters = 500, DepthRangeMeters = 400, ShowPlayersAndNpcs = true };
            EffectiveMapPolicy policy = new EffectiveMapPolicy();

            // PVE_Coop
            ServerMapPolicyConfig pve = new ServerMapPolicyConfig { PolicyPreset = "PVE_Coop", Enabled = true };
            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, pve, isLocalAdmin: false, hasVanillaChart: false, hasVanillaSatellite: false, isLocalServerHost: false);
            AssertEqual(200, policy.RadarRangeMeters, "PVE radar cap 200m");
            AssertEqual(240, policy.DepthRangeMeters, "PVE depth cap 240m");
            Assert(policy.DepthWorldMapAllowed, "PVE enables world depth view");
            Assert(!policy.CanTeleportPersonalWaypoint && policy.CanTeleportServerPoi, "PVE ServerPoiOnly");

            // Hardcore
            ServerMapPolicyConfig hc = new ServerMapPolicyConfig { PolicyPreset = "Hardcore", Enabled = true };
            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, hc, isLocalAdmin: false, hasVanillaChart: false, hasVanillaSatellite: false, isLocalServerHost: false);
            Assert(!policy.MinimapEnabled && policy.MinimapLocked, "Hardcore disables minimap");
            Assert(!policy.WaypointsFeatureAllowed && !policy.ShowAirdrops, "Hardcore disables waypoints & airdrops");

            // Custom AdminOnly radar + Admin bypass teleport
            ServerMapPolicyConfig custom = new ServerMapPolicyConfig
            {
                PolicyPreset = "Custom",
                Enabled = true,
                PlayersRadarPolicy = "AdminOnly",
                TeleportPolicy = "Off",
                TeleportAdminBypass = true
            };
            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, custom, isLocalAdmin: false, hasVanillaChart: true, hasVanillaSatellite: true, isLocalServerHost: false);
            AssertEqual(EPlayersRadarPolicy.Off, policy.EffectivePlayersRadarMode, "non-admin sees Off under AdminOnly");
            Assert(!policy.CanTeleportPersonalWaypoint, "non-admin blocked");

            policy.EvaluateCore(cfg, EMapRuntimeMode.ServerSynced, custom, isLocalAdmin: true, hasVanillaChart: true, hasVanillaSatellite: true, isLocalServerHost: false);
            AssertEqual(EPlayersRadarPolicy.AllWithinCap, policy.EffectivePlayersRadarMode, "admin gets AllWithinCap under AdminOnly");
            Assert(policy.CanTeleportPersonalWaypoint && policy.CanTeleportServerPoi && policy.IsAdminTeleportBypass, "admin bypass unlocks teleport");
        }

        // ---- 4. SimpleMapProtocol ----

        private static void TestProtocolPolicyRoundTrip()
        {
            ServerMapPolicyConfig src = new ServerMapPolicyConfig
            {
                PolicyPreset = "Custom",
                Enabled = true,
                MinimapPolicy = "ForceOn",
                WorldMapLayoutPolicy = "AllowClient",
                UnlockMapPolicy = "ForceUnlock",
                PlayersRadarPolicy = "AdminOnly",
                ShowNpcsPolicy = "ForceOff",
                ShowZombiesPolicy = "AllowClient",
                ShowAnimalsPolicy = "ForceOn",
                ShowVehiclesPolicy = "AllowClient",
                WorldMapFullRadarPolicy = "AllowClient",
                MaxRadarRangeMeters = 333,
                AirdropSyncPolicy = "PlaneAndFalling",
                DepthMinimapPolicy = "AllowClient",
                DepthWorldMapPolicy = "AllowClient",
                MaxDepthRangeMeters = 222,
                WaypointsPolicy = "AllowClient",
                DeathPointPolicy = "ForceOff",
                WorldBeaconsPolicy = "AllowClient",
                TeleportPolicy = "ServerPoiOnly",
                TeleportAdminBypass = false,
                TeleportCooldownSeconds = 120,
                TeleportCombatBlockSeconds = 25,
                BlockTeleportInVehicle = false
            };

            string pkt = SimpleMapProtocol.SerializePolicyPacket(src, "test_server_01");
            Assert(SimpleMapProtocol.TryParsePolicyPacket(pkt, out ServerMapPolicyConfig dst, out string scope), "POL parses");
            AssertEqual("test_server_01", scope, "scope preserved");
            AssertEqual("Custom", dst.PolicyPreset, "preset");
            AssertEqual(EPolicyMode.ForceOn, dst.MinimapMode, "minimap mode");
            AssertEqual(EUnlockMapPolicy.ForceUnlock, dst.UnlockMapMode, "unlock mode");
            AssertEqual(EPlayersRadarPolicy.AdminOnly, dst.PlayersRadarMode, "players radar mode");
            AssertEqual(333, dst.MaxRadarRangeMeters, "max radar range");
            AssertEqual(EAirdropSyncPolicy.PlaneAndFalling, dst.AirdropSyncMode, "airdrop mode");
            AssertEqual(222, dst.MaxDepthRangeMeters, "max depth range");
            AssertEqual(EPolicyMode.ForceOff, dst.DeathPointMode, "death point mode");
            AssertEqual(ETeleportPolicy.ServerPoiOnly, dst.TeleportMode, "teleport mode");
            Assert(!dst.TeleportAdminBypass && !dst.BlockTeleportInVehicle, "bool flags");
            AssertEqual(120, dst.TeleportCooldownSeconds, "cooldown");
            AssertEqual(25, dst.TeleportCombatBlockSeconds, "combat block");
        }

        private static void TestProtocolAirdropRoundTrip()
        {
            List<SyncedAirdropPlane> planes = new List<SyncedAirdropPlane>
            {
                new SyncedAirdropPlane(new Vector3(123.4f, 180.5f, -456.7f), new Vector3(30.2f, 0f, -15.8f), true, 0f)
            };
            List<SyncedAirdropCrate> crates = new List<SyncedAirdropCrate>
            {
                new SyncedAirdropCrate(new Vector3(10.5f, 55.0f, 20.5f), true),
                new SyncedAirdropCrate(new Vector3(-99.1f, 12.3f, 88.9f), false)
            };

            string pkt = SimpleMapProtocol.SerializeAirdropPacket(42, planes, crates);
            List<SyncedAirdropPlane> outPlanes = new List<SyncedAirdropPlane>();
            List<SyncedAirdropCrate> outCrates = new List<SyncedAirdropCrate>();
            Assert(SimpleMapProtocol.TryParseAirdropPacket(pkt, 10f, out int seq, outPlanes, outCrates), "AIR parses");
            AssertEqual(42, seq, "seq");
            AssertEqual(1, outPlanes.Count, "1 plane");
            Assert(outPlanes[0].HasDropped, "plane dropped flag");
            AssertNear(123.4f, outPlanes[0].Position.x, 0.1f, "plane x");
            AssertEqual(2, outCrates.Count, "2 crates");
            Assert(outCrates[0].IsFalling && !outCrates[1].IsFalling, "crate falling flags");
        }

        private static void TestProtocolPoiChunking()
        {
            List<ServerWaypointItem> pois = new List<ServerWaypointItem>();
            for (int i = 0; i < 60; i++)
            {
                pois.Add(new ServerWaypointItem
                {
                    Id = $"poi_{i:00}",
                    Name = i == 0 ? "军事基地<plugin_0/>|测试:分号;井号#" : $"安全区中文地标测试点号_{i:00}",
                    Group = "poi",
                    ColorHex = "#F2C94C",
                    X = i * 10.5f,
                    Y = 30.0f,
                    Z = -i * 12.2f,
                    CanTeleport = (i % 2 == 0)
                });
            }

            List<string> packets = SimpleMapProtocol.SerializeServerWaypointPackets(7, pois);
            Assert(packets.Count >= 2, $"expected multi-page split for 60 Chinese POIs, got {packets.Count}");

            List<ServerWaypointItem> reassembled = new List<ServerWaypointItem>();
            List<ServerWaypointItem> pageBuf = new List<ServerWaypointItem>();
            for (int i = 0; i < packets.Count; i++)
            {
                int utf8Bytes = Encoding.UTF8.GetByteCount(packets[i]);
                Assert(utf8Bytes <= SimpleMapProtocol.SafePacketUtf8ByteLimit,
                    $"page {i + 1} UTF-8 bytes {utf8Bytes} exceeds safe limit {SimpleMapProtocol.SafePacketUtf8ByteLimit}");
                Assert(SimpleMapProtocol.TryParseServerWaypointChunk(packets[i], out int snapId, out int pageIdx, out int totalPages, pageBuf),
                    $"page {i + 1} parses");
                AssertEqual(7, snapId, "snapshot id");
                AssertEqual(i + 1, pageIdx, "page index");
                AssertEqual(packets.Count, totalPages, "total pages");
                reassembled.AddRange(pageBuf);
            }

            AssertEqual(60, reassembled.Count, "all 60 POIs reassembled losslessly");
            Assert(!reassembled[0].Name.Contains("<") && !reassembled[0].Name.Contains("|") && !reassembled[0].Name.Contains(";"),
                "sanitized XML/protocol delimiters");
            AssertEqual(true, reassembled[0].CanTeleport, "poi 0 canTeleport");
            AssertEqual(false, reassembled[1].CanTeleport, "poi 1 canTeleport");
        }

        private static void TestProtocolTeleportAndToast()
        {
            string tpReq = SimpleMapProtocol.BuildTeleportRequest("poi", new Vector3(12.3f, 45.6f, -78.9f), "poi_01|bad");
            Assert(SimpleMapProtocol.TryParseTeleportRequest(tpReq, out string kind, out Vector3 pos, out string id), "TP parses");
            AssertEqual("poi", kind, "TP kind");
            AssertNear(12.3f, pos.x, 0.1f, "TP x");
            Assert(!id.Contains("|"), "TP id sanitized");

            string tpr = SimpleMapProtocol.SerializeTeleportReceipt(false, "COOLDOWN", 18, "安全区");
            Assert(SimpleMapProtocol.TryParseTeleportReceipt(tpr, out bool ok, out string reason, out int cd, out string lbl), "TPR parses");
            Assert(!ok && reason == "COOLDOWN" && cd == 18 && lbl == "安全区", "TPR fields");

            Assert(SimpleMapClientNetBridge.FormatTeleportToast(true, "OK", 30, "安全区").Contains("30s"), "OK toast with cooldown");
            Assert(SimpleMapClientNetBridge.FormatTeleportToast(false, "COMBAT", 12, "安全区").Contains("12 秒"), "COMBAT toast");
            Assert(SimpleMapClientNetBridge.FormatTeleportToast(false, "IN_VEHICLE", 0, "安全区").Contains("载具"), "IN_VEHICLE toast");
        }

        // ---- 5. ServerTeleportService.EvaluateTeleportRules ----

        private static void TestTeleportRulesSingleplayer()
        {
            ServerWaypointItem poi = new ServerWaypointItem { Id = "hub", Name = "补给站", X = 120f, Y = 30f, Z = -80f, CanTeleport = false };

            // Sandbox SP allows POI even when CanTeleport=false and resolves authoritative coords
            TeleportRuleDecision okPoi = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: false, policy: null, isDead: false, isInVehicle: true, isAdmin: false,
                kind: "poi", requestedPos: new Vector3(999f, 0f, 999f), idOrLabel: "hub", resolvedPoi: poi,
                nowSeconds: 100f, hasLastCombat: true, lastCombatSeconds: 99f, hasLastTeleport: true, lastTeleportSeconds: 99f, mapBoundLimit: 2048f));
            Assert(okPoi.Allowed, "SP sandbox allows POI");
            AssertNear(120f, okPoi.TargetPosition.x, 1e-3f, "SP uses POI coords");
            AssertEqual("补给站", okPoi.DisplayLabel, "SP uses POI name");

            // Dead still denied
            TeleportRuleDecision dead = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: false, policy: null, isDead: true, isInVehicle: false, isAdmin: true,
                kind: "wp", requestedPos: Vector3.zero, idOrLabel: "家", resolvedPoi: null,
                nowSeconds: 100f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!dead.Allowed && dead.ReasonCode == "DEAD", "dead blocked");

            // NaN & Out of bounds denied
            TeleportRuleDecision nan = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: false, policy: null, isDead: false, isInVehicle: false, isAdmin: true,
                kind: "wp", requestedPos: new Vector3(float.NaN, 0f, 0f), idOrLabel: "坏点", resolvedPoi: null,
                nowSeconds: 100f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!nan.Allowed && nan.ReasonCode == "INVALID", "NaN blocked");

            TeleportRuleDecision oob = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: false, policy: null, isDead: false, isInVehicle: false, isAdmin: true,
                kind: "wp", requestedPos: new Vector3(5000f, 0f, 0f), idOrLabel: "越界", resolvedPoi: null,
                nowSeconds: 100f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!oob.Allowed && oob.ReasonCode == "OUT_OF_BOUNDS", "OOB blocked");
        }

        private static void TestTeleportRulesServerPoiAuthority()
        {
            ServerMapPolicyConfig pve = new ServerMapPolicyConfig { PolicyPreset = "PVE_Coop", Enabled = true }.ResolvePresetRules();
            ServerWaypointItem tpPoi = new ServerWaypointItem { Id = "safe", Name = "主城安全区", X = 50f, Y = 25f, Z = -60f, CanTeleport = true };
            ServerWaypointItem noTpPoi = new ServerWaypointItem { Id = "boss", Name = "辐射禁区", X = 300f, Y = 25f, Z = 300f, CanTeleport = false };

            // Personal waypoint denied under ServerPoiOnly
            TeleportRuleDecision personal = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: true, policy: pve, isDead: false, isInVehicle: false, isAdmin: false,
                kind: "wp", requestedPos: new Vector3(10f, 10f, 10f), idOrLabel: "家", resolvedPoi: null,
                nowSeconds: 200f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!personal.Allowed && personal.ReasonCode == "DENIED", "personal blocked under ServerPoiOnly");

            // Non-teleportable POI denied
            TeleportRuleDecision lockedPoi = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: true, policy: pve, isDead: false, isInVehicle: false, isAdmin: false,
                kind: "poi", requestedPos: Vector3.zero, idOrLabel: "boss", resolvedPoi: noTpPoi,
                nowSeconds: 200f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!lockedPoi.Allowed && lockedPoi.ReasonCode == "DENIED", "non-tp POI blocked");

            // Missing POI denied with POI_NOT_FOUND
            TeleportRuleDecision missingPoi = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: true, policy: pve, isDead: false, isInVehicle: false, isAdmin: false,
                kind: "poi", requestedPos: Vector3.zero, idOrLabel: "ghost", resolvedPoi: null,
                nowSeconds: 200f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(!missingPoi.Allowed && missingPoi.ReasonCode == "POI_NOT_FOUND", "missing POI reported");

            // Valid POI overrides spoofed client coords (999, 999, 999) with server's (50, 25, -60)
            TeleportRuleDecision spoofed = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                enforcePolicy: true, policy: pve, isDead: false, isInVehicle: false, isAdmin: false,
                kind: "poi", requestedPos: new Vector3(999f, 999f, 999f), idOrLabel: "safe", resolvedPoi: tpPoi,
                nowSeconds: 200f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: false, lastTeleportSeconds: 0f, mapBoundLimit: 2048f));
            Assert(spoofed.Allowed, "valid POI allowed");
            AssertNear(50f, spoofed.TargetPosition.x, 1e-3f, "authoritative POI X overrides spoofed client X");
            AssertNear(-60f, spoofed.TargetPosition.z, 1e-3f, "authoritative POI Z overrides spoofed client Z");
            AssertEqual("主城安全区", spoofed.DisplayLabel, "authoritative POI label");
            AssertEqual(pve.TeleportCooldownSeconds, spoofed.CooldownSeconds, "cooldown propagated");
        }

        private static void TestTeleportRulesGuardsAndBypass()
        {
            ServerMapPolicyConfig custom = new ServerMapPolicyConfig
            {
                PolicyPreset = "Custom",
                Enabled = true,
                TeleportPolicy = "AllWaypoints",
                DeathPointPolicy = "ForceOff",
                TeleportAdminBypass = true,
                TeleportCooldownSeconds = 60,
                TeleportCombatBlockSeconds = 15,
                BlockTeleportInVehicle = true
            };

            // Vehicle guard
            TeleportRuleDecision veh = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                true, custom, false, isInVehicle: true, isAdmin: false, "wp", Vector3.zero, "家", null,
                200f, false, 0f, false, 0f, 2048f));
            Assert(!veh.Allowed && veh.ReasonCode == "IN_VEHICLE", "vehicle blocked");

            // DeathPoint disabled guard
            TeleportRuleDecision dpDenied = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                true, custom, false, false, false, "dp", Vector3.zero, "死亡点", null,
                200f, false, 0f, false, 0f, 2048f));
            Assert(!dpDenied.Allowed && dpDenied.ReasonCode == "DENIED", "death point teleport denied when ForceOff");

            // Combat block (10.3s remaining -> ceil 11)
            TeleportRuleDecision combat = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                true, custom, false, false, false, "wp", Vector3.zero, "家", null,
                200f, hasLastCombat: true, lastCombatSeconds: 195.3f, hasLastTeleport: false, lastTeleportSeconds: 0f, 2048f));
            Assert(!combat.Allowed && combat.ReasonCode == "COMBAT" && combat.CooldownSeconds == 11, "combat block remaining");

            // Cooldown (25.1s remaining -> ceil 26)
            TeleportRuleDecision cd = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                true, custom, false, false, false, "wp", Vector3.zero, "家", null,
                200f, hasLastCombat: false, lastCombatSeconds: 0f, hasLastTeleport: true, lastTeleportSeconds: 165.1f, 2048f));
            Assert(!cd.Allowed && cd.ReasonCode == "COOLDOWN" && cd.CooldownSeconds == 26, "cooldown remaining");

            // Admin bypass skips vehicle, combat, cooldown, and returns CooldownSeconds=0
            TeleportRuleDecision admin = ServerTeleportService.EvaluateTeleportRules(new TeleportRuleInput(
                true, custom, false, isInVehicle: true, isAdmin: true, "dp", new Vector3(10f, 5f, 10f), "死亡点", null,
                200f, hasLastCombat: true, lastCombatSeconds: 199f, hasLastTeleport: true, lastTeleportSeconds: 199f, 2048f));
            Assert(admin.Allowed && admin.IsAdminBypass && admin.CooldownSeconds == 0, "admin bypass succeeds with 0 cooldown");
        }

        // ---- 6. AirdropTracker.TryClipLineToUnitRect ----

        private static void TestAirdropLineClipping()
        {
            // Approaching horizontally from left of map
            Assert(AirdropTracker.TryClipLineToUnitRect(new Vector2(-0.5f, 0.5f), new Vector2(1f, 0f),
                out Vector2 s1, out Vector2 e1, out float p1), "approaching horizontal hits");
            AssertNear(0f, s1.x, 1e-4f, "enter x=0");
            AssertNear(1f, e1.x, 1e-4f, "exit x=1");
            Assert(p1 < 0f, "approaching progress < 0");

            // Inside diagonally
            Assert(AirdropTracker.TryClipLineToUnitRect(new Vector2(0.5f, 0.5f), new Vector2(1f, 1f),
                out Vector2 s2, out Vector2 e2, out float p2), "diagonal inside hits");
            AssertNear(0f, s2.x, 1e-4f, "diag start x=0");
            AssertNear(1f, e2.y, 1e-4f, "diag end y=1");
            AssertNear(0.5f, p2, 1e-4f, "midpoint progress 0.5");

            // Departed past top edge
            Assert(AirdropTracker.TryClipLineToUnitRect(new Vector2(0.5f, -0.5f), new Vector2(0f, -1f),
                out _, out _, out float p3), "departed vertical hits line");
            Assert(p3 > 1f, "departed progress > 1");

            // Parallel miss outside unit square
            Assert(!AirdropTracker.TryClipLineToUnitRect(new Vector2(0.5f, 1.5f), new Vector2(1f, 0f),
                out _, out _, out _), "outside parallel misses");

            // Zero velocity rejected
            Assert(!AirdropTracker.TryClipLineToUnitRect(new Vector2(0.5f, 0.5f), Vector2.zero,
                out _, out _, out _), "zero direction returns false");
        }

        // ---- Minimal Harness ----

        private static void Run(string name, Action body)
        {
            try
            {
                body();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{label}: expected '{expected}', got '{actual}'");
            }
        }

        private static void AssertNear(float expected, float actual, float eps, string label)
        {
            if (Math.Abs(expected - actual) > eps)
            {
                throw new InvalidOperationException($"{label}: expected {expected} (±{eps}), got {actual}");
            }
        }
    }
}
