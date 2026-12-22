using System.Collections.Generic;
using Engine;
using Engine.Graphics;
using Engine.Media;
using Game;

namespace CyclopsVisor
{
    /// <summary>
    /// 英雄面板 UI 的布局与绘制（纯 2D 绘制，不依赖原版 Widget 树）。
    /// 以 1280x720 为基准整体缩放，适配手机高分辨率屏幕与触控操作。
    /// </summary>
    public static class CyclopsUi
    {
        public static Texture2D Portrait;
        public static Texture2D VisorIcon;
        public static BitmapFont Font;

        /// <summary>游戏 HUD（物品栏/生命条等）在屏幕上的上边缘像素位置，0 表示未知；面板会自动上移避免被遮挡。</summary>
        public static float HudTopLimit;

        /// <summary>原版左右侧边栏/触控区占用的屏幕横向范围（像素），面板会避让它们。</summary>
        public static float SideLeftLimit;
        public static float SideRightLimit;

        public struct RectF
        {
            public float Left;
            public float Top;
            public float Width;
            public float Height;

            public RectF(float left, float top, float width, float height)
            {
                Left = left;
                Top = top;
                Width = width;
                Height = height;
            }

            public float Right => Left + Width;
            public float Bottom => Top + Height;
        }

        public struct Layout
        {
            public RectF Panel;
            public RectF PortraitArea;
            public RectF TextArea;
            public RectF EquipSlot;
            public RectF DestroyButton;
            public RectF CloseButton;
        }

        /// <summary>装备栏弹窗中的一行（信物条目或“解除装备”）。</summary>
        public struct PopupItem
        {
            public string Label;
            public bool IsUnequip;
            public Block Block;
            public int Value;
        }

        /// <summary>以 1280x720 为基准计算界面缩放系数，屏幕越大 UI 越大。</summary>
        public static float ComputeScale(Vector2 screen)
        {
            return MathUtils.Clamp(MathUtils.Min(screen.X / 1280f, screen.Y / 720f), 0.8f, 1.8f);
        }

        static float PopupWidth(Vector2 screen) => 290f * ComputeScale(screen);
        static float PopupRowHeight(Vector2 screen) => 44f * ComputeScale(screen);
        static float PopupPadding(Vector2 screen) => 10f * ComputeScale(screen);

        public static void LoadAssets()
        {
            if (Portrait == null)
            {
                Portrait = ContentManager.Get<Texture2D>("Textures/UI/CyclopsPortrait", null, false);
            }
            if (VisorIcon == null)
            {
                VisorIcon = ContentManager.Get<Texture2D>("Textures/UI/CyclopsVisorIcon", null, false);
            }
            if (Font == null)
            {
                Font = ContentManager.Get<BitmapFont>("Fonts/Pericles", null, false);
            }
        }

        /// <summary>手机触摸模式下的“英雄”按钮（屏幕顶部居中，避开两侧 HUD 按钮），点击打开面板。</summary>
        public static RectF ComputeOpenButton(Vector2 screen)
        {
            float s = ComputeScale(screen);
            float width = 140f * s;
            float height = 52f * s;
            return new RectF(screen.X * 0.5f - width * 0.5f, 12f * s, width, height);
        }

        /// <summary>手机触摸模式下的圆形“射击”按钮（屏幕右侧中间），按住持续发射。</summary>
        public static RectF ComputeFireButton(Vector2 screen)
        {
            float s = ComputeScale(screen);
            float radius = 58f * s;
            float cx = screen.X - 26f * s - radius;
            float cy = screen.Y * 0.5f;
            return new RectF(cx - radius, cy - radius, radius * 2f, radius * 2f);
        }

        /// <summary>判断触点是否落在圆形“射击”按钮内（比按钮略大一点，便于手指按住）。</summary>
        public static bool HitTestFireButton(Vector2 screen, Vector2 point)
        {
            float s = ComputeScale(screen);
            RectF rect = ComputeFireButton(screen);
            float cx = rect.Left + rect.Width * 0.5f;
            float cy = rect.Top + rect.Height * 0.5f;
            float radius = rect.Width * 0.5f + 6f * s;
            float dx = point.X - cx;
            float dy = point.Y - cy;
            return dx * dx + dy * dy <= radius * radius;
        }

