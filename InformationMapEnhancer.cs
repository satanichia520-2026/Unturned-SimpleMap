using System;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Slim World Map UI coordinator for PlayerDashboardInformationUI.
    /// Composes WorldMapHostAdapter (reflection boundary), WorldMapOverlayRenderer (Surface overlay),
    /// WorldDepthViewport (Depth View + overlay), the right-side Waypoints/Settings tab shell,
    /// and the bottom quick toggle bar. Emits TeleportIntent upward without executing teleports directly.
    /// </summary>
    internal sealed class InformationMapEnhancer : IDisposable
    {
        private const float OverlayUpdateInterval = 0.20f;

        private enum CustomTab
        {
            None,
            Waypoints,
            Settings
        }

        private readonly SimpleMapConfig config;
        private readonly EffectiveMapPolicy policy;
        private readonly SimpleMapClientNetBridge netBridge;
        private readonly WaypointStore waypointStore;
        private readonly MapCoordinateHelper coords;
        private readonly EntityRadarSampler radar;
        private readonly AirdropTracker airdrops;
        private readonly DepthMapController depthMap;
        private readonly System.Action onConfigChanged;
        private readonly System.Action onResetDefaults;
        private readonly Action<string, Vector3, string> onTeleportIntent;

        private readonly WorldMapHostAdapter host = new WorldMapHostAdapter();
        private readonly WorldMapOverlayRenderer surfaceOverlayRenderer;
        private readonly WorldMapOverlayPlan surfaceOverlayPlan = new WorldMapOverlayPlan();
        private readonly WorldDepthViewport depthViewport;
        private readonly Func<Vector3, Vector2> surfaceWorldToUv;
        private readonly Func<float, float> surfaceWorldYawToMapYaw;

        private ISleekElement quickToggleBar;
        private ISleekToggle toggleWaypoints;
        private ISleekToggle toggleZombies;
        private ISleekToggle toggleAnimals;
        private ISleekToggle toggleVehicles;
        private ISleekToggle togglePlayersNpcs;
        private ISleekToggle toggleAirdrops;

        private ISleekButton waypointsTabButton;
        private ISleekButton settingsTabButton;
        private WaypointsTabUI waypointsTabUI;
        private SettingsTabUI settingsTabUI;

        private bool uiAttached;
        private bool worldMapInDepthMode;
        private CustomTab activeCustomTab = CustomTab.None;
        private bool wasInfoActive;
        private float nextOverlayRefreshTime;

        private float BottomReservePx => policy.ShowQuickToggleBar ? 114f : 70f;

        public InformationMapEnhancer(
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            SimpleMapClientNetBridge netBridge,
            WaypointStore waypointStore,
            MapCoordinateHelper coords,
            EntityRadarSampler radar,
            AirdropTracker airdrops,
            DepthMapController depthMap,
            ProceduralTextures textures,
            System.Action onConfigChanged,
            System.Action onResetDefaults,
            Action<string, Vector3, string> onTeleportIntent)
        {
            this.config = config;
            this.policy = policy;
            this.netBridge = netBridge;
            this.waypointStore = waypointStore;
            this.coords = coords;
            this.radar = radar;
            this.airdrops = airdrops;
            this.depthMap = depthMap;
            this.onConfigChanged = onConfigChanged;
            this.onResetDefaults = onResetDefaults;
            this.onTeleportIntent = onTeleportIntent;

            surfaceWorldToUv = coords.WorldToMapUV;
            surfaceWorldYawToMapYaw = coords.WorldYawToMapYaw;
            surfaceOverlayRenderer = new WorldMapOverlayRenderer(textures);
            depthViewport = new WorldDepthViewport(config, policy, depthMap, textures);

            host.MapModeSwapped += OnMapModeSwapped;
            host.SurfaceRightClicked += OnSurfaceRightClicked;
            host.ZoomInClicked += OnHostZoomInClicked;
            host.ZoomOutClicked += OnHostZoomOutClicked;
            host.CenterClicked += OnHostCenterClicked;
            host.VanillaTabClicked += OnVanillaTabClicked;

            depthViewport.EngineToggled += OnDepthEngineToggled;
            depthViewport.ShiftRightClickWorldPoint += OnDepthShiftRightClicked;
            this.waypointStore.Changed += OnWaypointsChanged;
        }

        public void Dispose()
        {
            waypointStore.Changed -= OnWaypointsChanged;
            depthViewport.EngineToggled -= OnDepthEngineToggled;
            depthViewport.ShiftRightClickWorldPoint -= OnDepthShiftRightClicked;

            host.MapModeSwapped -= OnMapModeSwapped;
            host.SurfaceRightClicked -= OnSurfaceRightClicked;
            host.ZoomInClicked -= OnHostZoomInClicked;
            host.ZoomOutClicked -= OnHostZoomOutClicked;
            host.CenterClicked -= OnHostCenterClicked;
            host.VanillaTabClicked -= OnVanillaTabClicked;

            DetachReferences();
        }

        public void Tick()
        {
            SleekFullscreenBox currentContainer = WorldMapHostAdapter.GetLiveContainer();
            if (currentContainer == null)
            {
                if (host.IsAttached || uiAttached)
                {
                    DetachReferences();
                }
                wasInfoActive = false;
                return;
            }

            if (!host.IsAttachedTo(currentContainer))
            {
                AttachToContainer(currentContainer);
            }

            bool isActive = WorldMapHostAdapter.IsWorldMapOpen();
            if (isActive && !wasInfoActive)
            {
                OnMapOpened();
            }
            else if (!isActive && wasInfoActive)
            {
                depthMap?.UpdateWorldMapDepthView(null, config, policy, false, false, 0f);
            }
            wasInfoActive = isActive;

            if (!isActive || !uiAttached)
            {
                return;
            }

            if (host.NeedsLayoutRefresh(policy.OptimizeWorldMapLayout))
            {
                ApplyLayouts();
            }

            host.CaptureVanillaMarkerSnapshot();

            if (activeCustomTab != CustomTab.None && host.IsAnyVanillaTabVisible())
            {
                CloseCustomTabs();
            }

            settingsTabUI?.TickKeyCapture();

            if (policy.WorldMapScrollWheelZoom)
            {
                HandleScrollWheelZoom();
            }

            if (worldMapInDepthMode && !policy.DepthWorldMapAllowed)
            {
                ExitWorldDepthMode();
            }

            if (worldMapInDepthMode)
            {
                host.SetVanillaMapVisible(false);
                host.HideNoMapLabel();
                depthViewport.SetVisible(true, BottomReservePx);
                depthViewport.TickDepthTexture(BottomReservePx);

                if (Time.realtimeSinceStartup >= nextOverlayRefreshTime)
                {
                    nextOverlayRefreshTime = Time.realtimeSinceStartup + OverlayUpdateInterval;
                    RefreshDepthStaticOverlays();
                }
                depthViewport.RefreshAirdropOverlays(airdrops);
            }
            else
            {
                if (Time.realtimeSinceStartup >= nextOverlayRefreshTime)
                {
                    nextOverlayRefreshTime = Time.realtimeSinceStartup + OverlayUpdateInterval;
                    RefreshSurfaceStaticOverlays();
                }
                RefreshSurfaceAirdropOverlays();
            }
        }

        public void ApplyConfigChanges()
        {
            if (!uiAttached)
            {
                return;
            }

            SyncPolicyUiElements();
            SyncQuickTogglesFromConfig();
            ApplyLayouts();
            RefreshActiveViewport(applyUnlock: true);
        }

        public void ApplyPolicyChanges()
        {
            if (!uiAttached)
            {
                return;
            }

            SyncPolicyUiElements();
            SyncQuickTogglesFromConfig();
            ApplyLayouts();

            if (activeCustomTab == CustomTab.Settings)
            {
                settingsTabUI?.Rebuild();
            }
            else if (activeCustomTab == CustomTab.Waypoints)
            {
                if (!policy.WaypointsFeatureAllowed)
                {
                    OpenCustomTab(CustomTab.Settings);
                }
                else
                {
                    waypointsTabUI?.RebuildList();
                }
            }

            RefreshActiveViewport(applyUnlock: true);
        }

        public void OnServerWaypointsChanged()
        {
            if (activeCustomTab == CustomTab.Waypoints)
            {
                waypointsTabUI?.RebuildList();
            }

            if (WorldMapHostAdapter.IsWorldMapOpen() && uiAttached)
            {
                if (worldMapInDepthMode) RefreshDepthStaticOverlays();
                else RefreshSurfaceStaticOverlays();
            }
        }

        private void AttachToContainer(SleekFullscreenBox currentContainer)
        {
            DetachReferences();

            if (!host.TryAttach(currentContainer, policy.DepthWorldMapAllowed))
            {
                return;
            }

            try
            {
                surfaceOverlayRenderer.AttachTo(host.MapImage);
                depthViewport.AttachTo(host.MapInspect, BottomReservePx);
                BuildQuickToggleBar();
                BuildRightHeaderTabs();

                waypointsTabUI = new WaypointsTabUI(
                    host.BackdropBox,
                    waypointStore,
                    policy,
                    netBridge,
                    FocusOnWorldPosition,
                    onTeleportIntent);
                settingsTabUI = new SettingsTabUI(
                    host.BackdropBox,
                    config,
                    policy,
                    onConfigChanged,
                    onResetDefaults);

                uiAttached = true;
                SyncPolicyUiElements();
                ApplyLayouts();
                SyncQuickTogglesFromConfig();

                UnturnedLog.info("[SimpleMap] Attached native enhancements to PlayerDashboardInformationUI.");
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to attach custom UI elements to PlayerDashboardInformationUI.");
                uiAttached = false;
            }
        }

        private void BuildQuickToggleBar()
        {
            quickToggleBar = Glazier.Get().CreateFrame();
            quickToggleBar.PositionScale_Y = 1f;
            quickToggleBar.PositionOffset_Y = -108;
            quickToggleBar.SizeScale_X = 1f;
            quickToggleBar.SizeOffset_Y = 36;
            host.MapInspect.AddChild(quickToggleBar);

            toggleWaypoints = CreateQuickToggle("路径点", 0.00f, config.WorldMapShowWaypoints, v => { config.WorldMapShowWaypoints = v; NotifyQuickToggle(); });
            toggleAirdrops = CreateQuickToggle("空投", 0.165f, config.ShowAirdrops, v => { config.ShowAirdrops = v; NotifyQuickToggle(); });
            toggleZombies = CreateQuickToggle("僵尸", 0.330f, config.ShowZombies, v => { config.ShowZombies = v; NotifyQuickToggle(); });
            toggleAnimals = CreateQuickToggle("动物", 0.495f, config.ShowAnimals, v => { config.ShowAnimals = v; NotifyQuickToggle(); });
            toggleVehicles = CreateQuickToggle("载具", 0.660f, config.ShowVehicles, v => { config.ShowVehicles = v; NotifyQuickToggle(); });
            togglePlayersNpcs = CreateQuickToggle("玩家/NPC", 0.825f, config.ShowPlayersAndNpcs, v => { config.ShowPlayersAndNpcs = v; NotifyQuickToggle(); });
        }

        private ISleekToggle CreateQuickToggle(string label, float posScaleX, bool initial, Action<bool> onChanged)
        {
            ISleekToggle toggle = Glazier.Get().CreateToggle();
            toggle.PositionScale_X = posScaleX;
            toggle.PositionOffset_Y = -2;
            toggle.SizeOffset_X = 40;
            toggle.SizeOffset_Y = 40;
            toggle.AddLabel(label, ESleekSide.RIGHT);
            toggle.Value = initial;
            toggle.OnValueChanged += (_, state) => onChanged(state);
            quickToggleBar.AddChild(toggle);
            return toggle;
        }

        private void BuildRightHeaderTabs()
        {
            waypointsTabButton = Glazier.Get().CreateButton();
            waypointsTabButton.PositionOffset_Y = 40;
            waypointsTabButton.SizeScale_X = 0.5f;
            waypointsTabButton.SizeOffset_X = -3;
            waypointsTabButton.SizeOffset_Y = 36;
            waypointsTabButton.FontSize = ESleekFontSize.Medium;
            waypointsTabButton.Text = "路径点";
            waypointsTabButton.TooltipText = "管理路径点与最近死亡点";
            waypointsTabButton.OnClicked += _ => OpenCustomTab(CustomTab.Waypoints);
            host.HeaderButtons.AddChild(waypointsTabButton);

            settingsTabButton = Glazier.Get().CreateButton();
            settingsTabButton.PositionScale_X = 0.5f;
            settingsTabButton.PositionOffset_X = 3;
            settingsTabButton.PositionOffset_Y = 40;
            settingsTabButton.SizeScale_X = 0.5f;
            settingsTabButton.SizeOffset_X = -3;
            settingsTabButton.SizeOffset_Y = 36;
            settingsTabButton.FontSize = ESleekFontSize.Medium;
            settingsTabButton.Text = "地图配置";
            settingsTabButton.TooltipText = "配置小地图、大地图与实体雷达参数";
            settingsTabButton.OnClicked += _ => OpenCustomTab(CustomTab.Settings);
            host.HeaderButtons.AddChild(settingsTabButton);
        }

        private void NotifyQuickToggle()
        {
            onConfigChanged?.Invoke();
            RefreshActiveViewport(applyUnlock: false);
        }

        private void SyncPolicyUiElements()
        {
            if (quickToggleBar != null)
            {
                quickToggleBar.IsVisible = policy.ShowQuickToggleBar;
            }

            if (waypointsTabButton != null)
            {
                waypointsTabButton.IsClickable = policy.WaypointsFeatureAllowed;
                waypointsTabButton.TooltipText = policy.WaypointsFeatureAllowed
                    ? "管理路径点、服务器地标与最近死亡点"
                    : (policy.IsSilencedNoServer
                        ? "当前服务器未安装 SimpleMap 服务端，路径点功能已静默"
                        : "服主策略已关闭路径点功能");
            }

            host.SyncDepthModeOption(policy.DepthWorldMapAllowed);

            if (worldMapInDepthMode && !policy.DepthWorldMapAllowed)
            {
                ExitWorldDepthMode();
            }
        }

        private void SyncQuickTogglesFromConfig()
        {
            ApplyQuickToggleState(toggleWaypoints, policy.WorldMapShowWaypoints, policy.WaypointsLocked, "路径点显示");
            ApplyQuickToggleState(toggleAirdrops, policy.ShowAirdrops, policy.AirdropsLocked, "空投追踪");
            ApplyQuickToggleState(toggleZombies, policy.ShowZombies, policy.ZombiesLocked, "僵尸雷达");
            ApplyQuickToggleState(toggleAnimals, policy.ShowAnimals, policy.AnimalsLocked, "动物雷达");
            ApplyQuickToggleState(toggleVehicles, policy.ShowVehicles, policy.VehiclesLocked, "载具雷达");
            ApplyQuickToggleState(togglePlayersNpcs, policy.ShowPlayersOrNpcsQuickToggle, policy.PlayersNpcsLocked, "玩家/NPC雷达");
        }

        private void ApplyQuickToggleState(ISleekToggle toggle, bool effectiveValue, bool locked, string name)
        {
            if (toggle == null)
            {
                return;
            }

            toggle.Value = effectiveValue;
            toggle.IsInteractable = !locked;
            toggle.TooltipText = locked
                ? (policy.IsSilencedNoServer ? $"{name}（未检测到服务端，已静默）" : $"{name}（服主策略锁定）")
                : $"切换{name}";
        }

        private void ApplyLayouts()
        {
            float reserve = BottomReservePx;
            host.ApplySurfaceLayout(policy.OptimizeWorldMapLayout, coords.MapAspectRatio, reserve, coords);
            depthViewport.ApplyLayout(reserve);
        }

        private void OnMapOpened()
        {
            if (!uiAttached)
            {
                return;
            }

            SyncPolicyUiElements();
            ApplyLayouts();
            SyncQuickTogglesFromConfig();

            if (worldMapInDepthMode && policy.DepthWorldMapAllowed && host.HasDepthModeOption)
            {
                host.SetMapModeState(2, invokeVanillaHandler: false);
                ApplyViewModeVisibility();
                depthViewport.TickDepthTexture(BottomReservePx);
                depthViewport.ApplyLayout(BottomReservePx);
                depthViewport.CenterOnPlayer();
                RefreshDepthStaticOverlays();
                depthViewport.RefreshAirdropOverlays(airdrops);
            }
            else
            {
                worldMapInDepthMode = false;
                ApplyViewModeVisibility();
                host.ApplyUnlockMapIfAllowed(policy.UnlockMapWithoutItem, inDepthMode: false);
                RefreshSurfaceStaticOverlays();
                RefreshSurfaceAirdropOverlays();
            }

            if (activeCustomTab == CustomTab.Waypoints)
            {
                OpenCustomTab(policy.WaypointsFeatureAllowed ? CustomTab.Waypoints : CustomTab.Settings);
            }
            else if (activeCustomTab == CustomTab.Settings)
            {
                OpenCustomTab(CustomTab.Settings);
            }
        }

        private void RefreshActiveViewport(bool applyUnlock)
        {
            if (!WorldMapHostAdapter.IsWorldMapOpen() || !uiAttached)
            {
                return;
            }

            if (worldMapInDepthMode)
            {
                depthViewport.TickDepthTexture(BottomReservePx);
                RefreshDepthStaticOverlays();
                depthViewport.RefreshAirdropOverlays(airdrops);
            }
            else
            {
                if (applyUnlock)
                {
                    host.ApplyUnlockMapIfAllowed(policy.UnlockMapWithoutItem, inDepthMode: false);
                }
                RefreshSurfaceStaticOverlays();
                RefreshSurfaceAirdropOverlays();
            }
        }

        private void HandleScrollWheelZoom()
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) < 0.01f)
            {
                scroll = Input.GetAxis("Mouse ScrollWheel");
            }

            if (Mathf.Abs(scroll) < 0.01f)
            {
                return;
            }

            if (!WorldMapLayoutMath.IsCursorOverWorldMapViewport(Input.mousePosition, Screen.width, Screen.height))
            {
                return;
            }

            if (worldMapInDepthMode)
            {
                depthViewport.HandleScrollZoom(scroll, BottomReservePx);
            }
            else
            {
                host.TryHandleSurfaceScrollZoom(scroll, policy.OptimizeWorldMapLayout, coords.MapAspectRatio, BottomReservePx, coords);
            }
        }

        private void OnMapModeSwapped(int index)
        {
            if (index == 2 && policy.DepthWorldMapAllowed)
            {
                worldMapInDepthMode = true;
                ApplyViewModeVisibility();
                depthViewport.TickDepthTexture(BottomReservePx);
                depthViewport.ApplyLayout(BottomReservePx);
                depthViewport.CenterOnPlayer();
                RefreshDepthStaticOverlays();
                depthViewport.RefreshAirdropOverlays(airdrops);
                return;
            }

            worldMapInDepthMode = false;
            ApplyViewModeVisibility();
            host.SetMapModeState(Mathf.Clamp(index, 0, 1), invokeVanillaHandler: true);
            host.ApplyUnlockMapIfAllowed(policy.UnlockMapWithoutItem, inDepthMode: false);
            RefreshSurfaceStaticOverlays();
            RefreshSurfaceAirdropOverlays();
        }

        private void ExitWorldDepthMode()
        {
            worldMapInDepthMode = false;
            ApplyViewModeVisibility();
            host.SetMapModeState(Mathf.Clamp(host.CurrentMapModeState, 0, 1), invokeVanillaHandler: true);
            host.ApplyUnlockMapIfAllowed(policy.UnlockMapWithoutItem, inDepthMode: false);
            RefreshSurfaceStaticOverlays();
            RefreshSurfaceAirdropOverlays();
        }

        private void ApplyViewModeVisibility()
        {
            host.SetVanillaMapVisible(!worldMapInDepthMode);
            depthViewport.SetVisible(worldMapInDepthMode, BottomReservePx);
            if (worldMapInDepthMode)
            {
                host.HideNoMapLabel();
            }
        }

        private void OnSurfaceRightClicked()
        {
            if (!policy.WaypointsFeatureAllowed || host.MapImage == null)
            {
                return;
            }

            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!shiftHeld)
            {
                return;
            }

            host.RestoreVanillaMarkerIfChanged();

            Vector2 uv = host.MapImage.GetNormalizedCursorPosition();
            Vector3 worldPos = coords.MapUVToWorld(uv);
            float fallbackY = Player.LocalPlayer != null ? Player.LocalPlayer.transform.position.y : 0f;
            worldPos.y = MapCoordinateHelper.ResolveGroundHeight(worldPos.x, worldPos.z, fallbackY);

            CreateWaypointAtWorldPoint(worldPos);
            RefreshSurfaceStaticOverlays();
        }

        private void OnDepthShiftRightClicked(Vector3 worldPos)
        {
            CreateWaypointAtWorldPoint(worldPos);
            RefreshDepthStaticOverlays();
        }

        private void CreateWaypointAtWorldPoint(Vector3 worldPos)
        {
            string nearest = coords.GetNearestLocationName(worldPos);
            string wpName = string.IsNullOrEmpty(nearest)
                ? $"标点 ({Mathf.RoundToInt(worldPos.x)}, {Mathf.RoundToInt(worldPos.z)})"
                : $"{nearest} 标点";

            waypointStore.AddWaypoint(wpName, worldPos, WaypointPresets.Colors[0].Hex, "general");
        }

        private void OnHostZoomInClicked()
        {
            if (worldMapInDepthMode) depthViewport.ZoomIn(BottomReservePx);
        }

        private void OnHostZoomOutClicked()
        {
            if (worldMapInDepthMode) depthViewport.ZoomOut(BottomReservePx);
        }

        private void OnHostCenterClicked()
        {
            if (worldMapInDepthMode) depthViewport.CenterOnPlayer();
        }

        private void OnDepthEngineToggled()
        {
            onConfigChanged?.Invoke();
            if (activeCustomTab == CustomTab.Settings)
            {
                settingsTabUI?.Rebuild();
            }
        }

        private void OpenCustomTab(CustomTab target)
        {
            if (target == CustomTab.Waypoints && !policy.WaypointsFeatureAllowed)
            {
                return;
            }

            activeCustomTab = target;
            host.HideVanillaTabs();
            waypointsTabUI?.SetVisible(target == CustomTab.Waypoints);
            settingsTabUI?.SetVisible(target == CustomTab.Settings);
        }

        private void OnVanillaTabClicked()
        {
            CloseCustomTabs();
        }

        private void CloseCustomTabs()
        {
            activeCustomTab = CustomTab.None;
            waypointsTabUI?.SetVisible(false);
            settingsTabUI?.SetVisible(false);
        }

        private void FocusOnWorldPosition(Vector3 worldPos)
        {
            if (worldMapInDepthMode)
            {
                if (depthViewport.TryFocusWorldPoint(worldPos))
                {
                    return;
                }

                // Target lies outside the local depth square: switch cleanly to Satellite so focus always works.
                host.SetMapModeState(1, invokeVanillaHandler: false);
                OnMapModeSwapped(1);
            }

            host.FocusWorldPoint(worldPos);
        }

        private void OnWaypointsChanged()
        {
            if (!WorldMapHostAdapter.IsWorldMapOpen() || !uiAttached)
            {
                return;
            }

            if (worldMapInDepthMode) RefreshDepthStaticOverlays();
            else RefreshSurfaceStaticOverlays();
        }

        private void RefreshSurfaceStaticOverlays()
        {
            WorldMapProjection proj = WorldMapProjection.CreateSurface(
                coords.MapAspectRatio,
                surfaceWorldToUv,
                surfaceWorldYawToMapYaw);

            WorldMapOverlayPlanner.PlanStaticOverlays(
                in proj,
                radar.WorldMapSamples,
                waypointStore.Waypoints,
                netBridge?.ServerWaypoints,
                waypointStore.DeathPoint,
                policy.WorldMapShowWaypoints,
                policy.DeathPointAllowed,
                surfaceOverlayPlan);
            surfaceOverlayRenderer.RenderStaticPlan(surfaceOverlayPlan);
        }

        private void RefreshSurfaceAirdropOverlays()
        {
            WorldMapProjection proj = WorldMapProjection.CreateSurface(
                coords.MapAspectRatio,
                surfaceWorldToUv,
                surfaceWorldYawToMapYaw);

            WorldMapOverlayPlanner.PlanAirdropOverlays(
                in proj,
                airdrops?.ActivePlanes,
                airdrops?.ActiveCrates,
                policy.ShowAirdrops && airdrops != null && airdrops.HasAnyActiveAirdrop,
                Time.realtimeSinceStartup,
                surfaceOverlayPlan);
            surfaceOverlayRenderer.RenderAirdropPlan(surfaceOverlayPlan);
        }

        private void RefreshDepthStaticOverlays()
        {
            depthViewport.RefreshStaticOverlays(
                radar.WorldMapSamples,
                waypointStore.Waypoints,
                netBridge?.ServerWaypoints,
                waypointStore.DeathPoint);
        }

        private void DetachReferences()
        {
            depthViewport.Detach();
            surfaceOverlayRenderer.ClearReferences();
            host.Detach();

            waypointsTabUI?.Dispose();
            waypointsTabUI = null;
            settingsTabUI = null;

            quickToggleBar = null;
            toggleWaypoints = null;
            toggleAirdrops = null;
            toggleZombies = null;
            toggleAnimals = null;
            toggleVehicles = null;
            togglePlayersNpcs = null;
            waypointsTabButton = null;
            settingsTabButton = null;

            uiAttached = false;
            worldMapInDepthMode = false;
            activeCustomTab = CustomTab.None;
        }
    }
}
