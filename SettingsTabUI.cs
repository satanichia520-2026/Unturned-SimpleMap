using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    internal sealed class SettingsTabUI
    {
        private enum KeybindTarget
        {
            None,
            ZoomOut,
            ZoomIn,
            ToggleStyle
        }

        private static readonly KeyCode[] BindableKeys = BuildBindableKeyList();

        private readonly SimpleMapConfig config;
        private readonly EffectiveMapPolicy policy;
        private readonly System.Action onConfigChanged;
        private readonly System.Action onResetDefaults;

        private readonly ISleekScrollView root;

        private KeybindTarget capturingTarget = KeybindTarget.None;
        private int captureStartFrame;

        private static readonly string[] CornerLabels = { "右上角", "左上角", "顶部居中", "右下角", "左下角", "底部居中" };
        private static readonly string[] DepthModeLabels = { "自动 (洞穴/室内)", "常开 (便于对比)", "关闭 (仅静态图)" };
        private static readonly string[] DepthEngineLabels = { "方案1: 切片相机", "方案2: 声呐扫描" };

        public ISleekElement Root => root;
        public bool IsCapturingKey => capturingTarget != KeybindTarget.None;

        public SettingsTabUI(
            ISleekElement parent,
            SimpleMapConfig config,
            EffectiveMapPolicy policy,
            System.Action onConfigChanged,
            System.Action onResetDefaults)
        {
            this.config = config;
            this.policy = policy;
            this.onConfigChanged = onConfigChanged;
            this.onResetDefaults = onResetDefaults;

            root = Glazier.Get().CreateScrollView();
            root.PositionOffset_X = 5;
            root.PositionOffset_Y = 94;
            root.PositionScale_X = 0.6f;
            root.SizeOffset_X = -15;
            root.SizeOffset_Y = -104;
            root.SizeScale_X = 0.4f;
            root.SizeScale_Y = 1f;
            root.ScaleContentToWidth = true;
            root.IsVisible = false;
            parent.AddChild(root);

            Rebuild();
        }

        public void SetVisible(bool visible)
        {
            root.IsVisible = visible;
            if (!visible)
            {
                capturingTarget = KeybindTarget.None;
            }
            else
            {
                Rebuild();
            }
        }

        public void TickKeyCapture()
        {
            if (capturingTarget == KeybindTarget.None || !root.IsVisible)
            {
                return;
            }

            if (Time.frameCount <= captureStartFrame)
            {
                return;
            }

            if (InputEx.ConsumeKeyDown(KeyCode.Escape))
            {
                capturingTarget = KeybindTarget.None;
                Rebuild();
                return;
            }

            if (InputEx.ConsumeKeyDown(KeyCode.Backspace) || InputEx.ConsumeKeyDown(KeyCode.Delete))
            {
                ApplyCapturedKey(capturingTarget, "None");
                capturingTarget = KeybindTarget.None;
                Notify();
                Rebuild();
                return;
            }

            for (int i = 0; i < BindableKeys.Length; i++)
            {
                KeyCode key = BindableKeys[i];
                if (InputEx.ConsumeKeyDown(key))
                {
                    ApplyCapturedKey(capturingTarget, key.ToString());
                    capturingTarget = KeybindTarget.None;
                    Notify();
                    Rebuild();
                    return;
                }
            }
        }

        private void ApplyCapturedKey(KeybindTarget target, string keyName)
        {
            switch (target)
            {
                case KeybindTarget.ZoomOut:
                    config.MinimapZoomOutKey = keyName;
                    break;
                case KeybindTarget.ZoomIn:
                    config.MinimapZoomInKey = keyName;
                    break;
                case KeybindTarget.ToggleStyle:
                    config.MinimapToggleStyleKey = keyName;
                    break;
            }
        }

        public void Rebuild()
        {
            root.RemoveAllChildren();
            float y = 0f;

            // Runtime & Server Policy Status Banner
            y = AddModeBanner(y);

            bool silenced = policy.IsSilencedNoServer;
            bool miniLocked = policy.MinimapLocked;
            bool miniUnavailable = silenced || (miniLocked && !policy.MinimapEnabled);
            string lockTag = silenced ? " [已静默]" : " [服主锁定]";

            y = AddSectionHeader("原版大地图 (M) 优化", y);
            y = AddToggleRow(
                "铺满大地图视口（防竖条）" + (policy.WorldMapLayoutLocked ? " [服主锁定]" : string.Empty),
                policy.OptimizeWorldMapLayout,
                v => { config.OptimizeWorldMapLayout = v; Notify(); },
                y,
                locked: policy.WorldMapLayoutLocked);
            y = AddToggleRow(
                "允许大地图鼠标滚轮缩放" + (policy.WorldMapLayoutLocked ? " [服主锁定]" : string.Empty),
                policy.WorldMapScrollWheelZoom,
                v => { config.WorldMapScrollWheelZoom = v; Notify(); },
                y,
                locked: policy.WorldMapLayoutLocked);
            y = AddToggleRow(
                "免 GPS / 海图直接看地图" + (policy.UnlockMapLocked ? lockTag : string.Empty),
                policy.UnlockMapWithoutItem,
                v => { config.UnlockMapWithoutItem = v; Notify(); },
                y,
                locked: policy.UnlockMapLocked);

            y = AddSectionHeader("小地图外观与位置", y);
            y = AddToggleRow(
                "启用 HUD 小地图" + (miniLocked ? lockTag : string.Empty),
                policy.MinimapEnabled,
                v => { config.MinimapEnabled = v; Notify(); },
                y,
                locked: miniLocked);
            y = AddCycleButtonRow(
                "小地图形状",
                config.IsCircle ? "圆形" : "方形",
                () =>
                {
                    config.MinimapShape = config.IsCircle ? "Square" : "Circle";
                    Notify();
                    Rebuild();
                }, y, locked: miniUnavailable);

            int cornerIdx = GetCornerIndex(config.MinimapCorner);
            y = AddCycleButtonRow(
                "屏幕位置",
                CornerLabels[cornerIdx],
                () =>
                {
                    int next = (GetCornerIndex(config.MinimapCorner) + 1) % SimpleMapConfig.ValidCorners.Length;
                    config.MinimapCorner = SimpleMapConfig.ValidCorners[next];
                    Notify();
                    Rebuild();
                }, y, locked: miniUnavailable);

            y = AddCycleButtonRow(
                "小地图朝向",
                config.MinimapRotateWithPlayer ? "随视角旋转" : "锁定正北",
                () =>
                {
                    config.MinimapRotateWithPlayer = !config.MinimapRotateWithPlayer;
                    Notify();
                    Rebuild();
                }, y, locked: miniUnavailable);

            y = AddCycleButtonRow(
                "小地图底图",
                config.MinimapUseSatellite ? "卫星图 (Map)" : "海图 (Chart)",
                () =>
                {
                    config.MinimapUseSatellite = !config.MinimapUseSatellite;
                    Notify();
                    Rebuild();
                }, y, locked: miniUnavailable);

            y = AddIntRow("小地图尺寸 (64~640px)", config.MinimapSize, v => { config.MinimapSize = v; Notify(); }, y, locked: miniUnavailable);
            y = AddIntRow("人物箭头大小 (12~44px)", config.MinimapPlayerArrowSize, v => { config.MinimapPlayerArrowSize = v; Notify(); }, y, locked: miniUnavailable);
            y = AddIntRow("屏幕边距 (0~64px)", config.MinimapMargin, v => { config.MinimapMargin = v; Notify(); }, y, locked: miniUnavailable);
            y = AddFloatRow("小地图缩放 (0.5~12.0)", config.MinimapZoom, v => { config.MinimapZoom = v; Notify(); }, y, locked: miniUnavailable);
            y = AddFloatRow("不透明度 (0.2~1.0)", config.MinimapOpacity, v => { config.MinimapOpacity = v; Notify(); }, y, locked: miniUnavailable);

            y = AddSectionHeader("快捷键绑定（左键录制 / 右键解绑）", y);
            y = AddKeybindRow("小地图缩小", KeybindTarget.ZoomOut, config.MinimapZoomOutKey, y, locked: miniUnavailable);
            y = AddKeybindRow("小地图放大", KeybindTarget.ZoomIn, config.MinimapZoomInKey, y, locked: miniUnavailable);
            y = AddKeybindRow("切换小地图样式", KeybindTarget.ToggleStyle, config.MinimapToggleStyleKey, y, locked: miniUnavailable);
            y = AddToggleRow("方向键微调缩放与框大小", config.EnableArrowKeyAdjust, v => { config.EnableArrowKeyAdjust = v; Notify(); }, y, locked: miniUnavailable);

            y = AddSectionHeader("小地图信息叠加", y);
            y = AddToggleRow("显示东南西北方位标", config.ShowCardinals, v => { config.ShowCardinals = v; Notify(); }, y, locked: miniUnavailable);
            y = AddToggleRow("显示实时坐标 (X/Z/Y)", config.ShowCoordinates, v => { config.ShowCoordinates = v; Notify(); }, y, locked: miniUnavailable);
            y = AddToggleRow("显示当前最近地名", config.ShowLocationName, v => { config.ShowLocationName = v; Notify(); }, y, locked: miniUnavailable);
            y = AddToggleRow("小地图边缘路径点方向", config.ShowWaypointEdgeIndicators, v => { config.ShowWaypointEdgeIndicators = v; Notify(); }, y, locked: miniUnavailable || !policy.WaypointsFeatureAllowed);

            y = AddSectionHeader("边界与纵深地图（洞穴/室内）", y);
            y = AddToggleRow("地图边界外战术网格与红线边框", config.ShowOutOfBoundsGrid, v => { config.ShowOutOfBoundsGrid = v; Notify(); }, y, locked: miniUnavailable);

            int depthModeIdx = GetListIndex(policy.DepthMinimapMode, SimpleMapConfig.ValidDepthModes);
            string depthModeSuffix = policy.DepthMinimapLocked ? lockTag : (policy.DepthMinimapUndergroundOnly ? " [限地下]" : string.Empty);
            y = AddCycleButtonRow(
                "纵深地图触发模式" + depthModeSuffix,
                DepthModeLabels[depthModeIdx],
                () =>
                {
                    if (policy.DepthMinimapUndergroundOnly)
                    {
                        config.DepthMapMode = string.Equals(config.DepthMapMode, "Off", StringComparison.OrdinalIgnoreCase) ? "Auto" : "Off";
                    }
                    else
                    {
                        int next = (GetListIndex(config.DepthMapMode, SimpleMapConfig.ValidDepthModes) + 1) % SimpleMapConfig.ValidDepthModes.Length;
                        config.DepthMapMode = SimpleMapConfig.ValidDepthModes[next];
                    }
                    Notify();
                    Rebuild();
                }, y, locked: policy.DepthMinimapLocked);

            int depthEngineIdx = GetListIndex(config.DepthMapEngine, SimpleMapConfig.ValidDepthEngines);
            bool anyDepthAllowed = policy.DepthMinimapAllowed || policy.DepthWorldMapAllowed;
            y = AddCycleButtonRow(
                "纵深绘制方案切换",
                DepthEngineLabels[depthEngineIdx],
                () =>
                {
                    int next = (GetListIndex(config.DepthMapEngine, SimpleMapConfig.ValidDepthEngines) + 1) % SimpleMapConfig.ValidDepthEngines.Length;
                    config.DepthMapEngine = SimpleMapConfig.ValidDepthEngines[next];
                    Notify();
                    Rebuild();
                }, y, locked: !anyDepthAllowed);

            string depthCapLabel = policy.IsServerPolicyActive ? $" (上限 {policy.MaxDepthRangeCap}m)" : " (30~400m)";
            y = AddIntRow("纵深绘制半径" + depthCapLabel, policy.DepthRangeMeters, v => { config.DepthRangeMeters = v; Notify(); }, y, locked: !anyDepthAllowed);
            y = AddIntRow("切片相机刷新率 (4~30Hz)", config.DepthCameraFps, v => { config.DepthCameraFps = v; Notify(); }, y, locked: !anyDepthAllowed);
            y = AddToggleRow("纵深雷达楼层高度分级 (>4m变暗)", config.DepthRadarLayering, v => { config.DepthRadarLayering = v; Notify(); }, y, locked: !anyDepthAllowed);

            y = AddSectionHeader("雷达与路径点", y);
            y = AddToggleRow(
                "显示空投航线、飞机与落点信号" + (policy.AirdropsLocked ? lockTag : string.Empty),
                policy.ShowAirdrops,
                v => { config.ShowAirdrops = v; Notify(); },
                y,
                locked: policy.AirdropsLocked);

            string radarCapLabel = policy.IsServerPolicyActive ? $" (上限 {policy.MaxRadarRangeCap}m)" : " (20~500m)";
            bool radarLockedAll = silenced || policy.MaxRadarRangeCap <= 0;
            y = AddIntRow("小地图雷达范围" + radarCapLabel, Mathf.Max(20, policy.RadarRangeMeters), v => { config.RadarRangeMeters = v; Notify(); }, y, locked: radarLockedAll);
            y = AddToggleRow(
                "大地图显示全图已加载实体" + (policy.WorldFullRadarLocked ? lockTag : string.Empty),
                policy.WorldMapRadarFullMap,
                v => { config.WorldMapRadarFullMap = v; Notify(); },
                y,
                locked: policy.WorldFullRadarLocked);
            y = AddToggleRow(
                "世界内 3D 路径点距离标记" + (policy.BeaconsLocked ? lockTag : string.Empty),
                policy.ShowWorldWaypointBeacons,
                v => { config.ShowWorldWaypointBeacons = v; Notify(); },
                y,
                locked: policy.BeaconsLocked);
            y = AddToggleRow(
                "死亡时自动记录最近死亡点" + (policy.DeathPointLocked ? lockTag : string.Empty),
                policy.AutoRecordDeathPoint,
                v => { config.AutoRecordDeathPoint = v; Notify(); },
                y,
                locked: policy.DeathPointLocked);

            y += 6f;
            ISleekButton resetButton = Glazier.Get().CreateButton();
            resetButton.PositionOffset_Y = y;
            resetButton.SizeScale_X = 1f;
            resetButton.SizeOffset_Y = 36;
            resetButton.Text = "恢复默认地图配置";
            resetButton.OnClicked += _ =>
            {
                capturingTarget = KeybindTarget.None;
                onResetDefaults?.Invoke();
                Rebuild();
            };
            root.AddChild(resetButton);
            y += 42f;

            ISleekLabel creditLabel = Glazier.Get().CreateLabel();
            creditLabel.PositionOffset_Y = y;
            creditLabel.SizeScale_X = 1f;
            creditLabel.SizeOffset_Y = 24;
            creditLabel.FontSize = ESleekFontSize.Small;
            creditLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.6f);
            creditLabel.Text = $"{SimpleMapModule.ModuleName} v{SimpleMapModule.ModuleVersion} · Author: {SimpleMapModule.ModuleAuthor}";
            root.AddChild(creditLabel);
            y += 28f;

            root.ContentSizeOffset = new Vector2(0f, y);
        }

        private float AddModeBanner(float y)
        {
            ISleekBox banner = Glazier.Get().CreateBox();
            banner.PositionOffset_Y = y;
            banner.SizeScale_X = 1f;
            banner.FontSize = ESleekFontSize.Small;

            switch (policy.RuntimeMode)
            {
                case EMapRuntimeMode.SingleplayerHost:
                    banner.SizeOffset_Y = 36;
                    banner.TextColor = new SleekColor(new Color(0.48f, 0.90f, 0.56f, 1f));
                    banner.Text = "当前模式：单人 / 本地主机（全部地图功能可用）";
                    break;
                case EMapRuntimeMode.Handshaking:
                    banner.SizeOffset_Y = 44;
                    banner.TextColor = new SleekColor(new Color(0.95f, 0.80f, 0.35f, 1f));
                    banner.Text = "当前模式：正在检测服务端 SimpleMap...\n握手完成前已静默除大地图修复外的全部功能";
                    break;
                case EMapRuntimeMode.VanillaSafeFallback:
                    banner.SizeOffset_Y = 50;
                    banner.TextColor = new SleekColor(new Color(0.95f, 0.72f, 0.35f, 1f));
                    banner.Text = "当前模式：原版服务器纯净模式\n服务端未安装 SimpleMap，已自动静默除大地图修复外的全部功能";
                    break;
                default: // ServerSynced
                    if (policy.IsSilencedNoServer)
                    {
                        banner.SizeOffset_Y = 44;
                        banner.TextColor = new SleekColor(new Color(0.95f, 0.45f, 0.40f, 1f));
                        banner.Text = "当前模式：服务端已禁用 SimpleMap\n仅保留大地图视口与滚轮缩放优化";
                    }
                    else
                    {
                        banner.SizeOffset_Y = 50;
                        banner.TextColor = new SleekColor(new Color(0.35f, 0.84f, 0.96f, 1f));
                        string tpDesc = policy.IsAdminTeleportBypass ? "管理员豁免" : ServerMapPolicyConfig.FormatTeleportPolicy(policy.EffectiveTeleportPolicy);
                        banner.Text =
                            $"当前模式：已同步服务端策略 [{policy.ActivePresetName}]\n" +
                            $"雷达上限 {policy.MaxRadarRangeCap}m · 纵深上限 {policy.MaxDepthRangeCap}m · 传送 {tpDesc}";
                    }
                    break;
            }

            root.AddChild(banner);
            return y + banner.SizeOffset_Y + 8f;
        }

        private float AddKeybindRow(string label, KeybindTarget target, string rawKeyName, float y, bool locked = false)
        {
            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = 34;
            root.AddChild(row);

            ISleekBox labelBox = Glazier.Get().CreateBox();
            labelBox.SizeScale_X = 0.52f;
            labelBox.SizeOffset_X = -4;
            labelBox.SizeOffset_Y = 34;
            row.AddChild(labelBox);

            ISleekLabel text = Glazier.Get().CreateLabel();
            text.PositionOffset_X = 10;
            text.SizeScale_X = 1f;
            text.SizeOffset_X = -16;
            text.SizeOffset_Y = 34;
            text.TextAlignment = TextAnchor.MiddleLeft;
            text.TextColor = new SleekColor(ESleekTint.FONT, locked ? 0.48f : 1f);
            text.Text = label;
            labelBox.AddChild(text);

            bool isCapturing = !locked && capturingTarget == target;
            ISleekButton btn = Glazier.Get().CreateButton();
            btn.PositionScale_X = 0.52f;
            btn.PositionOffset_X = 4;
            btn.SizeScale_X = 0.48f;
            btn.SizeOffset_X = -4;
            btn.SizeOffset_Y = 34;
            btn.IsClickable = !locked;
            btn.Text = isCapturing ? "请按键... (Esc取消)" : SimpleMapConfig.FormatKeyDisplay(rawKeyName);
            btn.TooltipText = locked ? "当前模式下该功能已静默或锁定" : "左键点击后按下新快捷键；右键点击可取消绑定";
            btn.OnClicked += _ =>
            {
                if (locked) return;
                capturingTarget = isCapturing ? KeybindTarget.None : target;
                captureStartFrame = Time.frameCount;
                Rebuild();
            };
            btn.OnRightClicked += _ =>
            {
                if (locked) return;
                capturingTarget = KeybindTarget.None;
                ApplyCapturedKey(target, "None");
                Notify();
                Rebuild();
            };
            row.AddChild(btn);

            return y + 40f;
        }

        private float AddSectionHeader(string title, float y)
        {
            if (y > 0f)
            {
                y += 6f;
            }

            ISleekBox box = Glazier.Get().CreateBox();
            box.PositionOffset_Y = y;
            box.SizeScale_X = 1f;
            box.SizeOffset_Y = 30;
            box.FontSize = ESleekFontSize.Default;
            box.Text = title;
            root.AddChild(box);
            return y + 36f;
        }

        private float AddToggleRow(string label, bool value, Action<bool> onChanged, float y, bool locked = false)
        {
            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = 36;
            root.AddChild(row);

            ISleekBox labelBox = Glazier.Get().CreateBox();
            labelBox.SizeScale_X = 1f;
            labelBox.SizeOffset_X = -46;
            labelBox.SizeOffset_Y = 36;
            row.AddChild(labelBox);

            ISleekLabel text = Glazier.Get().CreateLabel();
            text.PositionOffset_X = 10;
            text.SizeScale_X = 1f;
            text.SizeOffset_X = -16;
            text.SizeOffset_Y = 36;
            text.TextAlignment = TextAnchor.MiddleLeft;
            text.TextColor = new SleekColor(ESleekTint.FONT, locked ? 0.48f : 1f);
            text.Text = label;
            labelBox.AddChild(text);

            ISleekToggle toggle = Glazier.Get().CreateToggle();
            toggle.PositionScale_X = 1f;
            toggle.PositionOffset_X = -40;
            toggle.PositionOffset_Y = -2;
            toggle.SizeOffset_X = 40;
            toggle.SizeOffset_Y = 40;
            toggle.Value = value;
            toggle.IsInteractable = !locked;
            toggle.OnValueChanged += (_, state) =>
            {
                if (!locked) onChanged(state);
            };
            row.AddChild(toggle);

            return y + 42f;
        }

        private float AddCycleButtonRow(string label, string buttonText, System.Action onClick, float y, bool locked = false)
        {
            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = 34;
            root.AddChild(row);

            ISleekBox labelBox = Glazier.Get().CreateBox();
            labelBox.SizeScale_X = 0.52f;
            labelBox.SizeOffset_X = -4;
            labelBox.SizeOffset_Y = 34;
            row.AddChild(labelBox);

            ISleekLabel text = Glazier.Get().CreateLabel();
            text.PositionOffset_X = 10;
            text.SizeScale_X = 1f;
            text.SizeOffset_X = -16;
            text.SizeOffset_Y = 34;
            text.TextAlignment = TextAnchor.MiddleLeft;
            text.TextColor = new SleekColor(ESleekTint.FONT, locked ? 0.48f : 1f);
            text.Text = label;
            labelBox.AddChild(text);

            ISleekButton btn = Glazier.Get().CreateButton();
            btn.PositionScale_X = 0.52f;
            btn.PositionOffset_X = 4;
            btn.SizeScale_X = 0.48f;
            btn.SizeOffset_X = -4;
            btn.SizeOffset_Y = 34;
            btn.IsClickable = !locked;
            btn.Text = buttonText;
            btn.OnClicked += _ =>
            {
                if (!locked) onClick();
            };
            row.AddChild(btn);

            return y + 40f;
        }

        private float AddIntRow(string label, int value, Action<int> onChanged, float y, bool locked = false)
        {
            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = 34;
            root.AddChild(row);

            ISleekBox labelBox = Glazier.Get().CreateBox();
            labelBox.SizeScale_X = 0.62f;
            labelBox.SizeOffset_X = -4;
            labelBox.SizeOffset_Y = 34;
            row.AddChild(labelBox);

            ISleekLabel text = Glazier.Get().CreateLabel();
            text.PositionOffset_X = 10;
            text.SizeScale_X = 1f;
            text.SizeOffset_X = -16;
            text.SizeOffset_Y = 34;
            text.TextAlignment = TextAnchor.MiddleLeft;
            text.TextColor = new SleekColor(ESleekTint.FONT, locked ? 0.48f : 1f);
            text.Text = label;
            labelBox.AddChild(text);

            ISleekInt32Field field = Glazier.Get().CreateInt32Field();
            field.PositionScale_X = 0.62f;
            field.PositionOffset_X = 4;
            field.SizeScale_X = 0.38f;
            field.SizeOffset_X = -4;
            field.SizeOffset_Y = 34;
            field.Value = value;
            field.IsClickable = !locked;
            field.OnValueChanged += (_, newVal) =>
            {
                if (!locked) onChanged(newVal);
            };
            row.AddChild(field);

            return y + 40f;
        }

        private float AddFloatRow(string label, float value, Action<float> onChanged, float y, bool locked = false)
        {
            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = 34;
            root.AddChild(row);

            ISleekBox labelBox = Glazier.Get().CreateBox();
            labelBox.SizeScale_X = 0.62f;
            labelBox.SizeOffset_X = -4;
            labelBox.SizeOffset_Y = 34;
            row.AddChild(labelBox);

            ISleekLabel text = Glazier.Get().CreateLabel();
            text.PositionOffset_X = 10;
            text.SizeScale_X = 1f;
            text.SizeOffset_X = -16;
            text.SizeOffset_Y = 34;
            text.TextAlignment = TextAnchor.MiddleLeft;
            text.TextColor = new SleekColor(ESleekTint.FONT, locked ? 0.48f : 1f);
            text.Text = label;
            labelBox.AddChild(text);

            ISleekFloat32Field field = Glazier.Get().CreateFloat32Field();
            field.PositionScale_X = 0.62f;
            field.PositionOffset_X = 4;
            field.SizeScale_X = 0.38f;
            field.SizeOffset_X = -4;
            field.SizeOffset_Y = 34;
            field.Value = value;
            field.IsClickable = !locked;
            field.OnValueChanged += (_, newVal) =>
            {
                if (!locked) onChanged(newVal);
            };
            row.AddChild(field);

            return y + 40f;
        }

        private void Notify()
        {
            config.ClampInPlace();
            onConfigChanged?.Invoke();
        }

        private static int GetCornerIndex(string corner)
        {
            return GetListIndex(corner, SimpleMapConfig.ValidCorners);
        }

        private static int GetListIndex(string value, string[] list)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private static KeyCode[] BuildBindableKeyList()
        {
            List<KeyCode> list = new List<KeyCode>(128);
            foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
            {
                int code = (int)key;
                if (key == KeyCode.None
                    || key == KeyCode.Escape
                    || key == KeyCode.Backspace
                    || key == KeyCode.Delete
                    || code >= (int)KeyCode.Mouse0)
                {
                    continue;
                }

                list.Add(key);
            }

            return list.ToArray();
        }
    }
}
