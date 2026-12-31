using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleMap
{
    internal readonly struct WorldMapProjection
    {
        public readonly bool IsDepthSquare;
        public readonly float MapAspectRatio;
        public readonly Func<Vector3, Vector2> WorldToUv;
        public readonly Func<float, float> WorldYawToMapYaw;
        public readonly bool ApplyFloorLayering;
        public readonly float PlayerY;

        private WorldMapProjection(
            bool isDepthSquare,
            float mapAspectRatio,
            Func<Vector3, Vector2> worldToUv,
            Func<float, float> worldYawToMapYaw,
            bool applyFloorLayering,
            float playerY)
        {
            IsDepthSquare = isDepthSquare;
            MapAspectRatio = Mathf.Clamp(mapAspectRatio, 0.25f, 4.0f);
            WorldToUv = worldToUv;
            WorldYawToMapYaw = worldYawToMapYaw;
            ApplyFloorLayering = applyFloorLayering;
            PlayerY = playerY;
        }

        public static WorldMapProjection CreateSurface(
            float mapAspectRatio,
            Func<Vector3, Vector2> worldToUv,
            Func<float, float> worldYawToMapYaw)
        {
            return new WorldMapProjection(
                isDepthSquare: false,
                mapAspectRatio: mapAspectRatio,
                worldToUv: worldToUv,
                worldYawToMapYaw: worldYawToMapYaw,
                applyFloorLayering: false,
                playerY: 0f);
        }

        public static WorldMapProjection CreateDepthSquare(
            Vector3 captureCenter,
            float captureSpanMeters,
            bool applyFloorLayering,
            float playerY)
        {
            float safeSpan = Mathf.Max(1f, captureSpanMeters);
            return new WorldMapProjection(
                isDepthSquare: true,
                mapAspectRatio: 1f,
                worldToUv: pos => new Vector2(
                    0.5f + ((pos.x - captureCenter.x) / safeSpan),
                    0.5f - ((pos.z - captureCenter.z) / safeSpan)),
                worldYawToMapYaw: yaw => yaw,
                applyFloorLayering: applyFloorLayering,
                playerY: playerY);
        }

        public Vector2 ProjectPoint(Vector3 worldPos)
        {
            return WorldToUv != null ? WorldToUv(worldPos) : new Vector2(0.5f, 0.5f);
        }

        public float ProjectYaw(float worldYaw)
        {
            return WorldYawToMapYaw != null ? WorldYawToMapYaw(worldYaw) : worldYaw;
        }

        public bool IsInsideUnitSquare(Vector2 uv)
        {
            return uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
        }

        public bool TryEvaluateFloorFade(float worldY, out float alphaScale, out float sizeScale)
        {
            if (!ApplyFloorLayering)
            {
                alphaScale = 1f;
                sizeScale = 1f;
                return true;
            }

            float absDy = Mathf.Abs(worldY - PlayerY);
            if (absDy > 16f)
            {
                alphaScale = 0f;
                sizeScale = 0f;
                return false;
            }

            if (absDy > 4f)
            {
                alphaScale = 0.42f;
                sizeScale = 0.80f;
                return true;
            }

            alphaScale = 1f;
            sizeScale = 1f;
            return true;
        }
    }

    internal readonly struct PlannedRadarMarker
    {
        public readonly Vector2 UV;
        public readonly float Size;
        public readonly float RotationDeg;
        public readonly Color Color;
        public readonly bool UseArrow;

        public PlannedRadarMarker(Vector2 uv, float size, float rotationDeg, Color color, bool useArrow)
        {
            UV = uv;
            Size = size;
            RotationDeg = rotationDeg;
            Color = color;
            UseArrow = useArrow;
        }
    }

    internal readonly struct PlannedWaypointMarker
    {
        public readonly Vector2 UV;
        public readonly float Size;
        public readonly Color Color;
        public readonly string Label;

        public PlannedWaypointMarker(Vector2 uv, float size, Color color, string label)
        {
            UV = uv;
            Size = size;
            Color = color;
            Label = label;
        }
    }

    internal readonly struct PlannedDeathMarker
    {
        public readonly bool Visible;
        public readonly Vector2 UV;

        public PlannedDeathMarker(bool visible, Vector2 uv)
        {
            Visible = visible;
            UV = uv;
        }
    }

    internal readonly struct PlannedAirdropDash
    {
        public readonly Vector2 UV;
        public readonly float RotationDeg;
        public readonly Color Color;

        public PlannedAirdropDash(Vector2 uv, float rotationDeg, Color color)
        {
            UV = uv;
            RotationDeg = rotationDeg;
            Color = color;
        }
    }

    internal readonly struct PlannedAirdropPlane
    {
        public readonly Vector2 UV;
        public readonly float RotationDeg;
        public readonly Color Color;

        public PlannedAirdropPlane(Vector2 uv, float rotationDeg, Color color)
        {
            UV = uv;
            RotationDeg = rotationDeg;
            Color = color;
        }
    }

    internal readonly struct PlannedAirdropPulse
    {
        public readonly Vector2 UV;
        public readonly float Size;
        public readonly Color Color;

        public PlannedAirdropPulse(Vector2 uv, float size, Color color)
        {
            UV = uv;
            Size = size;
            Color = color;
        }
    }

    internal readonly struct PlannedAirdropCrate
    {
        public readonly Vector2 UV;
        public readonly Color Color;
        public readonly string Label;

        public PlannedAirdropCrate(Vector2 uv, Color color, string label)
        {
            UV = uv;
            Color = color;
            Label = label;
        }
    }

    internal sealed class WorldMapOverlayPlan
    {
        public readonly List<PlannedRadarMarker> RadarMarkers = new List<PlannedRadarMarker>(64);
        public readonly List<PlannedWaypointMarker> WaypointMarkers = new List<PlannedWaypointMarker>(32);
        public PlannedDeathMarker DeathMarker;

        public readonly List<PlannedAirdropDash> AirdropDashes = new List<PlannedAirdropDash>(64);
        public readonly List<PlannedAirdropPlane> AirdropPlanes = new List<PlannedAirdropPlane>(4);
        public readonly List<PlannedAirdropPulse> AirdropPulses = new List<PlannedAirdropPulse>(8);
        public readonly List<PlannedAirdropCrate> AirdropCrates = new List<PlannedAirdropCrate>(8);

        public void ClearStatic()
        {
            RadarMarkers.Clear();
            WaypointMarkers.Clear();
            DeathMarker = new PlannedDeathMarker(false, Vector2.zero);
        }

        public void ClearAirdrops()
        {
            AirdropDashes.Clear();
            AirdropPlanes.Clear();
            AirdropPulses.Clear();
            AirdropCrates.Clear();
        }
    }

    /// <summary>
    /// Pure in-process World Map overlay planner serving BOTH Surface View and Depth View.
    /// Zero Glazier or UI dependencies; computes every marker's UV, size, rotation, alpha,
    /// floor fade, bounds clipping, and label in one place so Surface and Depth never drift.
    /// </summary>
    internal static class WorldMapOverlayPlanner
    {
        public const int MaxRadarMarkers = 320;
        public const int MaxWaypointMarkers = 64;
        public const int MaxAirdropDashes = 320;
        public const int MaxAirdropPlanes = 16;
        public const int MaxAirdropCrates = 24;

        public static void PlanStaticOverlays(
            in WorldMapProjection projection,
            IReadOnlyList<RadarEntitySample> radarSamples,
            IReadOnlyList<WaypointItem> personalWaypoints,
            IReadOnlyList<ServerWaypointItem> serverPois,
            DeathPointData deathPoint,
            bool showWaypoints,
            bool allowDeathPoint,
            WorldMapOverlayPlan output)
        {
            output.ClearStatic();

            // 1. Radar entities
            if (radarSamples != null)
            {
                for (int i = 0; i < radarSamples.Count && output.RadarMarkers.Count < MaxRadarMarkers; i++)
                {
                    RadarEntitySample sample = radarSamples[i];
                    Vector2 uv = projection.ProjectPoint(sample.Position);
                    if (projection.IsDepthSquare && !projection.IsInsideUnitSquare(uv))
                    {
                        continue;
                    }

                    if (!projection.TryEvaluateFloorFade(sample.Position.y, out float alphaScale, out float sizeScale))
                    {
                        continue;
                    }

                    bool isPlayer = sample.Kind == RadarEntityKind.RemotePlayer;
                    float baseSize = isPlayer
                        ? 16f
                        : (sample.Kind == RadarEntityKind.Vehicle
                            ? (projection.IsDepthSquare ? 11f : 10f)
                            : (projection.IsDepthSquare ? 9f : 8f));
                    float size = baseSize * sizeScale;

                    Color color = EntityRadarSampler.GetEntityColor(sample.Kind);
                    color.a *= alphaScale;
                    float rot = isPlayer ? projection.ProjectYaw(sample.Yaw) : 0f;

                    output.RadarMarkers.Add(new PlannedRadarMarker(uv, size, rot, color, isPlayer));
                }
            }

            // 2. Personal Waypoints + Server POIs
            if (showWaypoints)
            {
                if (personalWaypoints != null)
                {
                    for (int i = 0; i < personalWaypoints.Count && output.WaypointMarkers.Count < MaxWaypointMarkers; i++)
                    {
                        WaypointItem wp = personalWaypoints[i];
                        if (wp == null || !wp.Visible)
                        {
                            continue;
                        }

                        Vector2 uv = projection.ProjectPoint(wp.ToWorldPosition());
                        if (projection.IsDepthSquare && !projection.IsInsideUnitSquare(uv))
                        {
                            continue;
                        }

                        float size = wp.Favorite ? 16f : 14f;
                        output.WaypointMarkers.Add(new PlannedWaypointMarker(
                            uv,
                            size,
                            WaypointPresets.ParseColor(wp.ColorHex),
                            wp.Name ?? string.Empty));
                    }
                }

                if (serverPois != null)
                {
                    for (int i = 0; i < serverPois.Count && output.WaypointMarkers.Count < MaxWaypointMarkers; i++)
                    {
                        ServerWaypointItem poi = serverPois[i];
                        if (poi == null)
                        {
                            continue;
                        }

                        Vector2 uv = projection.ProjectPoint(poi.ToWorldPosition());
                        if (projection.IsDepthSquare && !projection.IsInsideUnitSquare(uv))
                        {
                            continue;
                        }

                        output.WaypointMarkers.Add(new PlannedWaypointMarker(
                            uv,
                            16f,
                            WaypointPresets.ParseColor(poi.ColorHex),
                            $"[地标] {poi.Name}"));
                    }
                }
            }

            // 3. Death point
            if (showWaypoints && allowDeathPoint && deathPoint != null && deathPoint.HasDeathPoint && deathPoint.Visible)
            {
                Vector2 dpUv = projection.ProjectPoint(deathPoint.ToWorldPosition());
                if (!projection.IsDepthSquare || projection.IsInsideUnitSquare(dpUv))
                {
                    output.DeathMarker = new PlannedDeathMarker(true, dpUv);
                }
            }
        }

        public static void PlanAirdropOverlays(
            in WorldMapProjection projection,
            IReadOnlyList<AirdropPlaneSample> planes,
            IReadOnlyList<AirdropCrateSample> crates,
            bool showAirdrops,
            float nowTime,
            WorldMapOverlayPlan output)
        {
            output.ClearAirdrops();

            if (!showAirdrops)
            {
                return;
            }

            float aspect = projection.MapAspectRatio;

            // 1. Flight path dashes & live planes
            if (planes != null && planes.Count > 0)
            {
                int perPlaneBudget = Mathf.Max(6, (MaxAirdropDashes / Mathf.Max(1, planes.Count)) - 1);

                for (int p = 0; p < planes.Count; p++)
                {
                    AirdropPlaneSample plane = planes[p];
                    Vector2 planeUv;
                    bool hasPath;
                    Vector2 startUv;
                    Vector2 endUv;
                    float progress;

                    if (projection.IsDepthSquare)
                    {
                        planeUv = projection.ProjectPoint(plane.Position);
                        Vector2 aheadUv = projection.ProjectPoint(plane.Position + plane.Velocity);
                        Vector2 dirUv = aheadUv - planeUv;
                        hasPath = AirdropTracker.TryClipLineToUnitRect(planeUv, dirUv, out startUv, out endUv, out progress);
                    }
                    else
                    {
                        planeUv = plane.PlaneUV;
                        hasPath = plane.HasFlightPath;
                        startUv = plane.PathStartUV;
                        endUv = plane.PathEndUV;
                        progress = plane.PathPlaneProgress;
                    }

                    if (hasPath)
                    {
                        Vector2 uvDelta = endUv - startUv;
                        float dxVisual = uvDelta.x * aspect;
                        float dyVisual = uvDelta.y;
                        float visualLen = Mathf.Sqrt((dxVisual * dxVisual) + (dyVisual * dyVisual));
                        if (visualLen > 0.01f)
                        {
                            // In Glazier top-left UV, Up (North) is (0, -1), Right (East) is (+1, 0).
                            float angleDeg = Mathf.Atan2(dxVisual, -dyVisual) * Mathf.Rad2Deg;
                            int dashCount = Mathf.Clamp(Mathf.RoundToInt(visualLen * 32f), 6, Mathf.Min(36, perPlaneBudget));
                            for (int d = 0; d <= dashCount && output.AirdropDashes.Count < MaxAirdropDashes; d++)
                            {
                                float t = (float)d / dashCount;
                                Vector2 uv = Vector2.Lerp(startUv, endUv, t);
                                bool isAhead = t >= progress;
                                Color dashColor = new Color(1.0f, 0.88f, 0.48f, isAhead ? 0.82f : 0.34f);
                                output.AirdropDashes.Add(new PlannedAirdropDash(uv, angleDeg, dashColor));
                            }
                        }
                    }

                    if (output.AirdropPlanes.Count < MaxAirdropPlanes)
                    {
                        bool inBounds = planeUv.x >= -0.02f && planeUv.x <= 1.02f
                            && planeUv.y >= -0.02f && planeUv.y <= 1.02f;
                        bool approaching = !projection.IsDepthSquare && !inBounds && hasPath && progress < 0f;

                        if (inBounds || approaching)
                        {
                            Vector2 drawUv = inBounds ? planeUv : startUv;
                            Color planeColor = approaching ? new Color(1f, 1f, 1f, 0.72f) : Color.white;
                            output.AirdropPlanes.Add(new PlannedAirdropPlane(
                                drawUv,
                                projection.ProjectYaw(plane.WorldYaw),
                                planeColor));
                        }
                    }
                }
            }

            // 2. Dropped / landed airdrop crates + dual staggered radar pulse rings
            if (crates != null && crates.Count > 0)
            {
                for (int c = 0; c < crates.Count && output.AirdropCrates.Count < MaxAirdropCrates; c++)
                {
                    AirdropCrateSample crate = crates[c];
                    Vector2 uv = projection.ProjectPoint(crate.Position);
                    if (projection.IsDepthSquare && !projection.IsInsideUnitSquare(uv))
                    {
                        continue;
                    }

                    for (int wave = 0; wave < 2; wave++)
                    {
                        float phase = ((nowTime * 0.65f) + (wave * 0.5f)) % 1f;
                        if (phase < 0f) phase += 1f;
                        float eased = 1f - ((1f - phase) * (1f - phase));
                        float ringSize = Mathf.Lerp(20f, 92f, eased);
                        float ringAlpha = Mathf.Sin(phase * Mathf.PI) * (1f - phase) * 1.45f;
                        Color ringColor = new Color(1.0f, 0.74f, 0.22f, Mathf.Clamp01(ringAlpha));
                        output.AirdropPulses.Add(new PlannedAirdropPulse(uv, ringSize, ringColor));
                    }

                    Color crateColor = crate.IsFalling
                        ? new Color(1.0f, 0.86f, 0.42f, 1f)
                        : new Color(1.0f, 0.75f, 0.24f, 1f);
                    string label = crate.IsFalling ? "空投 (降落中)" : "空投";
                    output.AirdropCrates.Add(new PlannedAirdropCrate(uv, crateColor, label));
                }
            }
        }
    }
}
