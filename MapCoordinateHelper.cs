using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    internal readonly struct CachedLocationNode
    {
        public readonly string Name;
        public readonly float X;
        public readonly float Z;

        public CachedLocationNode(string name, float x, float z)
        {
            Name = name;
            X = x;
            Z = z;
        }
    }

    internal sealed class MapCoordinateHelper : IDisposable
    {
        private CartographyVolume cachedCartographyVolume;
        private float cachedLevelSize = 1024f;
        private readonly List<CachedLocationNode> cachedLocations = new List<CachedLocationNode>(64);

        public Texture2D SatelliteTexture { get; private set; }
        public Texture2D ChartTexture { get; private set; }
        public float MapAspectRatio { get; private set; } = 1f;
        public string LoadedLevelPath { get; private set; }

        public void LoadForCurrentLevel()
        {
            DisposeTextures();
            cachedLocations.Clear();

            cachedCartographyVolume = CartographyVolumeManager.Get()?.GetMainVolume();
            if (cachedCartographyVolume != null)
            {
                Bounds bounds = cachedCartographyVolume.CalculateLocalBounds();
                Vector3 size = bounds.size;
                MapAspectRatio = size.z > 0.001f ? size.x / size.z : 1f;
                cachedLevelSize = Mathf.Max(size.x, size.z, 64f);
            }
            else
            {
                MapAspectRatio = 1f;
                cachedLevelSize = Mathf.Max(64f, Level.size - (Level.border * 2.0f));
            }

            LoadedLevelPath = Level.info?.path;
            if (!string.IsNullOrEmpty(LoadedLevelPath))
            {
                string satPath = LoadedLevelPath + "/Map.png";
                if (ReadWrite.fileExists(satPath, false, false))
                {
                    SatelliteTexture = ReadWrite.readTextureFromFile(satPath);
                    if (SatelliteTexture != null)
                    {
                        SatelliteTexture.wrapMode = TextureWrapMode.Clamp;
                    }
                }

                string chartPath = LoadedLevelPath + "/Chart.png";
                if (ReadWrite.fileExists(chartPath, false, false))
                {
                    ChartTexture = ReadWrite.readTextureFromFile(chartPath);
                    if (ChartTexture != null)
                    {
                        ChartTexture.wrapMode = TextureWrapMode.Clamp;
                    }
                }
            }

            CacheLocations();
        }

        public Texture2D GetActiveTexture(bool preferSatellite)
        {
            if (preferSatellite)
            {
                return SatelliteTexture != null ? SatelliteTexture : ChartTexture;
            }

            return ChartTexture != null ? ChartTexture : SatelliteTexture;
        }

        /// <summary>
        /// Converts world position into normalized top-left-origin map UV (matching PlayerDashboardInformationUI).
        /// (0,0) = top-left (North-West), (1,1) = bottom-right (South-East).
        /// </summary>
        public Vector2 WorldToMapUV(Vector3 worldPos)
        {
            if (cachedCartographyVolume != null)
            {
                Vector3 localPos = cachedCartographyVolume.transform.InverseTransformPoint(worldPos);
                return new Vector2(localPos.x + 0.5f, 0.5f - localPos.z);
            }

            return new Vector2(
                (worldPos.x / cachedLevelSize) + 0.5f,
                0.5f - (worldPos.z / cachedLevelSize));
        }

        public Vector3 MapUVToWorld(Vector2 mapUV)
        {
            if (cachedCartographyVolume != null)
            {
                Vector3 localPos = new Vector3(mapUV.x - 0.5f, 0f, 0.5f - mapUV.y);
                Vector3 world = cachedCartographyVolume.transform.TransformPoint(localPos);
                return new Vector3(world.x, 0f, world.z);
            }

            return new Vector3(
                (mapUV.x - 0.5f) * cachedLevelSize,
                0f,
                (0.5f - mapUV.y) * cachedLevelSize);
        }

        public float WorldYawToMapYaw(float yaw)
        {
            if (cachedCartographyVolume != null)
            {
                return yaw - cachedCartographyVolume.transform.eulerAngles.y;
            }

            return yaw;
        }

        public float GetWorldSpanMeters()
        {
            return cachedLevelSize;
        }

        /// <summary>
        /// Resolves a stable world Y height at (x, z) using sky-down waypoint raycast with terrain height fallback.
        /// </summary>
        public static float ResolveGroundHeight(float x, float z, float fallbackY)
        {
            Vector3 skyOrigin = new Vector3(x, 1024f, z);
            if (Physics.Raycast(skyOrigin, Vector3.down, out RaycastHit hit, 2048f, RayMasks.WAYPOINT))
            {
                return hit.point.y;
            }

            try
            {
                return LevelGround.getHeight(new Vector3(x, 0f, z));
            }
            catch
            {
                return fallbackY;
            }
        }

        /// <summary>
        /// Resolves a safe teleport landing point (preserves indoor floors first, then sky-down raycast, then terrain height).
        /// </summary>
        public static Vector3 ResolveSafeTeleportDestination(Vector3 target)
        {
            if (Physics.Raycast(target + new Vector3(0f, 3.5f, 0f), Vector3.down, out RaycastHit nearHit, 7.5f, RayMasks.WAYPOINT))
            {
                return nearHit.point + Vector3.up * 0.5f;
            }

            Vector3 skyOrigin = new Vector3(target.x, 1024f, target.z);
            if (Physics.Raycast(skyOrigin, Vector3.down, out RaycastHit skyHit, 2048f, RayMasks.WAYPOINT))
            {
                return skyHit.point + Vector3.up * 0.5f;
            }

            try
            {
                float groundY = LevelGround.getHeight(new Vector3(target.x, 0f, target.z));
                return new Vector3(target.x, groundY + 1.5f, target.z);
            }
            catch
            {
                return target + Vector3.up;
            }
        }

        public string GetNearestLocationName(Vector3 worldPos)
        {
            if (cachedLocations.Count == 0)
            {
                return string.Empty;
            }

            string bestName = string.Empty;
            float bestDistSq = float.MaxValue;
            float px = worldPos.x;
            float pz = worldPos.z;

            for (int i = 0; i < cachedLocations.Count; i++)
            {
                CachedLocationNode node = cachedLocations[i];
                float dx = node.X - px;
                float dz = node.Z - pz;
                float distSq = (dx * dx) + (dz * dz);
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestName = node.Name;
                }
            }

            return bestName;
        }

        private void CacheLocations()
        {
            try
            {
                Local mapLocalization = Level.info?.getLocalization();
                IReadOnlyList<LocationDevkitNode> nodes = LocationDevkitNodeSystem.Get()?.GetAllNodes();
                if (nodes == null)
                {
                    return;
                }

                for (int i = 0; i < nodes.Count; i++)
                {
                    LocationDevkitNode node = nodes[i];
                    if (node == null || !node.isVisibleOnMap || string.IsNullOrWhiteSpace(node.locationName))
                    {
                        continue;
                    }

                    string displayName = node.locationName;
                    string key = displayName.Replace(' ', '_');
                    if (mapLocalization != null && mapLocalization.has(key))
                    {
                        displayName = mapLocalization.format(key);
                    }

                    Vector3 pos = node.transform.position;
                    cachedLocations.Add(new CachedLocationNode(displayName, pos.x, pos.z));
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to cache map locations.");
            }
        }

        public void Dispose()
        {
            DisposeTextures();
            cachedLocations.Clear();
            cachedCartographyVolume = null;
            LoadedLevelPath = null;
        }

        private void DisposeTextures()
        {
            if (SatelliteTexture != null)
            {
                UnityEngine.Object.Destroy(SatelliteTexture);
                SatelliteTexture = null;
            }

            if (ChartTexture != null)
            {
                UnityEngine.Object.Destroy(ChartTexture);
                ChartTexture = null;
            }
        }
    }
}
