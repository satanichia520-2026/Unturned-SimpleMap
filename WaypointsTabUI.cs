using System;
using System.Collections.Generic;
using System.Globalization;
using SDG.Unturned;
using UnityEngine;

namespace SimpleMap
{
    internal sealed class WaypointsTabUI
    {
        private readonly WaypointStore store;
        private readonly EffectiveMapPolicy policy;
        private readonly SimpleMapClientNetBridge netBridge;
        private readonly Action<Vector3> onFocusWorldPoint;
        private readonly Action<string, Vector3, string> onTeleportRequest;

        private readonly ISleekElement root;
        private readonly ISleekField nameField;
        private readonly ISleekField xField;
        private readonly ISleekField zField;
        private readonly ISleekButton colorButton;
        private readonly ISleekButton groupButton;
        private readonly ISleekButton undoButton;
        private readonly ISleekField searchField;
        private readonly ISleekButton filterButton;
        private readonly ISleekScrollView listScrollView;

        private int selectedColorIndex;
        private int selectedGroupIndex;
        private int activeFilterIndex; // 0=全部, 1=服务器地标, 2=收藏, 3=常用, 4=基地, 5=物资, 6=危险
        private string searchQuery = string.Empty;

        // Inline waypoint editing state (rename + category + color)
        private string editingWaypointId;
        private string editingName = string.Empty;
        private int editingColorIndex;
        private int editingGroupIndex;

        private static readonly string[] FilterLabels =
        {
            "筛选: 全部",
            "筛选: 服务器地标",
            "筛选: 收藏",
            "筛选: 常用",
            "筛选: 基地",
            "筛选: 物资",
            "筛选: 危险"
        };

        public ISleekElement Root => root;

