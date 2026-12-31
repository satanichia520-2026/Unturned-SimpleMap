using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public enum RadarEntityKind : byte
    {
        Zombie = 0,
        AnimalPassive = 1,
        AnimalHostile = 2,
        Vehicle = 3,
        RemotePlayer = 4,
        Npc = 5
    }

    public readonly struct RadarEntitySample
    {
        public readonly RadarEntityKind Kind;
        public readonly Vector3 Position;
        public readonly float Yaw;

        public RadarEntitySample(RadarEntityKind kind, Vector3 position, float yaw)
        {
            Kind = kind;
            Position = position;
            Yaw = yaw;
        }
    }

    internal sealed class EntityRadarSampler
    {
        private const float SampleIntervalSeconds = 0.20f;
        private const int MaxMinimapEntities = 256;
        private const int MaxWorldMapEntities = 320;

        private readonly List<RadarEntitySample> minimapSamples = new List<RadarEntitySample>(128);
        private readonly List<RadarEntitySample> worldMapSamples = new List<RadarEntitySample>(256);
        private readonly List<Vector3> cachedNpcPositions = new List<Vector3>(32);

        private float nextSampleTime;
        private bool npcCacheReady;

        public IReadOnlyList<RadarEntitySample> MinimapSamples => minimapSamples;
        public IReadOnlyList<RadarEntitySample> WorldMapSamples => worldMapSamples;

        public void ResetForLevel()
        {
            minimapSamples.Clear();
            worldMapSamples.Clear();
            cachedNpcPositions.Clear();
            npcCacheReady = false;
            nextSampleTime = 0f;
        }

        public void Tick(Player localPlayer, EffectiveMapPolicy policy, bool includeWorldMap)
        {
            if (localPlayer == null || policy == null)
            {
                minimapSamples.Clear();
                worldMapSamples.Clear();
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (now < nextSampleTime)
            {
                return;
            }

            nextSampleTime = now + SampleIntervalSeconds;

            bool showPlayers = policy.EffectivePlayersRadarMode != EPlayersRadarPolicy.Off;
            bool showNpcs = policy.ShowNpcs;

            if (!npcCacheReady && showNpcs)
            {
                CacheLevelNpcs();
            }

            bool needAny = policy.ShowZombies || policy.ShowAnimals || policy.ShowVehicles || showPlayers || showNpcs;
            minimapSamples.Clear();
            if (includeWorldMap)
            {
                worldMapSamples.Clear();
            }

            if (!needAny || policy.RadarRangeMeters <= 0)
            {
                return;
            }

            Vector3 playerPos = localPlayer.transform.position;
            float rangeSq = policy.RadarRangeMeters * (float)policy.RadarRangeMeters;
            bool worldMapFull = includeWorldMap && policy.WorldMapRadarFullMap;

            // 1. Remote Players & NPCs (highest visual priority)
            if (showPlayers)
            {
                SampleRemotePlayers(localPlayer, policy, playerPos, rangeSq, includeWorldMap, worldMapFull);
            }

            if (showNpcs)
            {
                SampleNpcs(playerPos, rangeSq, includeWorldMap, worldMapFull);
            }

            // 2. Vehicles
            if (policy.ShowVehicles)
            {
                SampleVehicles(playerPos, rangeSq, includeWorldMap, worldMapFull);
            }

            // 3. Animals
            if (policy.ShowAnimals)
            {
                SampleAnimals(playerPos, rangeSq, includeWorldMap, worldMapFull);
            }

            // 4. Zombies
            if (policy.ShowZombies)
            {
                SampleZombies(playerPos, rangeSq, includeWorldMap, worldMapFull);
            }
        }

        private void CacheLevelNpcs()
        {
            npcCacheReady = true;
            cachedNpcPositions.Clear();

            InteractableObjectNPC[] npcs = Object.FindObjectsOfType<InteractableObjectNPC>();
            if (npcs == null)
            {
                return;
            }

            for (int i = 0; i < npcs.Length; i++)
            {
                if (npcs[i] != null)
                {
                    cachedNpcPositions.Add(npcs[i].transform.position);
                }
            }
        }

        private void SampleRemotePlayers(
            Player localPlayer,
            EffectiveMapPolicy policy,
            Vector3 playerPos,
            float rangeSq,
            bool includeWorldMap,
            bool worldMapFull)
        {
            List<SteamPlayer> clients = Provider.clients;
            if (clients == null)
            {
                return;
            }

            SteamPlayer localSteamPlayer = localPlayer.channel?.owner;
            bool groupOnly = policy.EffectivePlayersRadarMode == EPlayersRadarPolicy.GroupOnly;
            Vector3 culledPos = PlayerManager.CulledPosition;

            for (int i = 0; i < clients.Count; i++)
            {
                SteamPlayer sp = clients[i];
                if (sp == null || sp.player == null || sp.player == localPlayer || sp.model == null)
                {
                    continue;
                }

                if (sp.player.life != null && sp.player.life.isDead)
                {
                    continue;
                }

                // Hide invisible spectator admins from non-admin clients.
                if (!policy.IsLocalAdmin
                    && sp.player.AdminUsageFlags.HasFlag(EPlayerAdminUsageFlags.SpectatorStatsOverlay))
                {
                    continue;
                }

                if (groupOnly)
                {
                    if (localSteamPlayer == null || !sp.isMemberOfSameGroupAs(localSteamPlayer))
                    {
                        continue;
                    }
                }

                Transform t = sp.player.transform;
                Vector3 pos = t.position;

                // Filter out Unturned's PlayerManager.CulledPosition (-4095, -4095, -4095) sentinel for >576m non-group players!
                if (float.IsNaN(pos.x) || float.IsNaN(pos.z) || pos.y < -2000f
                    || Vector3.SqrMagnitude(pos - culledPos) < 100f)
                {
                    continue;
                }

                AddSample(RadarEntityKind.RemotePlayer, pos, t.eulerAngles.y, playerPos, rangeSq, includeWorldMap, worldMapFull);
            }
        }

        private void SampleNpcs(Vector3 playerPos, float rangeSq, bool includeWorldMap, bool worldMapFull)
        {
            for (int i = 0; i < cachedNpcPositions.Count; i++)
            {
                AddSample(RadarEntityKind.Npc, cachedNpcPositions[i], 0f, playerPos, rangeSq, includeWorldMap, worldMapFull);
            }
        }

        private void SampleVehicles(Vector3 playerPos, float rangeSq, bool includeWorldMap, bool worldMapFull)
        {
            List<InteractableVehicle> vehicles = VehicleManager.vehicles;
            if (vehicles == null)
            {
                return;
            }

            for (int i = 0; i < vehicles.Count; i++)
            {
                InteractableVehicle v = vehicles[i];
                if (v == null || v.isDead || v.isExploded)
                {
                    continue;
                }

                AddSample(RadarEntityKind.Vehicle, v.transform.position, v.transform.eulerAngles.y, playerPos, rangeSq, includeWorldMap, worldMapFull);
            }
        }

        private void SampleAnimals(Vector3 playerPos, float rangeSq, bool includeWorldMap, bool worldMapFull)
        {
            List<Animal> animals = AnimalManager.animals;
            if (animals == null)
            {
                return;
            }

            for (int i = 0; i < animals.Count; i++)
            {
                Animal a = animals[i];
                if (a == null || a.isDead)
                {
                    continue;
                }

                RadarEntityKind kind = a.asset != null && a.asset.behaviour == EAnimalBehaviour.OFFENSE
                    ? RadarEntityKind.AnimalHostile
                    : RadarEntityKind.AnimalPassive;

                AddSample(kind, a.transform.position, 0f, playerPos, rangeSq, includeWorldMap, worldMapFull);
            }
        }

        private void SampleZombies(Vector3 playerPos, float rangeSq, bool includeWorldMap, bool worldMapFull)
        {
            ZombieRegion[] regions = ZombieManager.regions;
            if (regions == null)
            {
                return;
            }

            for (int r = 0; r < regions.Length; r++)
            {
                ZombieRegion region = regions[r];
                if (region == null || region.zombies == null)
                {
                    continue;
                }

                List<Zombie> zombies = region.zombies;
                for (int i = 0; i < zombies.Count; i++)
                {
                    Zombie z = zombies[i];
                    if (z == null || z.isDead)
                    {
                        continue;
                    }

                    AddSample(RadarEntityKind.Zombie, z.transform.position, 0f, playerPos, rangeSq, includeWorldMap, worldMapFull);
                }
            }
        }

        private void AddSample(
            RadarEntityKind kind,
            Vector3 pos,
            float yaw,
            Vector3 playerPos,
            float rangeSq,
            bool includeWorldMap,
            bool worldMapFull)
        {
            float dx = pos.x - playerPos.x;
            float dz = pos.z - playerPos.z;
            float distSq = (dx * dx) + (dz * dz);

            bool inMinimapRange = distSq <= rangeSq;
            if (inMinimapRange && minimapSamples.Count < MaxMinimapEntities)
            {
                minimapSamples.Add(new RadarEntitySample(kind, pos, yaw));
            }

            if (includeWorldMap && (worldMapFull || inMinimapRange) && worldMapSamples.Count < MaxWorldMapEntities)
            {
                worldMapSamples.Add(new RadarEntitySample(kind, pos, yaw));
            }
        }

        public static Color GetEntityColor(RadarEntityKind kind)
        {
            switch (kind)
            {
                case RadarEntityKind.Zombie:
                    return new Color(0.92f, 0.30f, 0.30f, 1f);
                case RadarEntityKind.AnimalPassive:
                    return new Color(0.34f, 0.82f, 0.42f, 1f);
                case RadarEntityKind.AnimalHostile:
                    return new Color(0.96f, 0.76f, 0.25f, 1f);
                case RadarEntityKind.Vehicle:
                    return new Color(0.24f, 0.84f, 0.96f, 1f);
                case RadarEntityKind.RemotePlayer:
                    return new Color(0.29f, 0.56f, 1.00f, 1f);
                case RadarEntityKind.Npc:
                    return new Color(0.62f, 0.80f, 1.00f, 1f);
                default:
                    return Color.white;
            }
        }
    }
}
