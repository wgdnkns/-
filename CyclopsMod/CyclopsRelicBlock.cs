using Engine;
using Engine.Graphics;
using Game;

namespace CyclopsVisor
{
    /// <summary>
    /// 英雄信物·镭射眼护目镜：不可放置的普通物品方块。
    /// 使用固定方块索引（StaticBlockIndex），避免不同存档/启动之间动态索引漂移；
    /// 图标来自模组自带的独立图集（Textures/CyclopsRelicAtlas），不受火焰动态贴图影响。
    /// </summary>
    public class CyclopsRelicBlock : Block
    {
        public static int Index = 600;
        public const int RelicTextureSlot = 139;
        const string AtlasContentName = "Textures/CyclopsRelicAtlas";

        static Texture2D s_atlas;

        public override bool IsIndexDynamic => false;

        public CyclopsRelicBlock()
        {
            DefaultTextureSlot = RelicTextureSlot;
            IsPlaceable = false;
            IsCollidable = false;
            CraftingId = "cyclopsrelic";
            DefaultDisplayName = "英雄信物·镭射眼护目镜";
            DefaultDescription = "镭射眼的英雄信物。按 X 打开英雄面板，点击装备栏即可装备。";
            DefaultCategory = "Items";
            MaxStacking = 1;
            DefaultCreativeData = 0;
        }

        public override Texture2D GetDefaultTexture(int value)
        {
            if (s_atlas == null)
            {
                s_atlas = ContentManager.Get<Texture2D>(AtlasContentName, null, false);
            }
            return s_atlas;
        }

        public override void GenerateTerrainVertices(BlockGeometryGenerator generator, TerrainGeometry geometry,
            int value, int x, int y, int z)
        {
        }

        public override void DrawBlock(PrimitivesRenderer3D primitivesRenderer, int value, Color color, float size,
            ref Matrix matrix, DrawBlockEnvironmentData environmentData)
        {
            BlocksManager.DrawFlatOrImageExtrusionBlock(primitivesRenderer, value, size, ref matrix,
                GetDefaultTexture(value), color, false, environmentData);
        }
    }
}