        public WaypointsTabUI(
            ISleekElement parent,
            WaypointStore store,
            EffectiveMapPolicy policy,
            SimpleMapClientNetBridge netBridge,
            Action<Vector3> onFocusWorldPoint,
            Action<string, Vector3, string> onTeleportRequest)
        {
            this.store = store;
            this.policy = policy;
            this.netBridge = netBridge;
            this.onFocusWorldPoint = onFocusWorldPoint;
            this.onTeleportRequest = onTeleportRequest;

            root = Glazier.Get().CreateFrame();
            root.PositionOffset_X = 5;
            root.PositionOffset_Y = 94;
            root.PositionScale_X = 0.6f;
            root.SizeOffset_X = -15;
            root.SizeOffset_Y = -104;
            root.SizeScale_X = 0.4f;
            root.SizeScale_Y = 1f;
            root.IsVisible = false;
            parent.AddChild(root);

            // Row 1: Name input + Quick Add at current player position
            nameField = Glazier.Get().CreateStringField();
            nameField.PositionOffset_Y = 0;
            nameField.SizeScale_X = 0.56f;
            nameField.SizeOffset_X = -4;
            nameField.SizeOffset_Y = 30;
            nameField.MaxLength = 40;
            nameField.PlaceholderText = "路径点名称（留空自动命名）";
            root.AddChild(nameField);

            ISleekButton addHereButton = Glazier.Get().CreateButton();
            addHereButton.PositionScale_X = 0.56f;
            addHereButton.PositionOffset_X = 4;
            addHereButton.PositionOffset_Y = 0;
            addHereButton.SizeScale_X = 0.44f;
            addHereButton.SizeOffset_X = -4;
            addHereButton.SizeOffset_Y = 30;
            addHereButton.Text = "+ 记录当前位置";
            addHereButton.TooltipText = "在角色当前位置创建路径点（大地图上也可 Shift+右键 快速添加）";
            addHereButton.OnClicked += OnClickedAddHere;
            root.AddChild(addHereButton);

            // Row 2: Custom X / Z + Color cycle + Group cycle + Add by coords
            xField = Glazier.Get().CreateStringField();
            xField.PositionOffset_Y = 36;
            xField.SizeScale_X = 0.22f;
            xField.SizeOffset_X = -3;
            xField.SizeOffset_Y = 30;
            xField.PlaceholderText = "X 坐标";
            root.AddChild(xField);

            zField = Glazier.Get().CreateStringField();
            zField.PositionScale_X = 0.22f;
            zField.PositionOffset_X = 3;
            zField.PositionOffset_Y = 36;
            zField.SizeScale_X = 0.22f;
            zField.SizeOffset_X = -6;
            zField.SizeOffset_Y = 30;
            zField.PlaceholderText = "Z 坐标";
            root.AddChild(zField);

            colorButton = Glazier.Get().CreateButton();
            colorButton.PositionScale_X = 0.44f;
            colorButton.PositionOffset_X = 3;
            colorButton.PositionOffset_Y = 36;
            colorButton.SizeScale_X = 0.19f;
            colorButton.SizeOffset_X = -6;
            colorButton.SizeOffset_Y = 30;
            colorButton.OnClicked += OnClickedCycleColor;
            root.AddChild(colorButton);

            groupButton = Glazier.Get().CreateButton();
            groupButton.PositionScale_X = 0.63f;
            groupButton.PositionOffset_X = 3;
            groupButton.PositionOffset_Y = 36;
            groupButton.SizeScale_X = 0.17f;
            groupButton.SizeOffset_X = -6;
            groupButton.SizeOffset_Y = 30;
            groupButton.OnClicked += OnClickedCycleGroup;
            root.AddChild(groupButton);

            ISleekButton addCoordButton = Glazier.Get().CreateButton();
            addCoordButton.PositionScale_X = 0.80f;
            addCoordButton.PositionOffset_X = 3;
            addCoordButton.PositionOffset_Y = 36;
            addCoordButton.SizeScale_X = 0.20f;
            addCoordButton.SizeOffset_X = -3;
            addCoordButton.SizeOffset_Y = 30;
            addCoordButton.Text = "+ 按坐标";
            addCoordButton.TooltipText = "按左侧输入的 X / Z 坐标添加路径点";
            addCoordButton.OnClicked += OnClickedAddByCoords;
            root.AddChild(addCoordButton);

            // Row 3: Search + Filter + Undo delete
            searchField = Glazier.Get().CreateStringField();
            searchField.PositionOffset_Y = 72;
            searchField.SizeScale_X = 0.46f;
            searchField.SizeOffset_X = -4;
            searchField.SizeOffset_Y = 30;
            searchField.PlaceholderText = "搜索路径点 / 地标...";
            searchField.OnTextChanged += (_, text) =>
            {
                searchQuery = text ?? string.Empty;
                RebuildList();
            };
            root.AddChild(searchField);

            filterButton = Glazier.Get().CreateButton();
            filterButton.PositionScale_X = 0.46f;
            filterButton.PositionOffset_X = 4;
            filterButton.PositionOffset_Y = 72;
            filterButton.SizeScale_X = 0.30f;
            filterButton.SizeOffset_X = -8;
            filterButton.SizeOffset_Y = 30;
            filterButton.Text = FilterLabels[0];
            filterButton.OnClicked += OnClickedCycleFilter;
            root.AddChild(filterButton);

            undoButton = Glazier.Get().CreateButton();
            undoButton.PositionScale_X = 0.76f;
            undoButton.PositionOffset_X = 4;
            undoButton.PositionOffset_Y = 72;
            undoButton.SizeScale_X = 0.24f;
            undoButton.SizeOffset_X = -4;
            undoButton.SizeOffset_Y = 30;
            undoButton.Text = "撤销删除";
            undoButton.OnClicked += OnClickedUndo;
            root.AddChild(undoButton);

            // Scrollable list of Toast + Death Point + Server POIs + Personal Waypoints
            listScrollView = Glazier.Get().CreateScrollView();
            listScrollView.PositionOffset_Y = 110;
            listScrollView.SizeScale_X = 1f;
            listScrollView.SizeScale_Y = 1f;
            listScrollView.SizeOffset_Y = -110;
            listScrollView.ScaleContentToWidth = true;
            root.AddChild(listScrollView);

            UpdateColorAndGroupButtons();
            this.store.Changed += RebuildList;
            if (this.netBridge != null)
            {
                this.netBridge.TeleportReceiptReceived += OnTeleportReceipt;
            }
        }

        public void Dispose()
        {
            store.Changed -= RebuildList;
            if (netBridge != null)
            {
                netBridge.TeleportReceiptReceived -= OnTeleportReceipt;
            }
        }

        public void SetVisible(bool visible)
        {
            root.IsVisible = visible;
            if (!visible)
            {
                editingWaypointId = null;
            }
            else
            {
                RebuildList();
            }
        }

        private void OnTeleportReceipt(bool ok, string reasonCode, int cooldownSec, string label)
        {
            if (root.IsVisible && !ok)
            {
                RebuildList();
            }
        }

