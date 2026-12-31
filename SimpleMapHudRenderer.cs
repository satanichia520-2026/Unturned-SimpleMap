using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleMap
{
    internal sealed class SimpleMapHudRenderer : IDisposable
    {
        private const int MaxPooledMarkers = 256;
        private const int MaxPooledMaskedFx = 256;
        private const int MaxPooledBeacons = 48;

        private readonly ProceduralTextures textures;
        private readonly Font hudFont;

        private GameObject canvasObject;
        private CanvasGroup minimapCanvasGroup;
        private RectTransform minimapRoot;
        private Image maskImage;
        private RectTransform mapContainer;
        private RawImage outOfBoundsGridImage;
        private RawImage mapRawImage;
        private Image borderNorth;
        private Image borderSouth;
        private Image borderWest;
        private Image borderEast;
        private RectTransform maskedOverlayRoot;
        private Image borderImage;
        private RectTransform markersRoot;
        private RectTransform playerArrowRect;
        private Image playerArrowImage;
        private RectTransform infoPanelRect;
        private Text infoText;

        private readonly Text[] cardinalTexts = new Text[4];
        private readonly string[] cardinalLabels = { "N", "E", "S", "W" };

        private readonly List<Image> markerPool = new List<Image>(64);
        private int activeMarkerCount;

        private readonly List<Image> maskedFxPool = new List<Image>(32);
        private int activeMaskedFxCount;

        private RectTransform beaconsRoot;
        private readonly List<BeaconWidget> beaconPool = new List<BeaconWidget>(16);
        private GameObject toastRoot;
        private Text toastText;

        private float nextInfoTextUpdateTime;
        private string lastDepthTag = string.Empty;
        private int lastMinimapSize = -1;
        private int lastPlayerArrowSize = -1;
        private int lastMinimapMargin = -1;
        private string lastMinimapCorner;
        private bool? lastIsCircle;
        private string lastHudStateKey;
        private string lastToastRendered = string.Empty;

        private Player cachedBeaconPlayer;
        private WaypointStore cachedBeaconWaypoints;
        private EffectiveMapPolicy cachedBeaconPolicy;
        private SimpleMapClientNetBridge cachedBeaconNetBridge;
        private bool beaconsActiveThisFrame;

        private sealed class BeaconWidget
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Dot;
            public Text Label;
            public string LastTitle;
            public int LastDistMeters = int.MinValue;
        }

        public SimpleMapHudRenderer(ProceduralTextures textures)
        {
            this.textures = textures;
            hudFont = ResolveHudFont();
            BuildCanvas();
            Canvas.willRenderCanvases += OnWillRenderCanvases;
        }

        public void RenderFrame(in HudFrameContext ctx)
        {
            Player localPlayer = ctx.LocalPlayer;
            SimpleMapConfig config = ctx.Config;
            EffectiveMapPolicy policy = ctx.Policy;
            SimpleMapClientNetBridge netBridge = ctx.NetBridge;
            MapCoordinateHelper coords = ctx.Coords;
            EntityRadarSampler radar = ctx.Radar;
            AirdropTracker airdrops = ctx.Airdrops;
            WaypointStore waypoints = ctx.Waypoints;
            DepthMapController depthMap = ctx.DepthMap;

            if (canvasObject == null || config == null || policy == null)
            {
                return;
            }

            bool canShowHud = EvaluateHudVisibility(localPlayer, out string hideReason);
            bool showMinimap = canShowHud && policy.MinimapEnabled;
            bool showBeacons = canShowHud && policy.ShowWorldWaypointBeacons;
            bool showToast = localPlayer != null && Level.isLoaded && !Level.isExiting
                && netBridge != null && netBridge.HasActiveToast();

            depthMap?.UpdateDepthView(localPlayer, config, policy, showMinimap);

            string stateKey = !canShowHud
                ? $"Hidden({hideReason},mode={policy.RuntimeMode})"
                : (!showMinimap && !showBeacons)
                    ? $"Hidden(DisabledOrSilenced,mode={policy.RuntimeMode})"
                    : $"Visible(mode={policy.RuntimeMode},minimap={showMinimap},beacons={showBeacons},shape={config.MinimapShape},size={config.MinimapSize})";

            if (!string.Equals(stateKey, lastHudStateKey, StringComparison.Ordinal))
            {
                lastHudStateKey = stateKey;
                UnturnedLog.info($"[SimpleMap] HUD -> {stateKey}");
            }

            if (!showMinimap && !showBeacons && !showToast)
            {
                beaconsActiveThisFrame = false;
                cachedBeaconPlayer = null;
                cachedBeaconWaypoints = null;
                cachedBeaconPolicy = null;
                cachedBeaconNetBridge = null;
                if (canvasObject.activeSelf)
                {
                    canvasObject.SetActive(false);
                }
                return;
            }

            if (!canvasObject.activeSelf)
            {
                canvasObject.SetActive(true);
            }

            if (minimapRoot.gameObject.activeSelf != showMinimap)
            {
                minimapRoot.gameObject.SetActive(showMinimap);
            }

            if (beaconsRoot.gameObject.activeSelf != showBeacons)
            {
                beaconsRoot.gameObject.SetActive(showBeacons);
            }

            if (toastRoot != null)
            {
                if (toastRoot.activeSelf != showToast)
                {
                    toastRoot.SetActive(showToast);
                }

                if (showToast && toastText != null)
                {
                    if (!string.Equals(lastToastRendered, netBridge.ActiveToastMessage, StringComparison.Ordinal))
                    {
                        lastToastRendered = netBridge.ActiveToastMessage;
                        toastText.text = lastToastRendered;
                    }
                    toastText.color = netBridge.ActiveToastColor;
                }
            }

            if (showMinimap)
            {
                UpdateMinimap(localPlayer, config, policy, netBridge, coords, radar, airdrops, waypoints, depthMap);
            }

            beaconsActiveThisFrame = showBeacons;
            cachedBeaconPlayer = showBeacons ? localPlayer : null;
            cachedBeaconWaypoints = showBeacons ? waypoints : null;
            cachedBeaconPolicy = showBeacons ? policy : null;
            cachedBeaconNetBridge = showBeacons ? netBridge : null;
            if (showBeacons)
            {
                UpdateWorldBeacons(localPlayer, waypoints, policy, netBridge);
            }
        }

        private void OnWillRenderCanvases()
        {
            // Re-project 3D world beacons right before Canvas renders, after ALL Update() and LateUpdate()
            // camera movement / look / head-bob transforms have finalized, eliminating 1-frame sway & jitter.
            if (!beaconsActiveThisFrame
                || canvasObject == null
                || !canvasObject.activeInHierarchy
                || cachedBeaconPlayer == null
                || cachedBeaconWaypoints == null
                || cachedBeaconPolicy == null)
            {
                return;
            }

            UpdateWorldBeacons(cachedBeaconPlayer, cachedBeaconWaypoints, cachedBeaconPolicy, cachedBeaconNetBridge);
        }

        private static bool EvaluateHudVisibility(Player localPlayer, out string hideReason)
        {
            if (localPlayer == null)
            {
                hideReason = "NoLocalPlayer";
                return false;
            }

            if (!Level.isLoaded || Level.isExiting)
            {
                hideReason = "LevelNotLoaded";
                return false;
            }

            if (!Provider.isConnected)
            {
                hideReason = "NotConnected";
                return false;
            }

            if (LoadingUI.isBlocked)
            {
                hideReason = "LoadingBlocked";
                return false;
            }

            if (localPlayer.life != null && localPlayer.life.isDead)
            {
                hideReason = "PlayerDead";
                return false;
            }

            if (PlayerUI.window == null || !PlayerUI.window.isEnabled)
            {
                hideReason = "PlayerWindowDisabled";
                return false;
            }

            if (PlayerUI.isBlindfolded)
            {
                hideReason = "Blindfolded";
                return false;
            }

            // PlayerDashboardUI.close() intentionally leaves PlayerDashboardInformationUI.active = true
            // to remember the last-opened dashboard tab, so never check PlayerDashboardInformationUI.active alone!
            // PlayerLifeUI.active is Unturned's own authoritative flag for normal in-game HUD visibility
            // (false during Dashboard, Pause, Options/Graphics/Controls/Audio, Death, NPC, Sign, Attachments, etc.).
            if (!PlayerLifeUI.active)
            {
                hideReason = "PlayerLifeUIInactive";
                return false;
            }

            if (PlayerDashboardUI.active)
            {
                hideReason = "DashboardActive";
                return false;
            }

            if (PlayerPauseUI.active)
            {
                hideReason = "PauseActive";
                return false;
            }

            if (PlayerLifeUI.scopeOverlay != null && PlayerLifeUI.scopeOverlay.IsVisible)
            {
                hideReason = "ScopeVisible";
                return false;
            }

            if (PlayerLifeUI.binocularsOverlay != null && PlayerLifeUI.binocularsOverlay.IsVisible)
            {
                hideReason = "BinocularsVisible";
                return false;
            }

            hideReason = null;
            return true;
        }

        private void UpdateMinimap(
            Player localPlayer,
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            SimpleMapClientNetBridge netBridge,
            MapCoordinateHelper coords,
            EntityRadarSampler radar,
            AirdropTracker airdrops,
            WaypointStore waypoints,
            DepthMapController depthMap)
        {
            ApplyMinimapLayoutIfNeeded(config);
            minimapCanvasGroup.alpha = config.MinimapOpacity;

            Vector3 playerPos = localPlayer.transform.position;
            Vector2 playerMapUV = coords.WorldToMapUV(playerPos);
            bool isDepthActive = depthMap != null && depthMap.IsDepthActive && depthMap.ActiveTexture != null;
            bool missingSurfaceMapItem = false;
            float displayYaw = isDepthActive
                ? localPlayer.transform.eulerAngles.y
                : coords.WorldYawToMapYaw(localPlayer.transform.eulerAngles.y);

            float sizePx = config.MinimapSize;
            float zoom = Mathf.Clamp(config.MinimapZoom, 0.5f, 12.0f);
            float overscan = config.MinimapRotateWithPlayer ? 1.45f : 1.0f;
            float rawSize = sizePx * overscan;

            float pxPerUvX = 1f;
            float pxPerUvY = 1f;
            float pxPerMeter = 1f;

            if (isDepthActive)
            {
                SetSurfaceBorderExtrasHidden();

                if (!mapRawImage.enabled)
                {
                    mapRawImage.enabled = true;
                }

                if (mapRawImage.texture != depthMap.ActiveTexture)
                {
                    mapRawImage.texture = depthMap.ActiveTexture;
                }
                mapRawImage.color = Color.white;

                float viewMeters = Mathf.Max(4f, depthMap.ViewSpanMeters);
                float captureSpan = Mathf.Max(1f, depthMap.CaptureSpanMeters);
                float drawMeters = viewMeters * overscan;
                float uSpan = drawMeters / captureSpan;
                float centerU = 0.5f + ((playerPos.x - depthMap.CaptureCenter.x) / captureSpan);
                float centerV = 0.5f + ((playerPos.z - depthMap.CaptureCenter.z) / captureSpan);

                mapRawImage.rectTransform.anchoredPosition = Vector2.zero;
                mapRawImage.rectTransform.sizeDelta = new Vector2(rawSize, rawSize);
                mapRawImage.uvRect = new Rect(
                    centerU - (uSpan * 0.5f),
                    centerV - (uSpan * 0.5f),
                    uSpan,
                    uSpan);

                pxPerMeter = sizePx / viewMeters;
            }
            else
            {
                Texture2D mapTex = ResolvePermittedMinimapTexture(coords, config, policy, out missingSurfaceMapItem);
                if (mapRawImage.texture != mapTex)
                {
                    mapRawImage.texture = mapTex;
                }
                mapRawImage.color = mapTex != null ? Color.white : new Color(0.09f, 0.11f, 0.14f, 0.94f);

                float aspect = Mathf.Clamp(coords.MapAspectRatio, 0.25f, 4.0f);
                float uvSpanV = 1.0f / (zoom * 1.6f);
                float uvSpanU = uvSpanV / aspect;
                pxPerUvX = sizePx / uvSpanU;
                pxPerUvY = sizePx / uvSpanV;

                // Convert top-left map UV (y=0 north, y=1 south) to Unity RawImage bottom-left UV (v=1 north, v=0 south).
                float centerU = playerMapUV.x;
                float centerV = 1.0f - playerMapUV.y;
                float drawSpanU = uvSpanU * overscan;
                float drawSpanV = uvSpanV * overscan;

                float uMin = centerU - (drawSpanU * 0.5f);
                float uMax = centerU + (drawSpanU * 0.5f);
                float vMin = centerV - (drawSpanV * 0.5f);
                float vMax = centerV + (drawSpanV * 0.5f);
                bool hasOutOfBounds = uMin < 0f || uMax > 1f || vMin < 0f || vMax > 1f;

                // World-locked scrolling tactical grid behind the clamped map whenever out-of-bounds area is visible
                // OR when RespectVanilla blocks showing the terrain map without a GPS/Chart item.
                bool showGrid = (config.ShowOutOfBoundsGrid && hasOutOfBounds) || missingSurfaceMapItem;
                if (outOfBoundsGridImage.gameObject.activeSelf != showGrid)
                {
                    outOfBoundsGridImage.gameObject.SetActive(showGrid);
                }

                if (showGrid)
                {
                    outOfBoundsGridImage.rectTransform.sizeDelta = new Vector2(rawSize, rawSize);
                    float gridFreqU = 24f * aspect;
                    const float gridFreqV = 24f;
                    outOfBoundsGridImage.uvRect = new Rect(
                        uMin * gridFreqU,
                        vMin * gridFreqV,
                        drawSpanU * gridFreqU,
                        drawSpanV * gridFreqV);
                }

                // Clamp Map.png/Chart.png strictly to [0,1]x[0,1] to eliminate ugly clamped-edge pixel stretching
                float cu0 = Mathf.Clamp01(uMin);
                float cu1 = Mathf.Clamp01(uMax);
                float cv0 = Mathf.Clamp01(vMin);
                float cv1 = Mathf.Clamp01(vMax);
                float lx0 = (cu0 - centerU) * pxPerUvX;
                float lx1 = (cu1 - centerU) * pxPerUvX;
                float ly0 = (cv0 - centerV) * pxPerUvY;
                float ly1 = (cv1 - centerV) * pxPerUvY;

                bool anyMapVisible = !missingSurfaceMapItem && (cu1 > cu0 + 1e-5f) && (cv1 > cv0 + 1e-5f);
                if (mapRawImage.enabled != anyMapVisible)
                {
                    mapRawImage.enabled = anyMapVisible;
                }

                if (anyMapVisible)
                {
                    mapRawImage.uvRect = new Rect(cu0, cv0, cu1 - cu0, cv1 - cv0);
                    mapRawImage.rectTransform.anchoredPosition = new Vector2((lx0 + lx1) * 0.5f, (ly0 + ly1) * 0.5f);
                    mapRawImage.rectTransform.sizeDelta = new Vector2(lx1 - lx0, ly1 - ly0);
                }

                // Crisp red-amber border lines along the true [0,1] map boundary
                bool showEdgeLines = config.ShowOutOfBoundsGrid && hasOutOfBounds && !missingSurfaceMapItem;
                UpdateSurfaceBorderLine(
                    borderWest,
                    showEdgeLines && uMin <= 0f && uMax >= 0f && cv1 > cv0,
                    (0f - centerU) * pxPerUvX,
                    (ly0 + ly1) * 0.5f,
                    2f,
                    (ly1 - ly0) + 2f);
                UpdateSurfaceBorderLine(
                    borderEast,
                    showEdgeLines && uMin <= 1f && uMax >= 1f && cv1 > cv0,
                    (1f - centerU) * pxPerUvX,
                    (ly0 + ly1) * 0.5f,
                    2f,
                    (ly1 - ly0) + 2f);
                UpdateSurfaceBorderLine(
                    borderSouth,
                    showEdgeLines && vMin <= 0f && vMax >= 0f && cu1 > cu0,
                    (lx0 + lx1) * 0.5f,
                    (0f - centerV) * pxPerUvY,
                    (lx1 - lx0) + 2f,
                    2f);
                UpdateSurfaceBorderLine(
                    borderNorth,
                    showEdgeLines && vMin <= 1f && vMax >= 1f && cu1 > cu0,
                    (lx0 + lx1) * 0.5f,
                    (1f - centerV) * pxPerUvY,
                    (lx1 - lx0) + 2f,
                    2f);
            }

            if (config.MinimapRotateWithPlayer)
            {
                mapContainer.localEulerAngles = new Vector3(0f, 0f, displayYaw);
                playerArrowRect.localEulerAngles = Vector3.zero;
            }
            else
            {
                mapContainer.localEulerAngles = Vector3.zero;
                playerArrowRect.localEulerAngles = new Vector3(0f, 0f, -displayYaw);
            }

            // Update cardinals N/E/S/W
            float cardinalRadius = (sizePx * 0.5f) - 10f;
            for (int i = 0; i < 4; i++)
            {
                Text label = cardinalTexts[i];
                if (label.gameObject.activeSelf != config.ShowCardinals)
                {
                    label.gameObject.SetActive(config.ShowCardinals);
                }

                if (!config.ShowCardinals)
                {
                    continue;
                }

                float baseAngleDeg = i * 90f; // 0=N, 90=E, 180=S, 270=W
                float displayAngleDeg = config.MinimapRotateWithPlayer ? baseAngleDeg - displayYaw : baseAngleDeg;
                float rad = displayAngleDeg * Mathf.Deg2Rad;
                float cx = Mathf.Sin(rad) * cardinalRadius;
                float cy = Mathf.Cos(rad) * cardinalRadius;

                if (!config.IsCircle)
                {
                    // Project onto square perimeter
                    float maxAxis = Mathf.Max(Mathf.Abs(cx), Mathf.Abs(cy));
                    if (maxAxis > 0.001f)
                    {
                        float scale = cardinalRadius / maxAxis;
                        cx *= scale;
                        cy *= scale;
                    }
                }

                label.rectTransform.anchoredPosition = new Vector2(cx, cy);
            }

            // Update markers (radar entities + waypoints + death point + airdrops)
            activeMarkerCount = 0;
            activeMaskedFxCount = 0;
            float maxRadius = (sizePx * 0.5f) - 7f;
            float rotRad = config.MinimapRotateWithPlayer ? (displayYaw * Mathf.Deg2Rad) : 0f;
            float cosRot = Mathf.Cos(rotRad);
            float sinRot = Mathf.Sin(rotRad);

            // 1. Radar entities (with vertical floor layering when depth mode is active)
            IReadOnlyList<RadarEntitySample> samples = radar.MinimapSamples;
            for (int i = 0; i < samples.Count; i++)
            {
                RadarEntitySample sample = samples[i];

                float depthAlphaScale = 1f;
                float depthSizeScale = 1f;
                if (isDepthActive && depthMap.IsLowSlice && config.DepthRadarLayering)
                {
                    float absDy = Mathf.Abs(sample.Position.y - playerPos.y);
                    if (absDy > 16f)
                    {
                        continue;
                    }
                    if (absDy > 4f)
                    {
                        depthAlphaScale = 0.40f;
                        depthSizeScale = 0.80f;
                    }
                }

                if (!TryProjectWorldToMinimap(
                    sample.Position,
                    playerPos,
                    playerMapUV,
                    coords,
                    isDepthActive,
                    pxPerUvX,
                    pxPerUvY,
                    pxPerMeter,
                    config.IsCircle,
                    maxRadius,
                    config.MinimapRotateWithPlayer,
                    cosRot,
                    sinRot,
                    false,
                    out Vector2 localPos))
                {
                    continue;
                }

                bool isPlayer = sample.Kind == RadarEntityKind.RemotePlayer;
                Sprite sprite = isPlayer ? textures.ArrowSprite : textures.DotSprite;
                float markerSize = (isPlayer ? 13f : (sample.Kind == RadarEntityKind.Vehicle ? 8.5f : 7f)) * depthSizeScale;
                float sampleYaw = isDepthActive ? sample.Yaw : coords.WorldYawToMapYaw(sample.Yaw);
                float angleZ = isPlayer
                    ? (config.MinimapRotateWithPlayer ? (displayYaw - sampleYaw) : -sampleYaw)
                    : 0f;

                Color color = EntityRadarSampler.GetEntityColor(sample.Kind);
                color.a *= depthAlphaScale;
                PlaceMarker(localPos, markerSize, sprite, color, angleZ);
            }

            // 2. Personal Waypoints & Server POIs
            if (policy.WaypointsFeatureAllowed)
            {
                IReadOnlyList<WaypointItem> wpList = waypoints.Waypoints;
                for (int i = 0; i < wpList.Count; i++)
                {
                    WaypointItem wp = wpList[i];
                    if (!wp.Visible)
                    {
                        continue;
                    }

                    if (!TryProjectWorldToMinimap(
                        wp.ToWorldPosition(),
                        playerPos,
                        playerMapUV,
                        coords,
                        isDepthActive,
                        pxPerUvX,
                        pxPerUvY,
                        pxPerMeter,
                        config.IsCircle,
                        maxRadius,
                        config.MinimapRotateWithPlayer,
                        cosRot,
                        sinRot,
                        config.ShowWaypointEdgeIndicators,
                        out Vector2 localPos))
                    {
                        continue;
                    }

                    PlaceMarker(localPos, wp.Favorite ? 12f : 10f, textures.DotSprite, WaypointPresets.ParseColor(wp.ColorHex), 0f);
                }

                if (netBridge != null)
                {
                    IReadOnlyList<ServerWaypointItem> pois = netBridge.ServerWaypoints;
                    for (int i = 0; i < pois.Count; i++)
                    {
                        ServerWaypointItem poi = pois[i];
                        if (poi == null) continue;

                        if (!TryProjectWorldToMinimap(
                            poi.ToWorldPosition(),
                            playerPos,
                            playerMapUV,
                            coords,
                            isDepthActive,
                            pxPerUvX,
                            pxPerUvY,
                            pxPerMeter,
                            config.IsCircle,
                            maxRadius,
                            config.MinimapRotateWithPlayer,
                            cosRot,
                            sinRot,
                            config.ShowWaypointEdgeIndicators,
                            out Vector2 localPos))
                        {
                            continue;
                        }

                        PlaceMarker(localPos, 12.5f, textures.DotSprite, WaypointPresets.ParseColor(poi.ColorHex), 0f);
                    }
                }
            }

            // 3. Death Point
            DeathPointData dp = waypoints.DeathPoint;
            if (policy.DeathPointAllowed && dp != null && dp.HasDeathPoint && dp.Visible)
            {
                if (TryProjectWorldToMinimap(
                    dp.ToWorldPosition(),
                    playerPos,
                    playerMapUV,
                    coords,
                    isDepthActive,
                    pxPerUvX,
                    pxPerUvY,
                    pxPerMeter,
                    config.IsCircle,
                    maxRadius,
                    config.MinimapRotateWithPlayer,
                    cosRot,
                    sinRot,
                    config.ShowWaypointEdgeIndicators,
                    out Vector2 localPos))
                {
                    PlaceMarker(localPos, 13f, textures.DeathCrossSprite, new Color(0.95f, 0.28f, 0.28f, 1f), 0f);
                }
            }

            // 4. Airdrop flight paths, live dropships, and pulsing airdrop crates
            if (policy.ShowAirdrops && airdrops != null)
            {
                RenderMinimapAirdrops(
                    airdrops,
                    coords,
                    playerPos,
                    playerMapUV,
                    displayYaw,
                    isDepthActive,
                    isDepthActive ? depthMap.ViewSpanMeters : 0f,
                    sizePx,
                    pxPerUvX,
                    pxPerUvY,
                    pxPerMeter,
                    config.IsCircle,
                    maxRadius,
                    config.MinimapRotateWithPlayer,
                    cosRot,
                    sinRot);
            }

            // Hide unused pooled markers & masked effects
            for (int i = activeMarkerCount; i < markerPool.Count; i++)
            {
                if (markerPool[i].gameObject.activeSelf)
                {
                    markerPool[i].gameObject.SetActive(false);
                }
            }

            for (int i = activeMaskedFxCount; i < maskedFxPool.Count; i++)
            {
                if (maskedFxPool[i].gameObject.activeSelf)
                {
                    maskedFxPool[i].gameObject.SetActive(false);
                }
            }

            // Keep player arrow on top
            playerArrowRect.SetAsLastSibling();

            // Info readout (throttled to 4 Hz, or instant on depth mode/engine switch)
            string depthTag = isDepthActive
                ? (depthMap.IsUsingSonar ? "[纵深·声呐]" : "[纵深·相机]")
                : (missingSurfaceMapItem ? "[需海图/GPS]" : string.Empty);
            bool showInfo = config.ShowCoordinates || config.ShowLocationName || isDepthActive || missingSurfaceMapItem;
            if (infoPanelRect.gameObject.activeSelf != showInfo)
            {
                infoPanelRect.gameObject.SetActive(showInfo);
            }

            bool depthTagChanged = !string.Equals(depthTag, lastDepthTag, StringComparison.Ordinal);
            if (showInfo && (depthTagChanged || Time.realtimeSinceStartup >= nextInfoTextUpdateTime))
            {
                lastDepthTag = depthTag;
                nextInfoTextUpdateTime = Time.realtimeSinceStartup + 0.25f;
                string loc = config.ShowLocationName ? coords.GetNearestLocationName(playerPos) : string.Empty;
                string headerLine;
                if (!string.IsNullOrEmpty(loc) && !string.IsNullOrEmpty(depthTag))
                {
                    headerLine = $"{loc} {depthTag}";
                }
                else if (!string.IsNullOrEmpty(depthTag))
                {
                    headerLine = depthTag;
                }
                else
                {
                    headerLine = loc;
                }

                if (config.ShowCoordinates && !string.IsNullOrEmpty(headerLine))
                {
                    infoText.text = $"{headerLine}\nX:{Mathf.RoundToInt(playerPos.x)}  Z:{Mathf.RoundToInt(playerPos.z)}  Y:{Mathf.RoundToInt(playerPos.y)}";
                }
                else if (config.ShowCoordinates)
                {
                    infoText.text = $"X:{Mathf.RoundToInt(playerPos.x)}  Z:{Mathf.RoundToInt(playerPos.z)}  Y:{Mathf.RoundToInt(playerPos.y)}";
                }
                else
                {
                    infoText.text = headerLine;
                }
            }
        }

        private void SetSurfaceBorderExtrasHidden()
        {
            if (outOfBoundsGridImage.gameObject.activeSelf) outOfBoundsGridImage.gameObject.SetActive(false);
            if (borderNorth.gameObject.activeSelf) borderNorth.gameObject.SetActive(false);
            if (borderSouth.gameObject.activeSelf) borderSouth.gameObject.SetActive(false);
            if (borderWest.gameObject.activeSelf) borderWest.gameObject.SetActive(false);
            if (borderEast.gameObject.activeSelf) borderEast.gameObject.SetActive(false);
        }

        private static void UpdateSurfaceBorderLine(Image img, bool visible, float x, float y, float width, float height)
        {
            if (img.gameObject.activeSelf != visible)
            {
                img.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            RectTransform rt = img.rectTransform;
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(Mathf.Max(1f, width), Mathf.Max(1f, height));
        }

        private static Texture2D ResolvePermittedMinimapTexture(
            MapCoordinateHelper coords,
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            out bool missingMapItem)
        {
            missingMapItem = false;
            bool allowSat = policy.MinimapHasSatellitePermission;
            bool allowChart = policy.MinimapHasChartPermission;

            if (!allowSat && !allowChart)
            {
                missingMapItem = true;
                return null;
            }

            if (config.MinimapUseSatellite)
            {
                if (allowSat && coords.SatelliteTexture != null) return coords.SatelliteTexture;
                if (allowChart && coords.ChartTexture != null) return coords.ChartTexture;
            }
            else
            {
                if (allowChart && coords.ChartTexture != null) return coords.ChartTexture;
                if (allowSat && coords.SatelliteTexture != null) return coords.SatelliteTexture;
            }

            return null;
        }

        private void UpdateWorldBeacons(
            Player localPlayer,
            WaypointStore waypoints,
            EffectiveMapPolicy policy,
            SimpleMapClientNetBridge netBridge)
        {
            Camera cam = MainCamera.instance;
            if (cam == null)
            {
                HideBeaconsFrom(0);
                return;
            }

            Vector3 playerPos = localPlayer.transform.position;
            int used = 0;

            if (policy.WaypointsFeatureAllowed)
            {
                IReadOnlyList<WaypointItem> list = waypoints.Waypoints;
                for (int i = 0; i < list.Count && used < MaxPooledBeacons; i++)
                {
                    WaypointItem wp = list[i];
                    if (!wp.Visible)
                    {
                        continue;
                    }

                    Vector3 target = wp.ToWorldPosition();
                    target.y += 1.8f;
                    if (TryPlaceBeacon(cam, playerPos, target, wp.Name, WaypointPresets.ParseColor(wp.ColorHex), textures.DotSprite, used))
                    {
                        used++;
                    }
                }

                if (netBridge != null)
                {
                    IReadOnlyList<ServerWaypointItem> pois = netBridge.ServerWaypoints;
                    for (int i = 0; i < pois.Count && used < MaxPooledBeacons; i++)
                    {
                        ServerWaypointItem poi = pois[i];
                        if (poi == null) continue;
                        Vector3 target = poi.ToWorldPosition();
                        target.y += 2.0f;
                        if (TryPlaceBeacon(cam, playerPos, target, $"[地标] {poi.Name}", WaypointPresets.ParseColor(poi.ColorHex), textures.DotSprite, used))
                        {
                            used++;
                        }
                    }
                }
            }

            DeathPointData dp = waypoints.DeathPoint;
            if (policy.DeathPointAllowed && dp != null && dp.HasDeathPoint && dp.Visible && used < MaxPooledBeacons)
            {
                Vector3 target = dp.ToWorldPosition();
                target.y += 1.8f;
                if (TryPlaceBeacon(cam, playerPos, target, "死亡点", new Color(0.95f, 0.28f, 0.28f, 1f), textures.DeathCrossSprite, used))
                {
                    used++;
                }
            }

            HideBeaconsFrom(used);
        }

        private bool TryPlaceBeacon(
            Camera cam,
            Vector3 playerPos,
            Vector3 worldTarget,
            string title,
            Color color,
            Sprite sprite,
            int poolIndex)
        {
            Vector3 viewportPos = cam.WorldToViewportPoint(worldTarget);
            if (viewportPos.z <= 0.5f)
            {
                return false;
            }

            float screenX = viewportPos.x * Screen.width;
            float screenY = viewportPos.y * Screen.height;
            if (screenX < -80f || screenX > Screen.width + 80f || screenY < -40f || screenY > Screen.height + 40f)
            {
                return false;
            }

            BeaconWidget widget = GetOrCreateBeacon(poolIndex);
            if (!widget.Root.activeSelf)
            {
                widget.Root.SetActive(true);
            }

            int roundedDist = Mathf.RoundToInt(Vector3.Distance(playerPos, worldTarget));
            widget.Rect.anchoredPosition = new Vector2(screenX, screenY);
            if (widget.Dot.sprite != sprite)
            {
                widget.Dot.sprite = sprite;
            }
            if (widget.Dot.color != color)
            {
                widget.Dot.color = color;
            }
            if (widget.LastDistMeters != roundedDist || !string.Equals(widget.LastTitle, title, StringComparison.Ordinal))
            {
                widget.LastDistMeters = roundedDist;
                widget.LastTitle = title;
                widget.Label.text = $"{title} ({roundedDist}m)";
            }
            if (widget.Label.color != color)
            {
                widget.Label.color = color;
            }
            return true;
        }

        private void HideBeaconsFrom(int startIndex)
        {
            for (int i = startIndex; i < beaconPool.Count; i++)
            {
                if (beaconPool[i].Root.activeSelf)
                {
                    beaconPool[i].Root.SetActive(false);
                }
            }
        }

        private static bool TryProjectWorldToMinimap(
            Vector3 targetWorld,
            Vector3 playerPos,
            Vector2 playerUv,
            MapCoordinateHelper coords,
            bool isDepthActive,
            float pxPerUvX,
            float pxPerUvY,
            float pxPerMeter,
            bool isCircle,
            float maxRadius,
            bool rotateWithPlayer,
            float cosRot,
            float sinRot,
            bool clampToEdge,
            out Vector2 localPos)
        {
            Vector2 unclamped = ProjectWorldUnclamped(
                targetWorld,
                playerPos,
                playerUv,
                coords,
                isDepthActive,
                pxPerUvX,
                pxPerUvY,
                pxPerMeter,
                rotateWithPlayer,
                cosRot,
                sinRot);

            return TryClampToMinimap(unclamped.x, unclamped.y, isCircle, maxRadius, clampToEdge, out localPos);
        }

        private static Vector2 ProjectWorldUnclamped(
            Vector3 targetWorld,
            Vector3 playerPos,
            Vector2 playerUv,
            MapCoordinateHelper coords,
            bool isDepthActive,
            float pxPerUvX,
            float pxPerUvY,
            float pxPerMeter,
            bool rotateWithPlayer,
            float cosRot,
            float sinRot)
        {
            float dx;
            float dy;
            if (isDepthActive)
            {
                dx = (targetWorld.x - playerPos.x) * pxPerMeter;
                dy = (targetWorld.z - playerPos.z) * pxPerMeter;
            }
            else
            {
                Vector2 targetUv = coords.WorldToMapUV(targetWorld);
                dx = (targetUv.x - playerUv.x) * pxPerUvX;
                dy = (playerUv.y - targetUv.y) * pxPerUvY;
            }

            if (rotateWithPlayer)
            {
                float rx = (dx * cosRot) - (dy * sinRot);
                float ry = (dx * sinRot) + (dy * cosRot);
                dx = rx;
                dy = ry;
            }

            return new Vector2(dx, dy);
        }

        private static bool TryClampToMinimap(
            float dx,
            float dy,
            bool isCircle,
            float maxRadius,
            bool clampToEdge,
            out Vector2 localPos)
        {
            if (isCircle)
            {
                float distSq = (dx * dx) + (dy * dy);
                float maxSq = maxRadius * maxRadius;
                if (distSq > maxSq)
                {
                    if (!clampToEdge)
                    {
                        localPos = Vector2.zero;
                        return false;
                    }

                    float inv = maxRadius / Mathf.Sqrt(distSq);
                    dx *= inv;
                    dy *= inv;
                }
            }
            else
            {
                if (Mathf.Abs(dx) > maxRadius || Mathf.Abs(dy) > maxRadius)
                {
                    if (!clampToEdge)
                    {
                        localPos = Vector2.zero;
                        return false;
                    }

                    float maxAxis = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                    float inv = maxRadius / maxAxis;
                    dx *= inv;
                    dy *= inv;
                }
            }

            localPos = new Vector2(dx, dy);
            return true;
        }

        private void RenderMinimapAirdrops(
            AirdropTracker airdrops,
            MapCoordinateHelper coords,
            Vector3 playerPos,
            Vector2 playerUv,
            float displayYaw,
            bool isDepthActive,
            float depthViewMeters,
            float sizePx,
            float pxPerUvX,
            float pxPerUvY,
            float pxPerMeter,
            bool isCircle,
            float maxRadius,
            bool rotateWithPlayer,
            float cosRot,
            float sinRot)
        {
            float clipBound = (sizePx * 0.5f) + 28f;

            // A. Dropped / landed airdrop crates + dual radiating signal waves first (so dashes can never starve pulse waves)
            IReadOnlyList<AirdropCrateSample> crates = airdrops.ActiveCrates;
            float time = Time.realtimeSinceStartup;
            for (int c = 0; c < crates.Count; c++)
            {
                AirdropCrateSample crate = crates[c];

                // Radiating signal waves (rendered inside minimap mask so waves clip smoothly to circle/square)
                Vector2 unclampedLocal = ProjectWorldUnclamped(
                    crate.Position,
                    playerPos,
                    playerUv,
                    coords,
                    isDepthActive,
                    pxPerUvX,
                    pxPerUvY,
                    pxPerMeter,
                    rotateWithPlayer,
                    cosRot,
                    sinRot);
                bool insideView = Mathf.Abs(unclampedLocal.x) <= clipBound && Mathf.Abs(unclampedLocal.y) <= clipBound;
                if (insideView)
                {
                    for (int wave = 0; wave < 2; wave++)
                    {
                        float phase = ((time * 0.65f) + (wave * 0.5f)) % 1f;
                        float eased = 1f - ((1f - phase) * (1f - phase));
                        float ringSize = Mathf.Lerp(16f, 66f, eased);
                        float ringAlpha = Mathf.Sin(phase * Mathf.PI) * (1f - phase) * 1.45f;
                        Color ringColor = new Color(1.0f, 0.74f, 0.22f, Mathf.Clamp01(ringAlpha));
                        PlaceMaskedFx(unclampedLocal, new Vector2(ringSize, ringSize), textures.PulseRingSprite, ringColor, 0f);
                    }
                }

                // Crate icon (clamped to rim when out of minimap range so player always sees drop direction)
                if (TryClampToMinimap(unclampedLocal.x, unclampedLocal.y, isCircle, maxRadius, clampToEdge: true, out Vector2 crateLocal))
                {
                    Color crateColor = crate.IsFalling
                        ? new Color(1.0f, 0.86f, 0.42f, 1f)
                        : new Color(1.0f, 0.75f, 0.24f, 1f);
                    PlaceMarker(crateLocal, 20f, textures.AirdropCrateSprite, crateColor, 0f);
                }
            }

            // B. Dropship flight paths (inside minimap mask) & live plane icons
            IReadOnlyList<AirdropPlaneSample> planes = airdrops.ActivePlanes;
            for (int p = 0; p < planes.Count; p++)
            {
                AirdropPlaneSample plane = planes[p];
                if (plane.HasFlightPath)
                {
                    Vector2 startLocal;
                    Vector2 endLocal;
                    float planeProgress;

                    if (isDepthActive)
                    {
                        Vector2 velXZ = new Vector2(plane.Velocity.x, plane.Velocity.z);
                        float velLen = velXZ.magnitude;
                        if (velLen > 0.01f)
                        {
                            Vector2 dirXZ = velXZ / velLen;
                            Vector2 relPlayer = new Vector2(playerPos.x - plane.Position.x, playerPos.z - plane.Position.z);
                            float closestT = Vector2.Dot(relPlayer, dirXZ);
                            float halfSeg = Mathf.Max(40f, depthViewMeters * 1.3f);
                            float tStart = closestT - halfSeg;
                            float tEnd = closestT + halfSeg;
                            Vector3 startWorld = new Vector3(plane.Position.x + (dirXZ.x * tStart), 0f, plane.Position.z + (dirXZ.y * tStart));
                            Vector3 endWorld = new Vector3(plane.Position.x + (dirXZ.x * tEnd), 0f, plane.Position.z + (dirXZ.y * tEnd));
                            startLocal = ProjectWorldUnclamped(startWorld, playerPos, playerUv, coords, true, pxPerUvX, pxPerUvY, pxPerMeter, rotateWithPlayer, cosRot, sinRot);
                            endLocal = ProjectWorldUnclamped(endWorld, playerPos, playerUv, coords, true, pxPerUvX, pxPerUvY, pxPerMeter, rotateWithPlayer, cosRot, sinRot);
                            planeProgress = (0f - tStart) / (tEnd - tStart);
                        }
                        else
                        {
                            startLocal = Vector2.zero;
                            endLocal = Vector2.zero;
                            planeProgress = 0f;
                        }
                    }
                    else
                    {
                        startLocal = ProjectUvUnclamped(plane.PathStartUV, playerUv, pxPerUvX, pxPerUvY, rotateWithPlayer, cosRot, sinRot);
                        endLocal = ProjectUvUnclamped(plane.PathEndUV, playerUv, pxPerUvX, pxPerUvY, rotateWithPlayer, cosRot, sinRot);
                        planeProgress = plane.PathPlaneProgress;
                    }

                    Vector2 segDelta = endLocal - startLocal;
                    float segLen = segDelta.magnitude;
                    if (segLen > 4f)
                    {
                        float dashAngleZ = -Mathf.Atan2(segDelta.x, segDelta.y) * Mathf.Rad2Deg;
                        const float dashSpacing = 14f;
                        int steps = Mathf.Min(200, Mathf.Max(2, Mathf.FloorToInt(segLen / dashSpacing)));
                        for (int s = 0; s <= steps; s++)
                        {
                            float t = (float)s / steps;
                            Vector2 pt = Vector2.Lerp(startLocal, endLocal, t);
                            if (Mathf.Abs(pt.x) > clipBound || Mathf.Abs(pt.y) > clipBound)
                            {
                                continue;
                            }

                            bool isAhead = t >= planeProgress;
                            Color dashColor = isAhead
                                ? new Color(1.0f, 0.88f, 0.48f, 0.82f)
                                : new Color(1.0f, 0.88f, 0.48f, 0.32f);
                            PlaceMaskedFx(pt, new Vector2(3.5f, 8.5f), textures.DashLineSprite, dashColor, dashAngleZ);
                        }
                    }
                }

                // Live plane icon (clamped on rim while crossing or approaching the map)
                if (TryProjectWorldToMinimap(
                    plane.Position,
                    playerPos,
                    playerUv,
                    coords,
                    isDepthActive,
                    pxPerUvX,
                    pxPerUvY,
                    pxPerMeter,
                    isCircle,
                    maxRadius,
                    rotateWithPlayer,
                    cosRot,
                    sinRot,
                    clampToEdge: true,
                    out Vector2 planeLocal))
                {
                    float planeDisplayYaw = isDepthActive ? plane.WorldYaw : coords.WorldYawToMapYaw(plane.WorldYaw);
                    float planeAngleZ = rotateWithPlayer ? (displayYaw - planeDisplayYaw) : -planeDisplayYaw;
                    PlaceMarker(planeLocal, 24f, textures.PlaneSprite, Color.white, planeAngleZ);
                }
            }
        }

        private static Vector2 ProjectUvUnclamped(
            Vector2 targetUv,
            Vector2 playerUv,
            float pxPerUvX,
            float pxPerUvY,
            bool rotateWithPlayer,
            float cosRot,
            float sinRot)
        {
            float dx = (targetUv.x - playerUv.x) * pxPerUvX;
            float dy = (playerUv.y - targetUv.y) * pxPerUvY;

            if (rotateWithPlayer)
            {
                float rx = (dx * cosRot) - (dy * sinRot);
                float ry = (dx * sinRot) + (dy * cosRot);
                dx = rx;
                dy = ry;
            }

            return new Vector2(dx, dy);
        }

        private void PlaceMaskedFx(Vector2 anchoredPos, Vector2 size, Sprite sprite, Color color, float angleZ)
        {
            if (activeMaskedFxCount >= MaxPooledMaskedFx)
            {
                return;
            }

            Image img = GetOrCreateMaskedFx(activeMaskedFxCount++);
            if (!img.gameObject.activeSelf)
            {
                img.gameObject.SetActive(true);
            }

            img.sprite = sprite;
            img.color = color;
            RectTransform rt = img.rectTransform;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            rt.localEulerAngles = new Vector3(0f, 0f, angleZ);
        }

        private Image GetOrCreateMaskedFx(int index)
        {
            while (maskedFxPool.Count <= index)
            {
                GameObject go = new GameObject("MaskedFx", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(maskedOverlayRoot, false);
                Image img = go.GetComponent<Image>();
                img.raycastTarget = false;
                RectTransform rt = img.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                maskedFxPool.Add(img);
            }

            return maskedFxPool[index];
        }

        private void PlaceMarker(Vector2 anchoredPos, float size, Sprite sprite, Color color, float angleZ)
        {
            if (activeMarkerCount >= MaxPooledMarkers)
            {
                return;
            }

            Image img = GetOrCreateMarker(activeMarkerCount++);
            if (!img.gameObject.activeSelf)
            {
                img.gameObject.SetActive(true);
            }

            img.sprite = sprite;
            img.color = color;
            RectTransform rt = img.rectTransform;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(size, size);
            rt.localEulerAngles = new Vector3(0f, 0f, angleZ);
        }

        private Image GetOrCreateMarker(int index)
        {
            while (markerPool.Count <= index)
            {
                GameObject go = new GameObject("Marker", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(markersRoot, false);
                Image img = go.GetComponent<Image>();
                img.raycastTarget = false;
                RectTransform rt = img.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                markerPool.Add(img);
            }

            return markerPool[index];
        }

        private BeaconWidget GetOrCreateBeacon(int index)
        {
            while (beaconPool.Count <= index)
            {
                GameObject root = new GameObject("WaypointBeacon", typeof(RectTransform));
                root.transform.SetParent(beaconsRoot, false);
                RectTransform rt = root.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(180f, 36f);

                GameObject dotObj = new GameObject("Dot", typeof(RectTransform), typeof(Image));
                dotObj.transform.SetParent(root.transform, false);
                Image dot = dotObj.GetComponent<Image>();
                dot.raycastTarget = false;
                RectTransform dotRt = dot.rectTransform;
                dotRt.anchorMin = new Vector2(0.5f, 0.5f);
                dotRt.anchorMax = new Vector2(0.5f, 0.5f);
                dotRt.anchoredPosition = new Vector2(0f, 6f);
                dotRt.sizeDelta = new Vector2(12f, 12f);

                GameObject textObj = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(Shadow));
                textObj.transform.SetParent(root.transform, false);
                Text label = textObj.GetComponent<Text>();
                label.font = hudFont;
                label.fontSize = 13;
                label.alignment = TextAnchor.MiddleCenter;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                label.raycastTarget = false;
                Shadow shadow = textObj.GetComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
                shadow.effectDistance = new Vector2(1f, -1f);
                RectTransform textRt = label.rectTransform;
                textRt.anchorMin = new Vector2(0.5f, 0.5f);
                textRt.anchorMax = new Vector2(0.5f, 0.5f);
                textRt.anchoredPosition = new Vector2(0f, -11f);
                textRt.sizeDelta = new Vector2(180f, 20f);

                beaconPool.Add(new BeaconWidget
                {
                    Root = root,
                    Rect = rt,
                    Dot = dot,
                    Label = label
                });
            }

            return beaconPool[index];
        }

        private void ApplyMinimapLayoutIfNeeded(SimpleMapConfig config)
        {
            if (lastPlayerArrowSize != config.MinimapPlayerArrowSize)
            {
                lastPlayerArrowSize = config.MinimapPlayerArrowSize;
                float arrowPx = config.MinimapPlayerArrowSize;
                playerArrowRect.sizeDelta = new Vector2(arrowPx, arrowPx);
            }

            bool isCircle = config.IsCircle;
            if (lastMinimapSize == config.MinimapSize
                && lastMinimapMargin == config.MinimapMargin
                && string.Equals(lastMinimapCorner, config.MinimapCorner, StringComparison.OrdinalIgnoreCase)
                && lastIsCircle == isCircle)
            {
                return;
            }

            lastMinimapSize = config.MinimapSize;
            lastMinimapMargin = config.MinimapMargin;
            lastMinimapCorner = config.MinimapCorner;
            lastIsCircle = isCircle;

            float size = config.MinimapSize;
            float margin = config.MinimapMargin;
            minimapRoot.sizeDelta = new Vector2(size, size);

            Vector2 anchor;
            Vector2 pivot;
            Vector2 offset;
            bool infoAbove = false;

            switch (config.MinimapCorner)
            {
                case "TopLeft":
                    anchor = new Vector2(0f, 1f);
                    pivot = new Vector2(0f, 1f);
                    offset = new Vector2(margin, -margin);
                    break;
                case "TopCenter":
                    anchor = new Vector2(0.5f, 1f);
                    pivot = new Vector2(0.5f, 1f);
                    offset = new Vector2(0f, -margin);
                    break;
                case "BottomLeft":
                    anchor = new Vector2(0f, 0f);
                    pivot = new Vector2(0f, 0f);
                    offset = new Vector2(margin, margin);
                    infoAbove = true;
                    break;
                case "BottomCenter":
                    anchor = new Vector2(0.5f, 0f);
                    pivot = new Vector2(0.5f, 0f);
                    offset = new Vector2(0f, margin);
                    infoAbove = true;
                    break;
                case "BottomRight":
                    anchor = new Vector2(1f, 0f);
                    pivot = new Vector2(1f, 0f);
                    offset = new Vector2(-margin, margin);
                    infoAbove = true;
                    break;
                default: // TopRight
                    anchor = new Vector2(1f, 1f);
                    pivot = new Vector2(1f, 1f);
                    offset = new Vector2(-margin, -margin);
                    break;
            }

            minimapRoot.anchorMin = anchor;
            minimapRoot.anchorMax = anchor;
            minimapRoot.pivot = pivot;
            minimapRoot.anchoredPosition = offset;

            maskImage.sprite = isCircle ? textures.CircleMaskSprite : textures.SquareMaskSprite;
            borderImage.sprite = isCircle ? textures.CircleRingSprite : textures.SquareBorderSprite;
            borderImage.color = new Color(0.12f, 0.14f, 0.17f, 0.92f);

            // Place coordinate & location readout cleanly below (or above for bottom anchors)
            infoPanelRect.anchorMin = new Vector2(0.5f, infoAbove ? 1f : 0f);
            infoPanelRect.anchorMax = new Vector2(0.5f, infoAbove ? 1f : 0f);
            infoPanelRect.pivot = new Vector2(0.5f, infoAbove ? 0f : 1f);
            infoPanelRect.anchoredPosition = new Vector2(0f, infoAbove ? 6f : -6f);
            infoPanelRect.sizeDelta = new Vector2(Mathf.Max(size + 28f, 184f), 38f);
        }

        private void BuildCanvas()
        {
            canvasObject = new GameObject("SimpleMapHudCanvas", typeof(Canvas), typeof(CanvasScaler));
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Sit just below UnturnedCanvasSortOrders.Glazier (15) so native tooltips, chat,
            // pause/dashboard panels, and cursor always layer cleanly above the minimap.
            canvas.sortingOrder = 14;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

            // World-space 3D waypoint beacons layer (behind minimap)
            GameObject beaconsObj = new GameObject("BeaconsRoot", typeof(RectTransform));
            beaconsObj.transform.SetParent(canvasObject.transform, false);
            beaconsRoot = beaconsObj.GetComponent<RectTransform>();
            beaconsRoot.anchorMin = Vector2.zero;
            beaconsRoot.anchorMax = Vector2.one;
            beaconsRoot.offsetMin = Vector2.zero;
            beaconsRoot.offsetMax = Vector2.zero;

            // Minimap root
            GameObject rootObj = new GameObject("MinimapRoot", typeof(RectTransform), typeof(CanvasGroup));
            rootObj.transform.SetParent(canvasObject.transform, false);
            minimapRoot = rootObj.GetComponent<RectTransform>();
            minimapCanvasGroup = rootObj.GetComponent<CanvasGroup>();
            minimapCanvasGroup.blocksRaycasts = false;
            minimapCanvasGroup.interactable = false;

            // Circular / square mask container
            GameObject maskObj = new GameObject("Mask", typeof(RectTransform), typeof(Image), typeof(Mask));
            maskObj.transform.SetParent(minimapRoot, false);
            RectTransform maskRt = maskObj.GetComponent<RectTransform>();
            maskRt.anchorMin = Vector2.zero;
            maskRt.anchorMax = Vector2.one;
            maskRt.offsetMin = Vector2.zero;
            maskRt.offsetMax = Vector2.zero;
            maskImage = maskObj.GetComponent<Image>();
            maskImage.sprite = textures.CircleMaskSprite;
            maskImage.color = new Color(0.06f, 0.07f, 0.09f, 0.92f);
            maskImage.raycastTarget = false;
            Mask mask = maskObj.GetComponent<Mask>();
            mask.showMaskGraphic = true;

            // Rotating map container inside mask (holds out-of-bounds grid, clamped map texture, and 4 map-edge border strips)
            GameObject mapContainerObj = new GameObject("MapContainer", typeof(RectTransform));
            mapContainerObj.transform.SetParent(maskObj.transform, false);
            mapContainer = mapContainerObj.GetComponent<RectTransform>();
            mapContainer.anchorMin = new Vector2(0.5f, 0.5f);
            mapContainer.anchorMax = new Vector2(0.5f, 0.5f);
            mapContainer.pivot = new Vector2(0.5f, 0.5f);
            mapContainer.anchoredPosition = Vector2.zero;
            mapContainer.sizeDelta = Vector2.zero;

            // Out-of-bounds world-locked tactical coordinate grid (sits behind clamped MapTexture)
            GameObject gridObj = new GameObject("OutOfBoundsGrid", typeof(RectTransform), typeof(RawImage));
            gridObj.transform.SetParent(mapContainer, false);
            outOfBoundsGridImage = gridObj.GetComponent<RawImage>();
            outOfBoundsGridImage.texture = textures.OutOfBoundsGridTexture;
            outOfBoundsGridImage.color = Color.white;
            outOfBoundsGridImage.raycastTarget = false;
            RectTransform gridRt = outOfBoundsGridImage.rectTransform;
            gridRt.anchorMin = new Vector2(0.5f, 0.5f);
            gridRt.anchorMax = new Vector2(0.5f, 0.5f);
            gridRt.pivot = new Vector2(0.5f, 0.5f);
            gridRt.anchoredPosition = Vector2.zero;
            gridObj.SetActive(false);

            // Map texture RawImage inside rotating mapContainer
            GameObject mapObj = new GameObject("MapTexture", typeof(RectTransform), typeof(RawImage));
            mapObj.transform.SetParent(mapContainer, false);
            mapRawImage = mapObj.GetComponent<RawImage>();
            mapRawImage.raycastTarget = false;
            RectTransform mapRt = mapRawImage.rectTransform;
            mapRt.anchorMin = new Vector2(0.5f, 0.5f);
            mapRt.anchorMax = new Vector2(0.5f, 0.5f);
            mapRt.pivot = new Vector2(0.5f, 0.5f);

            // True [0,1] map-edge border lines (shown only when boundary enters minimap view)
            borderNorth = CreateSurfaceBorderStrip("MapEdge_North", mapContainer);
            borderSouth = CreateSurfaceBorderStrip("MapEdge_South", mapContainer);
            borderWest = CreateSurfaceBorderStrip("MapEdge_West", mapContainer);
            borderEast = CreateSurfaceBorderStrip("MapEdge_East", mapContainer);

            // Masked overlay layer (flight paths & radiating airdrop pulse rings clipped cleanly to circle/square)
            GameObject maskedFxObj = new GameObject("MaskedOverlays", typeof(RectTransform));
            maskedFxObj.transform.SetParent(maskObj.transform, false);
            maskedOverlayRoot = maskedFxObj.GetComponent<RectTransform>();
            maskedOverlayRoot.anchorMin = Vector2.zero;
            maskedOverlayRoot.anchorMax = Vector2.one;
            maskedOverlayRoot.offsetMin = Vector2.zero;
            maskedOverlayRoot.offsetMax = Vector2.zero;

            // Markers root (inside minimapRoot, unmasked so edge indicators sit cleanly on rim)
            GameObject markersObj = new GameObject("Markers", typeof(RectTransform));
            markersObj.transform.SetParent(minimapRoot, false);
            markersRoot = markersObj.GetComponent<RectTransform>();
            markersRoot.anchorMin = Vector2.zero;
            markersRoot.anchorMax = Vector2.one;
            markersRoot.offsetMin = Vector2.zero;
            markersRoot.offsetMax = Vector2.zero;

            // Border frame ring
            GameObject borderObj = new GameObject("Border", typeof(RectTransform), typeof(Image));
            borderObj.transform.SetParent(minimapRoot, false);
            borderImage = borderObj.GetComponent<Image>();
            borderImage.raycastTarget = false;
            RectTransform borderRt = borderImage.rectTransform;
            borderRt.anchorMin = Vector2.zero;
            borderRt.anchorMax = Vector2.one;
            borderRt.offsetMin = Vector2.zero;
            borderRt.offsetMax = Vector2.zero;

            // Cardinal letters N/E/S/W
            for (int i = 0; i < 4; i++)
            {
                GameObject cObj = new GameObject($"Cardinal_{cardinalLabels[i]}", typeof(RectTransform), typeof(Text), typeof(Shadow));
                cObj.transform.SetParent(minimapRoot, false);
                Text cText = cObj.GetComponent<Text>();
                cText.font = hudFont;
                cText.fontSize = 11;
                cText.fontStyle = FontStyle.Bold;
                cText.alignment = TextAnchor.MiddleCenter;
                cText.text = cardinalLabels[i];
                cText.color = i == 0 ? new Color(1f, 0.42f, 0.42f, 1f) : new Color(0.95f, 0.95f, 0.95f, 0.92f);
                cText.raycastTarget = false;
                Shadow shadow = cObj.GetComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
                shadow.effectDistance = new Vector2(1f, -1f);
                RectTransform cRt = cText.rectTransform;
                cRt.anchorMin = new Vector2(0.5f, 0.5f);
                cRt.anchorMax = new Vector2(0.5f, 0.5f);
                cRt.sizeDelta = new Vector2(18f, 18f);
                cardinalTexts[i] = cText;
            }

            // Player directional triangle (center)
            GameObject arrowObj = new GameObject("PlayerArrow", typeof(RectTransform), typeof(Image));
            arrowObj.transform.SetParent(markersRoot, false);
            playerArrowImage = arrowObj.GetComponent<Image>();
            playerArrowImage.sprite = textures.ArrowSprite;
            playerArrowImage.color = Color.white;
            playerArrowImage.raycastTarget = false;
            playerArrowRect = playerArrowImage.rectTransform;
            playerArrowRect.anchorMin = new Vector2(0.5f, 0.5f);
            playerArrowRect.anchorMax = new Vector2(0.5f, 0.5f);
            playerArrowRect.sizeDelta = new Vector2(24f, 24f);
            playerArrowRect.anchoredPosition = Vector2.zero;

            // Coordinate & nearest location readout panel (transparent background + crisp text outline/shadow)
            GameObject infoObj = new GameObject("InfoPanel", typeof(RectTransform));
            infoObj.transform.SetParent(minimapRoot, false);
            infoPanelRect = infoObj.GetComponent<RectTransform>();

            GameObject infoTextObj = new GameObject("InfoText", typeof(RectTransform), typeof(Text), typeof(Outline), typeof(Shadow));
            infoTextObj.transform.SetParent(infoObj.transform, false);
            infoText = infoTextObj.GetComponent<Text>();
            infoText.font = hudFont;
            infoText.fontSize = 13;
            infoText.alignment = TextAnchor.MiddleCenter;
            infoText.horizontalOverflow = HorizontalWrapMode.Overflow;
            infoText.verticalOverflow = VerticalWrapMode.Overflow;
            infoText.color = new Color(0.98f, 0.99f, 1.0f, 1.0f);
            infoText.raycastTarget = false;
            Outline infoOutline = infoTextObj.GetComponent<Outline>();
            infoOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            infoOutline.effectDistance = new Vector2(1f, -1f);
            Shadow infoShadow = infoTextObj.GetComponent<Shadow>();
            infoShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
            infoShadow.effectDistance = new Vector2(1.5f, -1.5f);
            RectTransform infoTextRt = infoText.rectTransform;
            infoTextRt.anchorMin = Vector2.zero;
            infoTextRt.anchorMax = Vector2.one;
            infoTextRt.offsetMin = new Vector2(4f, 2f);
            infoTextRt.offsetMax = new Vector2(-4f, -2f);

            // Lightweight transient toast banner (teleport feedback / server messages)
            toastRoot = new GameObject("SimpleMapToast", typeof(RectTransform), typeof(Image));
            toastRoot.transform.SetParent(canvasObject.transform, false);
            RectTransform toastRt = toastRoot.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 1f);
            toastRt.anchorMax = new Vector2(0.5f, 1f);
            toastRt.pivot = new Vector2(0.5f, 1f);
            toastRt.anchoredPosition = new Vector2(0f, -54f);
            toastRt.sizeDelta = new Vector2(420f, 34f);
            Image toastBg = toastRoot.GetComponent<Image>();
            toastBg.color = new Color(0.06f, 0.08f, 0.11f, 0.82f);
            toastBg.raycastTarget = false;

            GameObject toastTextObj = new GameObject("ToastText", typeof(RectTransform), typeof(Text), typeof(Shadow));
            toastTextObj.transform.SetParent(toastRoot.transform, false);
            toastText = toastTextObj.GetComponent<Text>();
            toastText.font = hudFont;
            toastText.fontSize = 14;
            toastText.alignment = TextAnchor.MiddleCenter;
            toastText.color = Color.white;
            toastText.raycastTarget = false;
            Shadow toastShadow = toastTextObj.GetComponent<Shadow>();
            toastShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
            toastShadow.effectDistance = new Vector2(1f, -1f);
            RectTransform toastTextRt = toastText.rectTransform;
            toastTextRt.anchorMin = Vector2.zero;
            toastTextRt.anchorMax = Vector2.one;
            toastTextRt.offsetMin = new Vector2(10f, 2f);
            toastTextRt.offsetMax = new Vector2(-10f, -2f);
            toastRoot.SetActive(false);

            canvasObject.SetActive(false);
        }

        private Image CreateSurfaceBorderStrip(string name, RectTransform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = textures.SquareMaskSprite;
            img.color = new Color(0.94f, 0.38f, 0.30f, 0.88f);
            img.raycastTarget = false;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            go.SetActive(false);
            return img;
        }

        private static Font ResolveHudFont()
        {
            try
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Arial" }, 14);
                if (osFont != null)
                {
                    return osFont;
                }
            }
            catch
            {
                // Fallback below.
            }

            Font legacy = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (legacy != null)
            {
                return legacy;
            }

            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        public void Dispose()
        {
            Canvas.willRenderCanvases -= OnWillRenderCanvases;
            beaconsActiveThisFrame = false;
            cachedBeaconPlayer = null;
            cachedBeaconWaypoints = null;
            cachedBeaconPolicy = null;
            cachedBeaconNetBridge = null;
            toastRoot = null;
            toastText = null;
            markerPool.Clear();
            maskedFxPool.Clear();
            beaconPool.Clear();
            if (canvasObject != null)
            {
                UnityEngine.Object.Destroy(canvasObject);
                canvasObject = null;
            }
        }
    }
}
