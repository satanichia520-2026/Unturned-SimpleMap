using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Isolated World Map Depth View module (mapButtonState == 2).
    /// Owns the slice-height toolbar, 1:1 scrollable depth RenderTexture/Sonar viewport,
    /// floor-accurate Shift+RightClick waypoint creation, and composes a single WorldMapOverlayRenderer.
    /// </summary>
    internal sealed class WorldDepthViewport
    {
        private readonly SimpleMapConfig config;
        private readonly EffectiveMapPolicy policy;
        private readonly DepthMapController depthMap;
        private readonly ProceduralTextures textures;
        private readonly WorldMapOverlayRenderer overlayRenderer;
        private readonly WorldMapOverlayPlan overlayPlan = new WorldMapOverlayPlan();

        private ISleekElement viewportRoot;
        private ISleekBox statusBox;
        private ISleekButton engineButton;
        private ISleekScrollView mapBox;
        private ISleekImage mapImage;
        private ISleekImage localPlayerImage;

        private int depthZoom = 1;
        private int lastAppliedZoom = -1;
        private bool useManualSlice;
        private float manualSliceOffset;
        private string lastStatusText = string.Empty;
        private string lastEngineText = string.Empty;

        public event System.Action EngineToggled;
        public event Action<Vector3> ShiftRightClickWorldPoint;

        public bool IsVisible => viewportRoot != null && viewportRoot.IsVisible;

        public WorldDepthViewport(
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            DepthMapController depthMap,
            ProceduralTextures textures)
        {
            this.config = config;
            this.policy = policy;
            this.depthMap = depthMap;
            this.textures = textures;
            overlayRenderer = new WorldMapOverlayRenderer(textures);
        }

        public void AttachTo(ISleekElement mapInspect, float bottomReservePx)
        {
            Detach();
            if (mapInspect == null)
            {
                return;
            }

            viewportRoot = Glazier.Get().CreateFrame();
            viewportRoot.SizeScale_X = 1f;
            viewportRoot.SizeScale_Y = 1f;
            viewportRoot.SizeOffset_Y = -bottomReservePx;
            viewportRoot.IsVisible = false;
            mapInspect.AddChild(viewportRoot);

            ISleekElement toolbar = Glazier.Get().CreateFrame();
            toolbar.SizeScale_X = 1f;
            toolbar.SizeOffset_Y = 30;
            viewportRoot.AddChild(toolbar);

            statusBox = Glazier.Get().CreateBox();
            statusBox.SizeScale_X = 0.42f;
            statusBox.SizeOffset_X = -4;
            statusBox.SizeOffset_Y = 30;
            statusBox.Text = "纵深地图";
            toolbar.AddChild(statusBox);

            engineButton = Glazier.Get().CreateButton();
            engineButton.PositionScale_X = 0.42f;
            engineButton.SizeScale_X = 0.22f;
            engineButton.SizeOffset_X = -4;
            engineButton.SizeOffset_Y = 30;
            engineButton.Text = "切片相机";
            engineButton.TooltipText = "点击一键切换 切片相机 / 声呐扫描 对比";
            engineButton.OnClicked += _ =>
            {
                bool currentlySonar = string.Equals(config.DepthMapEngine, "Sonar", StringComparison.OrdinalIgnoreCase);
                config.DepthMapEngine = currentlySonar ? "Camera" : "Sonar";
                EngineToggled?.Invoke();
            };
            toolbar.AddChild(engineButton);

            ISleekButton sliceDownBtn = Glazier.Get().CreateButton();
            sliceDownBtn.PositionScale_X = 0.64f;
            sliceDownBtn.SizeScale_X = 0.12f;
            sliceDownBtn.SizeOffset_X = -3;
            sliceDownBtn.SizeOffset_Y = 30;
            sliceDownBtn.Text = "切层 -";
            sliceDownBtn.TooltipText = "向下移动高度切片 (-3m)，可透视室内或下层洞穴";
            sliceDownBtn.OnClicked += _ =>
            {
                if (!useManualSlice)
                {
                    useManualSlice = true;
                    manualSliceOffset = 0f;
                }
                else
                {
                    manualSliceOffset = Mathf.Clamp(manualSliceOffset - 3f, -30f, 80f);
                }
                TickDepthTexture(bottomReservePx);
            };
            toolbar.AddChild(sliceDownBtn);

            ISleekButton sliceAutoBtn = Glazier.Get().CreateButton();
            sliceAutoBtn.PositionScale_X = 0.76f;
            sliceAutoBtn.SizeScale_X = 0.12f;
            sliceAutoBtn.SizeOffset_X = -3;
            sliceAutoBtn.SizeOffset_Y = 30;
            sliceAutoBtn.Text = "自动层";
            sliceAutoBtn.TooltipText = "恢复自动切片高度（地下/室内自动去顶，地表高空俯视）";
            sliceAutoBtn.OnClicked += _ =>
            {
                useManualSlice = false;
                manualSliceOffset = 0f;
                TickDepthTexture(bottomReservePx);
            };
            toolbar.AddChild(sliceAutoBtn);

            ISleekButton sliceUpBtn = Glazier.Get().CreateButton();
            sliceUpBtn.PositionScale_X = 0.88f;
            sliceUpBtn.SizeScale_X = 0.12f;
            sliceUpBtn.SizeOffset_Y = 30;
            sliceUpBtn.Text = "切层 +";
            sliceUpBtn.TooltipText = "向上移动高度切片 (+3m)";
            sliceUpBtn.OnClicked += _ =>
            {
                if (!useManualSlice)
                {
                    useManualSlice = true;
                    manualSliceOffset = 3f;
                }
                else
                {
                    manualSliceOffset = Mathf.Clamp(manualSliceOffset + 3f, -30f, 80f);
                }
                TickDepthTexture(bottomReservePx);
            };
            toolbar.AddChild(sliceUpBtn);

            mapBox = Glazier.Get().CreateScrollView();
            mapBox.PositionOffset_Y = 34;
            mapBox.SizeScale_X = 1f;
            mapBox.SizeScale_Y = 1f;
            mapBox.SizeOffset_Y = -34;
            mapBox.HandleScrollWheel = false;
            mapBox.ScaleContentToWidth = false;
            mapBox.ScaleContentToHeight = false;
            viewportRoot.AddChild(mapBox);

            mapImage = Glazier.Get().CreateImage();
            mapImage.ShouldDestroyTexture = false;
            mapImage.SizeScale_X = 1f;
            mapImage.SizeScale_Y = 1f;
            mapImage.OnRightClicked += OnRightClicked;
            mapBox.AddChild(mapImage);

            overlayRenderer.AttachTo(mapImage);

            localPlayerImage = Glazier.Get().CreateImage(textures.ArrowTexture);
            localPlayerImage.CanRotate = true;
            localPlayerImage.SizeOffset_X = 22;
            localPlayerImage.SizeOffset_Y = 22;
            localPlayerImage.PositionOffset_X = -11;
            localPlayerImage.PositionOffset_Y = -11;
            localPlayerImage.TintColor = new SleekColor(Color.white);
            string localName = string.IsNullOrEmpty(Characters.active.nick) ? Characters.active.name : Characters.active.nick;
            localPlayerImage.AddLabel(localName, ESleekSide.RIGHT);
            mapImage.AddChild(localPlayerImage);
        }

        public void SetVisible(bool visible, float bottomReservePx)
        {
            if (viewportRoot != null)
            {
                viewportRoot.SizeOffset_Y = -bottomReservePx;
                if (viewportRoot.IsVisible != visible)
                {
                    viewportRoot.IsVisible = visible;
                }
            }

            if (!visible)
            {
                depthMap?.UpdateWorldMapDepthView(null, config, policy, false, false, 0f);
            }
        }

        public void ApplyLayout(float bottomReservePx)
        {
            if (viewportRoot != null)
            {
                viewportRoot.SizeOffset_Y = -bottomReservePx;
            }

            if (mapBox == null)
            {
                return;
            }

            Vector2 safeCenter = GetSafeNormalizedCenter();
            depthZoom = Mathf.Clamp(depthZoom, 1, 8);
            lastAppliedZoom = depthZoom;
            mapBox.ContentSizeOffset = WorldMapLayoutMath.ComputeDepthContentSize(
                Screen.width,
                Screen.height,
                GraphicsSettings.userInterfaceScale,
                bottomReservePx,
                depthZoom);

            if (IsVisible && WorldMapHostAdapter.IsWorldMapOpen())
            {
                mapBox.NormalizedStateCenter = safeCenter;
            }
        }

        public void HandleScrollZoom(float scrollDelta, float bottomReservePx)
        {
            int nextZoom = WorldMapLayoutMath.ComputeNextZoom(depthZoom, 1, 8, scrollDelta);
            if (nextZoom != depthZoom)
            {
                SetZoom(nextZoom, bottomReservePx);
            }
        }

        public void ZoomIn(float bottomReservePx)
        {
            if (depthZoom < 8)
            {
                SetZoom(depthZoom + 1, bottomReservePx);
            }
        }

        public void ZoomOut(float bottomReservePx)
        {
            if (depthZoom > 1)
            {
                SetZoom(depthZoom - 1, bottomReservePx);
            }
        }

        public void CenterOnPlayer()
        {
            if (mapBox == null)
            {
                return;
            }

            if (Player.LocalPlayer != null && depthMap != null && depthMap.IsWorldDepthActive)
            {
                Vector2 uv = WorldToDepthUV(Player.LocalPlayer.transform.position);
                mapBox.NormalizedStateCenter = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
            }
            else
            {
                mapBox.NormalizedStateCenter = new Vector2(0.5f, 0.5f);
            }
        }

        public bool TryFocusWorldPoint(Vector3 worldPos)
        {
            if (mapBox == null || depthMap == null || !depthMap.IsWorldDepthActive)
            {
                return false;
            }

            Vector2 uv = WorldToDepthUV(worldPos);
            if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f)
            {
                return false;
            }

            mapBox.NormalizedStateCenter = uv;
            return true;
        }

        public void TickDepthTexture(float bottomReservePx)
        {
            Player localPlayer = Player.LocalPlayer;
            if (depthMap == null || localPlayer == null || mapImage == null)
            {
                return;
            }

            depthMap.UpdateWorldMapDepthView(localPlayer, config, policy, worldMapDepthActive: true, useManualSlice, manualSliceOffset);

            if (depthMap.WorldActiveTexture != null && mapImage.Texture != depthMap.WorldActiveTexture)
            {
                mapImage.Texture = depthMap.WorldActiveTexture;
            }

            if (lastAppliedZoom != depthZoom)
            {
                ApplyLayout(bottomReservePx);
            }

            if (localPlayerImage != null && depthMap.IsWorldDepthActive)
            {
                Vector2 playerUv = WorldToDepthUV(localPlayer.transform.position);
                bool inside = playerUv.x >= 0f && playerUv.x <= 1f && playerUv.y >= 0f && playerUv.y <= 1f;
                localPlayerImage.IsVisible = inside;
                if (inside)
                {
                    localPlayerImage.PositionScale_X = playerUv.x;
                    localPlayerImage.PositionScale_Y = playerUv.y;
                    localPlayerImage.RotationAngle = localPlayer.transform.eulerAngles.y;
                }
            }

            int radius = Mathf.Clamp(policy.DepthRangeMeters, 30, 400);
            string sliceDesc = useManualSlice
                ? $"手动({(manualSliceOffset + 3.5f >= 0f ? "+" : "")}{(manualSliceOffset + 3.5f):0.#}m)"
                : (depthMap.WorldIsLowSlice ? "自动·室内/洞穴" : "自动·高空");
            string statusText = $"半径{radius}m ({radius * 2}×{radius * 2}m) | {sliceDesc}";
            if (statusBox != null && !string.Equals(lastStatusText, statusText, StringComparison.Ordinal))
            {
                lastStatusText = statusText;
                statusBox.Text = statusText;
            }

            string engineText = depthMap.WorldIsUsingSonar ? "方案2: 声呐扫描" : "方案1: 切片相机";
            if (engineButton != null && !string.Equals(lastEngineText, engineText, StringComparison.Ordinal))
            {
                lastEngineText = engineText;
                engineButton.Text = engineText;
            }
        }

        public void RefreshStaticOverlays(
            IReadOnlyList<RadarEntitySample> radarSamples,
            IReadOnlyList<WaypointItem> personalWaypoints,
            IReadOnlyList<ServerWaypointItem> serverPois,
            DeathPointData deathPoint)
        {
            if (depthMap == null || !depthMap.IsWorldDepthActive)
            {
                return;
            }

            WorldMapProjection proj = BuildCurrentProjection();
            WorldMapOverlayPlanner.PlanStaticOverlays(
                in proj,
                radarSamples,
                personalWaypoints,
                serverPois,
                deathPoint,
                policy.WorldMapShowWaypoints,
                policy.DeathPointAllowed,
                overlayPlan);
            overlayRenderer.RenderStaticPlan(overlayPlan);
        }

        public void RefreshAirdropOverlays(AirdropTracker airdrops)
        {
            if (depthMap == null || !depthMap.IsWorldDepthActive)
            {
                return;
            }

            WorldMapProjection proj = BuildCurrentProjection();
            WorldMapOverlayPlanner.PlanAirdropOverlays(
                in proj,
                airdrops?.ActivePlanes,
                airdrops?.ActiveCrates,
                policy.ShowAirdrops && airdrops != null && airdrops.HasAnyActiveAirdrop,
                Time.realtimeSinceStartup,
                overlayPlan);
            overlayRenderer.RenderAirdropPlan(overlayPlan);
        }

        public void Detach()
        {
            if (mapImage != null)
            {
                try
                {
                    mapImage.OnRightClicked -= OnRightClicked;
                    mapImage.Texture = null;
                }
                catch
                {
                }
            }

            depthMap?.UpdateWorldMapDepthView(null, config, policy, false, false, 0f);
            overlayRenderer.ClearReferences();
            viewportRoot = null;
            statusBox = null;
            engineButton = null;
            mapBox = null;
            mapImage = null;
            localPlayerImage = null;
            lastAppliedZoom = -1;
            lastStatusText = string.Empty;
            lastEngineText = string.Empty;
        }

        private WorldMapProjection BuildCurrentProjection()
        {
            float playerY = Player.LocalPlayer != null ? Player.LocalPlayer.transform.position.y : 0f;
            bool applyFloorLayering = policy.DepthRadarLayering && depthMap.WorldIsLowSlice;
            return WorldMapProjection.CreateDepthSquare(
                depthMap.WorldCaptureCenter,
                depthMap.WorldCaptureSpanMeters,
                applyFloorLayering,
                playerY);
        }

        private void SetZoom(int newZoom, float bottomReservePx)
        {
            Vector2 center = GetSafeNormalizedCenter();
            depthZoom = Mathf.Clamp(newZoom, 1, 8);
            ApplyLayout(bottomReservePx);
            if (mapBox != null)
            {
                mapBox.NormalizedStateCenter = center;
            }
        }

        private Vector2 GetSafeNormalizedCenter()
        {
            Vector2 fallback = new Vector2(0.5f, 0.5f);
            if (mapBox != null && IsVisible && WorldMapHostAdapter.IsWorldMapOpen())
            {
                return WorldMapLayoutMath.SanitizeNormalizedCenter(mapBox.NormalizedStateCenter, fallback);
            }
            return fallback;
        }

        private Vector2 WorldToDepthUV(Vector3 worldPos)
        {
            Vector3 center = depthMap.WorldCaptureCenter;
            float span = Mathf.Max(1f, depthMap.WorldCaptureSpanMeters);
            return new Vector2(
                0.5f + ((worldPos.x - center.x) / span),
                0.5f - ((worldPos.z - center.z) / span));
        }

        private Vector3 DepthUVToWorld(Vector2 uv)
        {
            Vector3 center = depthMap.WorldCaptureCenter;
            float span = Mathf.Max(1f, depthMap.WorldCaptureSpanMeters);
            return new Vector3(
                center.x + ((uv.x - 0.5f) * span),
                0f,
                center.z + ((0.5f - uv.y) * span));
        }

        private void OnRightClicked()
        {
            if (!policy.WaypointsFeatureAllowed)
            {
                return;
            }

            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!shiftHeld || mapImage == null || depthMap == null || !depthMap.IsWorldDepthActive)
            {
                return;
            }

            Vector2 uv = mapImage.GetNormalizedCursorPosition();
            Vector3 worldPos = DepthUVToWorld(uv);
            float fallbackY = Player.LocalPlayer != null ? Player.LocalPlayer.transform.position.y : 0f;

            // Raycast down from the visible slice plane first so indoor/cave waypoints land on the active floor.
            if (depthMap.WorldIsLowSlice
                && Physics.Raycast(new Vector3(worldPos.x, depthMap.WorldEffectiveSliceY, worldPos.z), Vector3.down, out RaycastHit sliceHit, 48f, RayMasks.WAYPOINT))
            {
                worldPos.y = sliceHit.point.y;
            }
            else
            {
                worldPos.y = MapCoordinateHelper.ResolveGroundHeight(worldPos.x, worldPos.z, fallbackY);
            }

            ShiftRightClickWorldPoint?.Invoke(worldPos);
        }
    }
}