        public void RebuildList()
        {
            if (listScrollView == null)
            {
                return;
            }

            listScrollView.RemoveAllChildren();
            undoButton.IsClickable = store.CanUndoDelete;

            Vector3 playerPos = Player.LocalPlayer != null ? Player.LocalPlayer.transform.position : Vector3.zero;
            bool alive = Player.LocalPlayer != null && Player.LocalPlayer.life != null && !Player.LocalPlayer.life.isDead;
            bool canTpPersonal = alive && policy.CanTeleportPersonalWaypoint;
            bool canTpDeath = alive && policy.CanTeleportDeathPoint;
            bool canTpPoiPolicy = alive && policy.CanTeleportServerPoi;
            float y = 0f;

            // 0. Transient server feedback notice (e.g., teleport cooldown / combat block)
            if (netBridge != null && netBridge.HasActiveToast())
            {
                ISleekBox toastBox = Glazier.Get().CreateBox();
                toastBox.PositionOffset_Y = y;
                toastBox.SizeScale_X = 1f;
                toastBox.SizeOffset_Y = 34;
                toastBox.TextColor = new SleekColor(netBridge.ActiveToastColor);
                toastBox.Text = netBridge.ActiveToastMessage;
                listScrollView.AddChild(toastBox);
                y += 40f;
            }

            // 1. Death point card (always pinned at top when allowed & present)
            DeathPointData dp = store.DeathPoint;
            bool showDeath = policy.DeathPointAllowed && dp != null && dp.HasDeathPoint && activeFilterIndex != 1;
            if (showDeath)
            {
                y = AddDeathPointCard(dp, playerPos, canTpDeath, y);
            }

            // 2. Server Public POIs (shown in All or Server POI filter)
            int shownPois = 0;
            if (netBridge != null && netBridge.ServerWaypoints.Count > 0 && (activeFilterIndex == 0 || activeFilterIndex == 1))
            {
                IReadOnlyList<ServerWaypointItem> pois = netBridge.ServerWaypoints;
                for (int i = 0; i < pois.Count; i++)
                {
                    ServerWaypointItem poi = pois[i];
                    if (poi == null || !MatchesPoiSearch(poi))
                    {
                        continue;
                    }

                    bool poiCanTp = canTpPoiPolicy && (poi.CanTeleport || policy.IsAdminTeleportBypass);
                    y = AddServerPoiCard(poi, playerPos, poiCanTp, y);
                    shownPois++;
                }
            }

            // 3. Filtered & sorted personal waypoints (hidden when filter == 1 Server POI only)
            List<WaypointItem> filtered = new List<WaypointItem>();
            if (activeFilterIndex != 1)
            {
                IReadOnlyList<WaypointItem> all = store.Waypoints;
                for (int i = 0; i < all.Count; i++)
                {
                    WaypointItem item = all[i];
                    if (!MatchesFilter(item))
                    {
                        continue;
                    }

                    filtered.Add(item);
                }

                filtered.Sort((a, b) =>
                {
                    int favCmp = b.Favorite.CompareTo(a.Favorite);
                    if (favCmp != 0)
                    {
                        return favCmp;
                    }

                    return b.CreatedAtUnixSeconds.CompareTo(a.CreatedAtUnixSeconds);
                });
            }

            if (filtered.Count == 0 && shownPois == 0 && !showDeath)
            {
                ISleekBox emptyBox = Glazier.Get().CreateBox();
                emptyBox.PositionOffset_Y = y;
                emptyBox.SizeScale_X = 1f;
                emptyBox.SizeOffset_Y = 56;
                emptyBox.Text = activeFilterIndex == 1
                    ? "当前服务器暂无公共地标 POI\n管理员可使用指令 smap poi add <名称> 添加"
                    : "暂无路径点\n可点击上方「+ 记录当前位置」或在大地图上 Shift + 右键 添加";
                listScrollView.AddChild(emptyBox);
                y += 64f;
            }
            else
            {
                for (int i = 0; i < filtered.Count; i++)
                {
                    y = AddWaypointCard(filtered[i], playerPos, canTpPersonal, y);
                }
            }

            listScrollView.ContentSizeOffset = new Vector2(0f, Mathf.Max(0f, y - 8f));
        }