        public static void DrawOpenButton(PrimitivesRenderer2D pr, Vector2 screen, int layer)
        {
            float s = ComputeScale(screen);
            RectF rect = ComputeOpenButton(screen);
            Fill(pr, new RectF(rect.Left - 2f * s, rect.Top - 2f * s, rect.Width + 4f * s, rect.Height + 4f * s), new Color(255, 170, 60, 90), layer);
            Fill(pr, rect, new Color(232, 186, 96, 235), layer + 1);
            Fill(pr, new RectF(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, rect.Height - 4f), new Color(14, 16, 26, 240), layer + 2);
            DrawText(pr, "英雄", new Vector2(rect.Left + rect.Width * 0.5f, rect.Top + 12f * s), 1.0f * s,
                new Color(255, 214, 110, 255), TextAnchor.HorizontalCenter, layer + 3);
        }

        public static void DrawFireButton(PrimitivesRenderer2D pr, Vector2 screen, bool firing, bool overheated, int layer)
        {
            float s = ComputeScale(screen);
            RectF rect = ComputeFireButton(screen);
            Vector2 center = new Vector2(rect.Left + rect.Width * 0.5f, rect.Top + rect.Height * 0.5f);
            float radius = rect.Width * 0.5f;
            Color border = overheated ? new Color(160, 60, 50, 220) : new Color(235, 90, 70, 235);
            FillCircle(pr, center, radius + 5f * s, new Color(255, 60, 40, 70), layer);
            FillCircle(pr, center, radius, border, layer + 1);
            FillCircle(pr, center, radius - 3f * s,
                firing && !overheated ? new Color(120, 26, 18, 245) : new Color(34, 14, 12, 240), layer + 2);
            string text = overheated ? "过热中" : (firing ? "射击中" : "射击");
            DrawText(pr, text, new Vector2(center.X, center.Y - 13f * s), 1.0f * s,
                overheated ? new Color(190, 150, 140, 235) : new Color(255, 220, 190, 255), TextAnchor.HorizontalCenter, layer + 3);
        }

        public static Layout ComputeLayout(Vector2 screen)
        {
            float s = ComputeScale(screen);
            float panelWidth = MathUtils.Clamp(screen.X * 0.76f, 600f * s, 1280f * s);
            float panelHeight = MathUtils.Clamp(screen.Y * 0.80f, 360f * s, 680f * s);

            // 避让原版左右侧边栏 / 触控区：把面板限制在中间可用宽度内，尽量保持屏幕居中
            float minX = SideLeftLimit > 0f ? SideLeftLimit + 10f * s : 8f * s;
            float maxX = SideRightLimit > 0f && SideRightLimit < screen.X ? SideRightLimit - 10f * s : screen.X - 8f * s;
            if (maxX - minX < 420f * s)
            {
                minX = 8f * s;
                maxX = screen.X - 8f * s;
            }
            float availableWidth = MathUtils.Max(200f * s, maxX - minX);
            if (panelWidth > availableWidth)
            {
                panelWidth = availableWidth;
            }
            float px = MathUtils.Clamp((screen.X - panelWidth) * 0.5f, minX, MathUtils.Max(minX, maxX - panelWidth));
            float py = (screen.Y - panelHeight) * 0.5f;

            // 避免面板底部被底部的快捷物品栏/生命条遮挡：必要时缩小并整体上移
            if (HudTopLimit > 0f)
            {
                float minTop = 8f * s;
                float maxBottom = HudTopLimit - 10f * s;
                float available = maxBottom - minTop;
                if (available > 200f * s && panelHeight > available)
                {
                    panelHeight = available;
                }
                if (py + panelHeight > maxBottom)
                {
                    py = MathUtils.Max(minTop, maxBottom - panelHeight);
                }
            }

            Layout layout;
            layout.Panel = new RectF(px, py, panelWidth, panelHeight);

            float padding = 18f * s;
            float portraitWidth = panelWidth * 0.38f;
            layout.PortraitArea = new RectF(px + padding, py + padding,
                portraitWidth - padding, panelHeight - padding * 2f);
            layout.TextArea = new RectF(px + portraitWidth + padding * 0.5f, py + padding,
                panelWidth - portraitWidth - padding * 1.5f, panelHeight - padding * 2f);

            float slotSize = 92f * s;
            layout.EquipSlot = new RectF(
                layout.TextArea.Right - slotSize,
                layout.TextArea.Top + 82f * s,
                slotSize, slotSize);

            // 英雄专属功能按钮（如镭射眼的摧毁模式），放在装备栏左侧
            float buttonHeight = 42f * s;
            float buttonWidth = MathUtils.Min(180f * s,
                MathUtils.Max(125f * s, layout.EquipSlot.Left - layout.TextArea.Left - 14f * s));
            layout.DestroyButton = new RectF(
                layout.EquipSlot.Left - buttonWidth - 14f * s,
                layout.EquipSlot.Top + (slotSize - buttonHeight) * 0.5f,
                buttonWidth, buttonHeight);

            // 面板底部居中的关闭按钮（鼠标与手机均可点击）
            float closeWidth = 140f * s;
            float closeHeight = 38f * s;
            layout.CloseButton = new RectF(
                px + (panelWidth - closeWidth) * 0.5f,
                py + panelHeight - padding - closeHeight,
                closeWidth, closeHeight);
            return layout;
        }

