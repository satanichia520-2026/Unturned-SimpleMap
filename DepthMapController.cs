using System;
using SDG.Framework.Devkit;
using SDG.Unturned;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimpleMap
{
    /// <summary>
    /// Coordinates underground/indoor detection and drives the two selectable depth-map renderers
    /// for BOTH the HUD minimap (256x256 Camera / 64x64 Sonar) and the dedicated M-key World Map
    /// Depth View (lazy 512x512 Camera / 128x128 Sonar).
    /// All renderers stay 100% dormant (zero GPU/CPU cost) whenever not actively displayed.
    /// </summary>
    internal sealed class DepthMapController : IDisposable
    {
        private const float DetectIntervalSeconds = 0.20f;
        private const float HysteresisSeconds = 0.35f;

        private const int CeilingRayMask =
            RayMasks.GROUND | RayMasks.GROUND2 | RayMasks.LARGE | RayMasks.MEDIUM | RayMasks.STRUCTURE;

        private static readonly Vector2[] CeilingOffsets =
        {
            new Vector2(0f, 0f),
            new Vector2(1.2f, 0f),
            new Vector2(-1.2f, 0f),
            new Vector2(0f, 1.2f),
            new Vector2(0f, -1.2f)
        };

        // Minimap depth engines (optimized for high-FPS continuous gameplay)
        private readonly DepthSliceCameraRenderer minimapCamera =
            new DepthSliceCameraRenderer("SimpleMapMinimapDepth", 256, stationaryIntervalSeconds: 0.25f);

        private readonly DepthSonarScanner minimapSonar =
            new DepthSonarScanner("SimpleMapMinimapSonarTex", gridSize: 64, rowsPerFrame: 4, initialRowsPerFrame: 8, stationaryHoldSeconds: 0f);

        // World-map depth engines (higher clarity, lazy-allocated only when user switches world map to Depth View)
        private readonly DepthSliceCameraRenderer worldMapCamera =
            new DepthSliceCameraRenderer("SimpleMapWorldDepth", 512, stationaryIntervalSeconds: 0.75f);

        private readonly DepthSonarScanner worldMapSonar =
            new DepthSonarScanner("SimpleMapWorldSonarTex", gridSize: 128, rowsPerFrame: 8, initialRowsPerFrame: 16, stationaryHoldSeconds: 1.0f);

        private float nextDetectTime;
        private bool rawUnderground;
        private float rawStateSinceTime;
        private bool debouncedUnderground;
        private bool hasCeiling;
        private float detectedCeilingY;

        // Minimap state
        public bool IsDepthActive { get; private set; }
        public bool IsUndergroundOrIndoor => debouncedUnderground;
        public bool HasDetectedCeiling => hasCeiling;
        public float DetectedCeilingY => detectedCeilingY;
        public Texture ActiveTexture { get; private set; }
        public Vector3 CaptureCenter { get; private set; }
        public float CaptureSpanMeters { get; private set; } = 120f;
        public float ViewSpanMeters { get; private set; } = 96f;
        public bool IsUsingSonar { get; private set; }
        public bool IsLowSlice { get; private set; }

        // World-map depth view state
        public bool IsWorldDepthActive { get; private set; }
        public Texture WorldActiveTexture { get; private set; }
        public Vector3 WorldCaptureCenter { get; private set; }
        public float WorldCaptureSpanMeters { get; private set; } = 240f;
        public bool WorldIsUsingSonar { get; private set; }
        public float WorldEffectiveSliceY { get; private set; }
        public bool WorldIsLowSlice { get; private set; }

        public void ResetForLevel()
        {
            nextDetectTime = 0f;
            rawUnderground = false;
            rawStateSinceTime = 0f;
            debouncedUnderground = false;
            hasCeiling = false;
            detectedCeilingY = 0f;

            IsDepthActive = false;
            ActiveTexture = null;
            IsWorldDepthActive = false;
            WorldActiveTexture = null;

            minimapCamera.ResetForLevel();
            minimapSonar.ResetForLevel();
            worldMapCamera.ResetForLevel();
            worldMapSonar.ResetForLevel();
        }

        public void UpdateDepthView(Player localPlayer, SimpleMapConfig config, EffectiveMapPolicy policy, bool minimapVisible)
        {
            if (localPlayer == null || config == null || policy == null || !minimapVisible || !Level.isLoaded
                || !policy.DepthMinimapAllowed
                || string.Equals(policy.DepthMinimapMode, "Off", StringComparison.OrdinalIgnoreCase))
            {
                IsDepthActive = false;
                ActiveTexture = null;
                return;
            }

            Vector3 playerPos = localPlayer.transform.position;
            RefreshEnvironmentIfNeeded(playerPos);

            bool alwaysOn = !policy.DepthMinimapUndergroundOnly
                && string.Equals(policy.DepthMinimapMode, "Always", StringComparison.OrdinalIgnoreCase);
            bool shouldActivate = alwaysOn || debouncedUnderground;
            IsDepthActive = shouldActivate;

            if (!shouldActivate)
            {
                ActiveTexture = null;
                return;
            }

            // Honor server-clamped DepthRangeMeters (radius -> diameter = DepthRangeMeters * 2) scaled smoothly by MinimapZoom.
            float configuredDiameter = Mathf.Clamp(policy.DepthRangeMeters, 30, 400) * 2.0f;
            float zoom = Mathf.Clamp(config.MinimapZoom, 0.5f, 12.0f);
            float viewMeters = Mathf.Clamp(configuredDiameter / (0.5f + (zoom * 0.5f)), 20f, configuredDiameter * 1.33f);
            float overscan = config.MinimapRotateWithPlayer ? 1.45f : 1.0f;
            // Extra 1.25x margin around overscan allows smooth 400fps UV panning between throttled captures.
            float captureSpan = viewMeters * overscan * 1.25f;

            float sliceY = ComputeAutoSliceY(playerPos, outdoorHeight: 48f);
            bool isLowSlice = hasCeiling || debouncedUnderground;
            bool useSonar = string.Equals(config.DepthMapEngine, "Sonar", StringComparison.OrdinalIgnoreCase);
            IsUsingSonar = useSonar;
            IsLowSlice = isLowSlice;
            ViewSpanMeters = viewMeters;

            if (useSonar)
            {
                minimapSonar.Tick(playerPos, sliceY, hasCeiling, isLowSlice, captureSpan);
                ActiveTexture = minimapSonar.Texture;
                CaptureCenter = minimapSonar.FrontCenter;
                CaptureSpanMeters = Mathf.Max(1f, minimapSonar.FrontSpanMeters);
            }
            else
            {
                minimapCamera.Tick(playerPos, sliceY, hasCeiling, debouncedUnderground, isLowSlice, captureSpan, policy.DepthCameraFps);
                ActiveTexture = minimapCamera.Texture;
                CaptureCenter = minimapCamera.LastCenter;
                CaptureSpanMeters = Mathf.Max(1f, minimapCamera.LastSpanMeters);
            }
        }

        public void UpdateWorldMapDepthView(
            Player localPlayer,
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            bool worldMapDepthActive,
            bool useManualSlice,
            float manualSliceOffsetMeters)
        {
            if (localPlayer == null || config == null || policy == null || !policy.DepthWorldMapAllowed
                || !worldMapDepthActive || !Level.isLoaded)
            {
                IsWorldDepthActive = false;
                WorldActiveTexture = null;
                return;
            }

            Vector3 playerPos = localPlayer.transform.position;
            RefreshEnvironmentIfNeeded(playerPos);

            float spanMeters = Mathf.Clamp(policy.DepthRangeMeters, 30, 400) * 2.0f;
            float sliceY;
            bool isLowSlice;
            if (useManualSlice)
            {
                float clampedOffset = Mathf.Clamp(manualSliceOffsetMeters, -30f, 80f);
                sliceY = playerPos.y + 3.5f + clampedOffset;
                isLowSlice = (sliceY - playerPos.y) < 18f;
            }
            else
            {
                sliceY = ComputeAutoSliceY(playerPos, outdoorHeight: 65f);
                isLowSlice = hasCeiling || debouncedUnderground;
            }

            bool useSonar = string.Equals(config.DepthMapEngine, "Sonar", StringComparison.OrdinalIgnoreCase);
            IsWorldDepthActive = true;
            WorldIsUsingSonar = useSonar;
            WorldEffectiveSliceY = sliceY;
            WorldIsLowSlice = isLowSlice;

            if (useSonar)
            {
                worldMapSonar.Tick(playerPos, sliceY, hasCeiling, isLowSlice, spanMeters);
                WorldActiveTexture = worldMapSonar.Texture;
                WorldCaptureCenter = worldMapSonar.FrontCenter;
                WorldCaptureSpanMeters = Mathf.Max(1f, worldMapSonar.FrontSpanMeters);
            }
            else
            {
                int worldFps = Mathf.Clamp(Mathf.Min(policy.DepthCameraFps, 6), 4, 10);
                worldMapCamera.Tick(playerPos, sliceY, hasCeiling, debouncedUnderground, isLowSlice, spanMeters, worldFps);
                WorldActiveTexture = worldMapCamera.Texture;
                WorldCaptureCenter = worldMapCamera.LastCenter;
                WorldCaptureSpanMeters = Mathf.Max(1f, worldMapCamera.LastSpanMeters);
            }
        }

        private float ComputeAutoSliceY(Vector3 playerPos, float outdoorHeight)
        {
            if (hasCeiling)
            {
                // Slice just beneath the detected roof/tunnel ceiling so upper floors & surface terrain disappear cleanly.
                return Mathf.Clamp(detectedCeilingY - 0.20f, playerPos.y + 1.65f, playerPos.y + 5.5f);
            }

            if (debouncedUnderground)
            {
                return playerPos.y + 4.2f;
            }

            // Outdoors: clean overhead tactical view
            return playerPos.y + outdoorHeight;
        }

        private void RefreshEnvironmentIfNeeded(Vector3 playerPos)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextDetectTime)
            {
                return;
            }

            nextDetectTime = now + DetectIntervalSeconds;
            SampleEnvironment(playerPos, now);
        }

        private void SampleEnvironment(Vector3 playerPos, float now)
        {
            bool insideWhitelist = false;
            try
            {
                UndergroundWhitelistVolumeManager manager = UndergroundWhitelistVolumeManager.Get();
                insideWhitelist = manager != null && manager.IsPositionInsideAnyVolume(playerPos);
            }
            catch
            {
                // Ignore if volume manager is unavailable during transition.
            }

            int ceilingHits = 0;
            bool centerHit = false;
            float centerCeilingY = playerPos.y + 4.0f;

            for (int i = 0; i < CeilingOffsets.Length; i++)
            {
                Vector3 origin = new Vector3(
                    playerPos.x + CeilingOffsets[i].x,
                    playerPos.y + 1.45f,
                    playerPos.z + CeilingOffsets[i].y);

                if (Physics.Raycast(origin, Vector3.up, out RaycastHit hit, 32f, CeilingRayMask, QueryTriggerInteraction.Ignore))
                {
                    ceilingHits++;
                    if (i == 0)
                    {
                        centerHit = true;
                        centerCeilingY = hit.point.y;
                    }
                }
            }

            hasCeiling = centerHit && ceilingHits >= 3;
            detectedCeilingY = hasCeiling ? centerCeilingY : (playerPos.y + 4.0f);

            bool detectedNow = insideWhitelist || hasCeiling;
            if (detectedNow != rawUnderground)
            {
                rawUnderground = detectedNow;
                rawStateSinceTime = now;
            }
            else if (debouncedUnderground != rawUnderground && (now - rawStateSinceTime) >= HysteresisSeconds)
            {
                debouncedUnderground = rawUnderground;
            }
        }

        public void Dispose()
        {
            minimapCamera.Dispose();
            minimapSonar.Dispose();
            worldMapCamera.Dispose();
            worldMapSonar.Dispose();
        }
    }

    /// <summary>
    /// Approach 1: Throttled Orthographic Y-Slice Camera -> RenderTexture.
    /// Keeps camera.enabled = false and triggers camera.Render() manually at low Hz,
    /// with fog, shadowDistance, MSAA, and HDR disabled for minimal GPU overhead.
    /// </summary>
    internal sealed class DepthSliceCameraRenderer : IDisposable
    {
        private const int UndergroundCullingMask =
            RayMasks.GROUND | RayMasks.GROUND2 | RayMasks.LARGE | RayMasks.MEDIUM | RayMasks.SMALL
            | RayMasks.ENVIRONMENT | RayMasks.STRUCTURE | RayMasks.BARRICADE | RayMasks.WATER | RayMasks.VEHICLE;

        private const int OutdoorCullingMask = UndergroundCullingMask | RayMasks.RESOURCE;

        private readonly string resourcePrefix;
        private readonly int textureResolution;
        private readonly float stationaryIntervalSeconds;

        private GameObject cameraObject;
        private Camera sliceCamera;
        private RenderTexture renderTexture;

        private float nextRenderTime;
        private float lastSliceY;
        private bool lastLowSlice;
        private bool hasRenderedOnce;

        public RenderTexture Texture => renderTexture;
        public Vector3 LastCenter { get; private set; }
        public float LastSpanMeters { get; private set; } = 64f;

        public DepthSliceCameraRenderer(string resourcePrefix, int textureResolution, float stationaryIntervalSeconds)
        {
            this.resourcePrefix = resourcePrefix;
            this.textureResolution = textureResolution;
            this.stationaryIntervalSeconds = stationaryIntervalSeconds;
        }

        public void ResetForLevel()
        {
            hasRenderedOnce = false;
            nextRenderTime = 0f;
            LastCenter = Vector3.zero;
        }

        public void Tick(
            Vector3 playerPos,
            float sliceY,
            bool hasCeiling,
            bool isUnderground,
            bool isLowSlice,
            float captureSpanMeters,
            int targetFps)
        {
            EnsureCameraAndTexture();
            if (sliceCamera == null || renderTexture == null)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            float dx = playerPos.x - LastCenter.x;
            float dz = playerPos.z - LastCenter.z;
            float sqrDistXZ = (dx * dx) + (dz * dz);
            float dySlice = Mathf.Abs(sliceY - lastSliceY);
            float spanDiff = Mathf.Abs(captureSpanMeters - LastSpanMeters);

            // Immediately re-capture if player walked close to pan margin, changed floor/slice, or changed range/zoom.
            float panMarginMeters = captureSpanMeters * 0.08f;
            bool forceNow = !hasRenderedOnce
                || sqrDistXZ > (panMarginMeters * panMarginMeters)
                || dySlice > 0.45f
                || spanDiff > 1.0f
                || isLowSlice != lastLowSlice;

            if (!forceNow && now < nextRenderTime)
            {
                return;
            }

            // Adaptive cadence: configured Hz while moving, slower gentle cadence while standing still
            float clampedHz = Mathf.Clamp(targetFps, 4, 30);
            float interval = sqrDistXZ < 0.02f && dySlice < 0.05f
                ? Mathf.Max(stationaryIntervalSeconds, 1f / clampedHz)
                : (1f / clampedHz);
            nextRenderTime = now + interval;

            RenderSlice(playerPos, sliceY, hasCeiling, isUnderground, isLowSlice, captureSpanMeters);
        }

        private void RenderSlice(
            Vector3 playerPos,
            float sliceY,
            bool hasCeiling,
            bool isUnderground,
            bool isLowSlice,
            float captureSpanMeters)
        {
            sliceCamera.transform.SetPositionAndRotation(
                new Vector3(playerPos.x, sliceY, playerPos.z),
                Quaternion.Euler(90f, 0f, 0f));
            sliceCamera.orthographicSize = captureSpanMeters * 0.5f;
            sliceCamera.nearClipPlane = 0.05f;
            sliceCamera.farClipPlane = isLowSlice ? 48f : 220f;
            sliceCamera.cullingMask = isLowSlice ? UndergroundCullingMask : OutdoorCullingMask;

            // Temporarily disable fog & shadow rendering and lift ambient lighting in dark caves/bunkers,
            // restoring immediately inside finally so the main player camera is completely unaffected.
            // Use shadowDistance = 0f (cheap float uniform) instead of QualitySettings.shadows (which rebuilds cascades).
            bool prevFog = RenderSettings.fog;
            AmbientMode prevAmbientMode = RenderSettings.ambientMode;
            Color prevAmbientLight = RenderSettings.ambientLight;
            Color prevSky = RenderSettings.ambientSkyColor;
            Color prevEquator = RenderSettings.ambientEquatorColor;
            Color prevGround = RenderSettings.ambientGroundColor;
            float prevShadowDistance = QualitySettings.shadowDistance;

            try
            {
                RenderSettings.fog = false;
                QualitySettings.shadowDistance = 0f;

                if (hasCeiling || isUnderground || isLowSlice)
                {
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = new Color(0.62f, 0.66f, 0.72f, 1f);
                }

                sliceCamera.Render();
                LastCenter = playerPos;
                LastSpanMeters = captureSpanMeters;
                lastSliceY = sliceY;
                lastLowSlice = isLowSlice;
                hasRenderedOnce = true;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Depth slice camera render failed.");
            }
            finally
            {
                RenderSettings.fog = prevFog;
                RenderSettings.ambientMode = prevAmbientMode;
                RenderSettings.ambientLight = prevAmbientLight;
                RenderSettings.ambientSkyColor = prevSky;
                RenderSettings.ambientEquatorColor = prevEquator;
                RenderSettings.ambientGroundColor = prevGround;
                QualitySettings.shadowDistance = prevShadowDistance;
            }
        }

        private void EnsureCameraAndTexture()
        {
            if (renderTexture == null)
            {
                renderTexture = new RenderTexture(textureResolution, textureResolution, 16, RenderTextureFormat.ARGB32)
                {
                    name = resourcePrefix + "RT",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                renderTexture.Create();
            }

            if (cameraObject == null)
            {
                cameraObject = new GameObject(resourcePrefix + "Camera");
                UnityEngine.Object.DontDestroyOnLoad(cameraObject);
                sliceCamera = cameraObject.AddComponent<Camera>();
                sliceCamera.enabled = false; // Manual throttled Render() only!
                sliceCamera.orthographic = true;
                sliceCamera.aspect = 1f;
                sliceCamera.clearFlags = CameraClearFlags.SolidColor;
                sliceCamera.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 1f);
                sliceCamera.allowHDR = false;
                sliceCamera.allowMSAA = false;
                sliceCamera.useOcclusionCulling = false;
                sliceCamera.renderingPath = RenderingPath.Forward;
                sliceCamera.targetTexture = renderTexture;
            }
        }

        public void Dispose()
        {
            if (sliceCamera != null)
            {
                sliceCamera.targetTexture = null;
                sliceCamera = null;
            }

            if (cameraObject != null)
            {
                UnityEngine.Object.Destroy(cameraObject);
                cameraObject = null;
            }

            if (renderTexture != null)
            {
                renderTexture.Release();
                UnityEngine.Object.Destroy(renderTexture);
                renderTexture = null;
            }
        }
    }

    /// <summary>
    /// Approach 2: Time-sliced CPU Tactical Raycast Sonar (double-buffered Texture2D).
    /// Sweeps a small fixed row budget per frame so frame time stays minimal with zero GPU second-pass cost,
    /// rendering clean height-shaded walkable floors, solid walls, staircases, water, and crisp wall contours.
    /// </summary>
    internal sealed class DepthSonarScanner : IDisposable
    {
        private const int SonarRayMask =
            RayMasks.GROUND | RayMasks.GROUND2 | RayMasks.LARGE | RayMasks.MEDIUM
            | RayMasks.ENVIRONMENT | RayMasks.STRUCTURE | RayMasks.BARRICADE;

        private readonly string textureName;
        private readonly int gridSize;
        private readonly int rowsPerFrame;
        private readonly int initialRowsPerFrame;
        private readonly float stationaryHoldSeconds;

        private Texture2D frontTexture;
        private Color32[] backPixels;
        private float[] backHeights;

        private int currentRow;
        private bool hasFrontFrame;
        private Vector3 backCenter;
        private float backSpanMeters = 64f;
        private float backSliceY;
        private bool backHasCeiling;
        private bool backIsLowSlice;
        private float backPlayerY;

        private float lastCompleteTime;
        private float lastCompleteSliceY;
        private float lastCompleteSpan;

        public Texture2D Texture => frontTexture;
        public Vector3 FrontCenter { get; private set; }
        public float FrontSpanMeters { get; private set; } = 64f;

        public DepthSonarScanner(
            string textureName,
            int gridSize,
            int rowsPerFrame,
            int initialRowsPerFrame,
            float stationaryHoldSeconds)
        {
            this.textureName = textureName;
            this.gridSize = gridSize;
            this.rowsPerFrame = rowsPerFrame;
            this.initialRowsPerFrame = initialRowsPerFrame;
            this.stationaryHoldSeconds = stationaryHoldSeconds;
        }

        public void ResetForLevel()
        {
            currentRow = 0;
            hasFrontFrame = false;
            lastCompleteTime = 0f;
            FrontCenter = Vector3.zero;
            FrontSpanMeters = 64f;
            if (backPixels != null)
            {
                Color32 clear = new Color32(10, 14, 18, 255);
                for (int i = 0; i < backPixels.Length; i++)
                {
                    backPixels[i] = clear;
                }
                if (frontTexture != null)
                {
                    frontTexture.SetPixels32(backPixels);
                    frontTexture.Apply(false, false);
                }
            }
        }

        public void Tick(Vector3 playerPos, float sliceY, bool hasCeiling, bool isLowSlice, float captureSpanMeters)
        {
            EnsureBuffers();

            float now = Time.realtimeSinceStartup;
            float targetSpan = Mathf.Max(8f, captureSpanMeters);

            // Restart sweep immediately if range/zoom or slice height changed significantly
            if (currentRow > 0 && (Mathf.Abs(targetSpan - backSpanMeters) > 1.5f || Mathf.Abs(sliceY - backSliceY) > 0.45f))
            {
                currentRow = 0;
            }

            if (hasFrontFrame)
            {
                float dxFront = playerPos.x - FrontCenter.x;
                float dzFront = playerPos.z - FrontCenter.z;
                float distSq = (dxFront * dxFront) + (dzFront * dzFront);
                float maxDrift = FrontSpanMeters * 0.45f;
                if (distSq > (maxDrift * maxDrift))
                {
                    hasFrontFrame = false;
                    currentRow = 0;
                }
                else if (currentRow == 0 && stationaryHoldSeconds > 0f)
                {
                    // While reading the World Map stationary, hold completed scan at 0.00ms/frame until something changes.
                    bool changed = distSq > 2.25f
                        || Mathf.Abs(sliceY - lastCompleteSliceY) > 0.45f
                        || Mathf.Abs(targetSpan - lastCompleteSpan) > 1.0f;
                    if (!changed && now < lastCompleteTime + stationaryHoldSeconds)
                    {
                        return;
                    }
                }
            }

            if (currentRow == 0)
            {
                backCenter = playerPos;
                backSpanMeters = targetSpan;
                backSliceY = sliceY;
                backHasCeiling = hasCeiling;
                backIsLowSlice = isLowSlice;
                backPlayerY = playerPos.y;
                if (!hasFrontFrame)
                {
                    FrontCenter = backCenter;
                    FrontSpanMeters = backSpanMeters;
                }
            }

            float halfSpan = backSpanMeters * 0.5f;
            float cellMeters = backSpanMeters / gridSize;
            float rayLength = (backHasCeiling || backIsLowSlice) ? 48f : 200f;
            float seaLevel = SDG.Framework.Water.WaterVolumeManager.worldSeaLevel;

            int rowsBudget = hasFrontFrame ? rowsPerFrame : initialRowsPerFrame;
            int endRow = Mathf.Min(gridSize, currentRow + rowsBudget);
            for (int gz = currentRow; gz < endRow; gz++)
            {
                float wz = backCenter.z - halfSpan + ((gz + 0.5f) * cellMeters);
                int rowOffset = gz * gridSize;

                for (int gx = 0; gx < gridSize; gx++)
                {
                    float wx = backCenter.x - halfSpan + ((gx + 0.5f) * cellMeters);
                    Vector3 origin = new Vector3(wx, backSliceY, wz);

                    Color32 color;
                    float sampleHeight;

                    if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, rayLength, SonarRayMask, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.distance < 0.30f)
                        {
                            // Solid wall / pillar / rock intersecting the slice plane
                            sampleHeight = backSliceY;
                            color = new Color32(42, 50, 60, 255);
                        }
                        else
                        {
                            sampleHeight = hit.point.y;
                            color = ShadeSonarHit(hit, backPlayerY, seaLevel);
                        }
                    }
                    else
                    {
                        sampleHeight = float.NaN;
                        color = backPlayerY < seaLevel + 1.5f
                            ? new Color32(18, 46, 72, 255)
                            : new Color32(9, 13, 18, 255);
                    }

                    backHeights[rowOffset + gx] = sampleHeight;

                    // Crisp architectural edge-contour darkening wherever elevation jumps > 1.15m
                    if (!float.IsNaN(sampleHeight))
                    {
                        bool edge = false;
                        if (gx > 0)
                        {
                            float leftH = backHeights[rowOffset + gx - 1];
                            if (float.IsNaN(leftH) || Mathf.Abs(sampleHeight - leftH) > 1.15f)
                            {
                                edge = true;
                            }
                        }
                        if (!edge && gz > 0)
                        {
                            float downH = backHeights[rowOffset - gridSize + gx];
                            if (float.IsNaN(downH) || Mathf.Abs(sampleHeight - downH) > 1.15f)
                            {
                                edge = true;
                            }
                        }

                        if (edge)
                        {
                            color = new Color32(
                                (byte)(color.r * 0.58f),
                                (byte)(color.g * 0.58f),
                                (byte)(color.b * 0.62f),
                                255);
                        }
                    }

                    backPixels[rowOffset + gx] = color;
                }
            }

            currentRow = endRow;
            if (currentRow >= gridSize)
            {
                currentRow = 0;
                hasFrontFrame = true;
                lastCompleteTime = now;
                lastCompleteSliceY = backSliceY;
                lastCompleteSpan = backSpanMeters;
                frontTexture.SetPixels32(backPixels);
                frontTexture.Apply(false, false);
                FrontCenter = backCenter;
                FrontSpanMeters = backSpanMeters;
            }
        }

        private static Color32 ShadeSonarHit(RaycastHit hit, float playerY, float seaLevel)
        {
            float y = hit.point.y;
            if (y < seaLevel - 0.15f && SDG.Framework.Water.WaterUtility.isPointUnderwater(hit.point))
            {
                return new Color32(24, 66, 98, 255);
            }

            float relY = y - playerY;
            // Normalized height brightness: same floor ~1.0, higher floors warmer/brighter, lower pits cooler/darker
            float shade = Mathf.Clamp(1.0f + (relY * 0.045f), 0.42f, 1.38f);

            int layer = hit.collider != null ? hit.collider.gameObject.layer : LayerMasks.GROUND;
            float r, g, b;
            if (layer == LayerMasks.STRUCTURE || layer == LayerMasks.BARRICADE)
            {
                // Player-built / structural floor & walls: warm stone-tan
                r = 128f; g = 136f; b = 142f;
            }
            else if (layer == LayerMasks.LARGE || layer == LayerMasks.MEDIUM)
            {
                // Bunkers, metro corridors, buildings: crisp tactical blue-slate
                r = 104f; g = 122f; b = 136f;
            }
            else if (layer == LayerMasks.ENVIRONMENT)
            {
                // Roads / rails / bridges
                r = 132f; g = 126f; b = 112f;
            }
            else
            {
                // Natural terrain / cave dirt
                r = 86f; g = 114f; b = 90f;
            }

            // Subtle highlight for exact current walkable elevation band
            if (Mathf.Abs(relY) <= 1.2f)
            {
                shade *= 1.08f;
            }

            return new Color32(
                (byte)Mathf.Clamp(r * shade, 14f, 235f),
                (byte)Mathf.Clamp(g * shade, 16f, 238f),
                (byte)Mathf.Clamp(b * shade, 18f, 242f),
                255);
        }

        private void EnsureBuffers()
        {
            if (frontTexture == null)
            {
                frontTexture = new Texture2D(gridSize, gridSize, TextureFormat.RGBA32, false)
                {
                    name = textureName,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (backPixels == null)
            {
                backPixels = new Color32[gridSize * gridSize];
                backHeights = new float[gridSize * gridSize];
                Color32 init = new Color32(10, 14, 18, 255);
                for (int i = 0; i < backPixels.Length; i++)
                {
                    backPixels[i] = init;
                    backHeights[i] = float.NaN;
                }
                frontTexture.SetPixels32(backPixels);
                frontTexture.Apply(false, false);
            }
        }

        public void Dispose()
        {
            if (frontTexture != null)
            {
                UnityEngine.Object.Destroy(frontTexture);
                frontTexture = null;
            }

            backPixels = null;
            backHeights = null;
        }
    }
}
