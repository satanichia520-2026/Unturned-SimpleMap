using System;
using System.Collections.Generic;
using System.Reflection;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    internal readonly struct AirdropPlaneSample
    {
        public readonly Vector3 Position;
        public readonly Vector3 Velocity;
        public readonly float WorldYaw;
        public readonly Vector2 PlaneUV;
        public readonly bool HasFlightPath;
        public readonly Vector2 PathStartUV;
        public readonly Vector2 PathEndUV;
        public readonly float PathPlaneProgress;
        public readonly bool HasDropped;

        public AirdropPlaneSample(
            Vector3 position,
            Vector3 velocity,
            float worldYaw,
            Vector2 planeUv,
            bool hasFlightPath,
            Vector2 pathStartUv,
            Vector2 pathEndUv,
            float pathPlaneProgress,
            bool hasDropped)
        {
            Position = position;
            Velocity = velocity;
            WorldYaw = worldYaw;
            PlaneUV = planeUv;
            HasFlightPath = hasFlightPath;
            PathStartUV = pathStartUv;
            PathEndUV = pathEndUv;
            PathPlaneProgress = pathPlaneProgress;
            HasDropped = hasDropped;
        }
    }

    internal readonly struct AirdropCrateSample
    {
        public readonly Vector3 Position;
        public readonly bool IsFalling;

        public AirdropCrateSample(Vector3 position, bool isFalling)
        {
            Position = position;
            IsFalling = isFalling;
        }
    }

    /// <summary>
    /// Tracks active Unturned airdrop events across all 3 lifecycle phases with zero Harmony patches:
    /// 1) Incoming/passing dropship &amp; flight path (reflected from LevelManager.airdrops)
    /// 2) Parachuting Carepackage (low-frequency scan only while an airdrop is active)
    /// 3) Landed supply crate barricade (BarricadeManager.onBarricadeSpawned + initial region scan)
    /// Automatically cleans up markers once the dropship leaves or the landed crate is destroyed/despawned.
    /// </summary>
    internal sealed class AirdropTracker : IDisposable
    {
        private const ushort VanillaCarepackageBarricadeId = 1374;
        private const float CarepackageScanInterval = 0.35f;
        private const float PostPlaneScanWindowSeconds = 90f;

        private static readonly FieldInfo LevelAirdropsField =
            typeof(LevelManager).GetField("airdrops", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly struct TrackedLandedCrate
        {
            public readonly BarricadeRegion Region;
            public readonly BarricadeDrop Drop;
            public readonly Transform Model;

            public TrackedLandedCrate(BarricadeRegion region, BarricadeDrop drop)
            {
                Region = region;
                Drop = drop;
                Model = drop.model;
            }
        }

        private readonly List<AirdropPlaneSample> activePlanes = new List<AirdropPlaneSample>(4);
        private readonly List<AirdropCrateSample> activeCrates = new List<AirdropCrateSample>(8);
        private readonly List<Carepackage> trackedFalling = new List<Carepackage>(4);
        private readonly List<TrackedLandedCrate> trackedLandedCrates = new List<TrackedLandedCrate>(8);

        private Guid expectedCrateBarricadeGuid = Guid.Empty;
        private ushort expectedCrateBarricadeId = VanillaCarepackageBarricadeId;
        private float carepackageScanUntilTime;
        private float nextCarepackageScanTime;
        private bool subscribedBarricadeEvent;

        public IReadOnlyList<AirdropPlaneSample> ActivePlanes => activePlanes;
        public IReadOnlyList<AirdropCrateSample> ActiveCrates => activeCrates;
        public bool HasAnyActiveAirdrop => activePlanes.Count > 0 || activeCrates.Count > 0;

        public AirdropTracker()
        {
            BarricadeManager.onBarricadeSpawned += OnBarricadeSpawned;
            subscribedBarricadeEvent = true;
        }

        public void Dispose()
        {
            if (subscribedBarricadeEvent)
            {
                BarricadeManager.onBarricadeSpawned -= OnBarricadeSpawned;
                subscribedBarricadeEvent = false;
            }

            ResetForLevel();
        }

        public void ResetForLevel()
        {
            activePlanes.Clear();
            activeCrates.Clear();
            trackedFalling.Clear();
            trackedLandedCrates.Clear();
            expectedCrateBarricadeGuid = Guid.Empty;
            expectedCrateBarricadeId = VanillaCarepackageBarricadeId;
            carepackageScanUntilTime = 0f;
            nextCarepackageScanTime = 0f;
        }

        public void LoadForCurrentLevel()
        {
            ResetForLevel();
            ResolveLevelAirdropAsset();
            ScanExistingLandedCrates();
        }

        public void Tick(MapCoordinateHelper coords, EffectiveMapPolicy policy, SimpleMapClientNetBridge netBridge)
        {
            activePlanes.Clear();
            activeCrates.Clear();

            if (policy == null || !policy.ShowAirdrops || policy.AllowedAirdropSync == EAirdropSyncPolicy.Off
                || !Level.isLoaded || coords == null)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;

            // Multiplayer client synced with SimpleMap server: consume authoritative full-map server airdrop stream!
            // Includes smooth client-side velocity dead-reckoning between server ticks so planes glide smoothly at high FPS.
            if (policy.UseServerSyncedAirdrops && netBridge != null)
            {
                IReadOnlyList<SyncedAirdropPlane> syncedPlanes = netBridge.SyncedAirdropPlanes;
                for (int i = 0; i < syncedPlanes.Count; i++)
                {
                    SyncedAirdropPlane sp = syncedPlanes[i];
                    float dt = Mathf.Clamp(now - sp.ReceivedAtTime, 0f, 3.0f);
                    Vector3 pos = sp.Position + (sp.Velocity * dt);
                    Vector3 vel = sp.Velocity;
                    Vector2 planeUv = coords.WorldToMapUV(pos);
                    Vector2 aheadUv = coords.WorldToMapUV(pos + vel);
                    Vector2 dirUv = aheadUv - planeUv;
                    float worldYaw = (vel.x * vel.x + vel.z * vel.z) > 0.001f
                        ? Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg
                        : 0f;

                    bool hasPath = TryClipLineToUnitRect(planeUv, dirUv, out Vector2 startUv, out Vector2 endUv, out float progress);
                    activePlanes.Add(new AirdropPlaneSample(
                        pos,
                        vel,
                        worldYaw,
                        planeUv,
                        hasPath,
                        startUv,
                        endUv,
                        progress,
                        sp.HasDropped));
                }

                bool allowFallingSynced = policy.AllowedAirdropSync == EAirdropSyncPolicy.PlaneAndFalling
                    || policy.AllowedAirdropSync == EAirdropSyncPolicy.FullWithLandedCrates;
                bool allowLandedSynced = policy.AllowedAirdropSync == EAirdropSyncPolicy.FullWithLandedCrates;

                IReadOnlyList<SyncedAirdropCrate> syncedCrates = netBridge.SyncedAirdropCrates;
                for (int i = 0; i < syncedCrates.Count; i++)
                {
                    SyncedAirdropCrate sc = syncedCrates[i];
                    if (sc.IsFalling && !allowFallingSynced) continue;
                    if (!sc.IsFalling && !allowLandedSynced) continue;
                    activeCrates.Add(new AirdropCrateSample(sc.Position, sc.IsFalling));
                }

                return;
            }

            // Singleplayer / local host local tracking (respecting policy granularity when ApplyPolicyInSingleplayer is enabled)
            bool includeFalling = policy.AllowedAirdropSync == EAirdropSyncPolicy.PlaneAndFalling
                || policy.AllowedAirdropSync == EAirdropSyncPolicy.FullWithLandedCrates;
            bool includeLanded = policy.AllowedAirdropSync == EAirdropSyncPolicy.FullWithLandedCrates;

            // 1. Live dropships & clipped flight paths
            List<AirdropInfo> levelAirdrops = LevelAirdropsField?.GetValue(null) as List<AirdropInfo>;
            if (levelAirdrops != null && levelAirdrops.Count > 0)
            {
                carepackageScanUntilTime = now + PostPlaneScanWindowSeconds;
                for (int i = 0; i < levelAirdrops.Count; i++)
                {
                    AirdropInfo info = levelAirdrops[i];
                    if (info == null)
                    {
                        continue;
                    }

                    Vector3 pos = info.model != null ? info.model.position : info.state;
                    Vector3 vel = info.Velocity;
                    Vector2 planeUv = coords.WorldToMapUV(pos);
                    Vector2 aheadUv = coords.WorldToMapUV(pos + vel);
                    Vector2 dirUv = aheadUv - planeUv;
                    float worldYaw = (vel.x * vel.x + vel.z * vel.z) > 0.001f
                        ? Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg
                        : 0f;

                    bool hasPath = TryClipLineToUnitRect(planeUv, dirUv, out Vector2 startUv, out Vector2 endUv, out float progress);
                    bool dropped = Provider.isServer && info.ServerHasDeployedCarepackage;

                    activePlanes.Add(new AirdropPlaneSample(
                        pos,
                        vel,
                        worldYaw,
                        planeUv,
                        hasPath,
                        startUv,
                        endUv,
                        progress,
                        dropped));
                }
            }

            // 2. Falling carepackages (scanned gently ONLY while an airdrop window is active)
            if ((includeFalling || includeLanded) && now <= carepackageScanUntilTime && now >= nextCarepackageScanTime)
            {
                nextCarepackageScanTime = now + CarepackageScanInterval;
                ScanFallingCarepackages();
            }

            bool anyFallingJustLanded = false;
            for (int i = trackedFalling.Count - 1; i >= 0; i--)
            {
                Carepackage cp = trackedFalling[i];
                if (cp == null)
                {
                    trackedFalling.RemoveAt(i);
                    anyFallingJustLanded = true;
                    continue;
                }

                if (includeFalling)
                {
                    activeCrates.Add(new AirdropCrateSample(cp.transform.position, isFalling: true));
                }
            }

            // Backup scan right when a falling Carepackage disappears (catches custom-barricade map crates too)
            if (anyFallingJustLanded && includeLanded)
            {
                ScanExistingLandedCrates();
            }

            // 3. Landed supply crates (BarricadeManager pools destroyed barricades via SetActive(false) +
            // model.position = Vector3.zero + ReleaseNetId(), so validate NetId, activeInHierarchy, and region.drops!)
            for (int i = trackedLandedCrates.Count - 1; i >= 0; i--)
            {
                TrackedLandedCrate crate = trackedLandedCrates[i];
                if (!IsLandedCrateAlive(crate))
                {
                    trackedLandedCrates.RemoveAt(i);
                    continue;
                }

                if (includeLanded)
                {
                    activeCrates.Add(new AirdropCrateSample(crate.Model.position, isFalling: false));
                }
            }
        }

        private void ResolveLevelAirdropAsset()
        {
            try
            {
                LevelAsset levelAsset = Level.getAsset();
                AssetReference<AirdropAsset> airdropRef = levelAsset != null && !levelAsset.airdropRef.isNull
                    ? levelAsset.airdropRef
                    : AirdropAsset.defaultAirdrop;

                AirdropAsset airdropAsset = airdropRef.Find();
                if (airdropAsset != null && !airdropAsset.barricadeRef.isNull)
                {
                    expectedCrateBarricadeGuid = airdropAsset.barricadeRef.GUID;
                    ItemBarricadeAsset barAsset = airdropAsset.barricadeRef.Find();
                    if (barAsset != null && barAsset.id != 0)
                    {
                        expectedCrateBarricadeId = barAsset.id;
                    }
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to resolve level AirdropAsset.");
            }
        }

        private void OnBarricadeSpawned(BarricadeRegion region, BarricadeDrop drop)
        {
            if (region == null || drop == null || drop.model == null)
            {
                return;
            }

            if (IsAirdropCrateBarricade(drop))
            {
                RegisterLandedCrate(region, drop);
            }
        }

        private void ScanFallingCarepackages()
        {
            Carepackage[] found = UnityEngine.Object.FindObjectsOfType<Carepackage>();
            if (found == null || found.Length == 0)
            {
                return;
            }

            for (int i = 0; i < found.Length; i++)
            {
                Carepackage cp = found[i];
                if (cp != null && !trackedFalling.Contains(cp))
                {
                    trackedFalling.Add(cp);
                }
            }
        }

        private void ScanExistingLandedCrates()
        {
            try
            {
                BarricadeRegion[,] regions = BarricadeManager.regions;
                if (regions == null)
                {
                    return;
                }

                int sizeX = regions.GetLength(0);
                int sizeY = regions.GetLength(1);
                for (int x = 0; x < sizeX; x++)
                {
                    for (int y = 0; y < sizeY; y++)
                    {
                        BarricadeRegion region = regions[x, y];
                        if (region == null || region.drops == null)
                        {
                            continue;
                        }

                        List<BarricadeDrop> drops = region.drops;
                        for (int i = 0; i < drops.Count; i++)
                        {
                            BarricadeDrop drop = drops[i];
                            if (drop != null && drop.model != null && IsAirdropCrateBarricade(drop))
                            {
                                RegisterLandedCrate(region, drop);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to scan existing airdrop crates.");
            }
        }

        private bool IsAirdropCrateBarricade(BarricadeDrop drop)
        {
            if (drop == null || drop.model == null || !drop.model.gameObject.activeInHierarchy || drop.GetNetId().IsNull())
            {
                return false;
            }

            if (drop.model.GetComponent<CarepackageDestroy>() != null)
            {
                return true;
            }

            ItemBarricadeAsset asset = drop.asset;
            if (asset == null)
            {
                return false;
            }

            if (expectedCrateBarricadeGuid != Guid.Empty && asset.GUID == expectedCrateBarricadeGuid)
            {
                return true;
            }

            return asset.id == expectedCrateBarricadeId || asset.id == VanillaCarepackageBarricadeId;
        }

        private void RegisterLandedCrate(BarricadeRegion region, BarricadeDrop drop)
        {
            if (region == null || drop == null || drop.model == null)
            {
                return;
            }

            for (int i = 0; i < trackedLandedCrates.Count; i++)
            {
                if (ReferenceEquals(trackedLandedCrates[i].Drop, drop))
                {
                    return;
                }
            }

            trackedLandedCrates.Add(new TrackedLandedCrate(region, drop));
        }

        private static bool IsLandedCrateAlive(TrackedLandedCrate crate)
        {
            if (crate.Drop == null || crate.Model == null)
            {
                return false;
            }

            if (!crate.Model.gameObject.activeInHierarchy)
            {
                return false;
            }

            if (crate.Drop.GetNetId().IsNull())
            {
                return false;
            }

            if (crate.Region == null || crate.Region.drops == null || !crate.Region.drops.Contains(crate.Drop))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Intersects the infinite flight line (origin + t * dir) with the normalized [0,1]x[0,1] map square.
        /// Returns entry point (startUv), exit point (endUv), and plane progress along [startUv -> endUv].
        /// </summary>
        internal static bool TryClipLineToUnitRect(
            Vector2 origin,
            Vector2 dir,
            out Vector2 startUv,
            out Vector2 endUv,
            out float planeProgress)
        {
            startUv = Vector2.zero;
            endUv = Vector2.zero;
            planeProgress = 0f;

            if (dir.sqrMagnitude < 1e-10f)
            {
                return false;
            }

            float tMin = float.NegativeInfinity;
            float tMax = float.PositiveInfinity;

            // X slab [0, 1]
            if (Mathf.Abs(dir.x) < 1e-7f)
            {
                if (origin.x < 0f || origin.x > 1f)
                {
                    return false;
                }
            }
            else
            {
                float invX = 1f / dir.x;
                float tx1 = (0f - origin.x) * invX;
                float tx2 = (1f - origin.x) * invX;
                if (tx1 > tx2)
                {
                    float tmp = tx1;
                    tx1 = tx2;
                    tx2 = tmp;
                }
                tMin = Mathf.Max(tMin, tx1);
                tMax = Mathf.Min(tMax, tx2);
            }

            // Y slab [0, 1]
            if (Mathf.Abs(dir.y) < 1e-7f)
            {
                if (origin.y < 0f || origin.y > 1f)
                {
                    return false;
                }
            }
            else
            {
                float invY = 1f / dir.y;
                float ty1 = (0f - origin.y) * invY;
                float ty2 = (1f - origin.y) * invY;
                if (ty1 > ty2)
                {
                    float tmp = ty1;
                    ty1 = ty2;
                    ty2 = tmp;
                }
                tMin = Mathf.Max(tMin, ty1);
                tMax = Mathf.Min(tMax, ty2);
            }

            if (tMax <= tMin || float.IsInfinity(tMin) || float.IsInfinity(tMax))
            {
                return false;
            }

            startUv = origin + (dir * tMin);
            endUv = origin + (dir * tMax);
            planeProgress = (0f - tMin) / (tMax - tMin);
            return true;
        }
    }
}