        public static void DrawPanel(PrimitivesRenderer2D pr, Vector2 screen, bool equipped, float energyRatio, bool overheated,
            bool showDestroyButton, bool destroyMode)
        {
            float s = ComputeScale(screen);
            Layout layout = ComputeLayout(screen);
            RectF panel = layout.Panel;

            // 外发光 + 金色边框 + 深色主体
            Fill(pr, new RectF(panel.Left - 4f, panel.Top - 4f, panel.Width + 8f, panel.Height + 8f), new Color(255, 170, 60, 70), 200);
            Fill(pr, panel, new Color(232, 186, 96, 235), 201);
            Fill(pr, new RectF(panel.Left + 3f, panel.Top + 3f, panel.Width - 6f, panel.Height - 6f), new Color(14, 16, 26, 246), 202);

            // 左侧立绘区：只有装备信物后才显示英雄立绘
            Fill(pr, layout.PortraitArea, new Color(8, 10, 18, 220), 203);
            if (equipped)
            {
                DrawPortrait(pr, layout.PortraitArea, 204);
            }
            else
            {
                DrawPortraitLock(pr, layout.PortraitArea, s, 204);
            }
            Fill(pr, new RectF(layout.PortraitArea.Right - 2f, layout.PortraitArea.Top, 2f, layout.PortraitArea.Height), new Color(232, 186, 96, 120), 205);

            // 标题：只有装备信物后才显示英雄名字
            if (equipped)
            {
                DrawText(pr, "镭射眼  CYCLOPS", new Vector2(layout.TextArea.Left, layout.TextArea.Top), 1.35f * s, new Color(255, 214, 110, 255), TextAnchor.Left, 206);
            }
            else
            {
                DrawText(pr, "???  未装备信物", new Vector2(layout.TextArea.Left, layout.TextArea.Top), 1.35f * s, new Color(120, 124, 140, 235), TextAnchor.Left, 206);
            }
            Fill(pr, new RectF(layout.TextArea.Left, layout.TextArea.Top + 38f * s, layout.TextArea.Width, 2f), new Color(232, 186, 96, 150), 206);

            // 装备栏
            DrawEquipSlot(pr, layout.EquipSlot, equipped, s, 207);
            DrawText(pr, "装备栏", new Vector2(layout.EquipSlot.Left, layout.EquipSlot.Top - 26f * s), 0.85f * s,
                new Color(200, 200, 210, 235), TextAnchor.Left, 208);

            // 英雄专属按钮：仅装备对应英雄信物时显示
            if (showDestroyButton)
            {
                DrawDestroyButton(pr, layout.DestroyButton, destroyMode, s, 208);
            }

            float y = layout.EquipSlot.Bottom + 18f * s;
            float left = layout.TextArea.Left;

            if (!equipped)
            {
                DrawText(pr, "英雄信物未装备", new Vector2(left, y), 1.2f * s, new Color(255, 90, 80, 255), TextAnchor.Left, 208);
                y += 36f * s;
                DrawText(pr, "点击右侧装备栏，从列表中选择信物进行装备。", new Vector2(left, y), 0.85f * s, new Color(215, 215, 225, 240), TextAnchor.Left, 208);
                y += 26f * s;
                DrawText(pr, "背包和物品栏中的信物都会被识别（创造/生存通用）。", new Vector2(left, y), 0.85f * s, new Color(215, 215, 225, 240), TextAnchor.Left, 208);
                y += 26f * s;
                DrawText(pr, "装备后信物会从原物品栏移入此处，并解锁英雄能力。", new Vector2(left, y), 0.8f * s, new Color(160, 160, 175, 230), TextAnchor.Left, 208);
            }
            else
            {
                DrawText(pr, "英雄信物·镭射眼护目镜  已装备", new Vector2(left, y), 0.95f * s, new Color(120, 245, 150, 255), TextAnchor.Left, 208);
                y += 34f * s;
                DrawText(pr, "能力：光学冲击波", new Vector2(left, y), 1.08f * s, new Color(255, 214, 110, 255), TextAnchor.Left, 208);
                y += 32f * s;
                DrawText(pr, "· 按住 左Ctrl / 射击按钮：双眼射出光学冲击波，汇聚于准星目标", new Vector2(left, y), 0.85f * s, new Color(225, 225, 235, 240), TextAnchor.Left, 208);
                y += 26f * s;
                DrawText(pr, "· 伤害：每 0.5 秒 20~200 点随机伤害并强力击退", new Vector2(left, y), 0.85f * s, new Color(225, 225, 235, 240), TextAnchor.Left, 208);
                y += 26f * s;
                DrawText(pr, "· 射程无限，过热需冷却；摧毁模式开启后可摧毁方块", new Vector2(left, y), 0.85f * s, new Color(225, 225, 235, 240), TextAnchor.Left, 208);
                y += 26f * s;
                DrawText(pr, "· 点击装备栏可解除装备，信物自动放回背包", new Vector2(left, y), 0.85f * s, new Color(225, 225, 235, 240), TextAnchor.Left, 208);
                y += 32f * s;
                string state = overheated ? "状态：镜片过热，冷却中" : "状态：可射击";
                DrawText(pr, state, new Vector2(left, y), 0.9f * s,
                    overheated ? new Color(255, 110, 90, 255) : new Color(120, 245, 150, 255), TextAnchor.Left, 208);
            }

            DrawCloseButton(pr, layout.CloseButton, s, 209);
        }

