using System;
using System.IO;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    internal sealed class SimpleMapBehaviour : MonoBehaviour
    {
        private string moduleDirectory;
        private string configPath;
        private SimpleMapConfig config;

        private SimpleMapServerController serverController;
        private SimpleMapClientNetBridge netBridge;
        private EffectiveMapPolicy effectivePolicy;

        private ProceduralTextures textures;
        private MapCoordinateHelper coords;
        private WaypointStore waypointStore;
        private EntityRadarSampler radar;
        private AirdropTracker airdropTracker;
        private DepthMapController depthMap;
        private SimpleMapHudRenderer hudRenderer;
        private InformationMapEnhancer infoEnhancer;

        private string loadedLevelName;
        private string loadedWaypointScope;
        private bool wasLocalPlayerDead;
        private bool loggedEnhancerError;
        private bool loggedHudError;
        private bool loggedServerError;

        public void Init(string moduleDir)
        {
            moduleDirectory = moduleDir;
            configPath = Path.Combine(moduleDirectory ?? ".", "config.json");
            config = SimpleMapConfig.LoadOrCreate(configPath);

            effectivePolicy = new EffectiveMapPolicy();
            netBridge = new SimpleMapClientNetBridge();
            serverController = new SimpleMapServerController(moduleDirectory, OnLocalServerPolicyChanged);

            textures = new ProceduralTextures();
            coords = new MapCoordinateHelper();
            waypointStore = new WaypointStore(moduleDirectory);
            radar = new EntityRadarSampler();
            airdropTracker = new AirdropTracker();
            depthMap = new DepthMapController();
            hudRenderer = new SimpleMapHudRenderer(textures);
            infoEnhancer = new InformationMapEnhancer(
                config,
                effectivePolicy,
                netBridge,
                waypointStore,
                coords,
                radar,
                airdropTracker,
                depthMap,
                textures,
                OnConfigChanged,
                OnResetDefaults,
                OnTeleportIntent);

            netBridge.StateChanged += OnNetStateChanged;
            netBridge.ServerWaypointsChanged += OnServerWaypointsChanged;
            netBridge.TeleportReceiptReceived += OnTeleportReceiptReceived;
            PlayerLife.onPlayerLifeUpdated += OnPlayerLifeUpdated;
        }

        private void OnDestroy()
        {
            PlayerLife.onPlayerLifeUpdated -= OnPlayerLifeUpdated;
            if (netBridge != null)
            {
                netBridge.StateChanged -= OnNetStateChanged;
                netBridge.ServerWaypointsChanged -= OnServerWaypointsChanged;
                netBridge.TeleportReceiptReceived -= OnTeleportReceiptReceived;
            }

            infoEnhancer?.Dispose();
            hudRenderer?.Dispose();
            depthMap?.Dispose();
            airdropTracker?.Dispose();
            coords?.Dispose();
            textures?.Dispose();
            netBridge?.Dispose();
            serverController?.Dispose();
        }

        private void Update()
        {
            SafeTickLocalServer();

            Player localPlayer = Player.LocalPlayer;
            bool inWorld = Level.isLoaded && !Level.isExiting && localPlayer != null && Level.info != null;

            if (!inWorld)
            {
                if (loadedLevelName != null)
                {
                    loadedLevelName = null;
                    loadedWaypointScope = null;
                    wasLocalPlayerDead = false;
                    coords.Dispose();
                    radar.ResetForLevel();
                    airdropTracker.ResetForLevel();
                    depthMap.ResetForLevel();
                    netBridge.ResetForMenu();
                }

                SafeTickEnhancer();
                return;
            }

            string currentLevelName = Level.info.name;
            if (!string.Equals(loadedLevelName, currentLevelName, StringComparison.Ordinal))
            {
                // Reload client & server configs on entering a level so edits in Main Menu ModuleManager apply immediately.
                ReloadConfigIntoPlace();
                if (Provider.isServer)
                {
                    serverController?.ReloadPolicyFromDisk(broadcastToClients: false);
                }

                loadedLevelName = currentLevelName;
                wasLocalPlayerDead = localPlayer.life != null && localPlayer.life.isDead;
                loggedEnhancerError = false;
                loggedHudError = false;
                loggedServerError = false;

                coords.LoadForCurrentLevel();
                radar.ResetForLevel();
                airdropTracker.LoadForCurrentLevel();
                depthMap.ResetForLevel();

                netBridge.BeginLevelSession(
                    Provider.isServer ? serverController?.RawPolicy : null,
                    Provider.isServer ? serverController?.PoiStore?.Waypoints : null);

                loadedWaypointScope = netBridge.ServerScopeId;
                waypointStore.LoadForMap(currentLevelName, loadedWaypointScope);

                effectivePolicy.Evaluate(config, netBridge.RuntimeMode, netBridge.ReceivedServerPolicy, localPlayer);
                infoEnhancer?.ApplyPolicyChanges();

                UnturnedLog.info(
                    $"[SimpleMap] Loaded map resources for \"{currentLevelName}\" (Mode={netBridge.RuntimeMode}, Scope={(string.IsNullOrEmpty(loadedWaypointScope) ? "singleplayer" : loadedWaypointScope)}).");
            }

            netBridge.Tick();
            effectivePolicy.Evaluate(config, netBridge.RuntimeMode, netBridge.ReceivedServerPolicy, localPlayer);

            // If server handshake delivered an authoritative ServerScopeId different from fallback, switch waypoint file cleanly.
            if (!string.Equals(loadedWaypointScope, netBridge.ServerScopeId, StringComparison.Ordinal))
            {
                loadedWaypointScope = netBridge.ServerScopeId;
                waypointStore.LoadForMap(currentLevelName, loadedWaypointScope);
            }

            HandleMinimapHotkeys();

            bool worldMapActive = PlayerDashboardUI.active && PlayerDashboardInformationUI.active;
            radar.Tick(localPlayer, effectivePolicy, includeWorldMap: worldMapActive);
            airdropTracker.Tick(coords, effectivePolicy, netBridge);
            SafeTickEnhancer();
        }

        private void LateUpdate()
        {
            // Render minimap and 3D beacons in LateUpdate (after PlayerMovement & PlayerLook update
            // player position and MainCamera) to eliminate 1-frame camera lag and beacon sway.
            Player localPlayer = Player.LocalPlayer;
            bool inWorld = Level.isLoaded && !Level.isExiting && localPlayer != null && Level.info != null;
            SafeRenderHud(inWorld ? localPlayer : null);
        }

        private void SafeTickLocalServer()
        {
            if (serverController == null || !Provider.isServer)
            {
                return;
            }

            try
            {
                serverController.Tick();
            }
            catch (Exception ex)
            {
                if (!loggedServerError)
                {
                    loggedServerError = true;
                    UnturnedLog.exception(ex, "[SimpleMap] Error in local server controller Tick (suppressing repeat logs):");
                }
            }
        }

        private void SafeTickEnhancer()
        {
            try
            {
                infoEnhancer?.Tick();
            }
            catch (Exception ex)
            {
                if (!loggedEnhancerError)
                {
                    loggedEnhancerError = true;
                    UnturnedLog.exception(ex, "[SimpleMap] Error in InformationMapEnhancer.Tick (suppressing repeat logs):");
                }
            }
        }

        private void SafeRenderHud(Player localPlayer)
        {
            try
            {
                HudFrameContext frame = new HudFrameContext(
                    localPlayer,
                    config,
                    effectivePolicy,
                    netBridge,
                    coords,
                    radar,
                    airdropTracker,
                    waypointStore,
                    depthMap);
                hudRenderer?.RenderFrame(in frame);
            }
            catch (Exception ex)
            {
                if (!loggedHudError)
                {
                    loggedHudError = true;
                    UnturnedLog.exception(ex, "[SimpleMap] Error in SimpleMapHudRenderer.RenderFrame (suppressing repeat logs):");
                }
            }
        }

        private void HandleMinimapHotkeys()
        {
            if (!effectivePolicy.MinimapEnabled)
            {
                return;
            }

            if (PlayerDashboardUI.active || PlayerPauseUI.active || PlayerUI.isLocked || PlayerLifeUI.chatting)
            {
                return;
            }

            if (Glazier.Get() != null && !Glazier.Get().ShouldGameProcessKeyDown)
            {
                return;
            }

            bool changed = false;

            // Configurable hotkeys (defaults: [ zoom out, ] zoom in, \ toggle style)
            KeyCode zoomOutKey = SimpleMapConfig.ParseKeyCode(config.MinimapZoomOutKey, KeyCode.None);
            KeyCode zoomInKey = SimpleMapConfig.ParseKeyCode(config.MinimapZoomInKey, KeyCode.None);
            KeyCode toggleStyleKey = SimpleMapConfig.ParseKeyCode(config.MinimapToggleStyleKey, KeyCode.None);

            if (zoomInKey != KeyCode.None && Input.GetKeyDown(zoomInKey))
            {
                config.MinimapZoom = Mathf.Clamp(Mathf.Round((config.MinimapZoom + 0.5f) * 10f) / 10f, 0.5f, 12.0f);
                changed = true;
            }
            else if (zoomOutKey != KeyCode.None && Input.GetKeyDown(zoomOutKey))
            {
                config.MinimapZoom = Mathf.Clamp(Mathf.Round((config.MinimapZoom - 0.5f) * 10f) / 10f, 0.5f, 12.0f);
                changed = true;
            }
            else if (toggleStyleKey != KeyCode.None && Input.GetKeyDown(toggleStyleKey))
            {
                config.MinimapShape = config.IsCircle ? "Square" : "Circle";
                changed = true;
            }

            // Optional arrow-key zoom & size step adjustment
            if (!changed && config.EnableArrowKeyAdjust)
            {
                if (Input.GetKeyDown(KeyCode.UpArrow))
                {
                    config.MinimapZoom = Mathf.Clamp(Mathf.Round((config.MinimapZoom + 0.5f) * 10f) / 10f, 0.5f, 12.0f);
                    changed = true;
                }
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                {
                    config.MinimapZoom = Mathf.Clamp(Mathf.Round((config.MinimapZoom - 0.5f) * 10f) / 10f, 0.5f, 12.0f);
                    changed = true;
                }
                else if (Input.GetKeyDown(KeyCode.RightArrow))
                {
                    config.MinimapSize = Mathf.Clamp(config.MinimapSize + 16, 64, 640);
                    changed = true;
                }
                else if (Input.GetKeyDown(KeyCode.LeftArrow))
                {
                    config.MinimapSize = Mathf.Clamp(config.MinimapSize - 16, 64, 640);
                    changed = true;
                }
            }

            if (changed)
            {
                SimpleMapConfig.Save(configPath, config);
            }
        }

        private void OnPlayerLifeUpdated(Player player)
        {
            if (player == null || player != Player.LocalPlayer || player.life == null)
            {
                return;
            }

            bool isDeadNow = player.life.isDead;
            if (isDeadNow && !wasLocalPlayerDead && effectivePolicy.AutoRecordDeathPoint)
            {
                Vector3 deathPos = player.transform.position;
                waypointStore.SetDeathPoint(deathPos);
                UnturnedLog.info($"[SimpleMap] Recorded death point at ({deathPos.x:0.0}, {deathPos.y:0.0}, {deathPos.z:0.0}).");
            }

            wasLocalPlayerDead = isDeadNow;
        }

        private void OnLocalServerPolicyChanged(ServerMapPolicyConfig resolvedPolicy)
        {
            if (Provider.isServer && netBridge != null && loadedLevelName != null)
            {
                netBridge.RefreshLocalSingleplayerServerState(serverController?.RawPolicy, serverController?.PoiStore?.Waypoints);
            }
        }

        private void OnNetStateChanged()
        {
            if (Level.isLoaded && Player.LocalPlayer != null)
            {
                effectivePolicy.Evaluate(config, netBridge.RuntimeMode, netBridge.ReceivedServerPolicy, Player.LocalPlayer);
            }
            infoEnhancer?.ApplyPolicyChanges();
        }

        private void OnServerWaypointsChanged()
        {
            infoEnhancer?.OnServerWaypointsChanged();
        }

        private void OnTeleportIntent(string kind, Vector3 worldPos, string idOrLabel)
        {
            Player localPlayer = Player.LocalPlayer;
            if (localPlayer == null)
            {
                return;
            }

            if (!Provider.isServer)
            {
                netBridge?.SendTeleportRequest(kind, worldPos, idOrLabel);
                return;
            }

            if (serverController == null)
            {
                return;
            }

            serverController.HandleLocalHostTeleport(
                localPlayer,
                kind,
                worldPos,
                idOrLabel,
                out bool ok,
                out string reasonCode,
                out int cooldownSec,
                out string displayLabel);

            netBridge?.NotifyLocalTeleportReceipt(ok, reasonCode, cooldownSec, displayLabel);
        }

        private void OnTeleportReceiptReceived(bool ok, string reasonCode, int cooldownSec, string label)
        {
            if (ok && PlayerDashboardUI.active)
            {
                PlayerDashboardUI.close();
                PlayerLifeUI.open();
            }
        }

        private void OnConfigChanged()
        {
            SimpleMapConfig.Save(configPath, config);
            if (Level.isLoaded && Player.LocalPlayer != null)
            {
                effectivePolicy.Evaluate(config, netBridge.RuntimeMode, netBridge.ReceivedServerPolicy, Player.LocalPlayer);
            }
            infoEnhancer?.ApplyConfigChanges();
        }

        private void OnResetDefaults()
        {
            SimpleMapConfig defaults = new SimpleMapConfig();
            CopyConfigValues(defaults, config);
            SimpleMapConfig.Save(configPath, config);
            if (Level.isLoaded && Player.LocalPlayer != null)
            {
                effectivePolicy.Evaluate(config, netBridge.RuntimeMode, netBridge.ReceivedServerPolicy, Player.LocalPlayer);
            }
            infoEnhancer?.ApplyConfigChanges();
        }

        private void ReloadConfigIntoPlace()
        {
            SimpleMapConfig fresh = SimpleMapConfig.LoadOrCreate(configPath);
            CopyConfigValues(fresh, config);
        }

        private static void CopyConfigValues(SimpleMapConfig src, SimpleMapConfig dst)
        {
            dst.MinimapEnabled = src.MinimapEnabled;
            dst.MinimapShape = src.MinimapShape;
            dst.MinimapCorner = src.MinimapCorner;
            dst.MinimapSize = src.MinimapSize;
            dst.MinimapPlayerArrowSize = src.MinimapPlayerArrowSize;
            dst.MinimapMargin = src.MinimapMargin;
            dst.MinimapZoom = src.MinimapZoom;
            dst.MinimapRotateWithPlayer = src.MinimapRotateWithPlayer;
            dst.MinimapUseSatellite = src.MinimapUseSatellite;
            dst.MinimapOpacity = src.MinimapOpacity;
            dst.ShowCardinals = src.ShowCardinals;
            dst.ShowCoordinates = src.ShowCoordinates;
            dst.ShowLocationName = src.ShowLocationName;
            dst.ShowWaypointEdgeIndicators = src.ShowWaypointEdgeIndicators;
            dst.ShowOutOfBoundsGrid = src.ShowOutOfBoundsGrid;
            dst.EnableArrowKeyAdjust = src.EnableArrowKeyAdjust;
            dst.DepthMapMode = src.DepthMapMode;
            dst.DepthMapEngine = src.DepthMapEngine;
            dst.DepthRangeMeters = src.DepthRangeMeters;
            dst.DepthCameraFps = src.DepthCameraFps;
            dst.DepthRadarLayering = src.DepthRadarLayering;
            dst.MinimapZoomOutKey = src.MinimapZoomOutKey;
            dst.MinimapZoomInKey = src.MinimapZoomInKey;
            dst.MinimapToggleStyleKey = src.MinimapToggleStyleKey;
            dst.OptimizeWorldMapLayout = src.OptimizeWorldMapLayout;
            dst.WorldMapScrollWheelZoom = src.WorldMapScrollWheelZoom;
            dst.UnlockMapWithoutItem = src.UnlockMapWithoutItem;
            dst.WorldMapShowWaypoints = src.WorldMapShowWaypoints;
            dst.ShowZombies = src.ShowZombies;
            dst.ShowAnimals = src.ShowAnimals;
            dst.ShowVehicles = src.ShowVehicles;
            dst.ShowPlayersAndNpcs = src.ShowPlayersAndNpcs;
            dst.ShowAirdrops = src.ShowAirdrops;
            dst.RadarRangeMeters = src.RadarRangeMeters;
            dst.WorldMapRadarFullMap = src.WorldMapRadarFullMap;
            dst.ShowWorldWaypointBeacons = src.ShowWorldWaypointBeacons;
            dst.AutoRecordDeathPoint = src.AutoRecordDeathPoint;
            dst.ClampInPlace();
        }
    }
}
