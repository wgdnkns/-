using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Engine;
using Engine.Graphics;
using Game;
using GameEntitySystem;
using TemplatesDatabase;

namespace CyclopsVisor
{
    /// <summary>
    /// 镭射眼（Cyclops）主题模组：
    /// 护目镜作为「英雄信物」物品放在背包中，按 X 打开独立英雄面板并在装备栏中装备，
    /// 装备后按住左 Ctrl（手机为屏幕顶部“射击”按钮）从双眼射出光学冲击波（Optic Blast），汇聚到准星目标造成持续伤害并击退；
    /// 命中方块时会像中型炸药一样摧毁范围并激活爆炸物。
    /// </summary>
    public class CyclopsModLoader : ModLoader
    {
        public const string FireMappingName = "CyclopsFire";

        const float MaxHeat = 100f;
        const float HeatPerSecond = 28f;
        const float CoolRate = 22f;
        const float OverheatRecoverHeat = 40f;
        const float BlastRange = 300f;
        const float DamageInterval = 0.5f;
        const float DamageMin = 20f;
        const float DamageMax = 200f;
        const float ImpulsePerTick = 6f;
        const float SparkInterval = 0.2f;
        const float SoundInterval = 0.35f;
        const float EyeOffset = 0.12f;
        // 光学冲击波摧毁参数：压力与中型炸药桶一致（360），球形范围约 3 格
        const float BlastPressure = 360f;
        const float BlastRadius = 3.0f;
        const float BlastFalloff = 0.55f;
        const float BlastInterval = 0.5f;

        ComponentPlayer m_player;
        CyclopsBeamParticleSystem m_beam;
        readonly System.Random m_random = new System.Random();
        bool m_relicEquipped;
        int m_equippedValue;
        IInventory m_equippedInventory;
        bool m_panelOpen;
        bool m_popupOpen;
        bool m_destroyMode;
        // 当前存档持久化的装备状态（写入 project.xml，与运行期状态分开以支持跨存档隔离）
        readonly object m_stateLock = new object();
        bool m_persistEquipped;
        int m_persistValue;
        readonly List<CyclopsUi.PopupItem> m_popupItems = new List<CyclopsUi.PopupItem>();
        float m_heat;
        bool m_overheated;
        double m_nextDamageTime;
        double m_nextSparkTime;
        double m_nextSoundTime;
        double m_nextBlastTime;
        double m_lastGameTime;
        Vector2 m_screenSize = new Vector2(1280f, 720f);
        Vector2 m_cursor;
        bool m_cursorInit;
        bool m_touchMode;
        bool m_touchFire;
        // 手指按在“射击”按钮上后锁定持续射击：按住期间滑出按钮去转动视角也保持射击，松手才停止
        bool m_touchFireLatched;
        Widget m_panelWidget;
        // 面板点击去重与刚打开时的点击保护（防止打开面板的那次点击立刻触发面板内/外点击）
        double m_panelOpenedRealTime;
        double m_lastClickFrameStart = -1.0;
        // 是否由我们隐藏了原版侧边栏/触控区（PC 上关闭面板后延迟恢复，避开侧边栏滑出的瞬间动画）
        bool m_controlsHidden;
        double m_controlsRestoreTime;

        public CyclopsModLoader()
        {
        }

        public override void __ModInitialize()
        {
            ModsManager.RegisterHook("GuiUpdate", this, 0);
            ModsManager.RegisterHook("UpdateInput", this, 0);
            ModsManager.RegisterHook("DrawToScreen", this, 0);
            ModsManager.RegisterHook("BlocksInitalized", this, 0);
            ModsManager.RegisterHook("ProjectXmlSave", this, 0);
            ModsManager.RegisterHook("ProjectXmlLoad", this, 0);
            Log.Information("[CyclopsVisor] Mod initialized.");
        }

        void SetPersistedState(bool equipped, int value)
        {
            lock (m_stateLock)
            {
                m_persistEquipped = equipped;
                m_persistValue = equipped ? value : 0;
            }
        }

        /// <summary>从当前存档的 project.xml 读取装备状态（新存档没有该节点，不会继承其他存档的装备）。</summary>
#pragma warning disable CS0672
        public override void ProjectXmlLoad(XElement xElement)
        {
            LoadPersistedFromXml(xElement);
        }
#pragma warning restore CS0672

        public override void ProjectXmlLoad(XElement xElement, WorldInfo worldInfo, ContainerWidget gameWidget)
        {
            LoadPersistedFromXml(xElement);
        }