        static void DrawCloseButton(PrimitivesRenderer2D pr, RectF rect, float s, int layer)
        {
            Fill(pr, rect, new Color(232, 186, 96, 220), layer);
            Fill(pr, new RectF(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, rect.Height - 4f), new Color(30, 32, 44, 240), layer + 1);
            DrawText(pr, "关闭", new Vector2(rect.Left + rect.Width * 0.5f, rect.Top + 8f * s), 0.9f * s,
                new Color(235, 235, 245, 245), TextAnchor.HorizontalCenter, layer + 2);
        }

        static void DrawDestroyButton(PrimitivesRenderer2D pr, RectF rect, bool destroyMode, float s, int layer)
        {
            Fill(pr, rect, destroyMode ? new Color(210, 80, 56, 235) : new Color(86, 90, 104, 235), layer);
            Fill(pr, new RectF(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, rect.Height - 4f),
                destroyMode ? new Color(70, 22, 16, 240) : new Color(26, 28, 36, 240), layer + 1);
            string text = destroyMode ? "摧毁模式：开启" : "摧毁模式：关闭";
            DrawText(pr, text, new Vector2(rect.Left + rect.Width * 0.5f, rect.Top + 10f * s), 0.88f * s,
                destroyMode ? new Color(255, 200, 160, 255) : new Color(200, 204, 214, 240),
                TextAnchor.HorizontalCenter, layer + 2);
        }

        /// <summary>未装备时的立绘占位。</summary>
        static void DrawPortraitLock(PrimitivesRenderer2D pr, RectF area, float s, int layer)
        {
            float cx = area.Left + area.Width * 0.5f;
            DrawText(pr, "?", new Vector2(cx, area.Top + area.Height * 0.30f), 3.4f * s,
                new Color(90, 94, 110, 235), TextAnchor.HorizontalCenter, layer);
            DrawText(pr, "英雄信物未装备", new Vector2(cx, area.Top + area.Height * 0.62f), 0.8f * s,
                new Color(150, 154, 170, 230), TextAnchor.HorizontalCenter, layer);
        }

