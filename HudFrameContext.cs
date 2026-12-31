using SDG.Unturned;

namespace SimpleMap
{
    /// <summary>
    /// Compact read-only frame context passed to SimpleMapHudRenderer.RenderFrame,
    /// replacing the wide 9-parameter call surface.
    /// </summary>
    internal readonly struct HudFrameContext
    {
        public readonly Player LocalPlayer;
        public readonly SimpleMapConfig Config;
        public readonly EffectiveMapPolicy Policy;
        public readonly SimpleMapClientNetBridge NetBridge;
        public readonly MapCoordinateHelper Coords;
        public readonly EntityRadarSampler Radar;
        public readonly AirdropTracker Airdrops;
        public readonly WaypointStore Waypoints;
        public readonly DepthMapController DepthMap;

        public HudFrameContext(
            Player localPlayer,
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            SimpleMapClientNetBridge netBridge,
            MapCoordinateHelper coords,
            EntityRadarSampler radar,
            AirdropTracker airdrops,
            WaypointStore waypoints,
            DepthMapController depthMap)
        {
            LocalPlayer = localPlayer;
            Config = config;
            Policy = policy;
            NetBridge = netBridge;
            Coords = coords;
            Radar = radar;
            Airdrops = airdrops;
            Waypoints = waypoints;
            DepthMap = depthMap;
        }
    }
}
