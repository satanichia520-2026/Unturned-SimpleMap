using System;
using System.Collections.Generic;
using System.Reflection;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Server-authoritative full-map airdrop tracker covering all 3 phases:
    /// 1) Active dropships (including post-drop extrapolation on Dedicated Server where vanilla removes AirdropInfo at drop)
    /// 2) Parachuting Carepackage entities (scanned gently only during active airdrop windows)
    /// 3) Full-map landed supply crate barricades across ALL BarricadeManager.regions (solving the 256m client region cull)
    /// </summary>
    internal sealed class ServerAirdropService : IDisposable
    {
        private const ushort VanillaCarepackageBarricadeId = 1374;
        private const float CarepackageScanInterval = 0.35f;
        private const float PostPlaneScanWindowSeconds = 95f;

        private static readonly FieldInfo LevelAirdropsField =
            typeof(LevelManager).GetField("airdrops", BindingFlags.Static | BindingFlags.NonPublic);

        private sealed class TrackedPlane
        {
            public AirdropInfo SourceRef;
            public Vector3 Position;
            public Vector3 Velocity;
            public bool HasDropped;
            public bool DetachedAfterDrop;
            public float LastUpdateTime;
        }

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

        private readonly List<TrackedPlane> trackedPlanes = new List<TrackedPlane>(4);
        private readonly List<Carepackage> trackedFalling = new List<Carepackage>(4);
        private readonly List<TrackedLandedCrate> trackedLandedCrates = new List<TrackedLandedCrate>(8);

        private readonly List<SyncedAirdropPlane> outputPlanes = new List<SyncedAirdropPlane>(4);
        private readonly List<SyncedAirdropCrate> outputCrates = new List<SyncedAirdropCrate>(8);

        private Guid expectedCrateBarricadeGuid = Guid.Empty;
        private ushort expectedCrateBarricadeId = VanillaCarepackageBarricadeId;
        private float carepackageScanUntilTime;
        private float nextCarepackageScanTime;
        private bool subscribedBarricadeEvent;

        private int lastOutputPlaneCount;
        private int lastOutputCrateCount;
        private int lastFallingCrateCount;

        public IReadOnlyList<SyncedAirdropPlane> CurrentPlanes => outputPlanes;
        public IReadOnlyList<SyncedAirdropCrate> CurrentCrates => outputCrates;
        public bool HasAnyActive => outputPlanes.Count > 0 || outputCrates.Count > 0;

        public ServerAirdropService()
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
            trackedPlanes.Clear();
            trackedFalling.Clear();
            trackedLandedCrates.Clear();
            outputPlanes.Clear();
            outputCrates.Clear();
            expectedCrateBarricadeGuid = Guid.Empty;
            expectedCrateBarricadeId = VanillaCarepackageBarricadeId;
            carepackageScanUntilTime = 0f;
            nextCarepackageScanTime = 0f;
            lastOutputPlaneCount = 0;
            lastOutputCrateCount = 0;
            lastFallingCrateCount = 0;
        }

        public void LoadForCurrentLevel()
        {
            ResetForLevel();
            ResolveLevelAirdropAsset();
            ScanExistingLandedCrates();
        }

        /// <summary>
        /// Updates server-authoritative airdrop lists.
        /// Returns true when structural state changed (spawn/drop/land/destroy) so callers can push immediately via Reliable.
        /// </summary>
        public bool Tick(EAirdropSyncPolicy policy)
        {
            outputPlanes.Clear();
            outputCrates.Clear();

            if (!Provider.isServer || !Level.isLoaded || policy == EAirdropSyncPolicy.Off)
            {
                bool hadData = lastOutputPlaneCount > 0 || lastOutputCrateCount > 0;
                lastOutputPlaneCount = 0;
                lastOutputCrateCount = 0;
                lastFallingCrateCount = 0;
                return hadData;
            }

            float now = Time.realtimeSinceStartup;
            bool structuralChange = false;

            // 1. Track live dropships + extrapolate post-drop planes on Dedicated Server
            SyncPlanesFromLevelManager(now, ref structuralChange);

            // 2. Track falling Carepackages (only when active airdrop window is open)
            bool needFalling = policy == EAirdropSyncPolicy.PlaneAndFalling || policy == EAirdropSyncPolicy.FullWithLandedCrates;
            bool needLanded = policy == EAirdropSyncPolicy.FullWithLandedCrates;

            if ((needFalling || needLanded) && now <= carepackageScanUntilTime && now >= nextCarepackageScanTime)
            {
                nextCarepackageScanTime = now + CarepackageScanInterval;
                if (ScanFallingCarepackages())
                {
                    structuralChange = true;
                }
            }

            bool anyFallingJustLanded = false;
            for (int i = trackedFalling.Count - 1; i >= 0; i--)
            {
                Carepackage cp = trackedFalling[i];
                if (cp == null)
                {
                    trackedFalling.RemoveAt(i);
                    anyFallingJustLanded = true;
                    structuralChange = true;
                    continue;
                }

                if (needFalling)
                {
                    outputCrates.Add(new SyncedAirdropCrate(cp.transform.position, isFalling: true));
                }
            }

            if (anyFallingJustLanded && needLanded)
            {
                if (ScanExistingLandedCrates())
                {
                    structuralChange = true;
                }
            }

            // 3. Validate full-map landed supply crates (pool-safe check across ALL BarricadeManager.regions)
            for (int i = trackedLandedCrates.Count - 1; i >= 0; i--)
            {
                TrackedLandedCrate crate = trackedLandedCrates[i];
                if (!IsLandedCrateAlive(crate))
                {
                    trackedLandedCrates.RemoveAt(i);
                    structuralChange = true;
                    continue;
                }

                if (needLanded)
                {
                    outputCrates.Add(new SyncedAirdropCrate(crate.Model.position, isFalling: false));
                }
            }

            // Emit active planes
            for (int i = 0; i < trackedPlanes.Count; i++)
            {
                TrackedPlane tp = trackedPlanes[i];
                outputPlanes.Add(new SyncedAirdropPlane(tp.Position, tp.Velocity, tp.HasDropped, now));
            }

            int fallingCount = 0;
            for (int i = 0; i < outputCrates.Count; i++)
            {
                if (outputCrates[i].IsFalling) fallingCount++;
            }

            if (outputPlanes.Count != lastOutputPlaneCount
                || outputCrates.Count != lastOutputCrateCount
                || fallingCount != lastFallingCrateCount)
            {
                structuralChange = true;
                lastOutputPlaneCount = outputPlanes.Count;
                lastOutputCrateCount = outputCrates.Count;
                lastFallingCrateCount = fallingCount;
            }

            return structuralChange;
        }

        private void SyncPlanesFromLevelManager(float now, ref bool structuralChange)
        {
            List<AirdropInfo> levelAirdrops = LevelAirdropsField?.GetValue(null) as List<AirdropInfo>;

            // Register newly spawned planes and refresh attached ones
            if (levelAirdrops != null && levelAirdrops.Count > 0)
            {
                carepackageScanUntilTime = now + PostPlaneScanWindowSeconds;

                for (int i = 0; i < levelAirdrops.Count; i++)
                {
                    AirdropInfo info = levelAirdrops[i];
                    if (info == null) continue;

                    TrackedPlane existing = FindTrackedPlane(info);
                    Vector3 pos = info.model != null ? info.model.position : info.state;
                    if (existing == null)
                    {
                        trackedPlanes.Add(new TrackedPlane
                        {
                            SourceRef = info,
                            Position = pos,
                            Velocity = info.Velocity,
                            HasDropped = info.ServerHasDeployedCarepackage,
                            DetachedAfterDrop = false,
                            LastUpdateTime = now
                        });
                        structuralChange = true;
                    }
                    else
                    {
                        if (!existing.HasDropped && info.ServerHasDeployedCarepackage)
                        {
                            existing.HasDropped = true;
                            structuralChange = true;
                        }
                        existing.Position = pos;
                        existing.Velocity = info.Velocity;
                        existing.LastUpdateTime = now;
                    }
                }
            }

            // Advance planes detached by Dedicated Server right after dropping, and prune exited planes
            float exitLimit = (Level.size * 0.5f) + 2048f;
            for (int i = trackedPlanes.Count - 1; i >= 0; i--)
            {
                TrackedPlane tp = trackedPlanes[i];
                bool stillInLevelList = levelAirdrops != null && tp.SourceRef != null && levelAirdrops.Contains(tp.SourceRef);
                if (!stillInLevelList)
                {
                    if (!tp.DetachedAfterDrop)
                    {
                        // Dedicated Server deletes AirdropInfo on carepackage deployment; keep extrapolating to map exit!
                        tp.DetachedAfterDrop = true;
                        tp.HasDropped = true;
                        tp.SourceRef = null;
                        carepackageScanUntilTime = Mathf.Max(carepackageScanUntilTime, now + PostPlaneScanWindowSeconds);
                        structuralChange = true;
                    }

                    float dt = Mathf.Clamp(now - tp.LastUpdateTime, 0f, 1.0f);
                    tp.Position += tp.Velocity * dt;
                    tp.LastUpdateTime = now;
                }

                float dirX = Mathf.Sign(tp.Velocity.x);
                float dirZ = Mathf.Sign(tp.Velocity.z);
                bool hasVelocity = (tp.Velocity.x * tp.Velocity.x) + (tp.Velocity.z * tp.Velocity.z) > 0.01f;
                bool exited = !hasVelocity
                    || (tp.Position.x * dirX > exitLimit)
                    || (tp.Position.z * dirZ > exitLimit);

                if (exited)
                {
                    trackedPlanes.RemoveAt(i);
                    structuralChange = true;
                }
            }
        }

        private TrackedPlane FindTrackedPlane(AirdropInfo info)
        {
            for (int i = 0; i < trackedPlanes.Count; i++)
            {
                if (ReferenceEquals(trackedPlanes[i].SourceRef, info))
                {
                    return trackedPlanes[i];
                }
            }
            return null;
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
                UnturnedLog.exception(ex, "[SimpleMap] Server failed to resolve level AirdropAsset.");
            }
        }

        private void OnBarricadeSpawned(BarricadeRegion region, BarricadeDrop drop)
        {
            if (!Provider.isServer || region == null || drop == null || drop.model == null)
            {
                return;
            }

            if (IsAirdropCrateBarricade(drop))
            {
                RegisterLandedCrate(region, drop);
            }
        }

        private bool ScanFallingCarepackages()
        {
            bool added = false;
            Carepackage[] found = UnityEngine.Object.FindObjectsOfType<Carepackage>();
            if (found == null || found.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < found.Length; i++)
            {
                Carepackage cp = found[i];
                if (cp != null && !trackedFalling.Contains(cp))
                {
                    trackedFalling.Add(cp);
                    added = true;
                }
            }

            return added;
        }

        private bool ScanExistingLandedCrates()
        {
            bool added = false;
            try
            {
                BarricadeRegion[,] regions = BarricadeManager.regions;
                if (regions == null)
                {
                    return false;
                }

                int sizeX = regions.GetLength(0);
                int sizeY = regions.GetLength(1);
                for (int x = 0; x < sizeX; x++)
                {
                    for (int y = 0; y < sizeY; y++)
                    {
                        BarricadeRegion region = regions[x, y];
                        if (region == null || region.drops == null) continue;

                        List<BarricadeDrop> drops = region.drops;
                        for (int i = 0; i < drops.Count; i++)
                        {
                            BarricadeDrop drop = drops[i];
                            if (drop != null && drop.model != null && IsAirdropCrateBarricade(drop))
                            {
                                added |= RegisterLandedCrate(region, drop);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Server failed to scan existing airdrop crates.");
            }

            return added;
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

        private bool RegisterLandedCrate(BarricadeRegion region, BarricadeDrop drop)
        {
            for (int i = 0; i < trackedLandedCrates.Count; i++)
            {
                if (ReferenceEquals(trackedLandedCrates[i].Drop, drop))
                {
                    return false;
                }
            }

            trackedLandedCrates.Add(new TrackedLandedCrate(region, drop));
            return true;
        }

        private static bool IsLandedCrateAlive(TrackedLandedCrate crate)
        {
            if (crate.Drop == null || crate.Model == null) return false;
            if (!crate.Model.gameObject.activeInHierarchy) return false;
            if (crate.Drop.GetNetId().IsNull()) return false;
            if (crate.Region == null || crate.Region.drops == null || !crate.Region.drops.Contains(crate.Drop)) return false;
            return true;
        }
    }
}