        /// <summary>
        /// 能量条：优先锚定在游戏 HUD（快捷物品栏 + 生命/食物条）正上方居中显示，不遮挡生命值和物品栏。
        /// </summary>
        public static void DrawEnergyBar(PrimitivesRenderer2D pr, Vector2 screen, float energyRatio, bool overheated, float time,
            Vector2? anchorCenter, float? anchorBottom)
        {
            float s = ComputeScale(screen);
            float width = 200f * s;
            float height = 11f * s;
            float centerX = anchorCenter.HasValue ? anchorCenter.Value.X : screen.X * 0.5f;
            float x = centerX - width * 0.5f;
            float y;
            if (anchorBottom.HasValue)
            {
                y = anchorBottom.Value - 10f * s - height;
            }
            else
            {
                y = screen.Y - 104f;
            }
            y = MathUtils.Clamp(y, 8f * s, MathUtils.Max(8f * s, screen.Y - height - 8f * s));

            Fill(pr, new RectF(x - 3f * s, y - 3f * s, width + 6f * s, height + 6f * s), new Color(0, 0, 0, 160), 190);
            Fill(pr, new RectF(x, y, width, height), new Color(26, 28, 36, 210), 191);

            float ratio = MathUtils.Clamp(energyRatio, 0f, 1f);
            Color fillColor;
            if (overheated)
            {
                float flash = 0.55f + 0.45f * (float)System.Math.Sin(time * 18f);
                fillColor = new Color((byte)255, (byte)(60 * flash), (byte)(40 * flash), (byte)255);
            }
            else if (ratio > 0.45f)
            {
                fillColor = new Color(255, 210, 90, 245);
            }
            else
            {
                fillColor = new Color(255, 110, 60, 245);
            }

            if (ratio > 0f)
            {
                Fill(pr, new RectF(x + 1f, y + 1f, (width - 2f) * ratio, height - 2f), fillColor, 192);
            }

            DrawText(pr, overheated ? "过热" : "能量", new Vector2(x - 8f * s, y - 4f * s), 0.7f * s,
                new Color(235, 235, 245, 240), TextAnchor.Right, 193);
        }

        static void DrawPortrait(PrimitivesRenderer2D pr, RectF area, int layer)
        {
            if (Portrait == null)
            {
                return;
            }
            float aspect = (float)Portrait.Width / Portrait.Height;
            float height = area.Height - 12f;
            float width = height * aspect;
            if (width > area.Width - 8f)
            {
                width = area.Width - 8f;
                height = width / aspect;
            }
            float x = area.Left + (area.Width - width) * 0.5f;
            float y = area.Top + (area.Height - height) * 0.5f;
            DrawTexture(pr, Portrait, new RectF(x, y, width, height), Color.White, layer);
        }

        static void DrawEquipSlot(PrimitivesRenderer2D pr, RectF slot, bool equipped, float s, int layer)
        {
            Fill(pr, slot, equipped ? new Color(60, 140, 90, 235) : new Color(40, 42, 52, 235), layer);
            Fill(pr, new RectF(slot.Left + 2f, slot.Top + 2f, slot.Width - 4f, slot.Height - 4f), new Color(12, 14, 20, 235), layer + 1);

            if (equipped && VisorIcon != null)
            {
                float iconAspect = (float)VisorIcon.Width / VisorIcon.Height;
                float margin = 8f * s;
                float iconWidth = slot.Width - margin * 2f;
                float iconHeight = iconWidth / iconAspect;
                if (iconHeight > slot.Height - margin * 2f)
                {
                    iconHeight = slot.Height - margin * 2f;
                    iconWidth = iconHeight * iconAspect;
                }
                DrawTexture(pr, VisorIcon,
                    new RectF(slot.Left + (slot.Width - iconWidth) * 0.5f, slot.Top + (slot.Height - iconHeight) * 0.5f, iconWidth, iconHeight),
                    Color.White, layer + 2);
            }
            else
            {
                DrawText(pr, "空", new Vector2(slot.Left + slot.Width * 0.5f, slot.Top + slot.Height * 0.26f), 0.92f * s,
                    new Color(140, 140, 155, 230), TextAnchor.HorizontalCenter, layer + 2);
                DrawText(pr, "点击装备", new Vector2(slot.Left + slot.Width * 0.5f, slot.Top + slot.Height * 0.58f), 0.66f * s,
                    new Color(140, 140, 155, 210), TextAnchor.HorizontalCenter, layer + 2);
            }
        }