        void LoadPersistedFromXml(XElement xElement)
        {
            try
            {
                bool equipped = false;
                int value = 0;
                if (xElement != null)
                {
                    XAttribute equippedAttr = xElement.Attribute("CyclopsVisorEquipped");
                    XAttribute valueAttr = xElement.Attribute("CyclopsVisorValue");
                    equipped = equippedAttr != null
                        && string.Equals(equippedAttr.Value, "TRUE", StringComparison.OrdinalIgnoreCase);
                    if (valueAttr != null)
                    {
                        int.TryParse(valueAttr.Value, out value);
                    }
                }
                bool valid = equipped && value > 0 && IsRelicValue(value);
                SetPersistedState(valid, value);
                // 运行期状态清空，等玩家实体绑定后按存档恢复
                m_relicEquipped = false;
                m_equippedValue = 0;
                m_equippedInventory = null;
                m_destroyMode = false;
                Log.Information("[CyclopsVisor] Project loaded, persisted equipped=" + valid + ", value=" + value);
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        /// <summary>存档时把已装备的信物写入 project.xml，退出存档不再自动解除装备。</summary>
        public override void ProjectXmlSave(XElement xElement)
        {
            try
            {
                if (xElement == null)
                {
                    return;
                }
                bool equipped;
                int value;
                lock (m_stateLock)
                {
                    equipped = m_persistEquipped;
                    value = m_persistValue;
                }
                // 写在 project.xml 根节点属性上，随存档保存
                xElement.SetAttributeValue("CyclopsVisorEquipped", equipped ? "TRUE" : "FALSE");
                xElement.SetAttributeValue("CyclopsVisorValue", equipped ? value : 0);
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        public override void BlocksInitalized()
        {
            try
            {
                int index = GetRelicIndex();
                Block block = index >= 0 && index < BlocksManager.Blocks.Length ? BlocksManager.Blocks[index] : null;
                if (block != null)
                {
                    int value = Terrain.MakeBlockValue(index, 0, 0);
                    Log.Information("[CyclopsVisor] Relic block index=" + index
                        + ", type=" + block.GetType().Name
                        + ", textureSlot=" + block.DefaultTextureSlot
                        + ", isPlaceable=" + block.IsPlaceable
                        + ", craftingId=" + block.CraftingId
                        + ", name=" + block.GetDisplayName(null, value));
                }
                else
                {
                    Log.Information("[CyclopsVisor] Relic block not found, index=" + index);
                }
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        public override IEnumerable<KeyValuePair<string, object>> GetKeyboardMappings()
        {
            yield return new KeyValuePair<string, object>(FireMappingName, Engine.Input.Key.Control);
        }

        public override void GuiUpdate(ComponentGui componentGui)
        {
            try
            {
                Update(componentGui);
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        public override void UpdateInput(ComponentInput componentInput, WidgetInput widgetInput)
        {
            try
            {
                HandleInput(componentInput, widgetInput);
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        public override void DrawToScreen(ViewWidget viewWidget, Widget.DrawContext dc)
        {
            try
            {
                Draw(viewWidget, dc);
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        /// <summary>获取自定义信物方块的运行时索引（方块加载完成后由 BlocksManager 分配）。</summary>
        static int GetRelicIndex()
        {
            if (CyclopsRelicBlock.Index >= 0 && CyclopsRelicBlock.Index < BlocksManager.Blocks.Length
                && BlocksManager.Blocks[CyclopsRelicBlock.Index] is CyclopsRelicBlock)
            {
                return CyclopsRelicBlock.Index;
            }
            int index = BlocksManager.GetBlockIndex(typeof(CyclopsRelicBlock), false, false);
            if (index >= 0)
            {
                CyclopsRelicBlock.Index = index;
            }
            return index;
        }

        static bool IsRelicValue(int value)
        {
            int contents = Terrain.ExtractContents(value);
            return contents >= 0 && contents < BlocksManager.Blocks.Length
                && BlocksManager.Blocks[contents] is CyclopsRelicBlock;
        }

        /// <summary>收集玩家全部物品栏：生存背包/快捷栏 + 创造物品栏（二者在存档中独立保存）。</summary>
        static List<IInventory> GetPlayerInventories(ComponentPlayer player)
        {
            List<IInventory> inventories = new List<IInventory>();
            if (player == null || player.Entity == null)
            {
                return inventories;
            }
            ComponentInventory survival = player.Entity.FindComponent<ComponentInventory>();
            if (survival != null)
            {
                inventories.Add(survival);
            }
            ComponentCreativeInventory creative = player.Entity.FindComponent<ComponentCreativeInventory>();
            if (creative != null)
            {
                inventories.Add(creative);
            }
            return inventories;
        }

        /// <summary>当前是否为创造模式（创造模式物品可随意拿取，信物可随意装备/解除）。</summary>
        static bool IsCreativeMode(ComponentPlayer player)
        {
            if (player == null)
            {
                return false;
            }
            if (player.Project != null)
            {
                SubsystemGameInfo gameInfo = player.Project.FindSubsystem<SubsystemGameInfo>(false);
                if (gameInfo != null && gameInfo.WorldSettings != null)
                {
                    return gameInfo.WorldSettings.GameMode == GameMode.Creative;
                }
            }
            return player.ComponentMiner != null && player.ComponentMiner.Inventory is ComponentCreativeInventory;
        }

        /// <summary>打开面板时挂一个空的模态面板 Widget，让游戏进入和物品栏一样的 UI 模式（显示原生鼠标、屏蔽世界输入）。</summary>
        void OpenPanelUi(ComponentPlayer player)
        {
            m_panelWidget = new CanvasWidget();
            if (player.ComponentGui != null)
            {
                player.ComponentGui.ModalPanelWidget = m_panelWidget;
            }
            if (player.ComponentInput != null)
            {
                player.ComponentInput.AllowHandleInput = false;
            }
            Engine.Input.Mouse.IsMouseVisible = true;
            // 打开英雄面板时隐藏原版左右侧边栏与触控摇杆，避免它们显示出来与面板冲突/拦截点击
            SetOriginalControlsVisible(player, false);
            m_controlsHidden = true;
        }

        void ClosePanelUi(ComponentPlayer player)
        {
            if (player != null)
            {
                if (player.ComponentGui != null && m_panelWidget != null
                    && player.ComponentGui.ModalPanelWidget == m_panelWidget)
                {
                    player.ComponentGui.ModalPanelWidget = null;
                }
                if (player.ComponentInput != null)
                {
                    player.ComponentInput.AllowHandleInput = true;
                }
                // 触控模式下侧边栏本来就是常驻显示的，立即恢复；
                // PC 上关闭模态面板后原版侧边栏会播放滑出动画，等它滑出屏幕后再恢复显示，避免出现侧边栏一闪而过/滑出的效果。
                bool touch = m_touchMode || (player.ComponentInput != null && player.ComponentInput.IsControlledByTouch);
                if (touch)
                {
                    SetOriginalControlsVisible(player, true);
                    m_controlsHidden = false;
                }
                else
                {
                    m_controlsRestoreTime = Engine.Time.RealTime + 0.6;
                }
            }
            m_panelWidget = null;
        }

        /// <summary>显示/隐藏原版左右侧边栏（返回/衣物/背包/更多等按钮）与移动端触控摇杆。</summary>
        static void SetOriginalControlsVisible(ComponentPlayer player, bool visible)
        {
            try
            {
                if (player == null || player.ComponentGui == null)
                {
                    return;
                }
                GameWidget gameWidget = player.ComponentGui.GameWidget;
                ContainerWidget root = gameWidget != null ? gameWidget.GuiWidget : null;
                if (root == null)
                {
                    return;
                }
                string[] names = new string[]
                {
                    "LeftControlsContainer",
                    "RightControlsContainer",
                    "MoveContainer",
                    "LookContainer",
                };
                for (int i = 0; i < names.Length; i++)
                {
                    Widget widget = FindChildByName(root, names[i]);
                    if (widget != null)
                    {
                        widget.IsVisible = visible;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
        }

        static string DescribeInventory(IInventory inventory)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < inventory.SlotsCount; i++)
            {
                int count = inventory.GetSlotCount(i);
                if (count <= 0)
                {
                    continue;
                }
                int value = inventory.GetSlotValue(i);
                int contents = Terrain.ExtractContents(value);
                string typeName = contents >= 0 && contents < BlocksManager.Blocks.Length
                    && BlocksManager.Blocks[contents] != null
                    ? BlocksManager.Blocks[contents].GetType().Name : "null";
                sb.Append(i).Append(':').Append(typeName).Append("(value=").Append(value)
                    .Append(",data=").Append(Terrain.ExtractData(value)).Append(",count=").Append(count).Append(") ");
            }
            return sb.ToString();
        }

        void TogglePanel(bool open)
        {
            m_panelOpen = open;
            m_cursorInit = false;
            m_popupOpen = false;
            m_popupItems.Clear();
            if (m_player == null)
            {
                return;
            }
            if (open)
            {
                m_panelOpenedRealTime = Engine.Time.RealTime;
                OpenPanelUi(m_player);
            }
            else
            {
                ClosePanelUi(m_player);
                StopBeam(m_player);
            }
        }

        /// <summary>
        /// 统一处理鼠标点击、手机触摸点击与手柄软光标点击（均通过 WidgetInput.Tap 传入，屏幕像素坐标）。
        /// </summary>
        void HandleInput(ComponentInput componentInput, WidgetInput widgetInput)
        {
            if (m_player == null || componentInput == null || widgetInput == null
                || componentInput.Entity != m_player.Entity)
            {
                return;
            }

            m_touchMode = componentInput.IsControlledByTouch || Engine.Input.Touch.TouchLocations.Count > 0;

            // 手机触摸模式：按住右侧圆形“射击”按钮期间持续发射；
            // 按住后手指滑出按钮去转动视角也保持射击（锁定直到松手）
            m_touchFire = false;
            if (m_touchMode && !m_panelOpen && m_relicEquipped && widgetInput.Press.HasValue)
            {
                Vector2 press = widgetInput.Press.Value;
                if (m_touchFireLatched || CyclopsUi.HitTestFireButton(m_screenSize, press))
                {
                    m_touchFireLatched = true;
                    m_touchFire = true;
                }
            }
            else
            {
                m_touchFireLatched = false;
            }

            if (!widgetInput.Tap.HasValue)
            {
                return;
            }

            // WidgetInput.Tap 本身已是屏幕像素坐标（鼠标与触摸一致），与我们的绘制坐标一致
            Vector2 tap = widgetInput.Tap.Value;
            if (!m_panelOpen)
            {
                // 手机触摸模式：点击屏幕顶部的“英雄”按钮打开面板
                if (m_touchMode)
                {
                    CyclopsUi.RectF openButton = CyclopsUi.ComputeOpenButton(m_screenSize);
                    if (tap.X >= openButton.Left && tap.X <= openButton.Right
                        && tap.Y >= openButton.Top && tap.Y <= openButton.Bottom)
                    {
                        TogglePanel(true);
                    }
                }
                return;
            }

            ProcessClick(tap);
        }

        /// <summary>
        /// 处理一次屏幕像素坐标的点击：更新光标位置并分发到面板点击逻辑。
        /// 同一帧内 WidgetInput.Tap 与原始鼠标/触摸输入可能各触发一次，这里按帧去重；
        /// 面板刚打开的极短时间内忽略点击，避免打开面板的那次点击立刻又点到面板。
        /// </summary>
        void ProcessClick(Vector2 tap)
        {
            if (!m_panelOpen)
            {
                return;
            }
            double frameStart = Engine.Time.FrameStartTime;
            if (frameStart == m_lastClickFrameStart)
            {
                return;
            }
            if (Engine.Time.RealTime - m_panelOpenedRealTime < 0.15)
            {
                return;
            }
            m_lastClickFrameStart = frameStart;
            m_cursor = new Vector2(
                MathUtils.Clamp(tap.X, 0f, MathUtils.Max(1f, m_screenSize.X - 1f)),
                MathUtils.Clamp(tap.Y, 0f, MathUtils.Max(1f, m_screenSize.Y - 1f)));
            m_cursorInit = true;
            HandlePanelClick();
        }

        /// <summary>
        /// 直接读取鼠标左键与触摸按下的原始输入来点击面板。
        /// 不依赖原版 Widget 输入分发，即使底部关闭按钮被原版 HUD/侧边栏控件挡住也能正常点击。
        /// </summary>
        void ProcessRawClicks()
        {
            if (!m_panelOpen)
            {
                return;
            }
            if (Engine.Input.Mouse.IsMouseButtonDownOnce(Engine.Input.MouseButton.Left))
            {
                Point2? mousePos = Engine.Input.Mouse.MousePosition;
                if (mousePos.HasValue)
                {
                    ProcessClick(new Vector2(mousePos.Value.X, mousePos.Value.Y));
                }
            }
            ReadOnlyList<Engine.Input.TouchLocation> touches = Engine.Input.Touch.TouchLocations;
            for (int i = 0; i < touches.Count; i++)
            {
                Engine.Input.TouchLocation touch = touches[i];
                if (touch.State == Engine.Input.TouchLocationState.Pressed)
                {
                    ProcessClick(touch.Position);
                }
            }
        }

        void UpdateCursor()
        {
            if (!m_cursorInit)
            {
                m_cursor = new Vector2(m_screenSize.X * 0.5f, m_screenSize.Y * 0.55f);
                m_cursorInit = true;
            }

            Point2? position = Engine.Input.Mouse.MousePosition;
            if (position.HasValue && position.Value.X > 0 && position.Value.Y > 0)
            {
                m_cursor = new Vector2(position.Value.X, position.Value.Y);
            }
            else
            {
                Point2 movement = Engine.Input.Mouse.MouseMovement;
                m_cursor += new Vector2(movement.X, movement.Y);
            }

            m_cursor = new Vector2(
                MathUtils.Clamp(m_cursor.X, 0f, MathUtils.Max(1f, m_screenSize.X - 1f)),
                MathUtils.Clamp(m_cursor.Y, 0f, MathUtils.Max(1f, m_screenSize.Y - 1f)));
        }

        /// <summary>点击装备栏：已装备则弹出“解除装备”，未装备则列出所有物品栏中的信物。</summary>
        void OpenEquipPopup()
        {
            m_popupItems.Clear();
            if (m_relicEquipped)
            {
                CyclopsUi.PopupItem unequip = default;
                unequip.Label = "解除装备";
                unequip.IsUnequip = true;
                m_popupItems.Add(unequip);
                m_popupOpen = true;
                return;
            }

            List<IInventory> inventories = GetPlayerInventories(m_player);
            // 创造模式：物品可以随意拿取，直接列出所有已注册的英雄信物供随意装备
            if (IsCreativeMode(m_player))
            {
                for (int i = 0; i < BlocksManager.Blocks.Length; i++)
                {
                    Block block = BlocksManager.Blocks[i];
                    if (!(block is CyclopsRelicBlock))
                    {
                        continue;
                    }
                    int value = Terrain.MakeBlockValue(i, 0, 0);
                    CyclopsUi.PopupItem item = default;
                    item.Label = block.GetDisplayName(null, value);
                    item.Block = block;
                    item.Value = value;
                    m_popupItems.Add(item);
                }
                if (m_popupItems.Count == 0)
                {
                    m_popupOpen = false;
                    m_player.ComponentGui.DisplaySmallMessage("没有可用的英雄信物", new Color(255, 90, 80), true, true);
                    return;
                }
                m_popupOpen = true;
                return;
            }

            List<int> seenContents = new List<int>();
            for (int n = 0; n < inventories.Count; n++)
            {
                IInventory inventory = inventories[n];
                for (int i = 0; i < inventory.SlotsCount; i++)
                {
                    if (inventory.GetSlotCount(i) <= 0)
                    {
                        continue;
                    }
                    int value = inventory.GetSlotValue(i);
                    if (!IsRelicValue(value))
                    {
                        continue;
                    }
                    int contents = Terrain.ExtractContents(value);
                    if (seenContents.Contains(contents))
                    {
                        continue;
                    }
                    seenContents.Add(contents);
                    Block block = BlocksManager.Blocks[contents];
                    CyclopsUi.PopupItem item = default;
                    item.Label = block.GetDisplayName(null, value);
                    item.Block = block;
                    item.Value = value;
                    m_popupItems.Add(item);
                }
            }

            if (m_popupItems.Count == 0)
            {
                m_popupOpen = false;
                m_player.ComponentGui.DisplaySmallMessage("背包和物品栏中没有英雄信物", new Color(255, 90, 80), true, true);
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int n = 0; n < inventories.Count; n++)
                {
                    sb.Append('[').Append(inventories[n].GetType().Name).Append("] ")
                        .Append(DescribeInventory(inventories[n]));
                }
                Log.Information("[CyclopsVisor] No relic found, relicIndex=" + GetRelicIndex() + ", inventories=" + sb);
                return;
            }
            m_popupOpen = true;
        }

        void EquipRelicFromRow(CyclopsUi.PopupItem row)
        {
            int contents = Terrain.ExtractContents(row.Value);
            bool creative = IsCreativeMode(m_player);
            bool removed = false;
            IInventory removedFrom = null;
            List<IInventory> inventories = GetPlayerInventories(m_player);
            for (int n = 0; n < inventories.Count && !removed; n++)
            {
                IInventory inventory = inventories[n];
                for (int i = 0; i < inventory.SlotsCount; i++)
                {
                    if (inventory.GetSlotCount(i) <= 0)
                    {
                        continue;
                    }
                    int value = inventory.GetSlotValue(i);
                    if (Terrain.ExtractContents(value) != contents)
                    {
                        continue;
                    }
                    inventory.RemoveSlotItems(i, 1);
                    removed = true;
                    removedFrom = inventory;
                    break;
                }
            }
            // 生存模式必须从物品栏里拿出信物；创造模式物品可随意拿取，没有也能直接装备
            if (!removed && !creative)
            {
                m_player.ComponentGui.DisplaySmallMessage("没有找到该信物", new Color(255, 90, 80), true, true);
                return;
            }
            m_equippedValue = row.Value;
            m_equippedInventory = removedFrom;
            m_relicEquipped = true;
            m_destroyMode = false;
            SetPersistedState(true, row.Value);
            string name = row.Block != null ? row.Block.GetDisplayName(null, row.Value) : row.Label;
            m_player.ComponentGui.DisplaySmallMessage("英雄信物已装备：" + name, new Color(255, 210, 90), true, true);
        }

        void ClearEquippedState()
        {
            m_relicEquipped = false;
            m_equippedValue = 0;
            m_equippedInventory = null;
            m_destroyMode = false;
            SetPersistedState(false, 0);
            StopBeam(m_player);
        }

        void UnequipRelic()
        {
            // 创造模式物品可随意拿取：解除装备就是单纯解除，不会把信物放回背包或物品栏
            if (IsCreativeMode(m_player))
            {
                ClearEquippedState();
                m_player.ComponentGui.DisplaySmallMessage("已解除装备", new Color(220, 220, 230), false, false);
                return;
            }
            List<IInventory> inventories = GetPlayerInventories(m_player);
            // 生存模式：优先放回当前正在使用的物品栏，保证解除后能立刻在背包/快捷栏看到
            IInventory active = m_player.ComponentMiner != null ? m_player.ComponentMiner.Inventory : null;
            IInventory preferred = active != null && inventories.Contains(active) ? active : m_equippedInventory;
            if (preferred != null)
            {
                inventories.Remove(preferred);
                inventories.Insert(0, preferred);
            }
            for (int n = 0; n < inventories.Count; n++)
            {
                IInventory target = inventories[n];
                int slot = FindFreeSlot(target, m_equippedValue);
                if (slot < 0)
                {
                    continue;
                }
                try
                {
                    target.AddSlotItems(slot, m_equippedValue, 1);
                }
                catch (Exception e)
                {
                    Log.Error("[CyclopsVisor] AddSlotItems failed: " + e);
                    continue;
                }
                bool intoEquipped = m_equippedInventory == null || ReferenceEquals(target, m_equippedInventory);
                ClearEquippedState();
                m_player.ComponentGui.DisplaySmallMessage(
                    intoEquipped ? "已解除装备，信物已放回物品栏" : "已解除装备，信物已放入另一物品栏（切换生存/创造模式后可见）",
                    new Color(220, 220, 230), false, false);
                return;
            }
            m_player.ComponentGui.DisplaySmallMessage("背包已满，无法解除装备", new Color(255, 90, 80), true, true);
        }

        void HandlePanelClick()
        {
            if (m_player == null)
            {
                return;
            }

            CyclopsUi.Layout layout = CyclopsUi.ComputeLayout(m_screenSize);
            CyclopsUi.RectF panel = layout.Panel;
            CyclopsUi.RectF slot = layout.EquipSlot;
            bool onSlot = m_cursor.X >= slot.Left && m_cursor.X <= slot.Right
                && m_cursor.Y >= slot.Top && m_cursor.Y <= slot.Bottom;

            // 关闭按钮（鼠标与手机均可点击）
            CyclopsUi.RectF closeBtn = layout.CloseButton;
            if (m_cursor.X >= closeBtn.Left && m_cursor.X <= closeBtn.Right
                && m_cursor.Y >= closeBtn.Top && m_cursor.Y <= closeBtn.Bottom)
            {
                TogglePanel(false);
                return;
            }

            // 英雄专属按钮：仅装备对应英雄信物时显示与生效
            if (m_relicEquipped && IsRelicValue(m_equippedValue))
            {
                CyclopsUi.RectF btn = layout.DestroyButton;
                if (m_cursor.X >= btn.Left && m_cursor.X <= btn.Right
                    && m_cursor.Y >= btn.Top && m_cursor.Y <= btn.Bottom)
                {
                    m_destroyMode = !m_destroyMode;
                    m_popupOpen = false;
                    m_popupItems.Clear();
                    return;
                }
            }

            if (m_popupOpen)
            {
                int rowIndex;
                if (CyclopsUi.HitTestPopup(m_screenSize, m_popupItems.Count, m_cursor, out rowIndex))
                {
                    CyclopsUi.PopupItem row = m_popupItems[rowIndex];
                    m_popupOpen = false;
                    m_popupItems.Clear();
                    if (row.IsUnequip)
                    {
                        UnequipRelic();
                    }
                    else
                    {
                        EquipRelicFromRow(row);
                    }
                    return;
                }
                m_popupOpen = false;
                m_popupItems.Clear();
                if (!onSlot)
                {
                    if (m_touchMode && !HitTestRect(panel, m_cursor))
                    {
                        TogglePanel(false);
                    }
                    return;
                }
            }

            if (onSlot)
            {
                OpenEquipPopup();
                return;
            }

            // 手机触摸模式：点击面板外区域关闭面板
            if (m_touchMode && !HitTestRect(panel, m_cursor))
            {
                TogglePanel(false);
            }
        }

        static bool HitTestRect(CyclopsUi.RectF rect, Vector2 point)
        {
            return point.X >= rect.Left && point.X <= rect.Right
                && point.Y >= rect.Top && point.Y <= rect.Bottom;
        }

        /// <summary>
        /// 找一个能真正放入信物的格子：
        /// 优先与已有信物堆叠，其次空的可视快捷栏格子，最后空的背包格子；
        /// 用 GetSlotCapacity 过滤掉隐藏槽位（生存 7~9 号隐藏槽容量为 0，创造物品栏 10 号以后的槽位不显示）。
        /// </summary>
        static int FindFreeSlot(IInventory inventory, int value)
        {
            int slotsCount = inventory.SlotsCount;
            int visible = MathUtils.Clamp(inventory.VisibleSlotsCount, 0, slotsCount);
            bool creative = inventory is ComponentCreativeInventory;

            for (int i = 0; i < slotsCount; i++)
            {
                if (creative && i >= visible)
                {
                    continue;
                }
                int count = inventory.GetSlotCount(i);
                if (count > 0 && inventory.GetSlotValue(i) == value
                    && count < inventory.GetSlotCapacity(i, value))
                {
                    return i;
                }
            }

            for (int i = 0; i < visible; i++)
            {
                if (inventory.GetSlotCount(i) == 0 && inventory.GetSlotCapacity(i, value) > 0)
                {
                    return i;
                }
            }

            // 生存背包格子（7~9 号隐藏槽容量为 0 会被自动跳过；创造物品栏的隐藏槽位不显示，不使用）
            if (!creative)
            {
                for (int i = visible; i < slotsCount; i++)
                {
                    if (inventory.GetSlotCount(i) == 0 && inventory.GetSlotCapacity(i, value) > 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        /// <summary>
        /// 退出世界时只清理运行期状态：装备状态已随存档保存，不会自动解除装备；
        /// 下次进入该存档会按 project.xml 中的记录恢复装备。
        /// </summary>
        public override void OnProjectDisposed()
        {
            try
            {
                if (m_panelOpen)
                {
                    ClosePanelUi(m_player);
                }
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
            m_panelOpen = false;
            m_popupOpen = false;
            m_popupItems.Clear();
            m_destroyMode = false;
            m_touchMode = false;
            m_touchFire = false;
            m_relicEquipped = false;
            m_equippedValue = 0;
            m_equippedInventory = null;
            m_beam = null;
            m_player = null;
            // 防止状态泄漏到下一个存档；下一个项目加载时会由 ProjectXmlLoad 重新填充
            SetPersistedState(false, 0);
        }

        void Update(ComponentGui gui)
        {
            ComponentPlayer player = gui.Entity.FindComponent<ComponentPlayer>();
            if (player == null || player.Project == null)
            {
                return;
            }

            if (m_player != player)
            {
                if (m_panelOpen && m_player != null)
                {
                    ClosePanelUi(m_player);
                }
                m_player = player;
                m_panelOpen = false;
                m_popupOpen = false;
                m_popupItems.Clear();
                m_destroyMode = false;
                m_touchMode = false;
                m_touchFire = false;
                m_beam = null;
                m_heat = 0f;
                m_overheated = false;
                m_nextDamageTime = 0.0;
                m_nextSparkTime = 0.0;
                m_nextSoundTime = 0.0;
                m_nextBlastTime = 0.0;
                m_lastGameTime = 0.0;
                // 按当前存档持久化的状态恢复装备（新存档没有记录则保持未装备）
                bool equipped;
                int value;
                lock (m_stateLock)
                {
                    equipped = m_persistEquipped;
                    value = m_persistValue;
                }
                m_equippedInventory = null;
                if (equipped && IsRelicValue(value))
                {
                    m_relicEquipped = true;
                    m_equippedValue = value;
                }
                else
                {
                    m_relicEquipped = false;
                    m_equippedValue = 0;
                }
            }

            SubsystemTime subsystemTime = player.Project.FindSubsystem<SubsystemTime>(true);
            double now = subsystemTime.GameTime;
            float dt = m_lastGameTime > 0.0 ? (float)(now - m_lastGameTime) : 0f;
            m_lastGameTime = now;
            dt = MathUtils.Clamp(dt, 0f, 0.1f);

            m_touchMode = (player.ComponentInput != null && player.ComponentInput.IsControlledByTouch)
                || Engine.Input.Touch.TouchLocations.Count > 0;

            // 面板关闭后恢复之前隐藏的侧边栏：触控操作时立即恢复；PC 上等原版滑出动画结束后再恢复，避免侧边栏闪现
            if (!m_panelOpen && m_controlsHidden && (m_touchMode || Engine.Time.RealTime >= m_controlsRestoreTime))
            {
                SetOriginalControlsVisible(player, true);
                m_controlsHidden = false;
            }

            if (Engine.Input.Keyboard.IsKeyDownOnce(Engine.Input.Key.X))
            {
                TogglePanel(!m_panelOpen);
            }

            // 面板打开时：显示鼠标并更新悬停光标；点击同时监听 WidgetInput.Tap 与原始鼠标/触摸输入
            if (m_panelOpen)
            {
                Engine.Input.Mouse.IsMouseVisible = true;
                UpdateCursor();
                ProcessRawClicks();
            }

            bool holding = m_relicEquipped && !m_panelOpen
                && (Engine.Input.Keyboard.IsKeyDown(GetFireKey()) || m_touchFire);

            if (holding && !m_overheated)
            {
                Beam(gui, player, now);
                m_heat += HeatPerSecond * dt;
                if (m_heat >= MaxHeat)
                {
                    m_heat = MaxHeat;
                    m_overheated = true;
                    gui.DisplaySmallMessage("镜片过热！", new Color(255, 60, 50), true, true);
                }
            }
            else
            {
                m_heat = MathUtils.Max(0f, m_heat - CoolRate * dt);
                if (m_overheated && m_heat <= OverheatRecoverHeat)
                {
                    m_overheated = false;
                }
                StopBeam(player);
            }
        }

        /// <summary>
        /// 2D 绘制使用的是屏幕像素坐标，而 viewWidget.ActualSize 是 UI 逻辑坐标（会被 UIScale 缩放），
        /// 通过 GlobalTransform 把逻辑尺寸换算成真实屏幕像素尺寸，才能保证面板在屏幕正中。
        /// </summary>
        static Vector2 GetScreenPixelSize(ViewWidget viewWidget)
        {
            Vector2 size = viewWidget.ActualSize;
            try
            {
                Matrix transform = viewWidget.GlobalTransform;
                Vector2 p0 = Vector2.Transform(Vector2.Zero, transform);
                Vector2 p1 = Vector2.Transform(size, transform);
                Vector2 pixels = p1 - p0;
                if (pixels.X >= 1f && pixels.Y >= 1f)
                {
                    return pixels;
                }
            }
            catch (Exception e)
            {
                Log.Error("[CyclopsVisor] " + e);
            }
            return size;
        }

        void Draw(ViewWidget viewWidget, Widget.DrawContext dc)
        {
            Vector2 screen = GetScreenPixelSize(viewWidget);
            if (screen.X < 100f || screen.Y < 100f)
            {
                return;
            }
            m_screenSize = screen;

            if (m_panelOpen)
            {
                Engine.Input.Mouse.IsMouseVisible = true;
            }
            CyclopsUi.LoadAssets();
            PrimitivesRenderer2D pr = dc.PrimitivesRenderer2D;
            if (pr == null)
            {
                return;
            }

            double time = m_player != null && m_player.Project != null
                ? m_player.Project.FindSubsystem<SubsystemTime>(false)?.GameTime ?? 0.0
                : 0.0;

            // 读取游戏 HUD（快捷物品栏 + 生命/食物条）的屏幕包围盒，用于能量条定位与面板避让
            ComponentGui gui = m_player != null ? m_player.ComponentGui : null;
            BoundingRectangle? hudBounds = GetHudBounds(gui);
            CyclopsUi.HudTopLimit = hudBounds.HasValue ? hudBounds.Value.Min.Y : 0f;

            // 读取原版左右侧边栏与移动端触控区的屏幕横向范围，让英雄面板避让
            float sideLeft;
            float sideRight;
            GetSideLimits(gui, screen, out sideLeft, out sideRight);
            CyclopsUi.SideLeftLimit = sideLeft;
            CyclopsUi.SideRightLimit = sideRight;
            Vector2? anchorCenter = null;
            float? anchorBottom = null;
            if (hudBounds.HasValue)
            {
                anchorCenter = hudBounds.Value.Center();
                anchorBottom = hudBounds.Value.Min.Y;
            }

            float energyRatio = (MaxHeat - m_heat) / MaxHeat;
            if (m_relicEquipped || m_heat > 0.01f)
            {
                // 能量条居中显示在 HUD 正上方，避免遮挡生命值与物品栏
                CyclopsUi.DrawEnergyBar(pr, screen, energyRatio, m_overheated, (float)time, anchorCenter, anchorBottom);
            }

            if (m_panelOpen)
            {
                CyclopsUi.DrawPanel(pr, screen, m_relicEquipped, energyRatio, m_overheated,
                    m_relicEquipped && IsRelicValue(m_equippedValue), m_destroyMode);
                if (m_popupOpen && m_popupItems.Count > 0)
                {
                    CyclopsUi.DrawPopup(pr, screen, m_popupItems, m_cursor, 215);
                }
            }
            else if (m_touchMode)
            {
                // 手机触摸模式：顶部显示“英雄”打开按钮；装备信物后显示“射击”按钮（按住发射）
                CyclopsUi.DrawOpenButton(pr, screen, 180);
                if (m_relicEquipped)
                {
                    CyclopsUi.DrawFireButton(pr, screen, m_touchFire, m_overheated, 180);
                }
            }
        }

        /// <summary>
        /// 获取游戏底部 HUD（快捷物品栏、生命/食物/温度条，以及其它 mod 插入到底部 HUD 容器的护甲条等控件）
        /// 合并后的屏幕包围盒，能量条会锚定在它正上方。
        /// </summary>
        static BoundingRectangle? GetHudBounds(ComponentGui gui)
        {
            if (gui == null)
            {
                return null;
            }
            bool has = false;
            BoundingRectangle bounds = default(BoundingRectangle);
            Widget[] hudWidgets = new Widget[]
            {
                gui.ShortInventoryWidget,
                gui.HealthBarWidget,
                gui.FoodBarWidget,
                gui.TemperatureBarWidget,
            };
            for (int i = 0; i < hudWidgets.Length; i++)
            {
                UnionWidgetBounds(hudWidgets[i], ref has, ref bounds);
            }

            // 合并原版底部 HUD 容器内的所有可见控件（如其它 mod 往 BottomWidgetsContainer 里插入的护甲条），
            // 让能量条自动靠到它们上方，避免被遮挡；跳过会短暂出现的消息文本控件。
            GameWidget gameWidget = gui.GameWidget;
            ContainerWidget root = gameWidget != null ? gameWidget.GuiWidget : null;
            if (root != null)
            {
                Widget bottomContainer = FindChildByName(root, "BottomWidgetsContainer");
                if (bottomContainer != null)
                {
                    UnionHudSubtree(bottomContainer, ref has, ref bounds);
                }
            }
            return has ? (BoundingRectangle?)bounds : null;
        }

        static void UnionWidgetBounds(Widget widget, ref bool has, ref BoundingRectangle bounds)
        {
            if (widget == null || !widget.IsVisible)
            {
                return;
            }
            BoundingRectangle b = widget.GlobalBounds;
            Vector2 bSize = b.Size();
            if (bSize.X <= 0f || bSize.Y <= 0f)
            {
                return;
            }
            bounds = has ? BoundingRectangle.Union(bounds, b) : b;
            has = true;
        }

        static void UnionHudSubtree(Widget widget, ref bool has, ref BoundingRectangle bounds)
        {
            if (widget == null || !widget.IsVisible || widget is MessageWidget)
            {
                return;
            }
            ContainerWidget container = widget as ContainerWidget;
            if (container == null)
            {
                // 只统计叶子控件（护甲条、生命条、物品栏格子等），避免把整块容器（含短暂出现的消息文本）一起算进来
                UnionWidgetBounds(widget, ref has, ref bounds);
                return;
            }
            WidgetsList children = container.Children;
            for (int i = 0; i < children.Count; i++)
            {
                UnionHudSubtree(children[i], ref has, ref bounds);
            }
        }

        /// <summary>
        /// 计算原版左右侧边栏（左上返回/衣物/背包按钮、右上更多/飞行等按钮）以及移动端触控摇杆占用的屏幕横向范围，
        /// 让英雄面板避开它们，避免与原版侧边栏重叠。
        /// </summary>
        static void GetSideLimits(ComponentGui gui, Vector2 screen, out float leftLimit, out float rightLimit)
        {
            leftLimit = 0f;
            rightLimit = 0f;
            if (gui == null || screen.X < 100f)
            {
                return;
            }
            GameWidget gameWidget = gui.GameWidget;
            ContainerWidget root = gameWidget != null ? gameWidget.GuiWidget : null;
            if (root == null)
            {
                return;
            }
            bool hasLeft = false;
            bool hasRight = false;
            float left = 0f;
            float right = screen.X;
            CollectSideWidget(root, "LeftControlsContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            CollectSideWidget(root, "RightControlsContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            CollectSideWidget(root, "LookContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            CollectSideWidget(root, "LookPadContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            CollectSideWidget(root, "MoveContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            CollectSideWidget(root, "MoveButtonsContainer", screen, ref hasLeft, ref left, ref hasRight, ref right);
            leftLimit = hasLeft ? left : 0f;
            rightLimit = hasRight ? right : 0f;
        }

        static void CollectSideWidget(Widget root, string name, Vector2 screen,
            ref bool hasLeft, ref float left, ref bool hasRight, ref float right)
        {
            Widget widget = FindChildByName(root, name);
            if (widget == null || !widget.IsVisibleGlobal)
            {
                return;
            }
            BoundingRectangle b = widget.GlobalBounds;
            Vector2 bSize = b.Size();
            if (bSize.X <= 0f || bSize.Y <= 0f)
            {
                return;
            }
            // 按控件实际所处的屏幕横向位置判断属于左侧栏还是右侧栏（兼容左右手触控布局）
            if (b.Max.X <= screen.X * 0.4f)
            {
                if (!hasLeft || b.Max.X > left)
                {
                    left = b.Max.X;
                    hasLeft = true;
                }
            }
            else if (b.Min.X >= screen.X * 0.6f)
            {
                if (!hasRight || b.Min.X < right)
                {
                    right = b.Min.X;
                    hasRight = true;
                }
            }
        }

        static Widget FindChildByName(Widget root, string name)
        {
            ContainerWidget container = root as ContainerWidget;
            if (container == null)
            {
                return null;
            }
            WidgetsList children = container.Children;
            for (int i = 0; i < children.Count; i++)
            {
                Widget child = children[i];
                if (child == null)
                {
                    continue;
                }
                if (child.Name == name)
                {
                    return child;
                }
                Widget found = FindChildByName(child, name);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        static Engine.Input.Key GetFireKey()
        {
            object mapping = SettingsManager.GetKeyboardMapping(FireMappingName, false);
            if (mapping is Engine.Input.Key key)
            {
                return key;
            }
            return Engine.Input.Key.Control;
        }

        void Beam(ComponentGui gui, ComponentPlayer player, double now)
        {
            Project project = player.Project;
            Camera camera = player.GameWidget != null ? player.GameWidget.ActiveCamera : null;
            if (camera == null)
            {
                StopBeam(player);
                return;
            }

            Vector3 direction = camera.ViewDirection;
            if (direction.LengthSquared() < 1e-6f)
            {
                StopBeam(player);
                return;
            }
            direction = Vector3.Normalize(direction);

            Vector3 eyeCenter = camera.ViewPosition + direction * 0.35f;
            Vector3 right = Vector3.Cross(Vector3.UnitY, direction);
            if (right.LengthSquared() > 1e-4f)
            {
                right = Vector3.Normalize(right);
            }
            else
            {
                right = Vector3.UnitX;
            }
            Vector3 leftEye = eyeCenter - right * EyeOffset;
            Vector3 rightEye = eyeCenter + right * EyeOffset;

            Vector3 rangeEnd = eyeCenter + direction * BlastRange;

            SubsystemTerrain terrain = project.FindSubsystem<SubsystemTerrain>(true);
            TerrainRaycastResult? terrainHit = terrain.Raycast(eyeCenter, rangeEnd, false, true, (value, distance) => true);
            Vector3 convergePoint = rangeEnd;
            if (terrainHit.HasValue)
            {
                convergePoint = terrainHit.Value.HitPoint(0f);
            }

            SubsystemBodies bodies = project.FindSubsystem<SubsystemBodies>(true);
            ComponentBody targetBody = null;
            BodyRaycastResult? bodyHit = bodies.Raycast(eyeCenter, convergePoint, 0.9f,
                (body, distance) => body.Entity != player.Entity);
            if (!bodyHit.HasValue)
            {
                bodyHit = bodies.Raycast(eyeCenter, convergePoint, 1.6f,
                    (body, distance) => body.Entity != player.Entity);
            }
            if (bodyHit.HasValue)
            {
                targetBody = bodyHit.Value.ComponentBody;
                convergePoint = bodyHit.Value.HitPoint();
            }

            UpdateBeamSystem(project, leftEye, rightEye, convergePoint);

            if (terrainHit.HasValue && targetBody == null && m_destroyMode && now >= m_nextBlastTime)
            {
                m_nextBlastTime = now + BlastInterval;
                BlastHitBlock(project, terrainHit.Value);
            }

            if (targetBody != null && now >= m_nextDamageTime)
            {
                m_nextDamageTime = now + DamageInterval;

                float damage = DamageMin + (float)m_random.NextDouble() * (DamageMax - DamageMin);
                float shownDamage = damage;
                ComponentHealth health = targetBody.Entity.FindComponent<ComponentHealth>();
                if (health != null)
                {
                    // 游戏内生命值是 0~1 的归一化数值，生物“血量”由 AttackResilience 决定；
                    // 与近战武器一致：伤害 / 攻击抗性 = 实际扣除的生命比例，否则 5~20 会直接秒杀所有生物。
                    float resilience = MathUtils.Max(0.01f, health.AttackResilience);
                    float healthBefore = health.Health;
                    health.Injure(damage / resilience, player, true, "OpticBlast");
                    shownDamage = MathUtils.Max(0f, healthBefore - health.Health) * resilience;
                }

                targetBody.ApplyImpulse(direction * ImpulsePerTick + Vector3.UnitY * 2.5f);

                SubsystemParticles particles = project.FindSubsystem<SubsystemParticles>(true);
                particles.AddParticleSystem(
                    new FireworksParticleSystem(convergePoint, new Color(255, 70, 50), FireworksBlock.Shape.SmallBurst, 1f, 0.08f),
                    false);
                // 原版命中飘字：显示本次实际造成的伤害数值（与近战武器一致，按攻击抗性换算）
                particles.AddParticleSystem(
                    new HitValueParticleSystem(convergePoint + Vector3.UnitY * 0.6f,
                        direction * 0.6f + Vector3.UnitY * 1.2f,
                        new Color(255, 220, 90),
                        ((int)System.Math.Round(shownDamage)).ToString()),
                    false);

                SubsystemAudio audio = project.FindSubsystem<SubsystemAudio>(true);
                audio.PlaySound("Audio/CyclopsBlast", 0.8f, 1f, convergePoint, 2f, false);
            }
            else if (targetBody == null && now >= m_nextSparkTime)
            {
                m_nextSparkTime = now + SparkInterval;
                if (terrainHit.HasValue)
                {
                    SubsystemParticles particles = project.FindSubsystem<SubsystemParticles>(true);
                    particles.AddParticleSystem(
                        new FireworksParticleSystem(convergePoint, new Color(255, 90, 60), FireworksBlock.Shape.SmallBurst, 1f, 0.06f),
                        false);
                }
            }

            if (now >= m_nextSoundTime)
            {
                m_nextSoundTime = now + SoundInterval;
                SubsystemAudio audio = project.FindSubsystem<SubsystemAudio>(true);
                audio.PlaySound("Audio/CyclopsBlast", 0.45f, 1.1f, eyeCenter, 2f, false);
            }
        }

        /// <summary>
        /// 光学冲击波命中方块时的破坏：以命中方块为中心，按中型炸药桶的压力（360）做球形衰减，
        /// 正常摧毁范围内方块（矿物等按正常规则掉落，不点燃任何方块），并激活炸药桶等爆炸物。
        /// </summary>
        void BlastHitBlock(Project project, TerrainRaycastResult hit)
        {
            SubsystemTerrain terrain = project.FindSubsystem<SubsystemTerrain>(true);
            SubsystemExplosions explosions = project.FindSubsystem<SubsystemExplosions>(false);

            int cx = hit.CellFace.X;
            int cy = hit.CellFace.Y;
            int cz = hit.CellFace.Z;
            int radius = (int)MathUtils.Ceiling(BlastRadius);

            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        float dist = (float)System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (dist > BlastRadius)
                        {
                            continue;
                        }
                        int x = cx + dx;
                        int y = cy + dy;
                        int z = cz + dz;
                        int cellValue = terrain.Terrain.GetCellValue(x, y, z);
                        int contents = Terrain.ExtractContents(cellValue);
                        if (contents == 0 || contents >= BlocksManager.Blocks.Length)
                        {
                            continue;
                        }
                        // 炸药桶等爆炸物：激活它们（由原版爆炸系统接管连锁爆炸）
                        if (explosions != null && explosions.TryExplodeBlock(x, y, z, cellValue))
                        {
                            continue;
                        }
                        Block block = BlocksManager.Blocks[contents];
                        if (contents == FireBlock.Index || block is FluidBlock)
                        {
                            continue;
                        }
                        float localPressure = BlastPressure * (float)System.Math.Pow(BlastFalloff, dist);
                        float resilience = block.GetExplosionResilience(cellValue);
                        bool destroy = !float.IsInfinity(resilience) && localPressure > MathUtils.Max(1f, resilience);
                        if (destroy)
                        {
                            // 正常摧毁并掉落（toolLevel 给高值，保证矿物等按正常规则掉落；不点燃）
                            terrain.DestroyCell(127, x, y, z, 0, false, false, null);
                        }
                    }
                }
            }
        }

        void UpdateBeamSystem(Project project, Vector3 leftEye, Vector3 rightEye, Vector3 convergePoint)
        {
            SubsystemParticles particles = project.FindSubsystem<SubsystemParticles>(true);
            if (m_beam != null && particles.ContainsParticleSystem(m_beam))
            {
                m_beam.SetBeam(leftEye, rightEye, convergePoint);
                return;
            }

            m_beam = new CyclopsBeamParticleSystem(leftEye, rightEye, convergePoint);
            particles.AddParticleSystem(m_beam, false);
        }

        void StopBeam(ComponentPlayer player)
        {
            if (m_beam == null)
            {
                return;
            }
            SubsystemParticles particles = player.Project.FindSubsystem<SubsystemParticles>(false);
            if (particles != null && particles.ContainsParticleSystem(m_beam))
            {
                m_beam.StopBeam();
            }
            m_beam = null;
        }
    }
}
