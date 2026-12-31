using System;
using System.Collections.Generic;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace SimpleMap
{
    internal readonly struct TeleportRuleInput
    {
        public readonly bool EnforcePolicy;
        public readonly ServerMapPolicyConfig Policy;
        public readonly bool IsDead;
        public readonly bool IsInVehicle;
        public readonly bool IsAdmin;
        public readonly string Kind;
        public readonly Vector3 RequestedPos;
        public readonly string IdOrLabel;
        public readonly ServerWaypointItem ResolvedPoi;
        public readonly float NowSeconds;
        public readonly bool HasLastCombat;
        public readonly float LastCombatSeconds;
        public readonly bool HasLastTeleport;
        public readonly float LastTeleportSeconds;
        public readonly float MapBoundLimit;

        public TeleportRuleInput(
            bool enforcePolicy,
            ServerMapPolicyConfig policy,
            bool isDead,
            bool isInVehicle,
            bool isAdmin,
            string kind,
            Vector3 requestedPos,
            string idOrLabel,
            ServerWaypointItem resolvedPoi,
            float nowSeconds,
            bool hasLastCombat,
            float lastCombatSeconds,
            bool hasLastTeleport,
            float lastTeleportSeconds,
            float mapBoundLimit)
        {
            EnforcePolicy = enforcePolicy;
            Policy = policy;
            IsDead = isDead;
            IsInVehicle = isInVehicle;
            IsAdmin = isAdmin;
            Kind = kind;
            RequestedPos = requestedPos;
            IdOrLabel = idOrLabel;
            ResolvedPoi = resolvedPoi;
            NowSeconds = nowSeconds;
            HasLastCombat = hasLastCombat;
            LastCombatSeconds = lastCombatSeconds;
            HasLastTeleport = hasLastTeleport;
            LastTeleportSeconds = lastTeleportSeconds;
            MapBoundLimit = mapBoundLimit;
        }
    }

    internal readonly struct TeleportRuleDecision
    {
        public readonly bool Allowed;
        public readonly string ReasonCode;
        public readonly int CooldownSeconds;
        public readonly Vector3 TargetPosition;
        public readonly string DisplayLabel;
        public readonly bool IsAdminBypass;

        public TeleportRuleDecision(
            bool allowed,
            string reasonCode,
            int cooldownSeconds,
            Vector3 targetPosition,
            string displayLabel,
            bool isAdminBypass)
        {
            Allowed = allowed;
            ReasonCode = reasonCode;
            CooldownSeconds = cooldownSeconds;
            TargetPosition = targetPosition;
            DisplayLabel = displayLabel;
            IsAdminBypass = isAdminBypass;
        }

        public static TeleportRuleDecision Allow(Vector3 targetPosition, string displayLabel, int cooldownSeconds, bool isAdminBypass)
        {
            return new TeleportRuleDecision(true, "OK", cooldownSeconds, targetPosition, displayLabel, isAdminBypass);
        }

        public static TeleportRuleDecision Deny(string reasonCode, int cooldownSeconds, string displayLabel)
        {
            return new TeleportRuleDecision(false, reasonCode, cooldownSeconds, Vector3.zero, displayLabel, false);
        }
    }

    /// <summary>
    /// Single authoritative teleport service for BOTH Dedicated Server remote requests
    /// and Singleplayer / Listen Host local teleport intents.
    /// Owns ACL, cooldown, combat-block, vehicle/death checks, server-owned POI coordinate resolution,
    /// map-bounds validation, and safe raycast landing.
    /// </summary>
    internal sealed class ServerTeleportService : IDisposable
    {
        private readonly Dictionary<CSteamID, float> lastTeleportTimes = new Dictionary<CSteamID, float>(32);
        private readonly Dictionary<CSteamID, float> lastCombatTimes = new Dictionary<CSteamID, float>(32);
        private bool eventsBound;

        public ServerTeleportService()
        {
            DamageTool.damagePlayerRequested += OnDamagePlayerRequested;
            eventsBound = true;
        }

        public void Dispose()
        {
            if (eventsBound)
            {
                DamageTool.damagePlayerRequested -= OnDamagePlayerRequested;
                eventsBound = false;
            }

            ResetForLevel();
        }

        public void ResetForLevel()
        {
            lastTeleportTimes.Clear();
            lastCombatTimes.Clear();
        }

        public void OnPlayerDisconnected(CSteamID steamId)
        {
            lastTeleportTimes.Remove(steamId);
            lastCombatTimes.Remove(steamId);
        }

        private void OnDamagePlayerRequested(ref DamagePlayerParameters parameters, ref bool shouldAllow)
        {
            if (!Provider.isServer || !shouldAllow || parameters.player == null)
            {
                return;
            }

            if (parameters.damage * parameters.times <= 0.1f)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            SteamPlayer victim = parameters.player.channel?.owner;
            if (victim != null)
            {
                lastCombatTimes[victim.playerID.steamID] = now;
            }

            if (parameters.killer != CSteamID.Nil && parameters.killer.BIndividualAccount())
            {
                lastCombatTimes[parameters.killer] = now;
            }
        }

        internal static TeleportRuleDecision EvaluateTeleportRules(in TeleportRuleInput input)
        {
            string safeLabel = SimpleMapProtocol.SanitizeToken(input.IdOrLabel, 36);
            string displayLabel = string.IsNullOrEmpty(safeLabel) ? "目标点" : safeLabel;

            if (input.IsDead)
            {
                return TeleportRuleDecision.Deny("DEAD", 0, safeLabel);
            }

            bool isPoiKind = string.Equals(input.Kind, "poi", StringComparison.OrdinalIgnoreCase);
            bool isDeathKind = string.Equals(input.Kind, "dp", StringComparison.OrdinalIgnoreCase);

            Vector3 targetPos;
            bool isAdminBypass;
            int nextCooldown;

            if (!input.EnforcePolicy)
            {
                // Singleplayer sandbox mode (ApplyPolicyInSingleplayer == false):
                // bypass ACL/cooldown/combat while keeping authoritative POI resolution & bounds checks.
                if (isPoiKind)
                {
                    if (input.ResolvedPoi == null)
                    {
                        return TeleportRuleDecision.Deny("POI_NOT_FOUND", 0, safeLabel);
                    }

                    targetPos = input.ResolvedPoi.ToWorldPosition();
                    displayLabel = input.ResolvedPoi.Name;
                }
                else
                {
                    targetPos = input.RequestedPos;
                }

                isAdminBypass = true;
                nextCooldown = 0;
            }
            else
            {
                ServerMapPolicyConfig policy = input.Policy;
                if (policy == null || !policy.Enabled || policy.WaypointsMode == EPolicyMode.ForceOff)
                {
                    return TeleportRuleDecision.Deny("DENIED", 0, safeLabel);
                }

                isAdminBypass = input.IsAdmin && policy.TeleportAdminBypass;
                if (!isAdminBypass && policy.BlockTeleportInVehicle && input.IsInVehicle)
                {
                    return TeleportRuleDecision.Deny("IN_VEHICLE", 0, safeLabel);
                }

                // 1. Permission & authoritative destination resolution
                if (isPoiKind)
                {
                    if (input.ResolvedPoi == null)
                    {
                        return TeleportRuleDecision.Deny("POI_NOT_FOUND", 0, safeLabel);
                    }

                    bool poiAllowed = isAdminBypass
                        || (policy.TeleportMode == ETeleportPolicy.AdminOnly && input.IsAdmin)
                        || ((policy.TeleportMode == ETeleportPolicy.ServerPoiOnly || policy.TeleportMode == ETeleportPolicy.AllWaypoints)
                            && input.ResolvedPoi.CanTeleport);

                    if (!poiAllowed)
                    {
                        return TeleportRuleDecision.Deny("DENIED", 0, input.ResolvedPoi.Name);
                    }

                    // Always trust server-stored POI coordinates, never client-supplied coords!
                    targetPos = input.ResolvedPoi.ToWorldPosition();
                    displayLabel = input.ResolvedPoi.Name;
                }
                else
                {
                    if (isDeathKind && policy.DeathPointMode == EPolicyMode.ForceOff && !isAdminBypass)
                    {
                        return TeleportRuleDecision.Deny("DENIED", 0, displayLabel);
                    }

                    bool personalAllowed = isAdminBypass
                        || (policy.TeleportMode == ETeleportPolicy.AdminOnly && input.IsAdmin)
                        || policy.TeleportMode == ETeleportPolicy.AllWaypoints;

                    if (!personalAllowed)
                    {
                        return TeleportRuleDecision.Deny("DENIED", 0, displayLabel);
                    }

                    targetPos = input.RequestedPos;
                }

                // 2. Combat block check
                if (!isAdminBypass && policy.TeleportCombatBlockSeconds > 0 && input.HasLastCombat)
                {
                    float combatRemain = (input.LastCombatSeconds + policy.TeleportCombatBlockSeconds) - input.NowSeconds;
                    if (combatRemain > 0.2f)
                    {
                        return TeleportRuleDecision.Deny("COMBAT", Mathf.CeilToInt(combatRemain), displayLabel);
                    }
                }

                // 3. Cooldown check
                if (!isAdminBypass && policy.TeleportCooldownSeconds > 0 && input.HasLastTeleport)
                {
                    float cdRemain = (input.LastTeleportSeconds + policy.TeleportCooldownSeconds) - input.NowSeconds;
                    if (cdRemain > 0.2f)
                    {
                        return TeleportRuleDecision.Deny("COOLDOWN", Mathf.CeilToInt(cdRemain), displayLabel);
                    }
                }

                nextCooldown = isAdminBypass ? 0 : policy.TeleportCooldownSeconds;
            }

            // 4. Coordinate sanity & map bounds check
            if (float.IsNaN(targetPos.x) || float.IsNaN(targetPos.y) || float.IsNaN(targetPos.z)
                || float.IsInfinity(targetPos.x) || float.IsInfinity(targetPos.y) || float.IsInfinity(targetPos.z))
            {
                return TeleportRuleDecision.Deny("INVALID", 0, displayLabel);
            }

            if (input.MapBoundLimit > 0f
                && (Mathf.Abs(targetPos.x) > input.MapBoundLimit || Mathf.Abs(targetPos.z) > input.MapBoundLimit))
            {
                return TeleportRuleDecision.Deny("OUT_OF_BOUNDS", 0, displayLabel);
            }

            return TeleportRuleDecision.Allow(targetPos, displayLabel, nextCooldown, isAdminBypass);
        }

        public void HandleTeleportRequest(
            SteamPlayer caller,
            ServerMapPolicyConfig resolvedPolicy,
            ServerWaypointStore poiStore,
            string kind,
            Vector3 requestedPos,
            string idOrLabel)
        {
            if (caller == null || caller.player == null || resolvedPolicy == null)
            {
                return;
            }

            CSteamID steamId = caller.playerID.steamID;
            float now = Time.realtimeSinceStartup;
            TeleportRuleDecision decision = EvaluateForPlayer(
                caller.player,
                steamId,
                caller.isAdmin,
                enforcePolicy: true,
                resolvedPolicy,
                poiStore,
                kind,
                requestedPos,
                idOrLabel,
                now);

            if (!decision.Allowed)
            {
                SendReceipt(caller, false, decision.ReasonCode, decision.CooldownSeconds, decision.DisplayLabel);
                return;
            }

            Vector3 destination = ExecuteAuthorizedTeleport(caller.player, steamId, now, in decision);
            SendReceipt(caller, true, "OK", decision.CooldownSeconds, decision.DisplayLabel);

            UnturnedLog.info(
                $"[SimpleMap] Server teleported '{caller.playerID.characterName}' ({steamId}) to '{decision.DisplayLabel}' ({destination.x:0.0}, {destination.y:0.0}, {destination.z:0.0}).");
        }

        public void ExecuteLocalHostTeleport(
            Player localPlayer,
            ServerMapPolicyConfig resolvedPolicy,
            bool enforcePolicyInSingleplayer,
            ServerWaypointStore poiStore,
            string kind,
            Vector3 requestedPos,
            string idOrLabel,
            out bool ok,
            out string reasonCode,
            out int cooldownSec,
            out string displayLabel)
        {
            ok = false;
            reasonCode = "DENIED";
            cooldownSec = 0;
            displayLabel = SimpleMapProtocol.SanitizeToken(idOrLabel, 36);

            if (localPlayer == null)
            {
                return;
            }

            SteamPlayer owner = localPlayer.channel?.owner;
            CSteamID steamId = owner != null ? owner.playerID.steamID : CSteamID.Nil;
            bool isAdmin = owner != null && owner.isAdmin;
            float now = Time.realtimeSinceStartup;

            TeleportRuleDecision decision = EvaluateForPlayer(
                localPlayer,
                steamId,
                isAdmin,
                enforcePolicyInSingleplayer,
                resolvedPolicy,
                poiStore,
                kind,
                requestedPos,
                idOrLabel,
                now);

            displayLabel = decision.DisplayLabel;
            cooldownSec = decision.CooldownSeconds;
            reasonCode = decision.ReasonCode;

            if (!decision.Allowed)
            {
                return;
            }

            Vector3 destination = ExecuteAuthorizedTeleport(localPlayer, steamId, now, in decision);
            ok = true;

            UnturnedLog.info(
                $"[SimpleMap] Teleported local host to \"{decision.DisplayLabel}\" ({destination.x:0.0}, {destination.y:0.0}, {destination.z:0.0}).");
        }

        private TeleportRuleDecision EvaluateForPlayer(
            Player player,
            CSteamID steamId,
            bool isAdmin,
            bool enforcePolicy,
            ServerMapPolicyConfig resolvedPolicy,
            ServerWaypointStore poiStore,
            string kind,
            Vector3 requestedPos,
            string idOrLabel,
            float now)
        {
            bool isPoiKind = string.Equals(kind, "poi", StringComparison.OrdinalIgnoreCase);
            ServerWaypointItem poi = isPoiKind
                ? (poiStore?.FindById(idOrLabel) ?? poiStore?.FindByNameOrId(idOrLabel))
                : null;

            float lastCombat = 0f;
            float lastTp = 0f;
            bool hasCombat = steamId != CSteamID.Nil && lastCombatTimes.TryGetValue(steamId, out lastCombat);
            bool hasTp = steamId != CSteamID.Nil && lastTeleportTimes.TryGetValue(steamId, out lastTp);
            float boundLimit = (Level.size * 0.5f) + 128f;

            TeleportRuleInput input = new TeleportRuleInput(
                enforcePolicy: enforcePolicy,
                policy: resolvedPolicy,
                isDead: player.life == null || player.life.isDead,
                isInVehicle: player.movement?.getVehicle() != null,
                isAdmin: isAdmin,
                kind: kind,
                requestedPos: requestedPos,
                idOrLabel: idOrLabel,
                resolvedPoi: poi,
                nowSeconds: now,
                hasLastCombat: hasCombat,
                lastCombatSeconds: lastCombat,
                hasLastTeleport: hasTp,
                lastTeleportSeconds: lastTp,
                mapBoundLimit: boundLimit);

            return EvaluateTeleportRules(in input);
        }

        private Vector3 ExecuteAuthorizedTeleport(
            Player player,
            CSteamID steamId,
            float now,
            in TeleportRuleDecision decision)
        {
            Vector3 destination = MapCoordinateHelper.ResolveSafeTeleportDestination(decision.TargetPosition);
            float yaw = player.transform.eulerAngles.y;

            bool teleported = player.teleportToLocation(destination, yaw);
            if (!teleported)
            {
                teleported = player.teleportToLocation(destination + Vector3.up, yaw);
            }
            if (!teleported)
            {
                player.teleportToLocationUnsafe(destination + new Vector3(0f, 0.5f, 0f), yaw);
            }

            if (steamId != CSteamID.Nil)
            {
                lastTeleportTimes[steamId] = now;
            }

            return destination;
        }

        private static void SendReceipt(SteamPlayer target, bool ok, string reasonCode, int cooldownSec, string label)
        {
            if (target?.transportConnection == null)
            {
                return;
            }

            string pkt = SimpleMapProtocol.SerializeTeleportReceipt(ok, reasonCode, cooldownSec, label);
            SimpleMapProtocol.SendServerPacket(target.transportConnection, pkt, reliable: true);
        }
    }
}