        public static RectF ComputePopupRect(Vector2 screen, int rowCount)
        {
            float s = ComputeScale(screen);
            Layout layout = ComputeLayout(screen);
            float width = PopupWidth(screen);
            float height = PopupPadding(screen) * 2f + rowCount * PopupRowHeight(screen);
            float x = MathUtils.Clamp(layout.EquipSlot.Right - width, layout.Panel.Left + 8f * s, layout.Panel.Right - width - 8f * s);
            float y = layout.EquipSlot.Bottom + 8f * s;
            float bottomLimit = layout.CloseButton.Top - 8f * s;
            if (y + height > bottomLimit)
            {
                y = MathUtils.Max(layout.Panel.Top + 8f * s, bottomLimit - height);
            }
            return new RectF(x, y, width, height);
        }

        public static RectF GetPopupRowRect(Vector2 screen, int rowCount, int rowIndex)
        {
            RectF popup = ComputePopupRect(screen, rowCount);
            float rowHeight = PopupRowHeight(screen);
            return new RectF(popup.Left + 3f, popup.Top + PopupPadding(screen) + rowIndex * rowHeight,
                popup.Width - 6f, rowHeight);
        }

        public static bool HitTestPopup(Vector2 screen, int rowCount, Vector2 point, out int rowIndex)
        {
            rowIndex = -1;
            RectF popup = ComputePopupRect(screen, rowCount);
            if (point.X < popup.Left || point.X > popup.Right || point.Y < popup.Top || point.Y > popup.Bottom)
            {
                return false;
            }
            float rowHeight = PopupRowHeight(screen);
            int index = (int)((point.Y - popup.Top - PopupPadding(screen)) / rowHeight);
            if (index < 0 || index >= rowCount)
            {
                return false;
            }
            rowIndex = index;
            return true;
        }

        public static void DrawPopup(PrimitivesRenderer2D pr, Vector2 screen, IList<PopupItem> items, Vector2 cursor, int layer)
        {
            if (items == null || items.Count == 0)
            {
                return;
            }
            float s = ComputeScale(screen);
            float rowHeight = PopupRowHeight(screen);
            RectF popup = ComputePopupRect(screen, items.Count);
            Fill(pr, new RectF(popup.Left - 2f, popup.Top - 2f, popup.Width + 4f, popup.Height + 4f), new Color(232, 186, 96, 230), layer);
            Fill(pr, popup, new Color(18, 20, 30, 248), layer + 1);

            for (int i = 0; i < items.Count; i++)
            {
                RectF row = GetPopupRowRect(screen, items.Count, i);
                bool hover = cursor.X >= row.Left && cursor.X <= row.Right && cursor.Y >= row.Top && cursor.Y <= row.Bottom;
                PopupItem item = items[i];
                Color rowColor = hover
                    ? (item.IsUnequip ? new Color(140, 44, 44, 240) : new Color(64, 78, 110, 240))
                    : new Color(32, 36, 50, 240);
                Fill(pr, row, rowColor, layer + 2);
                Fill(pr, new RectF(row.Left, row.Bottom - 1f, row.Width, 1f), new Color(0, 0, 0, 120), layer + 3);

                if (item.IsUnequip)
                {
                    DrawText(pr, item.Label, new Vector2(row.Left + row.Width * 0.5f, row.Top + 11f * s), 0.88f * s,
                        new Color(255, 150, 140, 255), TextAnchor.HorizontalCenter, layer + 4);
                }
                else
                {
                    float iconSize = 32f * s;
                    DrawRelicIcon(pr, item.Block, item.Value,
                        new RectF(row.Left + 8f * s, row.Top + (rowHeight - iconSize) * 0.5f, iconSize, iconSize), layer + 4);
                    DrawText(pr, item.Label, new Vector2(row.Left + 46f * s, row.Top + 11f * s), 0.85f * s,
                        new Color(235, 235, 245, 245), TextAnchor.Left, layer + 4);
                }
            }
        }