        private float AddServerPoiCard(ServerWaypointItem poi, Vector3 playerPos, bool canTeleport, float y)
        {
            const float cardHeight = 66f;
            ISleekBox card = Glazier.Get().CreateBox();
            card.PositionOffset_Y = y;
            card.SizeScale_X = 1f;
            card.SizeOffset_Y = cardHeight;
            listScrollView.AddChild(card);

            Color poiColor = WaypointPresets.ParseColor(poi.ColorHex);
            float dist = Vector3.Distance(playerPos, poi.ToWorldPosition());

            ISleekLabel title = Glazier.Get().CreateLabel();
            title.PositionOffset_X = 10;
            title.PositionOffset_Y = 4;
            title.SizeScale_X = 1f;
            title.SizeOffset_X = -20;
            title.SizeOffset_Y = 24;
            title.TextAlignment = TextAnchor.MiddleLeft;
            title.TextColor = new SleekColor(poiColor);
            title.FontSize = ESleekFontSize.Default;
            title.Text = $"◆ [服务器地标] {poi.Name}  ({Mathf.RoundToInt(dist)}m)";
            card.AddChild(title);

            ISleekLabel coordLabel = Glazier.Get().CreateLabel();
            coordLabel.PositionOffset_X = 10;
            coordLabel.PositionOffset_Y = 30;
            coordLabel.SizeScale_X = 0.56f;
            coordLabel.SizeOffset_Y = 30;
            coordLabel.TextAlignment = TextAnchor.MiddleLeft;
            coordLabel.FontSize = ESleekFontSize.Small;
            coordLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.72f);
            coordLabel.Text = $"X:{Mathf.RoundToInt(poi.X)}  Z:{Mathf.RoundToInt(poi.Z)}  (服主公共标点)";
            card.AddChild(coordLabel);

            ISleekButton tpBtn = Glazier.Get().CreateButton();
            tpBtn.PositionScale_X = 1f;
            tpBtn.PositionOffset_X = -114;
            tpBtn.PositionOffset_Y = 32;
            tpBtn.SizeOffset_X = 52;
            tpBtn.SizeOffset_Y = 28;
            tpBtn.Text = "传送";
            tpBtn.IsClickable = canTeleport;
            tpBtn.TooltipText = canTeleport
                ? BuildTeleportTooltip($"服务器地标「{poi.Name}」")
                : (poi.CanTeleport ? "当前服主策略未开放地标传送" : "该服务器地标未开放传送");
            tpBtn.OnClicked += _ => onTeleportRequest?.Invoke("poi", poi.ToWorldPosition(), poi.Id);
            card.AddChild(tpBtn);

            ISleekButton focusBtn = Glazier.Get().CreateButton();
            focusBtn.PositionScale_X = 1f;
            focusBtn.PositionOffset_X = -58;
            focusBtn.PositionOffset_Y = 32;
            focusBtn.SizeOffset_X = 52;
            focusBtn.SizeOffset_Y = 28;
            focusBtn.Text = "定位";
            focusBtn.OnClicked += _ => onFocusWorldPoint?.Invoke(poi.ToWorldPosition());
            card.AddChild(focusBtn);

            return y + cardHeight + 8f;
        }

        private float AddDeathPointCard(DeathPointData dp, Vector3 playerPos, bool canTeleport, float y)
        {
            const float cardHeight = 68f;
            ISleekBox card = Glazier.Get().CreateBox();
            card.PositionOffset_Y = y;
            card.SizeScale_X = 1f;
            card.SizeOffset_Y = cardHeight;
            listScrollView.AddChild(card);

            float dist = Vector3.Distance(playerPos, dp.ToWorldPosition());

            ISleekLabel title = Glazier.Get().CreateLabel();
            title.PositionOffset_X = 10;
            title.PositionOffset_Y = 4;
            title.SizeScale_X = 1f;
            title.SizeOffset_X = -20;
            title.SizeOffset_Y = 24;
            title.TextAlignment = TextAnchor.MiddleLeft;
            title.TextColor = ESleekTint.BAD;
            title.FontSize = ESleekFontSize.Default;
            title.Text = $"✖ 最近死亡点  ({Mathf.RoundToInt(dist)}m)";
            card.AddChild(title);

            ISleekLabel coordLabel = Glazier.Get().CreateLabel();
            coordLabel.PositionOffset_X = 10;
            coordLabel.PositionOffset_Y = 30;
            coordLabel.SizeScale_X = 0.42f;
            coordLabel.SizeOffset_Y = 30;
            coordLabel.TextAlignment = TextAnchor.MiddleLeft;
            coordLabel.FontSize = ESleekFontSize.Small;
            coordLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.7f);
            coordLabel.Text = $"X:{Mathf.RoundToInt(dp.X)}  Z:{Mathf.RoundToInt(dp.Z)}";
            card.AddChild(coordLabel);

            ISleekButton tpBtn = Glazier.Get().CreateButton();
            tpBtn.PositionScale_X = 1f;
            tpBtn.PositionOffset_X = -260;
            tpBtn.PositionOffset_Y = 32;
            tpBtn.SizeOffset_X = 48;
            tpBtn.SizeOffset_Y = 28;
            tpBtn.Text = "传送";
            tpBtn.IsClickable = canTeleport;
            tpBtn.TooltipText = canTeleport
                ? BuildTeleportTooltip("最近死亡点")
                : "当前服主策略未开放死亡点传送";
            tpBtn.OnClicked += _ => onTeleportRequest?.Invoke("dp", dp.ToWorldPosition(), "最近死亡点");
            card.AddChild(tpBtn);

