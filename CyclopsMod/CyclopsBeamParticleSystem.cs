using System;
using Engine;
using Engine.Graphics;
using Game;

namespace CyclopsVisor
{
    /// <summary>
    /// 镭射眼光学冲击波可视化：从左右眼各射出一道红色光束，汇聚到同一个目标点，
    /// 停止射击后淡出并自动移除。
    /// </summary>
    public class CyclopsBeamParticleSystem : ParticleSystemBase
    {
        const float FadeSpeed = 5f;

        Vector3 m_leftEye;
        Vector3 m_rightEye;
        Vector3 m_end;
        bool m_active = true;
        float m_fade = 1f;
        float m_time;

        public CyclopsBeamParticleSystem(Vector3 leftEye, Vector3 rightEye, Vector3 end)
        {
            m_leftEye = leftEye;
            m_rightEye = rightEye;
            m_end = end;
        }

        /// <summary>每帧刷新左右眼位置与汇聚点，保持冲击波跟随准星。</summary>
        public void SetBeam(Vector3 leftEye, Vector3 rightEye, Vector3 end)
        {
            m_leftEye = leftEye;
            m_rightEye = rightEye;
            m_end = end;
            m_active = true;
            m_fade = 1f;
        }

        /// <summary>停止射击，开始淡出。</summary>
        public void StopBeam()
        {
            m_active = false;
        }

        public override bool Simulate(float dt)
        {
            m_time += dt;
            if (!m_active)
            {
                m_fade -= dt * FadeSpeed;
            }
            return !m_active && m_fade <= 0f;
        }

        public override void Draw(Camera camera)
        {
            float k = MathUtils.Clamp(m_fade, 0f, 1f);
            if (k <= 0f)
            {
                return;
            }

            Vector3 forward = camera.ViewDirection;
            if (forward.LengthSquared() < 1e-6f)
            {
                return;
            }
            forward = Vector3.Normalize(forward);

            float flicker = 0.88f + 0.12f * (float)Math.Sin(m_time * 70f);
            PrimitivesRenderer3D primitivesRenderer = SubsystemParticles.PrimitivesRenderer;

            Color glow = new Color((byte)210, (byte)25, (byte)18, (byte)(70f * k * flicker));
            Color body = new Color((byte)255, (byte)65, (byte)45, (byte)(160f * k * flicker));
            Color core = new Color((byte)255, (byte)235, (byte)225, (byte)(245f * k));

            FlatBatch3D batch = primitivesRenderer.FlatBatch(
                0,
                DepthStencilState.DepthRead,
                RasterizerState.CullNone,
                BlendState.Additive);

            // 面向摄像机的带状光束（沿眼睛→汇聚点方向拉伸），左右眼各一道
            QueueRibbon(batch, m_leftEye, m_end, forward, 0.16f, glow);
            QueueRibbon(batch, m_rightEye, m_end, forward, 0.16f, glow);
            QueueRibbon(batch, m_leftEye, m_end, forward, 0.055f, body);
            QueueRibbon(batch, m_rightEye, m_end, forward, 0.055f, body);
            QueueRibbon(batch, m_leftEye, m_end, forward, 0.018f, core);
            QueueRibbon(batch, m_rightEye, m_end, forward, 0.018f, core);

            Vector3 right = Vector3.Cross(Vector3.UnitY, forward);
            if (right.LengthSquared() < 1e-4f)
            {
                right = Vector3.UnitX;
            }
            right = Vector3.Normalize(right);
            Vector3 up = Vector3.Normalize(Vector3.Cross(forward, right));

            Texture2D glowTexture = ContentManager.Get<Texture2D>("Textures/RoundGlow", null, false);
            if (glowTexture == null)
            {
                return;
            }

            TexturedBatch3D texturedBatch = primitivesRenderer.TexturedBatch(
                glowTexture,
                false,
                0,
                DepthStencilState.DepthRead,
                RasterizerState.CullNone,
                BlendState.Additive,
                SamplerState.PointClamp);

            // 两只眼睛的枪口微光
            Color eyeColor = new Color((byte)255, (byte)170, (byte)150, (byte)(170f * k));
            QueueFlare(texturedBatch, m_leftEye + forward * 0.3f, right, up, 0.2f * k, eyeColor);
            QueueFlare(texturedBatch, m_rightEye + forward * 0.3f, right, up, 0.2f * k, eyeColor);

            // 汇聚点的爆闪
            QueueFlare(texturedBatch, m_end, right, up, 0.65f * k * flicker,
                new Color((byte)255, (byte)70, (byte)50, (byte)(220f * k)));
        }

        /// <summary>
        /// 在 start→end 之间画一条始终面向摄像机的带状光束。
        /// 注意：不能用 QueueCurvedCylinder，它只会沿世界 Y 轴生成竖直圆柱。
        /// </summary>
        static void QueueRibbon(FlatBatch3D batch, Vector3 start, Vector3 end, Vector3 viewDirection, float width, Color color)
        {
            Vector3 segment = end - start;
            float length = segment.Length();
            if (length < 1e-4f)
            {
                return;
            }
            Vector3 direction = segment / length;

            Vector3 side = Vector3.Cross(direction, viewDirection);
            if (side.LengthSquared() < 1e-6f)
            {
                side = Vector3.Cross(direction, Vector3.UnitY);
            }
            if (side.LengthSquared() < 1e-6f)
            {
                return;
            }
            side = Vector3.Normalize(side) * (width * 0.5f);

            // 靠近眼睛的一端稍微后移，避免被近裁剪面切断
            Vector3 from = start + direction * 0.25f;
            if (Vector3.Distance(from, end) < 0.05f)
            {
                from = start;
            }

            batch.QueueQuad(from - side, from + side, end + side, end - side, color);
        }

        static void QueueFlare(TexturedBatch3D batch, Vector3 center, Vector3 right, Vector3 up, float size, Color color)
        {
            if (size <= 0.001f)
            {
                return;
            }
            Vector3 r = right * size;
            Vector3 u = up * size;
            batch.QueueQuad(
                center - r - u,
                center - r + u,
                center + r + u,
                center + r - u,
                new Vector2(0f, 1f),
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                color);
        }
    }
}
