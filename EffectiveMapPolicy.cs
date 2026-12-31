using System;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public enum EMapRuntimeMode : byte
    {
        SingleplayerHost = 0,
        Handshaking = 1,
        ServerSynced = 2,
        VanillaSafeFallback = 3
    }

    /// <summary>
    /// Single source of truth for all client subsystems: merges client preferences (SimpleMapConfig),
    /// server authority (ServerMapPolicyConfig), and vanilla inventory/map permissions into one immutable-per-frame view.
    /// When connected to a server without SimpleMap installed, silences EVERY feature except World Map layout &amp; scroll-zoom fix.
    /// </summary>
    internal sealed class EffectiveMapPolicy
    {
        public EMapRuntimeMode RuntimeMode { get; private set; } = EMapRuntimeMode.SingleplayerHost;
        public string ActivePresetName { get; private set; } = string.Empty;
        public bool IsSilencedNoServer { get; private set; }
        public bool IsServerPolicyActive { get; private set; }
        public bool IsLocalAdmin { get; private set; }

        // World Map layout/zoom fix (stays available even in VanillaSafeFallback!)
        public bool OptimizeWorldMapLayout { get; private set; }
        public bool WorldMapScrollWheelZoom { get; private set; }
        public bool UnlockMapWithoutItem { get; private set; }

        // Minimap
        public bool MinimapEnabled { get; private set; }
        public bool MinimapHasChartPermission { get; private set; }
        public bool MinimapHasSatellitePermission { get; private set; }

        // Radar
        public EPlayersRadarPolicy EffectivePlayersRadarMode { get; private set; }
        public bool ShowNpcs { get; private set; }
        public bool ShowZombies { get; private set; }
        public bool ShowAnimals { get; private set; }
        public bool ShowVehicles { get; private set; }
        public bool ShowPlayersOrNpcsQuickToggle { get; private set; }
        public int RadarRangeMeters { get; private set; }
        public int MaxRadarRangeCap { get; private set; } = 500;
        public bool WorldMapRadarFullMap { get; private set; }

        // Airdrops
        public bool ShowAirdrops { get; private set; }
        public EAirdropSyncPolicy AllowedAirdropSync { get; private set; }
        public bool UseServerSyncedAirdrops { get; private set; }

        // Depth Map
        public string DepthMinimapMode { get; private set; } = "Off";
        public bool DepthMinimapAllowed { get; private set; }
        public bool DepthMinimapUndergroundOnly { get; private set; }
        public bool DepthWorldMapAllowed { get; private set; }
        public int DepthRangeMeters { get; private set; } = 120;
        public int MaxDepthRangeCap { get; private set; } = 400;
        public int DepthCameraFps { get; private set; } = 12;
        public bool DepthRadarLayering { get; private set; }

        // Waypoints / Death Point / Beacons / UI panels
        public bool WaypointsFeatureAllowed { get; private set; }
        public bool WorldMapShowWaypoints { get; private set; }
        public bool DeathPointAllowed { get; private set; }
        public bool AutoRecordDeathPoint { get; private set; }
        public bool ShowWorldWaypointBeacons { get; private set; }
        public bool ShowQuickToggleBar { get; private set; }

        // Teleport
        public ETeleportPolicy EffectiveTeleportPolicy { get; private set; }
        public bool IsAdminTeleportBypass { get; private set; }
        public bool CanTeleportPersonalWaypoint { get; private set; }
        public bool CanTeleportDeathPoint { get; private set; }
        public bool CanTeleportServerPoi { get; private set; }
        public int TeleportCooldownSeconds { get; private set; }

        // Per-feature server lock indicators for SettingsTabUI / quick toggles
        public bool MinimapLocked { get; private set; }
        public bool WorldMapLayoutLocked { get; private set; }
        public bool UnlockMapLocked { get; private set; }
        public bool ZombiesLocked { get; private set; }
        public bool AnimalsLocked { get; private set; }
        public bool VehiclesLocked { get; private set; }
        public bool PlayersNpcsLocked { get; private set; }
        public bool WorldFullRadarLocked { get; private set; }
        public bool AirdropsLocked { get; private set; }
        public bool DepthMinimapLocked { get; private set; }
        public bool DepthWorldMapLocked { get; private set; }
        public bool WaypointsLocked { get; private set; }
        public bool DeathPointLocked { get; private set; }
        public bool BeaconsLocked { get; private set; }

        private float nextInventoryCheckTime;
        private bool cachedHasChartItem;
        private bool cachedHasGpsItem;

        public void Evaluate(
            SimpleMapConfig client,
            EMapRuntimeMode mode,
            ServerMapPolicyConfig serverPolicy,
            Player localPlayer)
        {
            if (client == null)
            {
                return;
            }

            bool isLocalAdmin = localPlayer?.channel?.owner != null && localPlayer.channel.owner.isAdmin;
            RefreshVanillaMapItemsIfNeeded(localPlayer);
            EvaluateCore(
                client,
                mode,
                serverPolicy,
                isLocalAdmin,
                HasVanillaChartAccess(),
                HasVanillaSatelliteAccess(),
                Provider.isServer);
        }

        internal void EvaluateCore(
            SimpleMapConfig client,
            EMapRuntimeMode mode,
            ServerMapPolicyConfig serverPolicy,
            bool isLocalAdmin,
            bool hasVanillaChart,
            bool hasVanillaSatellite,
            bool isLocalServerHost)
        {
            if (client == null)
            {
                return;
            }

            RuntimeMode = mode;
            IsLocalAdmin = isLocalAdmin;

            // 1. Singleplayer / Listen Host (full functionality, zero regressions)
            if (mode == EMapRuntimeMode.SingleplayerHost)
            {
                ApplySingleplayerFull(client, hasVanillaChart, hasVanillaSatellite);
                return;
            }

            // 2. Remote server without SimpleMap (or while waiting for handshake, or server explicitly Enabled=false):
            //    SILENCE EVERYTHING EXCEPT World Map layout & scroll-wheel zoom fix!
            bool serverDisabled = mode == EMapRuntimeMode.ServerSynced && (serverPolicy == null || !serverPolicy.Enabled);
            if (mode == EMapRuntimeMode.VanillaSafeFallback || mode == EMapRuntimeMode.Handshaking || serverDisabled)
            {
                ApplySilencedWorldMapFixOnly(client, mode, serverDisabled, hasVanillaChart, hasVanillaSatellite);
                return;
            }

            // 3. Connected to a SimpleMap-enabled server -> enforce server's resolved policy
            ApplyServerSyncedPolicy(client, serverPolicy, hasVanillaChart, hasVanillaSatellite, isLocalServerHost);
        }

        private void ApplySingleplayerFull(SimpleMapConfig c, bool hasVanillaChart, bool hasVanillaSatellite)
        {
            ActivePresetName = "Singleplayer";
            IsSilencedNoServer = false;
            IsServerPolicyActive = false;

            OptimizeWorldMapLayout = c.OptimizeWorldMapLayout;
            WorldMapScrollWheelZoom = c.WorldMapScrollWheelZoom;
            UnlockMapWithoutItem = c.UnlockMapWithoutItem;

            MinimapEnabled = c.MinimapEnabled;
            MinimapHasChartPermission = c.UnlockMapWithoutItem || hasVanillaChart;
            MinimapHasSatellitePermission = c.UnlockMapWithoutItem || hasVanillaSatellite;

            EffectivePlayersRadarMode = c.ShowPlayersAndNpcs ? EPlayersRadarPolicy.AllWithinCap : EPlayersRadarPolicy.Off;
            ShowNpcs = c.ShowPlayersAndNpcs;
            ShowZombies = c.ShowZombies;
            ShowAnimals = c.ShowAnimals;
            ShowVehicles = c.ShowVehicles;
            ShowPlayersOrNpcsQuickToggle = c.ShowPlayersAndNpcs;
            RadarRangeMeters = c.RadarRangeMeters;
            MaxRadarRangeCap = 500;
            WorldMapRadarFullMap = c.WorldMapRadarFullMap;

            ShowAirdrops = c.ShowAirdrops;
            AllowedAirdropSync = EAirdropSyncPolicy.FullWithLandedCrates;
            UseServerSyncedAirdrops = false;

            DepthMinimapMode = c.DepthMapMode;
            DepthMinimapAllowed = true;
            DepthMinimapUndergroundOnly = false;
            DepthWorldMapAllowed = true;
            DepthRangeMeters = c.DepthRangeMeters;
            MaxDepthRangeCap = 400;
            DepthCameraFps = c.DepthCameraFps;
            DepthRadarLayering = c.DepthRadarLayering;

            WaypointsFeatureAllowed = true;
            WorldMapShowWaypoints = c.WorldMapShowWaypoints;
            DeathPointAllowed = true;
            AutoRecordDeathPoint = c.AutoRecordDeathPoint;
            ShowWorldWaypointBeacons = c.ShowWorldWaypointBeacons;
            ShowQuickToggleBar = true;

            EffectiveTeleportPolicy = ETeleportPolicy.AllWaypoints;
            IsAdminTeleportBypass = true;
            CanTeleportPersonalWaypoint = true;
            CanTeleportDeathPoint = true;
            CanTeleportServerPoi = true;
            TeleportCooldownSeconds = 0;

            ClearAllLocks();
        }

        private void ApplySilencedWorldMapFixOnly(
            SimpleMapConfig c,
            EMapRuntimeMode mode,
            bool serverDisabled,
            bool hasVanillaChart,
            bool hasVanillaSatellite)
        {
            ActivePresetName = serverDisabled ? "ServerDisabled" : (mode == EMapRuntimeMode.Handshaking ? "Handshaking" : "VanillaSilenced");
            IsSilencedNoServer = true;
            IsServerPolicyActive = serverDisabled;

            // ONLY World Map layout & scroll-wheel zoom fix stay active!
            OptimizeWorldMapLayout = c.OptimizeWorldMapLayout;
            WorldMapScrollWheelZoom = c.WorldMapScrollWheelZoom;
            UnlockMapWithoutItem = false;

            // Silence EVERYTHING else completely
            MinimapEnabled = false;
            MinimapHasChartPermission = hasVanillaChart;
            MinimapHasSatellitePermission = hasVanillaSatellite;

            EffectivePlayersRadarMode = EPlayersRadarPolicy.Off;
            ShowNpcs = false;
            ShowZombies = false;
            ShowAnimals = false;
            ShowVehicles = false;
            ShowPlayersOrNpcsQuickToggle = false;
            RadarRangeMeters = 0;
            MaxRadarRangeCap = 0;
            WorldMapRadarFullMap = false;

            ShowAirdrops = false;
            AllowedAirdropSync = EAirdropSyncPolicy.Off;
            UseServerSyncedAirdrops = false;

            DepthMinimapMode = "Off";
            DepthMinimapAllowed = false;
            DepthMinimapUndergroundOnly = false;
            DepthWorldMapAllowed = false;
            DepthRangeMeters = 30;
            MaxDepthRangeCap = 30;
            DepthCameraFps = c.DepthCameraFps;
            DepthRadarLayering = false;

            WaypointsFeatureAllowed = false;
            WorldMapShowWaypoints = false;
            DeathPointAllowed = false;
            AutoRecordDeathPoint = false;
            ShowWorldWaypointBeacons = false;
            ShowQuickToggleBar = false;

            EffectiveTeleportPolicy = ETeleportPolicy.Off;
            IsAdminTeleportBypass = false;
            CanTeleportPersonalWaypoint = false;
            CanTeleportDeathPoint = false;
            CanTeleportServerPoi = false;
            TeleportCooldownSeconds = 0;

            WorldMapLayoutLocked = false;
            MinimapLocked = true;
            UnlockMapLocked = true;
            ZombiesLocked = true;
            AnimalsLocked = true;
            VehiclesLocked = true;
            PlayersNpcsLocked = true;
            WorldFullRadarLocked = true;
            AirdropsLocked = true;
            DepthMinimapLocked = true;
            DepthWorldMapLocked = true;
            WaypointsLocked = true;
            DeathPointLocked = true;
            BeaconsLocked = true;
        }

        private void ApplyServerSyncedPolicy(
            SimpleMapConfig c,
            ServerMapPolicyConfig rawPolicy,
            bool hasVanillaChart,
            bool hasVanillaSatellite,
            bool isLocalServerHost)
        {
            ServerMapPolicyConfig s = rawPolicy.ResolvePresetRules();

            ActivePresetName = s.PolicyPreset;
            IsSilencedNoServer = false;
            IsServerPolicyActive = true;

            // World Map layout & scroll zoom
            OptimizeWorldMapLayout = ResolveBool(c.OptimizeWorldMapLayout, s.WorldMapLayoutMode);
            WorldMapScrollWheelZoom = ResolveBool(c.WorldMapScrollWheelZoom, s.WorldMapLayoutMode);
            WorldMapLayoutLocked = s.WorldMapLayoutMode != EPolicyMode.AllowClient;

            // Unlock Map without GPS/Chart
            switch (s.UnlockMapMode)
            {
                case EUnlockMapPolicy.ForceUnlock:
                    UnlockMapWithoutItem = true;
                    UnlockMapLocked = true;
                    break;
                case EUnlockMapPolicy.AllowClient:
                    UnlockMapWithoutItem = c.UnlockMapWithoutItem;
                    UnlockMapLocked = false;
                    break;
                default: // RespectVanilla
                    UnlockMapWithoutItem = false;
                    UnlockMapLocked = true;
                    break;
            }

            // Minimap
            MinimapEnabled = ResolveBool(c.MinimapEnabled, s.MinimapMode);
            MinimapLocked = s.MinimapMode != EPolicyMode.AllowClient;
            MinimapHasChartPermission = UnlockMapWithoutItem || hasVanillaChart;
            MinimapHasSatellitePermission = UnlockMapWithoutItem || hasVanillaSatellite;

            // Radar
            MaxRadarRangeCap = s.MaxRadarRangeMeters;
            RadarRangeMeters = Mathf.Clamp(c.RadarRangeMeters, 20, s.MaxRadarRangeMeters);

            ShowZombies = ResolveBool(c.ShowZombies, s.ShowZombiesMode);
            ZombiesLocked = s.ShowZombiesMode != EPolicyMode.AllowClient;

            ShowAnimals = ResolveBool(c.ShowAnimals, s.ShowAnimalsMode);
            AnimalsLocked = s.ShowAnimalsMode != EPolicyMode.AllowClient;

            ShowVehicles = ResolveBool(c.ShowVehicles, s.ShowVehiclesMode);
            VehiclesLocked = s.ShowVehiclesMode != EPolicyMode.AllowClient;

            WorldMapRadarFullMap = ResolveBool(c.WorldMapRadarFullMap, s.WorldMapFullRadarMode);
            WorldFullRadarLocked = s.WorldMapFullRadarMode != EPolicyMode.AllowClient;

            ShowNpcs = ResolveBool(c.ShowPlayersAndNpcs, s.ShowNpcsMode);
            bool allowAnyPlayerRadar = s.PlayersRadarMode != EPlayersRadarPolicy.Off
                && (s.PlayersRadarMode != EPlayersRadarPolicy.AdminOnly || IsLocalAdmin);
            EffectivePlayersRadarMode = (c.ShowPlayersAndNpcs && allowAnyPlayerRadar)
                ? (s.PlayersRadarMode == EPlayersRadarPolicy.AdminOnly ? EPlayersRadarPolicy.AllWithinCap : s.PlayersRadarMode)
                : EPlayersRadarPolicy.Off;

            bool bothPlayersAndNpcsBlocked = !allowAnyPlayerRadar && s.ShowNpcsMode == EPolicyMode.ForceOff;
            PlayersNpcsLocked = bothPlayersAndNpcsBlocked;
            ShowPlayersOrNpcsQuickToggle = !bothPlayersAndNpcsBlocked && (EffectivePlayersRadarMode != EPlayersRadarPolicy.Off || ShowNpcs);

            // Airdrops
            AllowedAirdropSync = s.AirdropSyncMode;
            AirdropsLocked = s.AirdropSyncMode == EAirdropSyncPolicy.Off;
            ShowAirdrops = s.AirdropSyncMode != EAirdropSyncPolicy.Off && c.ShowAirdrops;
            UseServerSyncedAirdrops = !isLocalServerHost;

            // Depth Map
            MaxDepthRangeCap = s.MaxDepthRangeMeters;
            DepthRangeMeters = Mathf.Clamp(c.DepthRangeMeters, 30, s.MaxDepthRangeMeters);
            DepthCameraFps = c.DepthCameraFps;
            DepthRadarLayering = c.DepthRadarLayering;

            switch (s.DepthMinimapMode)
            {
                case EDepthMinimapPolicy.Off:
                    DepthMinimapAllowed = false;
                    DepthMinimapUndergroundOnly = false;
                    DepthMinimapMode = "Off";
                    DepthMinimapLocked = true;
                    break;
                case EDepthMinimapPolicy.UndergroundOnly:
                    DepthMinimapAllowed = true;
                    DepthMinimapUndergroundOnly = true;
                    // Never allow "Always" outdoors under UndergroundOnly; clamp Always -> Auto
                    DepthMinimapMode = string.Equals(c.DepthMapMode, "Off", StringComparison.OrdinalIgnoreCase) ? "Off" : "Auto";
                    DepthMinimapLocked = false;
                    break;
                default: // AllowClient
                    DepthMinimapAllowed = true;
                    DepthMinimapUndergroundOnly = false;
                    DepthMinimapMode = c.DepthMapMode;
                    DepthMinimapLocked = false;
                    break;
            }

            DepthWorldMapAllowed = s.DepthWorldMapMode != EPolicyMode.ForceOff;
            DepthWorldMapLocked = s.DepthWorldMapMode != EPolicyMode.AllowClient;

            // Waypoints & Death Point & 3D Beacons
            WaypointsFeatureAllowed = s.WaypointsMode != EPolicyMode.ForceOff;
            WaypointsLocked = s.WaypointsMode != EPolicyMode.AllowClient;
            WorldMapShowWaypoints = WaypointsFeatureAllowed && ResolveBool(c.WorldMapShowWaypoints, s.WaypointsMode);

            DeathPointAllowed = WaypointsFeatureAllowed && s.DeathPointMode != EPolicyMode.ForceOff;
            DeathPointLocked = !WaypointsFeatureAllowed || s.DeathPointMode != EPolicyMode.AllowClient;
            AutoRecordDeathPoint = DeathPointAllowed && ResolveBool(c.AutoRecordDeathPoint, s.DeathPointMode);

            BeaconsLocked = !WaypointsFeatureAllowed || s.WorldBeaconsMode != EPolicyMode.AllowClient;
            ShowWorldWaypointBeacons = WaypointsFeatureAllowed && ResolveBool(c.ShowWorldWaypointBeacons, s.WorldBeaconsMode);

            ShowQuickToggleBar = true;

            // Teleport permissions
            EffectiveTeleportPolicy = s.TeleportMode;
            IsAdminTeleportBypass = IsLocalAdmin && s.TeleportAdminBypass;
            TeleportCooldownSeconds = IsAdminTeleportBypass ? 0 : s.TeleportCooldownSeconds;

            if (IsAdminTeleportBypass)
            {
                CanTeleportPersonalWaypoint = WaypointsFeatureAllowed;
                CanTeleportDeathPoint = DeathPointAllowed;
                CanTeleportServerPoi = WaypointsFeatureAllowed;
            }
            else
            {
                switch (s.TeleportMode)
                {
                    case ETeleportPolicy.AllWaypoints:
                        CanTeleportPersonalWaypoint = WaypointsFeatureAllowed;
                        CanTeleportDeathPoint = DeathPointAllowed;
                        CanTeleportServerPoi = WaypointsFeatureAllowed;
                        break;
                    case ETeleportPolicy.ServerPoiOnly:
                        CanTeleportPersonalWaypoint = false;
                        CanTeleportDeathPoint = false;
                        CanTeleportServerPoi = WaypointsFeatureAllowed;
                        break;
                    case ETeleportPolicy.AdminOnly:
                        CanTeleportPersonalWaypoint = IsLocalAdmin && WaypointsFeatureAllowed;
                        CanTeleportDeathPoint = IsLocalAdmin && DeathPointAllowed;
                        CanTeleportServerPoi = IsLocalAdmin && WaypointsFeatureAllowed;
                        break;
                    default: // Off
                        CanTeleportPersonalWaypoint = false;
                        CanTeleportDeathPoint = false;
                        CanTeleportServerPoi = false;
                        break;
                }
            }
        }

        private void ClearAllLocks()
        {
            MinimapLocked = false;
            WorldMapLayoutLocked = false;
            UnlockMapLocked = false;
            ZombiesLocked = false;
            AnimalsLocked = false;
            VehiclesLocked = false;
            PlayersNpcsLocked = false;
            WorldFullRadarLocked = false;
            AirdropsLocked = false;
            DepthMinimapLocked = false;
            DepthWorldMapLocked = false;
            WaypointsLocked = false;
            DeathPointLocked = false;
            BeaconsLocked = false;
        }

        private static bool ResolveBool(bool clientValue, EPolicyMode mode)
        {
            switch (mode)
            {
                case EPolicyMode.ForceOn: return true;
                case EPolicyMode.ForceOff: return false;
                default: return clientValue;
            }
        }

        private bool HasVanillaChartAccess()
        {
            if (Level.info != null && Level.info.type != ELevelType.SURVIVAL)
            {
                return true;
            }

            if (Provider.modeConfigData?.Gameplay != null && Provider.modeConfigData.Gameplay.Chart)
            {
                return true;
            }

            return cachedHasChartItem;
        }

        private bool HasVanillaSatelliteAccess()
        {
            if (Level.info != null && Level.info.type != ELevelType.SURVIVAL)
            {
                return true;
            }

            if (Provider.modeConfigData?.Gameplay != null && Provider.modeConfigData.Gameplay.Satellite)
            {
                return true;
            }

            return cachedHasGpsItem;
        }

        private void RefreshVanillaMapItemsIfNeeded(Player localPlayer)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextInventoryCheckTime)
            {
                return;
            }

            nextInventoryCheckTime = now + 0.50f;
            cachedHasChartItem = false;
            cachedHasGpsItem = false;

            PlayerInventory inv = localPlayer?.inventory;
            if (inv == null)
            {
                return;
            }

            for (byte page = 0; page < PlayerInventory.PAGES - 2; page++)
            {
                Items items = inv.items[page];
                if (items == null)
                {
                    continue;
                }

                byte count = items.getItemCount();
                for (byte idx = 0; idx < count; idx++)
                {
                    ItemJar jar = items.getItem(idx);
                    if (jar?.item == null)
                    {
                        continue;
                    }

                    ItemMapAsset mapAsset = Assets.find(EAssetType.ITEM, jar.item.id) as ItemMapAsset;
                    if (mapAsset == null)
                    {
                        continue;
                    }

                    cachedHasChartItem |= mapAsset.enablesChart;
                    cachedHasGpsItem |= mapAsset.enablesMap;
                    if (cachedHasChartItem && cachedHasGpsItem)
                    {
                        return;
                    }
                }
            }
        }
    }
}