            ISleekButton focusBtn = Glazier.Get().CreateButton();
            focusBtn.PositionScale_X = 1f;
            focusBtn.PositionOffset_X = -208;
            focusBtn.PositionOffset_Y = 32;
            focusBtn.SizeOffset_X = 48;
            focusBtn.SizeOffset_Y = 28;
            focusBtn.Text = "定位";
            focusBtn.OnClicked += _ => onFocusWorldPoint?.Invoke(dp.ToWorldPosition());
            card.AddChild(focusBtn);

            ISleekButton visBtn = Glazier.Get().CreateButton();
            visBtn.PositionScale_X = 1f;
            visBtn.PositionOffset_X = -156;
            visBtn.PositionOffset_Y = 32;
            visBtn.SizeOffset_X = 48;
            visBtn.SizeOffset_Y = 28;
            visBtn.Text = dp.Visible ? "显示" : "隐藏";
            visBtn.OnClicked += _ => store.ToggleDeathPointVisible();
            card.AddChild(visBtn);

            ISleekButton saveBtn = Glazier.Get().CreateButton();
            saveBtn.PositionScale_X = 1f;
            saveBtn.PositionOffset_X = -104;
            saveBtn.PositionOffset_Y = 32;
            saveBtn.SizeOffset_X = 48;
            saveBtn.SizeOffset_Y = 28;
            saveBtn.Text = "保存";
            saveBtn.TooltipText = "转为永久路径点";
            saveBtn.OnClicked += _ => store.PromoteDeathPointToWaypoint();
            card.AddChild(saveBtn);

            ISleekButton clearBtn = Glazier.Get().CreateButton();
            clearBtn.PositionScale_X = 1f;
            clearBtn.PositionOffset_X = -52;
            clearBtn.PositionOffset_Y = 32;
            clearBtn.SizeOffset_X = 46;
            clearBtn.SizeOffset_Y = 28;
            clearBtn.Text = "清除";
            clearBtn.OnClicked += _ => store.ClearDeathPoint();
            card.AddChild(clearBtn);

