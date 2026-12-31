using System;
using System.Reflection;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    /// <summary>
    /// Host adapter encapsulating ALL reflection access to Unturned's PlayerDashboardInformationUI
    /// and GlazierConstraintFrame_uGUI (26 handles in one locality), exposing a clean narrow seam
    /// for World Map layout, zoom, unlock, mode switching, tab shell, and vanilla marker preservation.
    /// </summary>
    internal sealed class WorldMapHostAdapter
    {
        private static readonly Type InfoUIType = typeof(PlayerDashboardInformationUI);
        private static readonly FieldInfo ContainerField = GetStaticField("container");
        private static readonly FieldInfo BackdropBoxField = GetStaticField("backdropBox");
        private static readonly FieldInfo MapInspectField = GetStaticField("mapInspect");
        private static readonly FieldInfo MapBoxField = GetStaticField("mapBox");
        private static readonly FieldInfo MapImageField = GetStaticField("mapImage");
        private static readonly FieldInfo MapButtonStateField = GetStaticField("mapButtonState");
        private static readonly FieldInfo HeaderButtonsField = GetStaticField("headerButtonsContainer");
        private static readonly FieldInfo QuestsButtonField = GetStaticField("questsButton");
        private static readonly FieldInfo GroupsButtonField = GetStaticField("groupsButton");
        private static readonly FieldInfo PlayersButtonField = GetStaticField("playersButton");
        private static readonly FieldInfo QuestsBoxField = GetStaticField("questsBox");
        private static readonly FieldInfo GroupsBoxField = GetStaticField("groupsBox");
        private static readonly FieldInfo PlayersBoxField = GetStaticField("playersBox");
        private static readonly FieldInfo HasChartField = GetStaticField("hasChart");
        private static readonly FieldInfo HasGpsField = GetStaticField("hasGPS");
        private static readonly FieldInfo ZoomMultiplierField = GetStaticField("zoomMultiplier");
        private static readonly FieldInfo MaxZoomMultiplierField = GetStaticField("maxZoomMultiplier");
        private static readonly FieldInfo ZoomInButtonField = GetStaticField("zoomInButton");
        private static readonly FieldInfo ZoomOutButtonField = GetStaticField("zoomOutButton");
        private static readonly FieldInfo CenterButtonField = GetStaticField("centerButton");
        private static readonly MethodInfo SyncMapVisibilityMethod = InfoUIType.GetMethod("synchronizeMapVisibility", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo UpdateZoomMethod = InfoUIType.GetMethod("updateZoom", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly Type ConstraintFrameUGuiType = InfoUIType.Assembly.GetType("SDG.Unturned.GlazierConstraintFrame_uGUI");
        private static readonly FieldInfo ConstraintFitterField = ConstraintFrameUGuiType?.GetField("aspectRatioFitter", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ConstraintContentTransformField = ConstraintFrameUGuiType?.GetField("contentTransform", BindingFlags.Instance | BindingFlags.NonPublic);

        private SleekFullscreenBox attachedContainer;
        private ISleekConstraintFrame scrollConstraint;
        private ISleekScrollView mapBox;
        private SleekButtonState mapButtonState;
        private GUIContent vanillaMapState0;
        private GUIContent vanillaMapState1;
        private bool mapModeHasDepthState;
        private SwappedState vanillaMapStateHandler;

        private SleekButtonIcon zoomInButton;
        private SleekButtonIcon zoomOutButton;
        private SleekButtonIcon centerButton;
        private SleekButtonIcon questsButton;
        private SleekButtonIcon groupsButton;
        private SleekButtonIcon playersButton;
        private ISleekScrollView questsBox;
        private ISleekScrollView groupsBox;
        private ISleekElement playersBox;

        private int originalMaxZoom = 4;
        private int lastScreenWidth;
        private int lastScreenHeight;
        private int lastAppliedZoom = -1;
        private bool preClickMarkerPlaced;
        private Vector3 preClickMarkerPos;

        public event Action<int> MapModeSwapped;
        public event System.Action SurfaceRightClicked;
        public event System.Action ZoomInClicked;
        public event System.Action ZoomOutClicked;
        public event System.Action CenterClicked;
        public event System.Action VanillaTabClicked;

        public bool IsAttached => attachedContainer != null;
        public ISleekBox BackdropBox { get; private set; }
        public ISleekElement MapInspect { get; private set; }
        public ISleekImage MapImage { get; private set; }
        public ISleekElement HeaderButtons { get; private set; }
        public int CurrentMapModeState => mapButtonState != null ? mapButtonState.state : 0;
        public bool HasDepthModeOption => mapModeHasDepthState;

        public static bool IsWorldMapOpen()
        {
            return PlayerDashboardUI.active && PlayerDashboardInformationUI.active;
        }

        public static SleekFullscreenBox GetLiveContainer()
        {
            if (!Level.isLoaded || Level.isExiting || Player.LocalPlayer == null || PlayerUI.window == null)
            {
                return null;
            }

            return ContainerField?.GetValue(null) as SleekFullscreenBox;
        }

        public bool IsAttachedTo(SleekFullscreenBox container)
        {
            return container != null && ReferenceEquals(attachedContainer, container);
        }

        public bool TryAttach(SleekFullscreenBox currentContainer, bool allowDepthModeOption)
        {
            Detach();

            try
            {
                BackdropBox = BackdropBoxField?.GetValue(null) as ISleekBox;
                MapInspect = MapInspectField?.GetValue(null) as ISleekElement;
                mapBox = MapBoxField?.GetValue(null) as ISleekScrollView;
                MapImage = MapImageField?.GetValue(null) as ISleekImage;
                mapButtonState = MapButtonStateField?.GetValue(null) as SleekButtonState;
                zoomInButton = ZoomInButtonField?.GetValue(null) as SleekButtonIcon;
                zoomOutButton = ZoomOutButtonField?.GetValue(null) as SleekButtonIcon;
                centerButton = CenterButtonField?.GetValue(null) as SleekButtonIcon;
                HeaderButtons = HeaderButtonsField?.GetValue(null) as ISleekElement;
                questsButton = QuestsButtonField?.GetValue(null) as SleekButtonIcon;
                groupsButton = GroupsButtonField?.GetValue(null) as SleekButtonIcon;
                playersButton = PlayersButtonField?.GetValue(null) as SleekButtonIcon;
                questsBox = QuestsBoxField?.GetValue(null) as ISleekScrollView;
                groupsBox = GroupsBoxField?.GetValue(null) as ISleekScrollView;
                playersBox = PlayersBoxField?.GetValue(null) as ISleekElement;

                if (BackdropBox == null || MapInspect == null || mapBox == null || MapImage == null
                    || HeaderButtons == null || questsButton == null || groupsButton == null || playersButton == null
                    || questsBox == null || groupsBox == null || playersBox == null)
                {
                    Detach();
                    return false;
                }

                if (MapInspect.GetChildCount() > 0)
                {
                    scrollConstraint = MapInspect.GetChildAtIndex(0) as ISleekConstraintFrame;
                }

                if (MaxZoomMultiplierField?.GetValue(null) is int vanillaMax)
                {
                    originalMaxZoom = vanillaMax;
                }

                MapImage.OnRightClicked += OnSurfaceRightClickedInternal;

                if (zoomInButton != null) zoomInButton.onClickedButton += OnZoomInInternal;
                if (zoomOutButton != null) zoomOutButton.onClickedButton += OnZoomOutInternal;
                if (centerButton != null) centerButton.onClickedButton += OnCenterInternal;

                AttachMapModeSelector(allowDepthModeOption);

                // Expand right-side header to 2 clean rows: vanilla 3 on top, custom tabs below
                HeaderButtons.SizeOffset_Y = 76;

                questsButton.SizeScale_Y = 0f;
                questsButton.SizeOffset_Y = 36;
                questsButton.onClickedButton += OnVanillaTabClickedInternal;

                groupsButton.SizeScale_Y = 0f;
                groupsButton.SizeOffset_Y = 36;
                groupsButton.onClickedButton += OnVanillaTabClickedInternal;

                playersButton.SizeScale_Y = 0f;
                playersButton.SizeOffset_Y = 36;
                playersButton.onClickedButton += OnVanillaTabClickedInternal;

                questsBox.PositionOffset_Y = 94;
                questsBox.SizeOffset_Y = -104;
                groupsBox.PositionOffset_Y = 94;
                groupsBox.SizeOffset_Y = -104;
                playersBox.PositionOffset_Y = 94;
                playersBox.SizeOffset_Y = -104;

                attachedContainer = currentContainer;
                return true;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] WorldMapHostAdapter failed to attach.");
                attachedContainer = currentContainer;
                return false;
            }
        }

        public void SyncDepthModeOption(bool allowDepthState)
        {
            if (mapButtonState == null || vanillaMapState0 == null || vanillaMapState1 == null)
            {
                return;
            }

            if (allowDepthState && !mapModeHasDepthState)
            {
                int prevState = Mathf.Clamp(mapButtonState.state, 0, 1);
                mapButtonState.setContent(
                    new GUIContent(vanillaMapState0.text, vanillaMapState0.image, vanillaMapState0.tooltip),
                    new GUIContent(vanillaMapState1.text, vanillaMapState1.image, vanillaMapState1.tooltip),
                    new GUIContent("纵深地图"));
                mapButtonState.state = prevState;
                mapModeHasDepthState = true;
            }
            else if (!allowDepthState && mapModeHasDepthState)
            {
                int prevState = mapButtonState.state >= 2 ? 1 : Mathf.Clamp(mapButtonState.state, 0, 1);
                mapButtonState.setContent(
                    new GUIContent(vanillaMapState0.text, vanillaMapState0.image, vanillaMapState0.tooltip),
                    new GUIContent(vanillaMapState1.text, vanillaMapState1.image, vanillaMapState1.tooltip));
                mapButtonState.state = prevState;
                mapModeHasDepthState = false;
            }
        }

        public void SetMapModeState(int index, bool invokeVanillaHandler)
        {
            if (mapButtonState == null)
            {
                return;
            }

            int maxIdx = mapModeHasDepthState ? 2 : 1;
            int clamped = Mathf.Clamp(index, 0, maxIdx);
            mapButtonState.state = clamped;
            if (invokeVanillaHandler && clamped <= 1)
            {
                vanillaMapStateHandler?.Invoke(mapButtonState, clamped);
            }
        }

        public void SetVanillaMapVisible(bool visible)
        {
            if (scrollConstraint != null && scrollConstraint.IsVisible != visible)
            {
                scrollConstraint.IsVisible = visible;
            }
        }

        public void HideNoMapLabel()
        {
            if (PlayerDashboardInformationUI.noLabel != null && PlayerDashboardInformationUI.noLabel.IsVisible)
            {
                PlayerDashboardInformationUI.noLabel.IsVisible = false;
            }
        }

        public void HideVanillaTabs()
        {
            if (questsBox != null) questsBox.IsVisible = false;
            if (groupsBox != null) groupsBox.IsVisible = false;
            if (playersBox != null) playersBox.IsVisible = false;
        }

        public bool IsAnyVanillaTabVisible()
        {
            return (questsBox != null && questsBox.IsVisible)
                || (groupsBox != null && groupsBox.IsVisible)
                || (playersBox != null && playersBox.IsVisible);
        }

        public bool NeedsLayoutRefresh(bool optimizeLayout)
        {
            int currentZoom = ZoomMultiplierField?.GetValue(null) is int z ? z : 1;
            return Screen.width != lastScreenWidth
                || Screen.height != lastScreenHeight
                || (optimizeLayout && currentZoom != lastAppliedZoom);
        }

        public void ApplySurfaceLayout(
            bool optimizeLayout,
            float mapAspectRatio,
            float bottomReservePx,
            MapCoordinateHelper coords)
        {
            if (scrollConstraint == null || mapBox == null)
            {
                return;
            }

            lastScreenWidth = Screen.width;
            lastScreenHeight = Screen.height;
            scrollConstraint.SizeOffset_Y = -bottomReservePx;

            if (optimizeLayout)
            {
                // Capture center BEFORE mutating ScaleContentToWidth/Height (which collapses contentRect to 0x0 -> NaN).
                Vector2 safeCenter = GetSafeNormalizedCenter(coords);

                SetConstraintFitterEnabled(scrollConstraint, enabled: false);
                mapBox.ScaleContentToWidth = false;
                mapBox.ScaleContentToHeight = false;

                int maxZoom = Mathf.Max(originalMaxZoom, 10);
                MaxZoomMultiplierField?.SetValue(null, maxZoom);
                int currentZoom = ZoomMultiplierField?.GetValue(null) is int z ? Mathf.Clamp(z, 1, maxZoom) : 1;
                lastAppliedZoom = currentZoom;

                mapBox.ContentSizeOffset = WorldMapLayoutMath.ComputeSurfaceContentSize(
                    Screen.width,
                    Screen.height,
                    GraphicsSettings.userInterfaceScale,
                    mapAspectRatio,
                    bottomReservePx,
                    currentZoom);

                if (IsWorldMapOpen())
                {
                    mapBox.NormalizedStateCenter = safeCenter;
                }
            }
            else
            {
                SetConstraintFitterEnabled(scrollConstraint, enabled: true);
                scrollConstraint.AspectRatio = mapAspectRatio;
                mapBox.ScaleContentToWidth = true;
                mapBox.ScaleContentToHeight = true;
                mapBox.ContentSizeOffset = Vector2.zero;
                MaxZoomMultiplierField?.SetValue(null, originalMaxZoom);
                lastAppliedZoom = -1;
            }
        }

        public void ApplyUnlockMapIfAllowed(bool unlockAllowed, bool inDepthMode)
        {
            if (!unlockAllowed || mapButtonState == null || inDepthMode)
            {
                return;
            }

            try
            {
                HasChartField?.SetValue(null, true);
                HasGpsField?.SetValue(null, true);
                SyncMapVisibilityMethod?.Invoke(null, new object[] { mapButtonState.state });
                PlayerDashboardInformationUI.updateDynamicMap();
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to unlock map visibility.");
            }
        }

        public bool TryHandleSurfaceScrollZoom(
            float scrollDelta,
            bool optimizeLayout,
            float mapAspectRatio,
            float bottomReservePx,
            MapCoordinateHelper coords)
        {
            if (mapBox == null
                || !(ZoomMultiplierField?.GetValue(null) is int currentZoom)
                || !(MaxZoomMultiplierField?.GetValue(null) is int maxZoom))
            {
                return false;
            }

            int nextZoom = WorldMapLayoutMath.ComputeNextZoom(currentZoom, 1, maxZoom, scrollDelta);
            if (nextZoom == currentZoom)
            {
                return false;
            }

            Vector2 center = GetSafeNormalizedCenter(coords);
            ZoomMultiplierField.SetValue(null, nextZoom);
            UpdateZoomMethod?.Invoke(null, null);
            if (optimizeLayout)
            {
                ApplySurfaceLayout(true, mapAspectRatio, bottomReservePx, coords);
            }
            mapBox.NormalizedStateCenter = center;
            return true;
        }

        public void CaptureVanillaMarkerSnapshot()
        {
            if (Player.LocalPlayer != null && Player.LocalPlayer.quests != null && !Input.GetMouseButton(1))
            {
                preClickMarkerPlaced = Player.LocalPlayer.quests.isMarkerPlaced;
                preClickMarkerPos = Player.LocalPlayer.quests.markerPosition;
            }
        }

        public void RestoreVanillaMarkerIfChanged()
        {
            if (Player.LocalPlayer == null || Player.LocalPlayer.quests == null)
            {
                return;
            }

            PlayerQuests quests = Player.LocalPlayer.quests;
            if (quests.isMarkerPlaced != preClickMarkerPlaced
                || (preClickMarkerPlaced && Vector3.SqrMagnitude(quests.markerPosition - preClickMarkerPos) > 0.01f))
            {
                quests.sendSetMarker(preClickMarkerPlaced, preClickMarkerPos);
            }
        }

        public void FocusWorldPoint(Vector3 worldPos)
        {
            PlayerDashboardInformationUI.focusPoint(worldPos);
        }

        public void Detach()
        {
            if (MapImage != null)
            {
                try { MapImage.OnRightClicked -= OnSurfaceRightClickedInternal; } catch { }
            }

            if (mapButtonState != null && vanillaMapStateHandler != null)
            {
                try { mapButtonState.onSwappedState = vanillaMapStateHandler; } catch { }
            }

            if (zoomInButton != null)
            {
                try { zoomInButton.onClickedButton -= OnZoomInInternal; } catch { }
            }
            if (zoomOutButton != null)
            {
                try { zoomOutButton.onClickedButton -= OnZoomOutInternal; } catch { }
            }
            if (centerButton != null)
            {
                try { centerButton.onClickedButton -= OnCenterInternal; } catch { }
            }
            if (questsButton != null)
            {
                try { questsButton.onClickedButton -= OnVanillaTabClickedInternal; } catch { }
            }
            if (groupsButton != null)
            {
                try { groupsButton.onClickedButton -= OnVanillaTabClickedInternal; } catch { }
            }
            if (playersButton != null)
            {
                try { playersButton.onClickedButton -= OnVanillaTabClickedInternal; } catch { }
            }

            attachedContainer = null;
            BackdropBox = null;
            MapInspect = null;
            MapImage = null;
            HeaderButtons = null;
            scrollConstraint = null;
            mapBox = null;
            mapButtonState = null;
            vanillaMapState0 = null;
            vanillaMapState1 = null;
            mapModeHasDepthState = false;
            vanillaMapStateHandler = null;
            zoomInButton = null;
            zoomOutButton = null;
            centerButton = null;
            questsButton = null;
            groupsButton = null;
            playersButton = null;
            questsBox = null;
            groupsBox = null;
            playersBox = null;
            lastAppliedZoom = -1;
        }

        private void AttachMapModeSelector(bool allowDepthModeOption)
        {
            if (mapButtonState == null || mapButtonState.states == null || mapButtonState.states.Length < 2)
            {
                return;
            }

            vanillaMapStateHandler = mapButtonState.onSwappedState;
            GUIContent s0 = mapButtonState.states[0];
            GUIContent s1 = mapButtonState.states[1];
            vanillaMapState0 = new GUIContent(s0.text, s0.image, s0.tooltip);
            vanillaMapState1 = new GUIContent(s1.text, s1.image, s1.tooltip);
            mapModeHasDepthState = mapButtonState.states.Length >= 3;

            SyncDepthModeOption(allowDepthModeOption);
            mapButtonState.onSwappedState = OnMapModeSwappedInternal;
        }

        private Vector2 GetSafeNormalizedCenter(MapCoordinateHelper coords)
        {
            Vector2 fallback = new Vector2(0.5f, 0.5f);
            if (Player.LocalPlayer != null && coords != null)
            {
                fallback = coords.WorldToMapUV(Player.LocalPlayer.transform.position);
            }

            if (mapBox != null && IsWorldMapOpen())
            {
                return WorldMapLayoutMath.SanitizeNormalizedCenter(mapBox.NormalizedStateCenter, fallback);
            }

            return WorldMapLayoutMath.SanitizeNormalizedCenter(fallback, new Vector2(0.5f, 0.5f));
        }

        private static void SetConstraintFitterEnabled(ISleekConstraintFrame constraintFrame, bool enabled)
        {
            if (constraintFrame == null)
            {
                return;
            }

            try
            {
                if (ConstraintFitterField?.GetValue(constraintFrame) is UnityEngine.UI.AspectRatioFitter fitter)
                {
                    fitter.enabled = enabled;
                }

                if (!enabled && ConstraintContentTransformField?.GetValue(constraintFrame) is RectTransform contentRt)
                {
                    contentRt.anchorMin = Vector2.zero;
                    contentRt.anchorMax = Vector2.one;
                    contentRt.anchoredPosition = Vector2.zero;
                    contentRt.sizeDelta = Vector2.zero;
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[SimpleMap] Failed to toggle AspectRatioFitter on map constraint frame.");
            }
        }

        private void OnMapModeSwappedInternal(SleekButtonState button, int index) => MapModeSwapped?.Invoke(index);
        private void OnSurfaceRightClickedInternal() => SurfaceRightClicked?.Invoke();
        private void OnZoomInInternal(ISleekElement button) => ZoomInClicked?.Invoke();
        private void OnZoomOutInternal(ISleekElement button) => ZoomOutClicked?.Invoke();
        private void OnCenterInternal(ISleekElement button) => CenterClicked?.Invoke();
        private void OnVanillaTabClickedInternal(ISleekElement button) => VanillaTabClicked?.Invoke();

        private static FieldInfo GetStaticField(string name)
        {
            return InfoUIType.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        }
    }
}
