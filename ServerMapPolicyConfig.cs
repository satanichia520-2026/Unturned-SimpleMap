using System;
using System.IO;
using Newtonsoft.Json;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    public enum EPolicyMode : byte
    {
        AllowClient = 0,
        ForceOn = 1,
        ForceOff = 2
    }

    public enum EPlayersRadarPolicy : byte
    {
        Off = 0,
        GroupOnly = 1,
        AllWithinCap = 2,
        AdminOnly = 3
    }

    public enum EUnlockMapPolicy : byte
    {
        RespectVanilla = 0,
        AllowClient = 1,
        ForceUnlock = 2
    }

    public enum EAirdropSyncPolicy : byte
    {
        Off = 0,
        PlaneOnly = 1,
        PlaneAndFalling = 2,
        FullWithLandedCrates = 3
    }

    public enum EDepthMinimapPolicy : byte
    {
        Off = 0,
        UndergroundOnly = 1,
        AllowClient = 2
    }

    public enum ETeleportPolicy : byte
    {
        Off = 0,
        AdminOnly = 1,
        ServerPoiOnly = 2,
        AllWaypoints = 3
    }

    public enum EServerPolicyPreset : byte
    {
        PVP_Fair = 0,
        PVE_Coop = 1,
        Hardcore = 2,
        Custom = 3
    }

    /// <summary>
    /// Server-authoritative policy configuration stored in server_config.json.
    /// Defaults to PVP_Fair (conservative anti-wallhack / anti-radar preset).
    /// </summary>
    public sealed class ServerMapPolicyConfig
    {
        // Master control
        public bool Enabled { get; set; } = true;
        public bool ApplyPolicyInSingleplayer { get; set; } = false;
        public string ServerScopeId { get; set; } = string.Empty;
        public string PolicyPreset { get; set; } = "PVP_Fair";

        // Display & World Map policies
        public string MinimapPolicy { get; set; } = "AllowClient";
        public string WorldMapLayoutPolicy { get; set; } = "AllowClient";
        public string UnlockMapPolicy { get; set; } = "RespectVanilla";

        // Radar policies (conservative anti-ESP defaults matching PVP_Fair)
        public string PlayersRadarPolicy { get; set; } = "GroupOnly";
        public string ShowNpcsPolicy { get; set; } = "AllowClient";
        public string ShowZombiesPolicy { get; set; } = "ForceOff";
        public string ShowAnimalsPolicy { get; set; } = "ForceOff";
        public string ShowVehiclesPolicy { get; set; } = "ForceOff";
        public string WorldMapFullRadarPolicy { get; set; } = "ForceOff";
        public int MaxRadarRangeMeters { get; set; } = 80;

        // Airdrop & Depth View policies
        public string AirdropSyncPolicy { get; set; } = "PlaneOnly";
        public float AirdropSyncIntervalSeconds { get; set; } = 0.75f;
        public string DepthMinimapPolicy { get; set; } = "UndergroundOnly";
        public string DepthWorldMapPolicy { get; set; } = "ForceOff";
        public int MaxDepthRangeMeters { get; set; } = 60;

        // Waypoints & Death Point policies
        public string WaypointsPolicy { get; set; } = "AllowClient";
        public string DeathPointPolicy { get; set; } = "AllowClient";
        public string WorldBeaconsPolicy { get; set; } = "AllowClient";

        // Authoritative Server Teleport policies
        public string TeleportPolicy { get; set; } = "Off";
        public bool TeleportAdminBypass { get; set; } = true;
        public int TeleportCooldownSeconds { get; set; } = 60;
        public int TeleportCombatBlockSeconds { get; set; } = 15;
        public bool BlockTeleportInVehicle { get; set; } = true;

        [JsonIgnore] public EServerPolicyPreset PresetEnum => ParsePreset(PolicyPreset);
        [JsonIgnore] public EPolicyMode MinimapMode => ParsePolicyMode(MinimapPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public EPolicyMode WorldMapLayoutMode => ParsePolicyMode(WorldMapLayoutPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public EUnlockMapPolicy UnlockMapMode => ParseUnlockMapPolicy(UnlockMapPolicy);
        [JsonIgnore] public EPlayersRadarPolicy PlayersRadarMode => ParsePlayersRadarPolicy(PlayersRadarPolicy);
        [JsonIgnore] public EPolicyMode ShowNpcsMode => ParsePolicyMode(ShowNpcsPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public EPolicyMode ShowZombiesMode => ParsePolicyMode(ShowZombiesPolicy, EPolicyMode.ForceOff);
        [JsonIgnore] public EPolicyMode ShowAnimalsMode => ParsePolicyMode(ShowAnimalsPolicy, EPolicyMode.ForceOff);
        [JsonIgnore] public EPolicyMode ShowVehiclesMode => ParsePolicyMode(ShowVehiclesPolicy, EPolicyMode.ForceOff);
        [JsonIgnore] public EPolicyMode WorldMapFullRadarMode => ParsePolicyMode(WorldMapFullRadarPolicy, EPolicyMode.ForceOff);
        [JsonIgnore] public EAirdropSyncPolicy AirdropSyncMode => ParseAirdropSyncPolicy(AirdropSyncPolicy);
        [JsonIgnore] public EDepthMinimapPolicy DepthMinimapMode => ParseDepthMinimapPolicy(DepthMinimapPolicy);
        [JsonIgnore] public EPolicyMode DepthWorldMapMode => ParsePolicyMode(DepthWorldMapPolicy, EPolicyMode.ForceOff);
        [JsonIgnore] public EPolicyMode WaypointsMode => ParsePolicyMode(WaypointsPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public EPolicyMode DeathPointMode => ParsePolicyMode(DeathPointPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public EPolicyMode WorldBeaconsMode => ParsePolicyMode(WorldBeaconsPolicy, EPolicyMode.AllowClient);
        [JsonIgnore] public ETeleportPolicy TeleportMode => ParseTeleportPolicy(TeleportPolicy);

        public ServerMapPolicyConfig Clone()
        {
            return new ServerMapPolicyConfig
            {
                Enabled = Enabled,
                ApplyPolicyInSingleplayer = ApplyPolicyInSingleplayer,
                ServerScopeId = ServerScopeId,
                PolicyPreset = PolicyPreset,
                MinimapPolicy = MinimapPolicy,
                WorldMapLayoutPolicy = WorldMapLayoutPolicy,
                UnlockMapPolicy = UnlockMapPolicy,
                PlayersRadarPolicy = PlayersRadarPolicy,
                ShowNpcsPolicy = ShowNpcsPolicy,
                ShowZombiesPolicy = ShowZombiesPolicy,
                ShowAnimalsPolicy = ShowAnimalsPolicy,
                ShowVehiclesPolicy = ShowVehiclesPolicy,
                WorldMapFullRadarPolicy = WorldMapFullRadarPolicy,
                MaxRadarRangeMeters = MaxRadarRangeMeters,
                AirdropSyncPolicy = AirdropSyncPolicy,
                AirdropSyncIntervalSeconds = AirdropSyncIntervalSeconds,
                DepthMinimapPolicy = DepthMinimapPolicy,
                DepthWorldMapPolicy = DepthWorldMapPolicy,
                MaxDepthRangeMeters = MaxDepthRangeMeters,
                WaypointsPolicy = WaypointsPolicy,
                DeathPointPolicy = DeathPointPolicy,
                WorldBeaconsPolicy = WorldBeaconsPolicy,
                TeleportPolicy = TeleportPolicy,
                TeleportAdminBypass = TeleportAdminBypass,
                TeleportCooldownSeconds = TeleportCooldownSeconds,
                TeleportCombatBlockSeconds = TeleportCombatBlockSeconds,
                BlockTeleportInVehicle = BlockTeleportInVehicle
            };
        }

        /// <summary>
        /// Returns a resolved policy snapshot where built-in presets (PVP_Fair / PVE_Coop / Hardcore)
        /// populate their canonical rules, while Custom preserves every individual field verbatim.
        /// </summary>
        public ServerMapPolicyConfig ResolvePresetRules()
        {
            ServerMapPolicyConfig resolved = Clone();
            resolved.ClampInPlace();

            switch (resolved.PresetEnum)
            {
                case EServerPolicyPreset.PVP_Fair:
                    ApplyPvpFairPreset(resolved);
                    break;
                case EServerPolicyPreset.PVE_Coop:
                    ApplyPveCoopPreset(resolved);
                    break;
                case EServerPolicyPreset.Hardcore:
                    ApplyHardcorePreset(resolved);
                    break;
            }

            resolved.ClampInPlace();
            return resolved;
        }

        public void ApplyPresetInPlace(EServerPolicyPreset preset)
        {
            PolicyPreset = FormatPreset(preset);
            switch (preset)
            {
                case EServerPolicyPreset.PVP_Fair:
                    ApplyPvpFairPreset(this);
                    break;
                case EServerPolicyPreset.PVE_Coop:
                    ApplyPveCoopPreset(this);
                    break;
                case EServerPolicyPreset.Hardcore:
                    ApplyHardcorePreset(this);
                    break;
            }
            ClampInPlace();
        }

        private static void ApplyPvpFairPreset(ServerMapPolicyConfig cfg)
        {
            cfg.MinimapPolicy = "AllowClient";
            cfg.WorldMapLayoutPolicy = "AllowClient";
            cfg.UnlockMapPolicy = "RespectVanilla";

            cfg.PlayersRadarPolicy = "GroupOnly";
            cfg.ShowNpcsPolicy = "AllowClient";
            cfg.ShowZombiesPolicy = "ForceOff";
            cfg.ShowAnimalsPolicy = "ForceOff";
            cfg.ShowVehiclesPolicy = "ForceOff";
            cfg.WorldMapFullRadarPolicy = "ForceOff";
            cfg.MaxRadarRangeMeters = 80;

            cfg.AirdropSyncPolicy = "PlaneOnly";
            cfg.DepthMinimapPolicy = "UndergroundOnly";
            cfg.DepthWorldMapPolicy = "ForceOff";
            cfg.MaxDepthRangeMeters = 60;

            cfg.WaypointsPolicy = "AllowClient";
            cfg.DeathPointPolicy = "AllowClient";
            cfg.WorldBeaconsPolicy = "AllowClient";

            cfg.TeleportPolicy = "Off";
            cfg.TeleportAdminBypass = true;
            cfg.TeleportCooldownSeconds = 60;
            cfg.TeleportCombatBlockSeconds = 15;
            cfg.BlockTeleportInVehicle = true;
        }

        private static void ApplyPveCoopPreset(ServerMapPolicyConfig cfg)
        {
            cfg.MinimapPolicy = "AllowClient";
            cfg.WorldMapLayoutPolicy = "AllowClient";
            cfg.UnlockMapPolicy = "AllowClient";

            cfg.PlayersRadarPolicy = "AllWithinCap";
            cfg.ShowNpcsPolicy = "AllowClient";
            cfg.ShowZombiesPolicy = "AllowClient";
            cfg.ShowAnimalsPolicy = "AllowClient";
            cfg.ShowVehiclesPolicy = "AllowClient";
            cfg.WorldMapFullRadarPolicy = "AllowClient";
            cfg.MaxRadarRangeMeters = 200;

            cfg.AirdropSyncPolicy = "FullWithLandedCrates";
            cfg.DepthMinimapPolicy = "AllowClient";
            cfg.DepthWorldMapPolicy = "AllowClient";
            cfg.MaxDepthRangeMeters = 240;

            cfg.WaypointsPolicy = "AllowClient";
            cfg.DeathPointPolicy = "AllowClient";
            cfg.WorldBeaconsPolicy = "AllowClient";

            cfg.TeleportPolicy = "ServerPoiOnly";
            cfg.TeleportAdminBypass = true;
            cfg.TeleportCooldownSeconds = 60;
            cfg.TeleportCombatBlockSeconds = 10;
            cfg.BlockTeleportInVehicle = true;
        }

        private static void ApplyHardcorePreset(ServerMapPolicyConfig cfg)
        {
            cfg.MinimapPolicy = "ForceOff";
            cfg.WorldMapLayoutPolicy = "AllowClient";
            cfg.UnlockMapPolicy = "RespectVanilla";

            cfg.PlayersRadarPolicy = "Off";
            cfg.ShowNpcsPolicy = "ForceOff";
            cfg.ShowZombiesPolicy = "ForceOff";
            cfg.ShowAnimalsPolicy = "ForceOff";
            cfg.ShowVehiclesPolicy = "ForceOff";
            cfg.WorldMapFullRadarPolicy = "ForceOff";
            cfg.MaxRadarRangeMeters = 20;

            cfg.AirdropSyncPolicy = "Off";
            cfg.DepthMinimapPolicy = "Off";
            cfg.DepthWorldMapPolicy = "ForceOff";
            cfg.MaxDepthRangeMeters = 30;

            cfg.WaypointsPolicy = "ForceOff";
            cfg.DeathPointPolicy = "ForceOff";
            cfg.WorldBeaconsPolicy = "ForceOff";

            cfg.TeleportPolicy = "Off";
            cfg.TeleportAdminBypass = false;
            cfg.TeleportCooldownSeconds = 120;
            cfg.TeleportCombatBlockSeconds = 30;
            cfg.BlockTeleportInVehicle = true;
        }

        public void ClampInPlace()
        {
            PolicyPreset = FormatPreset(ParsePreset(PolicyPreset));
            MinimapPolicy = FormatPolicyMode(ParsePolicyMode(MinimapPolicy, EPolicyMode.AllowClient));
            WorldMapLayoutPolicy = FormatPolicyMode(ParsePolicyMode(WorldMapLayoutPolicy, EPolicyMode.AllowClient));
            UnlockMapPolicy = FormatUnlockMapPolicy(ParseUnlockMapPolicy(UnlockMapPolicy));
            PlayersRadarPolicy = FormatPlayersRadarPolicy(ParsePlayersRadarPolicy(PlayersRadarPolicy));
            ShowNpcsPolicy = FormatPolicyMode(ParsePolicyMode(ShowNpcsPolicy, EPolicyMode.AllowClient));
            ShowZombiesPolicy = FormatPolicyMode(ParsePolicyMode(ShowZombiesPolicy, EPolicyMode.ForceOff));
            ShowAnimalsPolicy = FormatPolicyMode(ParsePolicyMode(ShowAnimalsPolicy, EPolicyMode.ForceOff));
            ShowVehiclesPolicy = FormatPolicyMode(ParsePolicyMode(ShowVehiclesPolicy, EPolicyMode.ForceOff));
            WorldMapFullRadarPolicy = FormatPolicyMode(ParsePolicyMode(WorldMapFullRadarPolicy, EPolicyMode.ForceOff));
            AirdropSyncPolicy = FormatAirdropSyncPolicy(ParseAirdropSyncPolicy(AirdropSyncPolicy));
            DepthMinimapPolicy = FormatDepthMinimapPolicy(ParseDepthMinimapPolicy(DepthMinimapPolicy));
            DepthWorldMapPolicy = FormatPolicyMode(ParsePolicyMode(DepthWorldMapPolicy, EPolicyMode.ForceOff));
            WaypointsPolicy = FormatPolicyMode(ParsePolicyMode(WaypointsPolicy, EPolicyMode.AllowClient));
            DeathPointPolicy = FormatPolicyMode(ParsePolicyMode(DeathPointPolicy, EPolicyMode.AllowClient));
            WorldBeaconsPolicy = FormatPolicyMode(ParsePolicyMode(WorldBeaconsPolicy, EPolicyMode.AllowClient));
            TeleportPolicy = FormatTeleportPolicy(ParseTeleportPolicy(TeleportPolicy));

            MaxRadarRangeMeters = Mathf.Clamp(MaxRadarRangeMeters, 20, 500);
            MaxDepthRangeMeters = Mathf.Clamp(MaxDepthRangeMeters, 30, 400);
            AirdropSyncIntervalSeconds = Mathf.Clamp(AirdropSyncIntervalSeconds, 0.25f, 5.0f);
            TeleportCooldownSeconds = Mathf.Clamp(TeleportCooldownSeconds, 0, 3600);
            TeleportCombatBlockSeconds = Mathf.Clamp(TeleportCombatBlockSeconds, 0, 300);
            ServerScopeId = (ServerScopeId ?? string.Empty).Trim();
        }

        public static ServerMapPolicyConfig LoadOrCreate(string filePath)
        {
            ServerMapPolicyConfig defaults = new ServerMapPolicyConfig();
            defaults.ApplyPresetInPlace(EServerPolicyPreset.PVP_Fair);

            if (string.IsNullOrEmpty(filePath))
            {
                return defaults;
            }

            try
            {
                if (!File.Exists(filePath))
                {
                    Save(filePath, defaults);
                    return defaults;
                }

                string json = File.ReadAllText(filePath);
                ServerMapPolicyConfig loaded = JsonConvert.DeserializeObject<ServerMapPolicyConfig>(json);
                if (loaded == null)
                {
                    return defaults;
                }

                loaded.ClampInPlace();
                return loaded;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to load server config from {filePath}, using conservative PVP_Fair defaults.");
                return defaults;
            }
        }

        public static void Save(string filePath, ServerMapPolicyConfig config)
        {
            if (string.IsNullOrEmpty(filePath) || config == null)
            {
                return;
            }

            try
            {
                config.ClampInPlace();
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = filePath + ".tmp";
                string json = JsonConvert.SerializeObject(config, Formatting.Indented);
                File.WriteAllText(tempPath, json);
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
                File.Move(tempPath, filePath);
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[SimpleMap] Failed to save server config to {filePath}");
            }
        }

        public static EServerPolicyPreset ParsePreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return EServerPolicyPreset.PVP_Fair;
            }

            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "PVP_Fair", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "pvp", StringComparison.OrdinalIgnoreCase))
            {
                return EServerPolicyPreset.PVP_Fair;
            }
            if (t == "1" || string.Equals(t, "PVE_Coop", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "pve", StringComparison.OrdinalIgnoreCase))
            {
                return EServerPolicyPreset.PVE_Coop;
            }
            if (t == "2" || string.Equals(t, "Hardcore", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "hc", StringComparison.OrdinalIgnoreCase))
            {
                return EServerPolicyPreset.Hardcore;
            }
            if (t == "3" || string.Equals(t, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                return EServerPolicyPreset.Custom;
            }

            return EServerPolicyPreset.PVP_Fair;
        }

        public static string FormatPreset(EServerPolicyPreset preset)
        {
            switch (preset)
            {
                case EServerPolicyPreset.PVE_Coop: return "PVE_Coop";
                case EServerPolicyPreset.Hardcore: return "Hardcore";
                case EServerPolicyPreset.Custom: return "Custom";
                default: return "PVP_Fair";
            }
        }

        public static EPolicyMode ParsePolicyMode(string raw, EPolicyMode fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "AllowClient", StringComparison.OrdinalIgnoreCase)) return EPolicyMode.AllowClient;
            if (t == "1" || string.Equals(t, "ForceOn", StringComparison.OrdinalIgnoreCase)) return EPolicyMode.ForceOn;
            if (t == "2" || string.Equals(t, "ForceOff", StringComparison.OrdinalIgnoreCase)) return EPolicyMode.ForceOff;
            return fallback;
        }

        public static string FormatPolicyMode(EPolicyMode mode)
        {
            switch (mode)
            {
                case EPolicyMode.ForceOn: return "ForceOn";
                case EPolicyMode.ForceOff: return "ForceOff";
                default: return "AllowClient";
            }
        }

        public static EPlayersRadarPolicy ParsePlayersRadarPolicy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return EPlayersRadarPolicy.GroupOnly;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase)) return EPlayersRadarPolicy.Off;
            if (t == "1" || string.Equals(t, "GroupOnly", StringComparison.OrdinalIgnoreCase)) return EPlayersRadarPolicy.GroupOnly;
            if (t == "2" || string.Equals(t, "AllWithinCap", StringComparison.OrdinalIgnoreCase)) return EPlayersRadarPolicy.AllWithinCap;
            if (t == "3" || string.Equals(t, "AdminOnly", StringComparison.OrdinalIgnoreCase)) return EPlayersRadarPolicy.AdminOnly;
            return EPlayersRadarPolicy.GroupOnly;
        }

        public static string FormatPlayersRadarPolicy(EPlayersRadarPolicy mode)
        {
            switch (mode)
            {
                case EPlayersRadarPolicy.Off: return "Off";
                case EPlayersRadarPolicy.AllWithinCap: return "AllWithinCap";
                case EPlayersRadarPolicy.AdminOnly: return "AdminOnly";
                default: return "GroupOnly";
            }
        }

        public static EUnlockMapPolicy ParseUnlockMapPolicy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return EUnlockMapPolicy.RespectVanilla;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "RespectVanilla", StringComparison.OrdinalIgnoreCase)) return EUnlockMapPolicy.RespectVanilla;
            if (t == "1" || string.Equals(t, "AllowClient", StringComparison.OrdinalIgnoreCase)) return EUnlockMapPolicy.AllowClient;
            if (t == "2" || string.Equals(t, "ForceUnlock", StringComparison.OrdinalIgnoreCase)) return EUnlockMapPolicy.ForceUnlock;
            return EUnlockMapPolicy.RespectVanilla;
        }

        public static string FormatUnlockMapPolicy(EUnlockMapPolicy mode)
        {
            switch (mode)
            {
                case EUnlockMapPolicy.AllowClient: return "AllowClient";
                case EUnlockMapPolicy.ForceUnlock: return "ForceUnlock";
                default: return "RespectVanilla";
            }
        }

        public static EAirdropSyncPolicy ParseAirdropSyncPolicy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return EAirdropSyncPolicy.PlaneOnly;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase)) return EAirdropSyncPolicy.Off;
            if (t == "1" || string.Equals(t, "PlaneOnly", StringComparison.OrdinalIgnoreCase)) return EAirdropSyncPolicy.PlaneOnly;
            if (t == "2" || string.Equals(t, "PlaneAndFalling", StringComparison.OrdinalIgnoreCase)) return EAirdropSyncPolicy.PlaneAndFalling;
            if (t == "3" || string.Equals(t, "FullWithLandedCrates", StringComparison.OrdinalIgnoreCase)) return EAirdropSyncPolicy.FullWithLandedCrates;
            return EAirdropSyncPolicy.PlaneOnly;
        }

        public static string FormatAirdropSyncPolicy(EAirdropSyncPolicy mode)
        {
            switch (mode)
            {
                case EAirdropSyncPolicy.Off: return "Off";
                case EAirdropSyncPolicy.PlaneAndFalling: return "PlaneAndFalling";
                case EAirdropSyncPolicy.FullWithLandedCrates: return "FullWithLandedCrates";
                default: return "PlaneOnly";
            }
        }

        public static EDepthMinimapPolicy ParseDepthMinimapPolicy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return EDepthMinimapPolicy.UndergroundOnly;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase)) return EDepthMinimapPolicy.Off;
            if (t == "1" || string.Equals(t, "UndergroundOnly", StringComparison.OrdinalIgnoreCase)) return EDepthMinimapPolicy.UndergroundOnly;
            if (t == "2" || string.Equals(t, "AllowClient", StringComparison.OrdinalIgnoreCase)) return EDepthMinimapPolicy.AllowClient;
            return EDepthMinimapPolicy.UndergroundOnly;
        }

        public static string FormatDepthMinimapPolicy(EDepthMinimapPolicy mode)
        {
            switch (mode)
            {
                case EDepthMinimapPolicy.Off: return "Off";
                case EDepthMinimapPolicy.AllowClient: return "AllowClient";
                default: return "UndergroundOnly";
            }
        }

        public static ETeleportPolicy ParseTeleportPolicy(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ETeleportPolicy.Off;
            string t = raw.Trim();
            if (t == "0" || string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase)) return ETeleportPolicy.Off;
            if (t == "1" || string.Equals(t, "AdminOnly", StringComparison.OrdinalIgnoreCase)) return ETeleportPolicy.AdminOnly;
            if (t == "2" || string.Equals(t, "ServerPoiOnly", StringComparison.OrdinalIgnoreCase)) return ETeleportPolicy.ServerPoiOnly;
            if (t == "3" || string.Equals(t, "AllWaypoints", StringComparison.OrdinalIgnoreCase)) return ETeleportPolicy.AllWaypoints;
            return ETeleportPolicy.Off;
        }

        public static string FormatTeleportPolicy(ETeleportPolicy mode)
        {
            switch (mode)
            {
                case ETeleportPolicy.AdminOnly: return "AdminOnly";
                case ETeleportPolicy.ServerPoiOnly: return "ServerPoiOnly";
                case ETeleportPolicy.AllWaypoints: return "AllWaypoints";
                default: return "Off";
            }
        }
    }
}