            return y + cardHeight + 10f;
        }

        private float AddWaypointCard(WaypointItem item, Vector3 playerPos, bool canTeleport, float y)
        {
            string id = item.Id;
            bool isEditing = string.Equals(editingWaypointId, id, StringComparison.Ordinal);

            if (isEditing)
            {
                return AddWaypointInlineEditorCard(item, y);
            }

            const float cardHeight = 66f;
            ISleekBox card = Glazier.Get().CreateBox();
            card.PositionOffset_Y = y;
            card.SizeScale_X = 1f;
            card.SizeOffset_Y = cardHeight;
            listScrollView.AddChild(card);

            Color wpColor = WaypointPresets.ParseColor(item.ColorHex);
            float dist = Vector3.Distance(playerPos, item.ToWorldPosition());

            ISleekLabel title = Glazier.Get().CreateLabel();
            title.PositionOffset_X = 10;
            title.PositionOffset_Y = 4;
            title.SizeScale_X = 1f;
            title.SizeOffset_X = -20;
            title.SizeOffset_Y = 24;
            title.TextAlignment = TextAnchor.MiddleLeft;
            title.TextColor = new SleekColor(wpColor);
            title.FontSize = ESleekFontSize.Default;
            string starPrefix = item.Favorite ? "★ " : "● ";
            title.Text = $"{starPrefix}{item.Name}  [{WaypointPresets.GetGroupDisplayName(item.Group)}]  ({Mathf.RoundToInt(dist)}m)";
            card.AddChild(title);

            ISleekLabel coordLabel = Glazier.Get().CreateLabel();
            coordLabel.PositionOffset_X = 10;
            coordLabel.PositionOffset_Y = 30;
            coordLabel.SizeScale_X = 0.40f;
            coordLabel.SizeOffset_Y = 30;
            coordLabel.TextAlignment = TextAnchor.MiddleLeft;
            coordLabel.FontSize = ESleekFontSize.Small;
            coordLabel.TextColor = new SleekColor(ESleekTint.FONT, item.Visible ? 0.72f : 0.4f);
            coordLabel.Text = $"X:{Mathf.RoundToInt(item.X)}  Z:{Mathf.RoundToInt(item.Z)}";
            card.AddChild(coordLabel);

            ISleekButton tpBtn = Glazier.Get().CreateButton();
            tpBtn.PositionScale_X = 1f;
            tpBtn.PositionOffset_X = -286;
            tpBtn.PositionOffset_Y = 32;
            tpBtn.SizeOffset_X = 46;
            tpBtn.SizeOffset_Y = 28;
            tpBtn.Text = "传送";
            tpBtn.IsClickable = canTeleport;
            tpBtn.TooltipText = canTeleport
                ? BuildTeleportTooltip($"「{item.Name}」")
                : "当前服主策略未开放个人路径点传送";
            tpBtn.OnClicked += _ => onTeleportRequest?.Invoke("wp", item.ToWorldPosition(), item.Name);
            card.AddChild(tpBtn);

            ISleekButton focusBtn = Glazier.Get().CreateButton();
            focusBtn.PositionScale_X = 1f;
            focusBtn.PositionOffset_X = -236;
            focusBtn.PositionOffset_Y = 32;
            focusBtn.SizeOffset_X = 46;
            focusBtn.SizeOffset_Y = 28;
            focusBtn.Text = "定位";
            focusBtn.OnClicked += _ => onFocusWorldPoint?.Invoke(item.ToWorldPosition());
            card.AddChild(focusBtn);

            ISleekButton editBtn = Glazier.Get().CreateButton();
            editBtn.PositionScale_X = 1f;
            editBtn.PositionOffset_X = -186;
            editBtn.PositionOffset_Y = 32;
            editBtn.SizeOffset_X = 46;
            editBtn.SizeOffset_Y = 28;
            editBtn.Text = "编辑";
            editBtn.TooltipText = "重命名并重新选择分类与颜色";
            editBtn.OnClicked += _ => BeginInlineEdit(item);
            card.AddChild(editBtn);

            ISleekButton favBtn = Glazier.Get().CreateButton();
            favBtn.PositionScale_X = 1f;
            favBtn.PositionOffset_X = -136;
            favBtn.PositionOffset_Y = 32;
            favBtn.SizeOffset_X = 34;
            favBtn.SizeOffset_Y = 28;
            favBtn.Text = item.Favorite ? "★" : "☆";
            favBtn.TooltipText = "收藏 / 取消收藏";
            favBtn.OnClicked += _ => store.ToggleFavorite(id);
            card.AddChild(favBtn);

            ISleekButton visBtn = Glazier.Get().CreateButton();
            visBtn.PositionScale_X = 1f;
            visBtn.PositionOffset_X = -98;
            visBtn.PositionOffset_Y = 32;
            visBtn.SizeOffset_X = 44;
            visBtn.SizeOffset_Y = 28;
            visBtn.Text = item.Visible ? "显示" : "隐藏";
            visBtn.OnClicked += _ => store.ToggleVisible(id);
            card.AddChild(visBtn);

            ISleekButton delBtn = Glazier.Get().CreateButton();
            delBtn.PositionScale_X = 1f;
            delBtn.PositionOffset_X = -50;
            delBtn.PositionOffset_Y = 32;
            delBtn.SizeOffset_X = 44;
            delBtn.SizeOffset_Y = 28;
            delBtn.Text = "删除";
            delBtn.OnClicked += _ => store.DeleteWaypoint(id);
            card.AddChild(delBtn);

            return y + cardHeight + 8f;
        }

        private string BuildTeleportTooltip(string targetDesc)
        {
            if (Provider.isServer)
            {
                return $"直接传送到 {targetDesc}（自动检测安全落点）";
            }

            return policy.TeleportCooldownSeconds > 0
                ? $"请求服务端安全传送到 {targetDesc}（冷却 {policy.TeleportCooldownSeconds}s）"
                : $"请求服务端安全传送到 {targetDesc}";
        }

        private float AddWaypointInlineEditorCard(WaypointItem item, float y)
        {
            const float cardHeight = 114f;
            ISleekBox card = Glazier.Get().CreateBox();
            card.PositionOffset_Y = y;
            card.SizeScale_X = 1f;
            card.SizeOffset_Y = cardHeight;
            listScrollView.AddChild(card);

            string id = item.Id;

            ISleekField editNameField = Glazier.Get().CreateStringField();
            editNameField.PositionOffset_X = 8;
            editNameField.PositionOffset_Y = 8;
            editNameField.SizeScale_X = 1f;
            editNameField.SizeOffset_X = -16;
            editNameField.SizeOffset_Y = 30;
            editNameField.MaxLength = 40;
            editNameField.PlaceholderText = "输入新的路径点名称...";
            editNameField.Text = editingName;
            editNameField.OnTextChanged += (_, text) => editingName = text ?? string.Empty;
            editNameField.OnTextSubmitted += _ => CommitInlineEdit(id);
            card.AddChild(editNameField);

            WaypointColorPreset currentColor = WaypointPresets.Colors[editingColorIndex];
            ISleekButton editColorBtn = Glazier.Get().CreateButton();
            editColorBtn.PositionOffset_X = 8;
            editColorBtn.PositionOffset_Y = 44;
            editColorBtn.SizeScale_X = 0.5f;
            editColorBtn.SizeOffset_X = -12;
            editColorBtn.SizeOffset_Y = 28;
            editColorBtn.Text = $"颜色: ● {currentColor.Label}";
            editColorBtn.TextColor = new SleekColor(currentColor.Color);
            editColorBtn.TooltipText = "左键下一颜色 / 右键上一颜色";
            editColorBtn.OnClicked += _ =>
            {
                editingColorIndex = (editingColorIndex + 1) % WaypointPresets.Colors.Length;
                WaypointColorPreset next = WaypointPresets.Colors[editingColorIndex];
                editColorBtn.Text = $"颜色: ● {next.Label}";
                editColorBtn.TextColor = new SleekColor(next.Color);
            };
            editColorBtn.OnRightClicked += _ =>
            {
                editingColorIndex = (editingColorIndex - 1 + WaypointPresets.Colors.Length) % WaypointPresets.Colors.Length;
                WaypointColorPreset prev = WaypointPresets.Colors[editingColorIndex];
                editColorBtn.Text = $"颜色: ● {prev.Label}";
                editColorBtn.TextColor = new SleekColor(prev.Color);
            };
            card.AddChild(editColorBtn);

            ISleekButton editGroupBtn = Glazier.Get().CreateButton();
            editGroupBtn.PositionScale_X = 0.5f;
            editGroupBtn.PositionOffset_X = 4;
            editGroupBtn.PositionOffset_Y = 44;
            editGroupBtn.SizeScale_X = 0.5f;
            editGroupBtn.SizeOffset_X = -12;
            editGroupBtn.SizeOffset_Y = 28;
            editGroupBtn.Text = $"分类: {WaypointPresets.GroupLabels[editingGroupIndex]}";
            editGroupBtn.TooltipText = "左键下一分类 / 右键上一分类";
            editGroupBtn.OnClicked += _ =>
            {
                editingGroupIndex = (editingGroupIndex + 1) % WaypointPresets.GroupIds.Length;
                editGroupBtn.Text = $"分类: {WaypointPresets.GroupLabels[editingGroupIndex]}";
            };
            editGroupBtn.OnRightClicked += _ =>
            {
                editingGroupIndex = (editingGroupIndex - 1 + WaypointPresets.GroupIds.Length) % WaypointPresets.GroupIds.Length;
                editGroupBtn.Text = $"分类: {WaypointPresets.GroupLabels[editingGroupIndex]}";
            };
            card.AddChild(editGroupBtn);

            ISleekLabel coordHint = Glazier.Get().CreateLabel();
            coordHint.PositionOffset_X = 10;
            coordHint.PositionOffset_Y = 78;
            coordHint.SizeScale_X = 0.5f;
            coordHint.SizeOffset_Y = 28;
            coordHint.TextAlignment = TextAnchor.MiddleLeft;
            coordHint.FontSize = ESleekFontSize.Small;
            coordHint.TextColor = new SleekColor(ESleekTint.FONT, 0.65f);
            coordHint.Text = $"坐标 X:{Mathf.RoundToInt(item.X)}  Z:{Mathf.RoundToInt(item.Z)}";
            card.AddChild(coordHint);

            ISleekButton saveBtn = Glazier.Get().CreateButton();
            saveBtn.PositionScale_X = 1f;
            saveBtn.PositionOffset_X = -152;
            saveBtn.PositionOffset_Y = 78;
            saveBtn.SizeOffset_X = 76;
            saveBtn.SizeOffset_Y = 28;
            saveBtn.Text = "保存修改";
            saveBtn.OnClicked += _ => CommitInlineEdit(id);
            card.AddChild(saveBtn);

            ISleekButton cancelBtn = Glazier.Get().CreateButton();
            cancelBtn.PositionScale_X = 1f;
            cancelBtn.PositionOffset_X = -72;
            cancelBtn.PositionOffset_Y = 78;
            cancelBtn.SizeOffset_X = 64;
            cancelBtn.SizeOffset_Y = 28;
            cancelBtn.Text = "取消";
            cancelBtn.OnClicked += _ =>
            {
                editingWaypointId = null;
                RebuildList();
            };
            card.AddChild(cancelBtn);

            return y + cardHeight + 8f;
        }

        private void BeginInlineEdit(WaypointItem item)
        {
            editingWaypointId = item.Id;
            editingName = item.Name ?? string.Empty;
            editingColorIndex = FindColorIndex(item.ColorHex);
            editingGroupIndex = FindGroupIndex(item.Group);
            RebuildList();
        }

        private void CommitInlineEdit(string id)
        {
            string finalName = string.IsNullOrWhiteSpace(editingName) ? null : editingName.Trim();
            string finalColor = WaypointPresets.Colors[editingColorIndex].Hex;
            string finalGroup = WaypointPresets.GroupIds[editingGroupIndex];
            editingWaypointId = null;
            store.UpdateWaypoint(id, finalName, finalColor, finalGroup);
        }

        private static int FindColorIndex(string hex)
        {
            for (int i = 0; i < WaypointPresets.Colors.Length; i++)
            {
                if (string.Equals(WaypointPresets.Colors[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private static int FindGroupIndex(string groupId)
        {
            for (int i = 0; i < WaypointPresets.GroupIds.Length; i++)
            {
                if (string.Equals(WaypointPresets.GroupIds[i], groupId, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private bool MatchesPoiSearch(ServerWaypointItem poi)
        {
            if (string.IsNullOrWhiteSpace(searchQuery))
            {
                return true;
            }

            string q = searchQuery.Trim();
            return (poi.Name != null && poi.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (poi.Group != null && poi.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private bool MatchesFilter(WaypointItem item)
        {
            if (activeFilterIndex == 2 && !item.Favorite)
            {
                return false;
            }
            else if (activeFilterIndex >= 3)
            {
                string groupId = WaypointPresets.GroupIds[activeFilterIndex - 3];
                if (!string.Equals(item.Group, groupId, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                string q = searchQuery.Trim();
                bool matchName = item.Name != null && item.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                bool matchGroup = WaypointPresets.GetGroupDisplayName(item.Group).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!matchName && !matchGroup)
                {
                    return false;
                }
            }

            return true;
        }

        private void OnClickedAddHere(ISleekElement button)
        {
            if (Player.LocalPlayer == null)
            {
                return;
            }

            Vector3 pos = Player.LocalPlayer.transform.position;
            string name = string.IsNullOrWhiteSpace(nameField.Text)
                ? $"路径点 #{store.Waypoints.Count + 1}"
                : nameField.Text.Trim();

            store.AddWaypoint(
                name,
                pos,
                WaypointPresets.Colors[selectedColorIndex].Hex,
                WaypointPresets.GroupIds[selectedGroupIndex]);

            nameField.Text = string.Empty;
        }

        private void OnClickedAddByCoords(ISleekElement button)
        {
            if (!float.TryParse(xField.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(zField.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
            {
                return;
            }

            float fallbackY = Player.LocalPlayer != null ? Player.LocalPlayer.transform.position.y : 0f;
            float y = MapCoordinateHelper.ResolveGroundHeight(x, z, fallbackY);
            string name = string.IsNullOrWhiteSpace(nameField.Text)
                ? $"({Mathf.RoundToInt(x)}, {Mathf.RoundToInt(z)})"
                : nameField.Text.Trim();

            store.AddWaypoint(
                name,
                new Vector3(x, y, z),
                WaypointPresets.Colors[selectedColorIndex].Hex,
                WaypointPresets.GroupIds[selectedGroupIndex]);

            nameField.Text = string.Empty;
            xField.Text = string.Empty;
            zField.Text = string.Empty;
        }

        private void OnClickedCycleColor(ISleekElement button)
        {
            selectedColorIndex = (selectedColorIndex + 1) % WaypointPresets.Colors.Length;
            UpdateColorAndGroupButtons();
        }

        private void OnClickedCycleGroup(ISleekElement button)
        {
            selectedGroupIndex = (selectedGroupIndex + 1) % WaypointPresets.GroupIds.Length;
            UpdateColorAndGroupButtons();
        }

        private void OnClickedCycleFilter(ISleekElement button)
        {
            activeFilterIndex = (activeFilterIndex + 1) % FilterLabels.Length;
            filterButton.Text = FilterLabels[activeFilterIndex];
            RebuildList();
        }

        private void OnClickedUndo(ISleekElement button)
        {
            store.UndoLastDelete();
        }

        private void UpdateColorAndGroupButtons()
        {
            WaypointColorPreset preset = WaypointPresets.Colors[selectedColorIndex];
            colorButton.Text = $"● {preset.Label}";
            colorButton.TextColor = new SleekColor(preset.Color);
            groupButton.Text = WaypointPresets.GroupLabels[selectedGroupIndex];
        }
    }
}
