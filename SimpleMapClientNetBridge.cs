using System;
using System.Collections.Generic;
using System.Text;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Client-side network bridge managing the zero-Harmony EffectManager silent mailbox,
    /// server handshake retries, three-mode runtime state machine, synced airdrops,
    /// synced server POIs, and teleport request / toast receipt handling.
    /// </summary>
    internal sealed class SimpleMapClientNetBridge : IDisposable
    {
        private static readonly float[] HandshakeRetryDelays = { 0.6f, 2.2f, 5.0f };
        private const float HandshakeTimeoutSeconds = 7.2f;
        private const float MailboxWatchdogInterval = 1.5f;

        private readonly SimpleMapClientMailbox mailbox;
        private readonly List<ServerWaypointItem> serverWaypoints = new List<ServerWaypointItem>(16);
        private readonly Dictionary<int, List<ServerWaypointItem>> pendingPoiPages = new Dictionary<int, List<ServerWaypointItem>>();
        private readonly List<SyncedAirdropPlane> syncedPlanes = new List<SyncedAirdropPlane>(4);
        private readonly List<SyncedAirdropCrate> syncedCrates = new List<SyncedAirdropCrate>(8);
        private readonly List<ServerWaypointItem> scratchPoiChunk = new List<ServerWaypointItem>(16);

        private int pendingPoiSnapshotId = -1;
        private int pendingPoiTotalPages;
        private int lastAirdropSeq = -1;

        private float handshakeStartTime;
        private int handshakeAttemptIndex;
        private float nextMailboxWatchdogTime;
        private bool loggedFallbackNotice;

        public event System.Action StateChanged;
        public event System.Action ServerWaypointsChanged;
        public event Action<bool, string, int, string> TeleportReceiptReceived;

        public EMapRuntimeMode RuntimeMode { get; private set; } = EMapRuntimeMode.SingleplayerHost;
        public ServerMapPolicyConfig ReceivedServerPolicy { get; private set; }
        public string ServerScopeId { get; private set; } = string.Empty;
        public IReadOnlyList<ServerWaypointItem> ServerWaypoints => serverWaypoints;
        public IReadOnlyList<SyncedAirdropPlane> SyncedAirdropPlanes => syncedPlanes;
        public IReadOnlyList<SyncedAirdropCrate> SyncedAirdropCrates => syncedCrates;

        public string ActiveToastMessage { get; private set; } = string.Empty;
        public Color ActiveToastColor { get; private set; } = Color.white;
        public float ToastExpireTime { get; private set; }

        public SimpleMapClientNetBridge()
        {
            mailbox = new SimpleMapClientMailbox(OnPacketReceived);
        }

        public void ResetForMenu()
        {
            mailbox.UnregisterFromCurrentLevel();
            RuntimeMode = EMapRuntimeMode.SingleplayerHost;
            ReceivedServerPolicy = null;
            ServerScopeId = string.Empty;
            serverWaypoints.Clear();
            pendingPoiPages.Clear();
            pendingPoiSnapshotId = -1;
            pendingPoiTotalPages = 0;
            syncedPlanes.Clear();
            syncedCrates.Clear();
            lastAirdropSeq = -1;
            handshakeAttemptIndex = 0;
            loggedFallbackNotice = false;
            ClearToast();
        }

        public void BeginLevelSession(ServerMapPolicyConfig localServerPolicy, IReadOnlyList<ServerWaypointItem> localServerPois)
        {
            serverWaypoints.Clear();
            pendingPoiPages.Clear();
            pendingPoiSnapshotId = -1;
            pendingPoiTotalPages = 0;
            syncedPlanes.Clear();
            syncedCrates.Clear();
            lastAirdropSeq = -1;
            loggedFallbackNotice = false;
            ClearToast();

            if (Provider.isServer)
            {
                mailbox.UnregisterFromCurrentLevel();
                ServerScopeId = string.Empty; // Keep singleplayer legacy waypoints_<map>.json path!

                if (localServerPois != null)
                {
                    for (int i = 0; i < localServerPois.Count; i++)
                    {
                        serverWaypoints.Add(localServerPois[i]);
                    }
                }

                if (localServerPolicy != null && localServerPolicy.ApplyPolicyInSingleplayer)
                {
                    ReceivedServerPolicy = localServerPolicy.ResolvePresetRules();
                    RuntimeMode = EMapRuntimeMode.ServerSynced;
                    UnturnedLog.info($"[SimpleMap] Local singleplayer testing server policy preset: {ReceivedServerPolicy.PolicyPreset}.");
                }
                else
                {
                    ReceivedServerPolicy = null;
                    RuntimeMode = EMapRuntimeMode.SingleplayerHost;
                }

                StateChanged?.Invoke();
                ServerWaypointsChanged?.Invoke();
                return;
            }

            // Remote multiplayer client -> start fail-closed in Handshaking until server responds with POL!
            ReceivedServerPolicy = null;
            ServerScopeId = ResolveFallbackRemoteServerScopeId();
            RuntimeMode = EMapRuntimeMode.Handshaking;
            handshakeStartTime = Time.realtimeSinceStartup;
            handshakeAttemptIndex = 0;
            nextMailboxWatchdogTime = 0f;

            mailbox.EnsureRegistered();
            StateChanged?.Invoke();
            ServerWaypointsChanged?.Invoke();
        }

        public void RefreshLocalSingleplayerServerState(ServerMapPolicyConfig localServerPolicy, IReadOnlyList<ServerWaypointItem> localServerPois)
        {
            if (!Provider.isServer)
            {
                return;
            }

            serverWaypoints.Clear();
            if (localServerPois != null)
            {
                for (int i = 0; i < localServerPois.Count; i++)
                {
                    serverWaypoints.Add(localServerPois[i]);
                }
            }

            if (localServerPolicy != null && localServerPolicy.ApplyPolicyInSingleplayer)
            {
                ReceivedServerPolicy = localServerPolicy.ResolvePresetRules();
                RuntimeMode = EMapRuntimeMode.ServerSynced;
            }
            else
            {
                ReceivedServerPolicy = null;
                RuntimeMode = EMapRuntimeMode.SingleplayerHost;
            }

            StateChanged?.Invoke();
            ServerWaypointsChanged?.Invoke();
        }

        public void Tick()
        {
            if (Provider.isServer || !Level.isLoaded || !Provider.isConnected)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;

            // Keep mailbox registered even if another plugin runs EffectManager.destroyAllUI()
            if (now >= nextMailboxWatchdogTime)
            {
                nextMailboxWatchdogTime = now + MailboxWatchdogInterval;
                mailbox.EnsureRegistered();
            }

            if (RuntimeMode == EMapRuntimeMode.Handshaking)
            {
                float elapsed = now - handshakeStartTime;
                if (handshakeAttemptIndex < HandshakeRetryDelays.Length && elapsed >= HandshakeRetryDelays[handshakeAttemptIndex])
                {
                    handshakeAttemptIndex++;
                    mailbox.EnsureRegistered();
                    SimpleMapProtocol.SendClientRequest(SimpleMapProtocol.BuildHelloRequest());
                }
                else if (elapsed >= HandshakeTimeoutSeconds)
                {
                    RuntimeMode = EMapRuntimeMode.VanillaSafeFallback;
                    if (!loggedFallbackNotice)
                    {
                        loggedFallbackNotice = true;
                        UnturnedLog.info("[SimpleMap] No SimpleMap server module detected — silenced all features except World Map fix.");
                    }
                    StateChanged?.Invoke();
                }
            }
        }

        public void SendTeleportRequest(string kind, Vector3 pos, string idOrLabel)
        {
            if (Provider.isServer || RuntimeMode != EMapRuntimeMode.ServerSynced)
            {
                return;
            }

            SimpleMapProtocol.SendClientRequest(SimpleMapProtocol.BuildTeleportRequest(kind, pos, idOrLabel));
        }

        public void ShowToast(string message, Color color, float durationSeconds = 4.0f)
        {
            ActiveToastMessage = message ?? string.Empty;
            ActiveToastColor = color;
            ToastExpireTime = Time.realtimeSinceStartup + Mathf.Max(1f, durationSeconds);
        }

        public void NotifyLocalTeleportReceipt(bool ok, string reasonCode, int cooldownSec, string label)
        {
            string display = FormatTeleportToast(ok, reasonCode, cooldownSec, label);
            ShowToast(display, ok ? new Color(0.45f, 0.94f, 0.56f, 1f) : new Color(0.98f, 0.45f, 0.38f, 1f), 4.0f);
            TeleportReceiptReceived?.Invoke(ok, reasonCode, cooldownSec, label);
        }

        public void ClearToast()
        {
            ActiveToastMessage = string.Empty;
            ToastExpireTime = 0f;
        }

        public bool HasActiveToast()
        {
            return !string.IsNullOrEmpty(ActiveToastMessage) && Time.realtimeSinceStartup < ToastExpireTime;
        }

        private void OnPacketReceived(string payload)
        {
            if (Provider.isServer || string.IsNullOrEmpty(payload))
            {
                return;
            }

            if (payload.StartsWith("POL|", StringComparison.Ordinal))
            {
                if (SimpleMapProtocol.TryParsePolicyPacket(payload, out ServerMapPolicyConfig policy, out string scopeId))
                {
                    ReceivedServerPolicy = policy;
                    if (!string.IsNullOrWhiteSpace(scopeId))
                    {
                        ServerScopeId = scopeId;
                    }

                    bool changedMode = RuntimeMode != EMapRuntimeMode.ServerSynced;
                    RuntimeMode = EMapRuntimeMode.ServerSynced;
                    UnturnedLog.info(
                        $"[SimpleMap] Synced server policy (Enabled={policy.Enabled}, Preset={policy.PolicyPreset}, Scope={ServerScopeId}).");
                    if (changedMode || true)
                    {
                        StateChanged?.Invoke();
                    }
                }
                return;
            }

            if (payload.StartsWith("AIR|", StringComparison.Ordinal))
            {
                List<SyncedAirdropPlane> tmpPlanes = new List<SyncedAirdropPlane>(4);
                List<SyncedAirdropCrate> tmpCrates = new List<SyncedAirdropCrate>(8);
                if (SimpleMapProtocol.TryParseAirdropPacket(payload, Time.realtimeSinceStartup, out int seq, tmpPlanes, tmpCrates))
                {
                    if (seq >= lastAirdropSeq || (lastAirdropSeq - seq) > 1000)
                    {
                        lastAirdropSeq = seq;
                        syncedPlanes.Clear();
                        syncedPlanes.AddRange(tmpPlanes);
                        syncedCrates.Clear();
                        syncedCrates.AddRange(tmpCrates);
                    }
                }
                return;
            }

            if (payload.StartsWith("POI|", StringComparison.Ordinal))
            {
                if (SimpleMapProtocol.TryParseServerWaypointChunk(payload, out int snapId, out int pageIdx, out int totalPages, scratchPoiChunk))
                {
                    if (snapId != pendingPoiSnapshotId)
                    {
                        pendingPoiSnapshotId = snapId;
                        pendingPoiTotalPages = totalPages;
                        pendingPoiPages.Clear();
                    }

                    pendingPoiPages[pageIdx] = new List<ServerWaypointItem>(scratchPoiChunk);
                    if (pendingPoiPages.Count >= pendingPoiTotalPages)
                    {
                        serverWaypoints.Clear();
                        for (int p = 1; p <= pendingPoiTotalPages; p++)
                        {
                            if (pendingPoiPages.TryGetValue(p, out List<ServerWaypointItem> list))
                            {
                                serverWaypoints.AddRange(list);
                            }
                        }
                        pendingPoiPages.Clear();
                        ServerWaypointsChanged?.Invoke();
                    }
                }
                return;
            }

            if (payload.StartsWith("TPR|", StringComparison.Ordinal))
            {
                if (SimpleMapProtocol.TryParseTeleportReceipt(payload, out bool ok, out string reasonCode, out int cooldownSec, out string label))
                {
                    string display = FormatTeleportToast(ok, reasonCode, cooldownSec, label);
                    ShowToast(display, ok ? new Color(0.45f, 0.94f, 0.56f, 1f) : new Color(0.98f, 0.45f, 0.38f, 1f), 4.0f);
                    TeleportReceiptReceived?.Invoke(ok, reasonCode, cooldownSec, label);
                }
            }
        }

        internal static string FormatTeleportToast(bool ok, string reasonCode, int cooldownSec, string label)
        {
            string target = string.IsNullOrEmpty(label) ? "目标点" : label;
            if (ok)
            {
                return cooldownSec > 0
                    ? $"已传送至「{target}」（下次冷却 {cooldownSec}s）"
                    : $"已传送至「{target}」";
            }

            switch (reasonCode)
            {
                case "COOLDOWN":
                    return $"传送冷却中，剩余 {cooldownSec} 秒";
                case "COMBAT":
                    return $"战斗保护中，{cooldownSec} 秒后可传送";
                case "DEAD":
                    return "死亡状态下无法传送";
                case "IN_VEHICLE":
                    return "请先离开载具再传送";
                case "OUT_OF_BOUNDS":
                    return "目标坐标超出地图范围，拒绝传送";
                case "POI_NOT_FOUND":
                    return "服务器地标不存在或已移除";
                case "INVALID":
                    return "传送坐标无效";
                default:
                    return "服主策略已限制此传送操作";
            }
        }

        private static string ResolveFallbackRemoteServerScopeId()
        {
            SteamServerAdvertisement adv = Provider.CurrentServerAdvertisement;
            if (adv != null && adv.ip != 0)
            {
                return $"srv_{adv.ip}_{adv.queryPort}";
            }

            if (Provider.server.m_SteamID != 0)
            {
                return $"srv_{Provider.server.m_SteamID}";
            }

            if (!string.IsNullOrWhiteSpace(Provider.serverName))
            {
                StringBuilder sb = new StringBuilder(24);
                for (int i = 0; i < Provider.serverName.Length && sb.Length < 24; i++)
                {
                    char c = Provider.serverName[i];
                    sb.Append(char.IsLetterOrDigit(c) ? c : '_');
                }
                return "srv_" + sb.ToString().Trim('_');
            }

            return "srv_remote";
        }

        public void Dispose()
        {
            mailbox?.Dispose();
        }
    }
}
