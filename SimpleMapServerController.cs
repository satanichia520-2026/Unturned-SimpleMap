using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Server-side orchestrator for SimpleMap (runs on Dedicated Server and Listen/Singleplayer Host).
    /// Manages server_config.json policy, handshaked SimpleMap client sessions, full-map airdrop syncing,
    /// public Server POIs, authoritative teleport requests, and native Commander 'smap' commands.
    /// Sends ZERO packets to vanilla clients that do not install SimpleMap.
    /// </summary>
    internal sealed class SimpleMapServerController : IDisposable
    {
        private sealed class SyncedClientSession
        {
            public CSteamID SteamId;
            public float LastRequestTime;
        }

        private readonly string moduleDirectory;
        private readonly string serverConfigPath;
        private readonly ServerWaypointStore poiStore;
        private readonly ServerAirdropService airdropService;
        private readonly ServerTeleportService teleportService;
        private readonly Action<ServerMapPolicyConfig> onLocalPolicyChanged;

        private readonly Dictionary<CSteamID, SyncedClientSession> syncedClients = new Dictionary<CSteamID, SyncedClientSession>(32);
        private readonly List<CSteamID> scratchRemove = new List<CSteamID>(8);

        private ServerMapPolicyConfig rawPolicy;
        private ServerMapPolicyConfig resolvedPolicy;
        private SimpleMapCommand adminCommand;

        private string loadedLevelName;
        private bool eventsBound;
        private int airdropSeq;
        private float nextAirdropSyncTime;
        private bool sentEmptyAirdropClear = true;

        public ServerMapPolicyConfig RawPolicy => rawPolicy;
        public ServerMapPolicyConfig ResolvedPolicy => resolvedPolicy;
        public ServerWaypointStore PoiStore => poiStore;
        public ServerAirdropService AirdropService => airdropService;
        public int SyncedClientCount => syncedClients.Count;

        public SimpleMapServerController(string moduleDir, Action<ServerMapPolicyConfig> onLocalPolicyChanged = null)
        {
            moduleDirectory = moduleDir ?? ".";
            serverConfigPath = Path.Combine(moduleDirectory, "server_config.json");
            this.onLocalPolicyChanged = onLocalPolicyChanged;

            poiStore = new ServerWaypointStore(moduleDirectory);
            airdropService = new ServerAirdropService();
            teleportService = new ServerTeleportService();

            ReloadPolicyFromDisk(broadcastToClients: false);
            BindEvents();
            RegisterCommand();
        }

        public string GetEffectiveServerScopeId()
        {
            if (resolvedPolicy != null && !string.IsNullOrWhiteSpace(resolvedPolicy.ServerScopeId))
            {
                return SanitizeScopeId(resolvedPolicy.ServerScopeId);
            }

            if (!string.IsNullOrWhiteSpace(Provider.serverID))
            {
                return SanitizeScopeId(Provider.serverID);
            }

            if (!string.IsNullOrWhiteSpace(Provider.serverName))
            {
                return SanitizeScopeId(Provider.serverName);
            }

            return "server_default";
        }

        public void ReloadPolicyFromDisk(bool broadcastToClients)
        {
            rawPolicy = ServerMapPolicyConfig.LoadOrCreate(serverConfigPath);
            resolvedPolicy = rawPolicy.ResolvePresetRules();

            if (!string.IsNullOrEmpty(loadedLevelName))
            {
                poiStore.LoadForMap(loadedLevelName);
            }

            onLocalPolicyChanged?.Invoke(resolvedPolicy);

            if (broadcastToClients && Provider.isServer)
            {
                BroadcastPolicyAndPoisToAll();
                BroadcastAirdropsToAll(reliable: true);
            }
        }

        public void ApplyPresetAndSave(EServerPolicyPreset preset)
        {
            rawPolicy.ApplyPresetInPlace(preset);
            ServerMapPolicyConfig.Save(serverConfigPath, rawPolicy);
            resolvedPolicy = rawPolicy.ResolvePresetRules();

            onLocalPolicyChanged?.Invoke(resolvedPolicy);
            BroadcastPolicyAndPoisToAll();
            BroadcastAirdropsToAll(reliable: true);
        }

        public void BroadcastPoisToAll()
        {
            if (!Provider.isServer || syncedClients.Count == 0)
            {
                return;
            }

            PruneDisconnectedClients();
            foreach (KeyValuePair<CSteamID, SyncedClientSession> kvp in syncedClients)
            {
                SteamPlayer sp = PlayerTool.getSteamPlayer(kvp.Key);
                if (sp?.transportConnection != null)
                {
                    SimpleMapProtocol.SendServerWaypoints(sp.transportConnection, poiStore.SnapshotVersion, poiStore.Waypoints);
                }
            }
        }

        public void HandleLocalHostTeleport(
            Player localPlayer,
            string kind,
            Vector3 requestedPos,
            string idOrLabel,
            out bool ok,
            out string reasonCode,
            out int cooldownSec,
            out string displayLabel)
        {
            bool enforcePolicy = rawPolicy != null && rawPolicy.ApplyPolicyInSingleplayer;
            teleportService.ExecuteLocalHostTeleport(
                localPlayer,
                resolvedPolicy,
                enforcePolicy,
                poiStore,
                kind,
                requestedPos,
                idOrLabel,
                out ok,
                out reasonCode,
                out cooldownSec,
                out displayLabel);
        }

        public void Tick()
        {
            if (!Provider.isServer)
            {
                return;
            }

            if (!Level.isLoaded || Level.isExiting || Level.info == null)
            {
                if (loadedLevelName != null)
                {
                    loadedLevelName = null;
                    syncedClients.Clear();
                    airdropService.ResetForLevel();
                    teleportService.ResetForLevel();
                    sentEmptyAirdropClear = true;
                }
                return;
            }

            string currentLevel = Level.info.name;
            if (!string.Equals(loadedLevelName, currentLevel, StringComparison.Ordinal))
            {
                loadedLevelName = currentLevel;
                syncedClients.Clear();
                poiStore.LoadForMap(currentLevel);
                airdropService.LoadForCurrentLevel();
                teleportService.ResetForLevel();
                nextAirdropSyncTime = 0f;
                sentEmptyAirdropClear = true;
                UnturnedLog.info(
                    $"[SimpleMap] Server initialized for map \"{currentLevel}\" (Preset={resolvedPolicy.PolicyPreset}, Enabled={resolvedPolicy.Enabled}, POIs={poiStore.Waypoints.Count}).");
            }

            // Airdrop tracking & sync (zero bandwidth when idle or no handshaked remote clients)
            EAirdropSyncPolicy airPolicy = resolvedPolicy.Enabled ? resolvedPolicy.AirdropSyncMode : EAirdropSyncPolicy.Off;
            bool structuralChange = airdropService.Tick(airPolicy);

            if (syncedClients.Count == 0)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (airdropService.HasAnyActive)
            {
                sentEmptyAirdropClear = false;
                if (structuralChange)
                {
                    nextAirdropSyncTime = now + resolvedPolicy.AirdropSyncIntervalSeconds;
                    BroadcastAirdropsToAll(reliable: true);
                }
                else if (now >= nextAirdropSyncTime)
                {
                    nextAirdropSyncTime = now + resolvedPolicy.AirdropSyncIntervalSeconds;
                    BroadcastAirdropsToAll(reliable: false);
                }
            }
            else if (!sentEmptyAirdropClear || structuralChange)
            {
                sentEmptyAirdropClear = true;
                BroadcastAirdropsToAll(reliable: true);
            }
        }

        private void OnEffectTextCommitted(Player player, string inputFieldName, string text)
        {
            if (!Provider.isServer || player == null || player.channel?.owner == null)
            {
                return;
            }

            if (!string.Equals(inputFieldName, SimpleMapProtocol.RequestFieldName, StringComparison.Ordinal))
            {
                return;
            }

            SteamPlayer owner = player.channel.owner;
            CSteamID steamId = owner.playerID.steamID;

            // Skip loopback local singleplayer host; local host uses in-process state directly.
            if (!SimpleMapModule.IsDedicatedServer && player.channel.IsLocalPlayer)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            if (text.StartsWith("HELLO|", StringComparison.Ordinal))
            {
                HandleHello(owner, text);
                return;
            }

            if (text.StartsWith("TP|", StringComparison.Ordinal))
            {
                if (syncedClients.TryGetValue(steamId, out SyncedClientSession session))
                {
                    float now = Time.realtimeSinceStartup;
                    if (now - session.LastRequestTime < 0.25f)
                    {
                        return;
                    }
                    session.LastRequestTime = now;
                }

                if (SimpleMapProtocol.TryParseTeleportRequest(text, out string kind, out Vector3 pos, out string idOrLabel))
                {
                    teleportService.HandleTeleportRequest(owner, resolvedPolicy, poiStore, kind, pos, idOrLabel);
                }
            }
        }

        private void HandleHello(SteamPlayer owner, string payload)
        {
            CSteamID steamId = owner.playerID.steamID;
            bool isNew = !syncedClients.ContainsKey(steamId);
            syncedClients[steamId] = new SyncedClientSession
            {
                SteamId = steamId,
                LastRequestTime = Time.realtimeSinceStartup
            };

            if (isNew)
            {
                UnturnedLog.info(
                    $"[SimpleMap] Server handshaked with '{owner.playerID.characterName}' ({steamId}, {payload}). Active synced clients: {syncedClients.Count}.");
            }

            SendPolicyToClient(owner);
            if (resolvedPolicy.Enabled)
            {
                SimpleMapProtocol.SendServerWaypoints(owner.transportConnection, poiStore.SnapshotVersion, poiStore.Waypoints);
                SendAirdropsToClient(owner, reliable: true);
            }
        }

        private void OnServerDisconnected(CSteamID steamId)
        {
            syncedClients.Remove(steamId);
            teleportService.OnPlayerDisconnected(steamId);
        }

        private void SendPolicyToClient(SteamPlayer target)
        {
            if (target?.transportConnection == null) return;
            string pkt = SimpleMapProtocol.SerializePolicyPacket(resolvedPolicy, GetEffectiveServerScopeId());
            SimpleMapProtocol.SendServerPacket(target.transportConnection, pkt, reliable: true);
        }

        private void SendAirdropsToClient(SteamPlayer target, bool reliable)
        {
            if (target?.transportConnection == null) return;
            airdropSeq++;
            string pkt = SimpleMapProtocol.SerializeAirdropPacket(airdropSeq, airdropService.CurrentPlanes, airdropService.CurrentCrates);
            SimpleMapProtocol.SendServerPacket(target.transportConnection, pkt, reliable);
        }

        private void BroadcastPolicyAndPoisToAll()
        {
            if (syncedClients.Count == 0) return;

            PruneDisconnectedClients();
            string polPkt = SimpleMapProtocol.SerializePolicyPacket(resolvedPolicy, GetEffectiveServerScopeId());
            foreach (KeyValuePair<CSteamID, SyncedClientSession> kvp in syncedClients)
            {
                SteamPlayer sp = PlayerTool.getSteamPlayer(kvp.Key);
                if (sp?.transportConnection == null) continue;

                SimpleMapProtocol.SendServerPacket(sp.transportConnection, polPkt, reliable: true);
                if (resolvedPolicy.Enabled)
                {
                    SimpleMapProtocol.SendServerWaypoints(sp.transportConnection, poiStore.SnapshotVersion, poiStore.Waypoints);
                }
            }
        }

        private void BroadcastAirdropsToAll(bool reliable)
        {
            if (syncedClients.Count == 0) return;

            PruneDisconnectedClients();
            airdropSeq++;
            string pkt = SimpleMapProtocol.SerializeAirdropPacket(airdropSeq, airdropService.CurrentPlanes, airdropService.CurrentCrates);
            foreach (KeyValuePair<CSteamID, SyncedClientSession> kvp in syncedClients)
            {
                SteamPlayer sp = PlayerTool.getSteamPlayer(kvp.Key);
                if (sp?.transportConnection != null)
                {
                    SimpleMapProtocol.SendServerPacket(sp.transportConnection, pkt, reliable);
                }
            }
        }

        private void PruneDisconnectedClients()
        {
            scratchRemove.Clear();
            foreach (KeyValuePair<CSteamID, SyncedClientSession> kvp in syncedClients)
            {
                if (PlayerTool.getSteamPlayer(kvp.Key) == null)
                {
                    scratchRemove.Add(kvp.Key);
                }
            }

            for (int i = 0; i < scratchRemove.Count; i++)
            {
                syncedClients.Remove(scratchRemove[i]);
            }
        }

        private void BindEvents()
        {
            if (eventsBound) return;
            EffectManager.onEffectTextCommitted += OnEffectTextCommitted;
            Provider.onServerDisconnected += OnServerDisconnected;
            eventsBound = true;
        }

        private void UnbindEvents()
        {
            if (!eventsBound) return;
            EffectManager.onEffectTextCommitted -= OnEffectTextCommitted;
            Provider.onServerDisconnected -= OnServerDisconnected;
            eventsBound = false;
        }

        private void RegisterCommand()
        {
            try
            {
                adminCommand = new SimpleMapCommand(this);
                Commander.register(adminCommand);
            }
            catch (Exception ex)
            {
                UnturnedLog.warn($"[SimpleMap] Failed to register 'smap' command: {ex.Message}");
                adminCommand = null;
            }
        }

        private void UnregisterCommand()
        {
            if (adminCommand == null) return;
            try
            {
                Commander.deregister(adminCommand);
            }
            catch
            {
            }
            adminCommand = null;
        }

        private static string SanitizeScopeId(string raw)
        {
            StringBuilder sb = new StringBuilder(Mathf.Min(raw.Length, 32));
            for (int i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            string result = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(result) ? "server_default" : result;
        }

        public void Dispose()
        {
            UnbindEvents();
            UnregisterCommand();
            airdropService?.Dispose();
            teleportService?.Dispose();
            syncedClients.Clear();
        }

        private sealed class SimpleMapCommand : Command
        {
            private readonly SimpleMapServerController controller;

            public SimpleMapCommand(SimpleMapServerController controller)
            {
                this.controller = controller;
                _command = "smap";
                _info = "smap <status|reload|preset|poi>";
                _help = "Manage SimpleMap server policy, presets (pvp/pve/hardcore/custom), and public server POIs.";
            }

            protected override void execute(CSteamID executorID, string parameter)
            {
                SteamPlayer caller = null;
                if (executorID != CSteamID.Nil)
                {
                    caller = PlayerTool.getSteamPlayer(executorID);
                    if (caller == null || !caller.isAdmin)
                    {
                        return;
                    }
                }

                string trimmed = (parameter ?? string.Empty).Trim();
                string[] args = string.IsNullOrEmpty(trimmed)
                    ? Array.Empty<string>()
                    : trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (args.Length == 0 || string.Equals(args[0], "status", StringComparison.OrdinalIgnoreCase))
                {
                    ServerMapPolicyConfig p = controller.ResolvedPolicy;
                    Reply(
                        executorID,
                        $"[SimpleMap v{SimpleMapModule.ModuleVersion}] Enabled={p.Enabled}, Preset={p.PolicyPreset}, " +
                        $"SyncedClients={controller.SyncedClientCount}, POIs={controller.PoiStore.Waypoints.Count}, " +
                        $"Airdrops=({controller.AirdropService.CurrentPlanes.Count} planes / {controller.AirdropService.CurrentCrates.Count} crates), " +
                        $"Players={p.PlayersRadarPolicy}, RadarCap={p.MaxRadarRangeMeters}m, AirdropSync={p.AirdropSyncPolicy}, " +
                        $"Depth=({p.DepthMinimapPolicy}/{p.DepthWorldMapPolicy}/{p.MaxDepthRangeMeters}m), TP={p.TeleportPolicy}. " +
                        "Usage: smap status | reload | preset <pvp|pve|hardcore|custom> | poi <list|add|del>");
                    return;
                }

                if (string.Equals(args[0], "reload", StringComparison.OrdinalIgnoreCase))
                {
                    controller.ReloadPolicyFromDisk(broadcastToClients: true);
                    Reply(
                        executorID,
                        $"[SimpleMap] Reloaded server_config.json & server_waypoints (Preset={controller.ResolvedPolicy.PolicyPreset}, POIs={controller.PoiStore.Waypoints.Count}) -> pushed to {controller.SyncedClientCount} client(s).");
                    return;
                }

                if (string.Equals(args[0], "preset", StringComparison.OrdinalIgnoreCase))
                {
                    if (args.Length < 2)
                    {
                        Reply(executorID, "[SimpleMap] Usage: smap preset <pvp|pve|hardcore|custom>");
                        return;
                    }

                    EServerPolicyPreset preset = ServerMapPolicyConfig.ParsePreset(args[1]);
                    controller.ApplyPresetAndSave(preset);
                    Reply(
                        executorID,
                        $"[SimpleMap] Switched policy preset to {ServerMapPolicyConfig.FormatPreset(preset)} and pushed to {controller.SyncedClientCount} client(s).");
                    return;
                }

                if (string.Equals(args[0], "poi", StringComparison.OrdinalIgnoreCase))
                {
                    HandlePoiCommand(executorID, caller, args);
                    return;
                }

                Reply(executorID, "[SimpleMap] Unknown subcommand. Usage: smap status | reload | preset <pvp|pve|hardcore|custom> | poi <list|add|del>");
            }

            private void HandlePoiCommand(CSteamID executorID, SteamPlayer caller, string[] args)
            {
                if (args.Length < 2 || string.Equals(args[1], "list", StringComparison.OrdinalIgnoreCase))
                {
                    IReadOnlyList<ServerWaypointItem> list = controller.PoiStore.Waypoints;
                    if (list.Count == 0)
                    {
                        Reply(executorID, "[SimpleMap] No server POIs configured for this map. Use 'smap poi add <name> [tp:true|false] [colorHex]' in-game.");
                        return;
                    }

                    StringBuilder sb = new StringBuilder();
                    sb.Append($"[SimpleMap] Server POIs ({list.Count}): ");
                    for (int i = 0; i < list.Count; i++)
                    {
                        ServerWaypointItem p = list[i];
                        if (i > 0) sb.Append(" | ");
                        sb.Append($"{p.Name}({p.Id}, {Mathf.RoundToInt(p.X)},{Mathf.RoundToInt(p.Z)}, tp={(p.CanTeleport ? "Y" : "N")})");
                    }
                    Reply(executorID, sb.ToString());
                    return;
                }

                if (string.Equals(args[1], "add", StringComparison.OrdinalIgnoreCase))
                {
                    if (args.Length < 3)
                    {
                        Reply(executorID, "[SimpleMap] Usage: smap poi add <name> [tp:true|false] [colorHex]  OR  smap poi add <name> <x> <z> [tp:true|false]");
                        return;
                    }

                    string name = args[2];
                    bool canTp = true;
                    string colorHex = "#F2C94C";
                    Vector3 pos;

                    if (args.Length >= 5
                        && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    {
                        float y = MapCoordinateHelper.ResolveGroundHeight(x, z, 0f);
                        pos = new Vector3(x, y, z);
                        if (args.Length >= 6) canTp = ParseBoolArg(args[5], true);
                        if (args.Length >= 7 && args[6].StartsWith("#", StringComparison.Ordinal)) colorHex = args[6];
                    }
                    else if (caller?.player != null)
                    {
                        pos = caller.player.transform.position;
                        if (args.Length >= 4) canTp = ParseBoolArg(args[3], true);
                        if (args.Length >= 5 && args[4].StartsWith("#", StringComparison.Ordinal)) colorHex = args[4];
                    }
                    else
                    {
                        Reply(executorID, "[SimpleMap] From dedicated console, specify coordinates: smap poi add <name> <x> <z> [true|false]");
                        return;
                    }

                    ServerWaypointItem added = controller.PoiStore.AddOrUpdatePoi(name, pos, "poi", colorHex, canTp);
                    controller.BroadcastPoisToAll();
                    Reply(
                        executorID,
                        $"[SimpleMap] Saved server POI '{added.Name}' ({added.Id}) at ({added.X:0.0}, {added.Y:0.0}, {added.Z:0.0}, tp={added.CanTeleport}).");
                    return;
                }

                if (string.Equals(args[1], "del", StringComparison.OrdinalIgnoreCase) || string.Equals(args[1], "remove", StringComparison.OrdinalIgnoreCase))
                {
                    if (args.Length < 3)
                    {
                        Reply(executorID, "[SimpleMap] Usage: smap poi del <nameOrId>");
                        return;
                    }

                    if (controller.PoiStore.RemovePoi(args[2], out string removedName))
                    {
                        controller.BroadcastPoisToAll();
                        Reply(executorID, $"[SimpleMap] Removed server POI '{removedName}' and synced to clients.");
                    }
                    else
                    {
                        Reply(executorID, $"[SimpleMap] Server POI '{args[2]}' not found.");
                    }
                    return;
                }

                Reply(executorID, "[SimpleMap] Usage: smap poi list | add <name> [tp] [#color] | del <nameOrId>");
            }

            private static bool ParseBoolArg(string raw, bool fallback)
            {
                if (string.IsNullOrWhiteSpace(raw)) return fallback;
                string t = raw.Trim();
                if (t.StartsWith("tp:", StringComparison.OrdinalIgnoreCase)) t = t.Substring(3);
                if (t == "1" || string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "yes", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "on", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (t == "0" || string.Equals(t, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "no", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "off", StringComparison.OrdinalIgnoreCase))
                    return false;
                return fallback;
            }

            private static void Reply(CSteamID executorID, string message)
            {
                if (executorID == CSteamID.Nil)
                {
                    CommandWindow.Log(message);
                }
                else
                {
                    SteamPlayer sp = PlayerTool.getSteamPlayer(executorID);
                    if (sp != null)
                    {
                        ChatManager.serverSendMessage(message, Color.cyan, null, sp, EChatMode.SAY, null, false);
                    }
                }
            }
        }
    }
}