        /// <summary>绘制任意信物方块的图标：镭射眼用高清图标，其它英雄信物用其图集槽位。</summary>
        static void DrawRelicIcon(PrimitivesRenderer2D pr, Block block, int value, RectF rect, int layer)
        {
            if (block == null)
            {
                return;
            }
            if (block is CyclopsRelicBlock && VisorIcon != null)
            {
                float aspect = (float)VisorIcon.Width / VisorIcon.Height;
                float width = rect.Width;
                float height = width / aspect;
                if (height > rect.Height)
                {
                    height = rect.Height;
                    width = height * aspect;
                }
                DrawTexture(pr, VisorIcon,
                    new RectF(rect.Left + (rect.Width - width) * 0.5f, rect.Top + (rect.Height - height) * 0.5f, width, height),
                    Color.White, layer);
                return;
            }

            Texture2D texture = block.GetDefaultTexture(value);
            int slot = block.GetFaceTextureSlot(-1, value);
            if (texture == null || slot < 0)
            {
                return;
            }
            float u0 = (slot % 16) / 16f;
            float v0 = (slot / 16) / 16f;
            float u1 = u0 + 1f / 16f;
            float v1 = v0 + 1f / 16f;
            TexturedBatch2D batch = pr.TexturedBatch(texture, false, layer, DepthStencilState.None, RasterizerState.CullNone, BlendState.AlphaBlend, SamplerState.LinearClamp);
            batch.QueueQuad(
                new Vector2(rect.Left, rect.Top),
                new Vector2(rect.Left, rect.Bottom),
                new Vector2(rect.Right, rect.Bottom),
                new Vector2(rect.Right, rect.Top),
                0f,
                new Vector2(u0, v0),
                new Vector2(u0, v1),
                new Vector2(u1, v1),
                new Vector2(u1, v0),
                Color.White);
        }

        public static void Fill(PrimitivesRenderer2D pr, RectF rect, Color color, int layer)
        {
            FlatBatch2D batch = pr.FlatBatch(layer, DepthStencilState.None, RasterizerState.CullNone, BlendState.AlphaBlend);
            batch.QueueQuad(
                new Vector2(rect.Left, rect.Top),
                new Vector2(rect.Left, rect.Bottom),
                new Vector2(rect.Right, rect.Bottom),
                new Vector2(rect.Right, rect.Top),
                0f,
                color);
        }

        public static void FillCircle(PrimitivesRenderer2D pr, Vector2 center, float radius, Color color, int layer)
        {
            FlatBatch2D batch = pr.FlatBatch(layer, DepthStencilState.None, RasterizerState.CullNone, BlendState.AlphaBlend);
            batch.QueueDisc(center, new Vector2(radius, radius), 0f, color, 48, 0f, (float)(System.Math.PI * 2.0));
        }

        public static void DrawTexture(PrimitivesRenderer2D pr, Texture2D texture, RectF rect, Color color, int layer)
        {
            TexturedBatch2D batch = pr.TexturedBatch(texture, false, layer, DepthStencilState.None, RasterizerState.CullNone, BlendState.AlphaBlend, SamplerState.LinearClamp);
            batch.QueueQuad(
                new Vector2(rect.Left, rect.Top),
                new Vector2(rect.Left, rect.Bottom),
                new Vector2(rect.Right, rect.Bottom),
                new Vector2(rect.Right, rect.Top),
                0f,
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
                color);
        }

        public static void DrawText(PrimitivesRenderer2D pr, string text, Vector2 position, float scale, Color color, TextAnchor anchor, int layer)
        {
            if (Font == null)
            {
                return;
            }
            FontBatch2D batch = pr.FontBatch(Font, layer, DepthStencilState.None, RasterizerState.CullNone, BlendState.AlphaBlend, SamplerState.LinearClamp);
            batch.QueueText(text, position, 0f, color, anchor, new Vector2(scale, scale), Vector2.Zero, 0f);
        }
    }
}
