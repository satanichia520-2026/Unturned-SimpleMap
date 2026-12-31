using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using SDG.NetTransport;
using SDG.Unturned;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleMap
{
    public sealed class ServerWaypointItem
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = "服务器地标";
        public string Group { get; set; } = "poi";
        public string ColorHex { get; set; } = "#F2C94C";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public bool CanTeleport { get; set; } = true;

        public Vector3 ToWorldPosition() => new Vector3(X, Y, Z);
    }

    internal readonly struct SyncedAirdropPlane
    {
        public readonly Vector3 Position;
        public readonly Vector3 Velocity;
        public readonly bool HasDropped;
        public readonly float ReceivedAtTime;

        public SyncedAirdropPlane(Vector3 position, Vector3 velocity, bool hasDropped, float receivedAtTime)
        {
            Position = position;
            Velocity = velocity;
            HasDropped = hasDropped;
            ReceivedAtTime = receivedAtTime;
        }
    }

    internal readonly struct SyncedAirdropCrate
    {
        public readonly Vector3 Position;
        public readonly bool IsFalling;

        public SyncedAirdropCrate(Vector3 position, bool isFalling)
        {
            Position = position;
            IsFalling = isFalling;
        }
    }

    /// <summary>
    /// Zero-Harmony bidirectional messaging protocol over Unturned's built-in EffectManager channels.
    /// Isolated on EffectKey 29482 ("smpkt") and field "SMAP_REQ" so it never collides with sibling modules
    /// or breaks NetReflection RPC compatibility with vanilla clients.
    /// Reserved prefix for future Phase 3: "GWP|" (group-shared waypoints).
    /// </summary>
    internal static class SimpleMapProtocol
    {
        public const short MailboxEffectKey = 29482;
        public const string MailboxChildName = "smpkt";
        public const string RequestFieldName = "SMAP_REQ";
        public const string ProtocolVersion = "1";
        public const int SafePacketUtf8ByteLimit = 1750; // Strictly below NetPakConst.MAX_STRING_BYTE_COUNT = 2048

        private static readonly FieldInfo IndexedUIEffectsField = typeof(EffectManager).GetField(
            "indexedUIEffects",
            BindingFlags.Static | BindingFlags.NonPublic);

        public static Dictionary<short, GameObject> GetIndexedUIEffects()
        {
            return IndexedUIEffectsField?.GetValue(null) as Dictionary<short, GameObject>;
        }

        public static void SendClientRequest(string payload)
        {
            if (!Provider.isConnected || Provider.isServer || string.IsNullOrEmpty(payload))
            {
                return;
            }

            EffectManager.sendEffectTextCommitted(RequestFieldName, payload);
        }

        public static void SendServerPacket(ITransportConnection connection, string payload, bool reliable)
        {
            if (connection == null || string.IsNullOrEmpty(payload))
            {
                return;
            }

            EffectManager.sendUIEffectText(MailboxEffectKey, connection, reliable, MailboxChildName, payload);
        }

        // ---- C -> S builders ----

        public static string BuildHelloRequest()
        {
            return "HELLO|" + ProtocolVersion;
        }

        public static string BuildTeleportRequest(string kind, Vector3 pos, string idOrLabel)
        {
            return string.Concat(
                "TP|",
                SanitizeToken(kind, 8), "|",
                FormatFloat(pos.x), "|",
                FormatFloat(pos.y), "|",
                FormatFloat(pos.z), "|",
                SanitizeToken(idOrLabel, 48));
        }

        public static bool TryParseTeleportRequest(
            string payload,
            out string kind,
            out Vector3 pos,
            out string idOrLabel)
        {
            kind = string.Empty;
            pos = Vector3.zero;
            idOrLabel = string.Empty;

            if (string.IsNullOrEmpty(payload) || !payload.StartsWith("TP|", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = payload.Split('|');
            if (parts.Length < 6)
            {
                return false;
            }

            if (!TryParseFloat(parts[2], out float x)
                || !TryParseFloat(parts[3], out float y)
                || !TryParseFloat(parts[4], out float z))
            {
                return false;
            }

            kind = parts[1];
            pos = new Vector3(x, y, z);
            idOrLabel = parts[5];
            return true;
        }

        // ---- S -> C: Policy (POL) ----

        public static string SerializePolicyPacket(ServerMapPolicyConfig resolvedPolicy, string effectiveScopeId)
        {
            ServerMapPolicyConfig p = resolvedPolicy.ResolvePresetRules();
            return string.Concat(
                "POL|", ProtocolVersion,
                "|", SanitizeToken(effectiveScopeId, 40),
                "|", ((int)p.PresetEnum).ToString(CultureInfo.InvariantCulture),
                "|", p.Enabled ? "1" : "0",
                "|", ((int)p.MinimapMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.WorldMapLayoutMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.UnlockMapMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.PlayersRadarMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.ShowNpcsMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.ShowZombiesMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.ShowAnimalsMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.ShowVehiclesMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.WorldMapFullRadarMode).ToString(CultureInfo.InvariantCulture),
                "|", p.MaxRadarRangeMeters.ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.AirdropSyncMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.DepthMinimapMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.DepthWorldMapMode).ToString(CultureInfo.InvariantCulture),
                "|", p.MaxDepthRangeMeters.ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.WaypointsMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.DeathPointMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.WorldBeaconsMode).ToString(CultureInfo.InvariantCulture),
                "|", ((int)p.TeleportMode).ToString(CultureInfo.InvariantCulture),
                "|", p.TeleportAdminBypass ? "1" : "0",
                "|", p.TeleportCooldownSeconds.ToString(CultureInfo.InvariantCulture),
                "|", p.TeleportCombatBlockSeconds.ToString(CultureInfo.InvariantCulture),
                "|", p.BlockTeleportInVehicle ? "1" : "0");
        }

        public static bool TryParsePolicyPacket(string payload, out ServerMapPolicyConfig policy, out string serverScopeId)
        {
            policy = null;
            serverScopeId = string.Empty;

            if (string.IsNullOrEmpty(payload) || !payload.StartsWith("POL|", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = payload.Split('|');
            if (parts.Length < 27)
            {
                return false;
            }

            serverScopeId = parts[2];
            ServerMapPolicyConfig parsed = new ServerMapPolicyConfig
            {
                ServerScopeId = serverScopeId,
                PolicyPreset = ServerMapPolicyConfig.FormatPreset(ServerMapPolicyConfig.ParsePreset(parts[3])),
                Enabled = parts[4] == "1",
                MinimapPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[5], EPolicyMode.AllowClient)),
                WorldMapLayoutPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[6], EPolicyMode.AllowClient)),
                UnlockMapPolicy = ServerMapPolicyConfig.FormatUnlockMapPolicy(ServerMapPolicyConfig.ParseUnlockMapPolicy(parts[7])),
                PlayersRadarPolicy = ServerMapPolicyConfig.FormatPlayersRadarPolicy(ServerMapPolicyConfig.ParsePlayersRadarPolicy(parts[8])),
                ShowNpcsPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[9], EPolicyMode.AllowClient)),
                ShowZombiesPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[10], EPolicyMode.ForceOff)),
                ShowAnimalsPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[11], EPolicyMode.ForceOff)),
                ShowVehiclesPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[12], EPolicyMode.ForceOff)),
                WorldMapFullRadarPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[13], EPolicyMode.ForceOff)),
                MaxRadarRangeMeters = ParseInt(parts[14], 80),
                AirdropSyncPolicy = ServerMapPolicyConfig.FormatAirdropSyncPolicy(ServerMapPolicyConfig.ParseAirdropSyncPolicy(parts[15])),
                DepthMinimapPolicy = ServerMapPolicyConfig.FormatDepthMinimapPolicy(ServerMapPolicyConfig.ParseDepthMinimapPolicy(parts[16])),
                DepthWorldMapPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[17], EPolicyMode.ForceOff)),
                MaxDepthRangeMeters = ParseInt(parts[18], 60),
                WaypointsPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[19], EPolicyMode.AllowClient)),
                DeathPointPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[20], EPolicyMode.AllowClient)),
                WorldBeaconsPolicy = ServerMapPolicyConfig.FormatPolicyMode(ServerMapPolicyConfig.ParsePolicyMode(parts[21], EPolicyMode.AllowClient)),
                TeleportPolicy = ServerMapPolicyConfig.FormatTeleportPolicy(ServerMapPolicyConfig.ParseTeleportPolicy(parts[22])),
                TeleportAdminBypass = parts[23] == "1",
                TeleportCooldownSeconds = ParseInt(parts[24], 60),
                TeleportCombatBlockSeconds = ParseInt(parts[25], 15),
                BlockTeleportInVehicle = parts[26] == "1"
            };
            parsed.ClampInPlace();
            policy = parsed;
            return true;
        }

        // ---- S -> C: Airdrops (AIR) ----

        public static string SerializeAirdropPacket(
            int seq,
            IReadOnlyList<SyncedAirdropPlane> planes,
            IReadOnlyList<SyncedAirdropCrate> crates)
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("AIR|");
            sb.Append(seq.ToString(CultureInfo.InvariantCulture));
            sb.Append('|');

            if (planes != null)
            {
                for (int i = 0; i < planes.Count; i++)
                {
                    SyncedAirdropPlane p = planes[i];
                    string entry = string.Concat(
                        FormatFloat(p.Position.x), ",",
                        FormatFloat(p.Position.y), ",",
                        FormatFloat(p.Position.z), ",",
                        FormatFloat(p.Velocity.x), ",",
                        FormatFloat(p.Velocity.y), ",",
                        FormatFloat(p.Velocity.z), ",",
                        p.HasDropped ? "1" : "0");

                    if (sb.Length + entry.Length + 64 > SafePacketUtf8ByteLimit)
                    {
                        break;
                    }

                    if (i > 0) sb.Append(';');
                    sb.Append(entry);
                }
            }

            sb.Append('#');

            if (crates != null)
            {
                int written = 0;
                for (int i = 0; i < crates.Count; i++)
                {
                    SyncedAirdropCrate c = crates[i];
                    string entry = string.Concat(
                        FormatFloat(c.Position.x), ",",
                        FormatFloat(c.Position.y), ",",
                        FormatFloat(c.Position.z), ",",
                        c.IsFalling ? "1" : "0");

                    if (sb.Length + entry.Length + 8 > SafePacketUtf8ByteLimit)
                    {
                        break;
                    }

                    if (written > 0) sb.Append(';');
                    sb.Append(entry);
                    written++;
                }
            }

            return sb.ToString();
        }

        public static bool TryParseAirdropPacket(
            string payload,
            float nowTime,
            out int seq,
            List<SyncedAirdropPlane> planesOut,
            List<SyncedAirdropCrate> cratesOut)
        {
            seq = 0;
            if (string.IsNullOrEmpty(payload) || !payload.StartsWith("AIR|", StringComparison.Ordinal))
            {
                return false;
            }

            int secondPipe = payload.IndexOf('|', 4);
            if (secondPipe < 0)
            {
                return false;
            }

            if (!int.TryParse(payload.Substring(4, secondPipe - 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out seq))
            {
                return false;
            }

            int hashIdx = payload.IndexOf('#', secondPipe + 1);
            if (hashIdx < 0)
            {
                return false;
            }

            planesOut.Clear();
            cratesOut.Clear();

            string planesSeg = payload.Substring(secondPipe + 1, hashIdx - secondPipe - 1);
            if (!string.IsNullOrEmpty(planesSeg))
            {
                string[] entries = planesSeg.Split(';');
                for (int i = 0; i < entries.Length; i++)
                {
                    string[] cols = entries[i].Split(',');
                    if (cols.Length < 7) continue;
                    if (TryParseFloat(cols[0], out float px)
                        && TryParseFloat(cols[1], out float py)
                        && TryParseFloat(cols[2], out float pz)
                        && TryParseFloat(cols[3], out float vx)
                        && TryParseFloat(cols[4], out float vy)
                        && TryParseFloat(cols[5], out float vz))
                    {
                        planesOut.Add(new SyncedAirdropPlane(
                            new Vector3(px, py, pz),
                            new Vector3(vx, vy, vz),
                            cols[6] == "1",
                            nowTime));
                    }
                }
            }

            string cratesSeg = hashIdx + 1 < payload.Length ? payload.Substring(hashIdx + 1) : string.Empty;
            if (!string.IsNullOrEmpty(cratesSeg))
            {
                string[] entries = cratesSeg.Split(';');
                for (int i = 0; i < entries.Length; i++)
                {
                    string[] cols = entries[i].Split(',');
                    if (cols.Length < 4) continue;
                    if (TryParseFloat(cols[0], out float cx)
                        && TryParseFloat(cols[1], out float cy)
                        && TryParseFloat(cols[2], out float cz))
                    {
                        cratesOut.Add(new SyncedAirdropCrate(
                            new Vector3(cx, cy, cz),
                            cols[3] == "1"));
                    }
                }
            }

            return true;
        }

        // ---- S -> C: Server POIs (POI) with safe UTF-8 chunking ----

        public static List<string> SerializeServerWaypointPackets(
            int snapshotId,
            IReadOnlyList<ServerWaypointItem> items)
        {
            List<string> packets = new List<string>(4);
            if (items == null || items.Count == 0)
            {
                packets.Add($"POI|{snapshotId}|1/1|");
                return packets;
            }

            List<string> formattedEntries = new List<string>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                ServerWaypointItem item = items[i];
                if (item == null) continue;
                formattedEntries.Add(string.Concat(
                    SanitizeToken(item.Id, 24), ":",
                    SanitizeToken(item.Name, 32), ":",
                    SanitizeToken(item.Group, 16), ":",
                    SanitizeToken(item.ColorHex, 10), ":",
                    FormatFloat(item.X), ":",
                    FormatFloat(item.Y), ":",
                    FormatFloat(item.Z), ":",
                    item.CanTeleport ? "1" : "0"));
            }

            List<string> chunks = new List<string>(4);
            StringBuilder sb = new StringBuilder(512);
            int curBytes = 0;
            const int maxChunkBodyBytes = SafePacketUtf8ByteLimit - 48;

            for (int i = 0; i < formattedEntries.Count; i++)
            {
                string entry = formattedEntries[i];
                int entryBytes = Encoding.UTF8.GetByteCount(entry) + (sb.Length > 0 ? 1 : 0);
                if (sb.Length > 0 && curBytes + entryBytes > maxChunkBodyBytes)
                {
                    chunks.Add(sb.ToString());
                    sb.Clear();
                    curBytes = 0;
                    entryBytes = Encoding.UTF8.GetByteCount(entry);
                }

                if (sb.Length > 0)
                {
                    sb.Append(';');
                }
                sb.Append(entry);
                curBytes += entryBytes;
            }

            if (sb.Length > 0 || chunks.Count == 0)
            {
                chunks.Add(sb.ToString());
            }

            int total = chunks.Count;
            for (int page = 0; page < total; page++)
            {
                packets.Add($"POI|{snapshotId}|{page + 1}/{total}|{chunks[page]}");
            }

            return packets;
        }

        public static void SendServerWaypoints(
            ITransportConnection connection,
            int snapshotId,
            IReadOnlyList<ServerWaypointItem> items)
        {
            if (connection == null)
            {
                return;
            }

            List<string> packets = SerializeServerWaypointPackets(snapshotId, items);
            for (int i = 0; i < packets.Count; i++)
            {
                SendServerPacket(connection, packets[i], reliable: true);
            }
        }

        public static bool TryParseServerWaypointChunk(
            string payload,
            out int snapshotId,
            out int pageIndex,
            out int totalPages,
            List<ServerWaypointItem> parsedOut)
        {
            snapshotId = 0;
            pageIndex = 0;
            totalPages = 0;
            parsedOut.Clear();

            if (string.IsNullOrEmpty(payload) || !payload.StartsWith("POI|", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = payload.Split('|');
            if (parts.Length < 4)
            {
                return false;
            }

            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out snapshotId))
            {
                return false;
            }

            string[] pageParts = parts[2].Split('/');
            if (pageParts.Length != 2
                || !int.TryParse(pageParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out pageIndex)
                || !int.TryParse(pageParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out totalPages)
                || pageIndex < 1 || totalPages < 1)
            {
                return false;
            }

            string body = parts[3];
            if (string.IsNullOrEmpty(body))
            {
                return true;
            }

            string[] entries = body.Split(';');
            for (int i = 0; i < entries.Length; i++)
            {
                string[] cols = entries[i].Split(':');
                if (cols.Length < 8) continue;
                if (TryParseFloat(cols[4], out float x)
                    && TryParseFloat(cols[5], out float y)
                    && TryParseFloat(cols[6], out float z))
                {
                    parsedOut.Add(new ServerWaypointItem
                    {
                        Id = cols[0],
                        Name = string.IsNullOrEmpty(cols[1]) ? "服务器地标" : cols[1],
                        Group = string.IsNullOrEmpty(cols[2]) ? "poi" : cols[2],
                        ColorHex = string.IsNullOrEmpty(cols[3]) ? "#F2C94C" : cols[3],
                        X = x,
                        Y = y,
                        Z = z,
                        CanTeleport = cols[7] == "1"
                    });
                }
            }

            return true;
        }

        // ---- S -> C: Teleport Receipt (TPR) ----

        public static string SerializeTeleportReceipt(bool ok, string reasonCode, int cooldownSeconds, string label)
        {
            return string.Concat(
                "TPR|",
                ok ? "1" : "0", "|",
                SanitizeToken(reasonCode, 24), "|",
                Mathf.Max(0, cooldownSeconds).ToString(CultureInfo.InvariantCulture), "|",
                SanitizeToken(label, 40));
        }

        public static bool TryParseTeleportReceipt(
            string payload,
            out bool ok,
            out string reasonCode,
            out int cooldownSeconds,
            out string label)
        {
            ok = false;
            reasonCode = string.Empty;
            cooldownSeconds = 0;
            label = string.Empty;

            if (string.IsNullOrEmpty(payload) || !payload.StartsWith("TPR|", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = payload.Split('|');
            if (parts.Length < 5)
            {
                return false;
            }

            ok = parts[1] == "1";
            reasonCode = parts[2];
            cooldownSeconds = ParseInt(parts[3], 0);
            label = parts[4];
            return true;
        }

        public static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(Mathf.Min(raw.Length, maxLen));
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char c = raw[i];
                // Strip delimiters and '<'/'>' (which prevents ControlsSettings.formatPluginHotkeysIntoText collisions)
                if (c == '|' || c == ';' || c == ':' || c == '#' || c == ',' || c == '\r' || c == '\n' || c == '<' || c == '>')
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString().Trim();
        }

        private static string FormatFloat(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
            {
                return "0";
            }
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static bool TryParseFloat(string raw, out float value)
        {
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value)
                && !float.IsInfinity(value))
            {
                return true;
            }

            value = 0f;
            return false;
        }

        private static int ParseInt(string raw, int fallback)
        {
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }
    }

    internal sealed class SimpleMapMailboxText : Text
    {
        public Action<string> OnPacketReceived;

        public override string text
        {
            get => base.text;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    OnPacketReceived?.Invoke(value);
                }
            }
        }
    }

    internal sealed class SimpleMapClientMailbox : IDisposable
    {
        private GameObject rootObject;
        private SimpleMapMailboxText mailboxText;
        private readonly Action<string> onPacketReceived;
        private bool loggedReflectionWarning;

        public SimpleMapClientMailbox(Action<string> onPacketReceived)
        {
            this.onPacketReceived = onPacketReceived;
            EnsureObjectsCreated();
        }

        public void EnsureRegistered()
        {
            EnsureObjectsCreated();
            Dictionary<short, GameObject> dict = SimpleMapProtocol.GetIndexedUIEffects();
            if (dict == null)
            {
                if (!loggedReflectionWarning && Level.isLoaded)
                {
                    loggedReflectionWarning = true;
                    UnturnedLog.warn("[SimpleMap] Could not access EffectManager.indexedUIEffects for server sync.");
                }
                return;
            }

            if (!dict.TryGetValue(SimpleMapProtocol.MailboxEffectKey, out GameObject existing) || existing != rootObject)
            {
                dict[SimpleMapProtocol.MailboxEffectKey] = rootObject;
            }
        }

        public void UnregisterFromCurrentLevel()
        {
            Dictionary<short, GameObject> dict = SimpleMapProtocol.GetIndexedUIEffects();
            if (dict != null
                && dict.TryGetValue(SimpleMapProtocol.MailboxEffectKey, out GameObject existing)
                && existing == rootObject)
            {
                dict.Remove(SimpleMapProtocol.MailboxEffectKey);
            }
        }

        private void EnsureObjectsCreated()
        {
            if (rootObject != null && mailboxText != null)
            {
                return;
            }

            rootObject = new GameObject("SimpleMap_NetMailbox");
            UnityEngine.Object.DontDestroyOnLoad(rootObject);
            rootObject.SetActive(false);

            GameObject child = new GameObject(SimpleMapProtocol.MailboxChildName);
            child.transform.SetParent(rootObject.transform, false);
            mailboxText = child.AddComponent<SimpleMapMailboxText>();
            mailboxText.enabled = false;
            mailboxText.raycastTarget = false;
            mailboxText.OnPacketReceived = HandlePacket;
        }

        private void HandlePacket(string payload)
        {
            try
            {
                onPacketReceived?.Invoke(payload);
            }
            catch (Exception ex)
            {
                UnturnedLog.warn($"[SimpleMap] Error processing server packet: {ex.Message}");
            }
        }

        public void Dispose()
        {
            UnregisterFromCurrentLevel();
            if (mailboxText != null)
            {
                mailboxText.OnPacketReceived = null;
                mailboxText = null;
            }

            if (rootObject != null)
            {
                UnityEngine.Object.Destroy(rootObject);
                rootObject = null;
            }
        }
    }
}
