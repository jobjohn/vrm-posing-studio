using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PosingStudio
{
    /// <summary>
    /// エフェクト（炎・火球・水しぶき・泡・風・木の葉・花びら・雪・煙・キラキラ）の粒子をコードで組み立てる。
    /// 画像やプレハブは使わず、テクスチャも起動時に描く。どれも「上が +Y、向きのあるものは +Z へ流れる」で作る
    /// </summary>
    public static class EffectFactory
    {
        /// <summary>組み立てたエフェクト 1 つ分（粒子の群れいくつかと、周りを照らす光）</summary>
        public sealed class Instance
        {
            public GameObject Root;
            public readonly List<ParticleSystem> Systems = new List<ParticleSystem>();
            public Light Glow;
            /// <summary>作り直したときに、ここまで進めた状態から見せる（すぐ「燃えている」状態にする）</summary>
            public float Prewarm;
        }

        enum Blend { Additive, Alpha }

        static Shader shader;
        static Texture2D soft, spark, leaf, petal, ring;
        static Mesh quad;
        static readonly Dictionary<(Texture2D, Blend), Material> materials = new Dictionary<(Texture2D, Blend), Material>();

        /// <summary>種類ごとのはじめの色</summary>
        public static Color DefaultColor(SceneObjectKind kind)
        {
            switch (kind)
            {
                case SceneObjectKind.Fire: return new Color(1f, 0.55f, 0.2f);
                case SceneObjectKind.Fireball: return new Color(1f, 0.5f, 0.15f);
                case SceneObjectKind.WaterSplash: return new Color(0.65f, 0.85f, 1f);
                case SceneObjectKind.Bubbles: return new Color(0.75f, 0.92f, 1f);
                case SceneObjectKind.Wind: return new Color(0.92f, 0.97f, 1f);
                case SceneObjectKind.Leaves: return new Color(0.42f, 0.7f, 0.25f);
                case SceneObjectKind.Petals: return new Color(1f, 0.75f, 0.85f);
                case SceneObjectKind.Snow: return Color.white;
                case SceneObjectKind.Smoke: return new Color(0.6f, 0.6f, 0.63f);
                case SceneObjectKind.Sparkles: return new Color(1f, 0.92f, 0.55f);
                default: return Color.white;
            }
        }

        /// <summary>種類ごとの「周りを照らす明るさ」のはじめの値（炎・火球・キラキラだけ光る）</summary>
        public static float DefaultGlow(SceneObjectKind kind) =>
            kind == SceneObjectKind.Fire ? 0.8f : kind == SceneObjectKind.Fireball ? 0.7f : kind == SceneObjectKind.Sparkles ? 0.25f : 0f;

        /// <summary>向き（流れる方向）に意味がある種類。印に向きの線を出す</summary>
        public static bool HasFlowDirection(SceneObjectKind kind) =>
            kind == SceneObjectKind.Wind || kind == SceneObjectKind.Leaves || kind == SceneObjectKind.Petals;

        public static Instance Build(Transform parent, SceneObjectData d)
        {
            Init();
            var inst = new Instance { Root = new GameObject("Effect") };
            inst.Root.layer = parent.gameObject.layer;
            inst.Root.transform.SetParent(parent, false);
            var amount = Mathf.Max(0f, d.intensity);
            var c = d.color;
            switch (d.kind)
            {
                case SceneObjectKind.Fire: BuildFire(inst, c, amount); break;
                case SceneObjectKind.Fireball: BuildFireball(inst, c, amount); break;
                case SceneObjectKind.WaterSplash: BuildWater(inst, c, amount); break;
                case SceneObjectKind.Bubbles: BuildBubbles(inst, c, amount); break;
                case SceneObjectKind.Wind: BuildWind(inst, c, amount); break;
                case SceneObjectKind.Leaves: BuildFalling(inst, c, amount, leaf, 0.07f, 0.11f, 0.45f); break;
                case SceneObjectKind.Petals: BuildFalling(inst, c, amount, petal, 0.04f, 0.06f, 0.3f); break;
                case SceneObjectKind.Snow: BuildSnow(inst, c, amount); break;
                case SceneObjectKind.Smoke: BuildSmoke(inst, c, amount); break;
                case SceneObjectKind.Sparkles: BuildSparkles(inst, c, amount); break;
            }
            // 周りを照らす光（炎の照り返し）
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(inst.Root.transform, false);
            lightGo.transform.localPosition = d.kind == SceneObjectKind.Fire ? new Vector3(0f, 0.25f, 0f) : Vector3.zero;
            inst.Glow = lightGo.AddComponent<Light>();
            inst.Glow.type = LightType.Point;
            inst.Glow.shadows = LightShadows.None;
            inst.Glow.renderMode = LightRenderMode.ForcePixel;
            Restart(inst, d);
            return inst;
        }

        /// <summary>見た目を決める設定（これが変わったら作り直す）</summary>
        public static string Signature(SceneObjectData d) => $"{d.kind}|{d.color}|{d.intensity:F3}|{d.seed}";

        /// <summary>種と時間を決めて最初から進め直す（止めているときはその形で止める）</summary>
        public static void Restart(Instance inst, SceneObjectData d)
        {
            var seed = (uint)d.seed;
            foreach (var ps in inst.Systems)
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.randomSeed = seed++;
                var main = ps.main;
                main.simulationSpeed = 1f;
                ps.Simulate(inst.Prewarm, false, true, true);
            }
            ApplyLive(inst, d);
        }

        /// <summary>作り直さなくてよい設定（速さ・止める・表示・光）を反映する</summary>
        public static void ApplyLive(Instance inst, SceneObjectData d)
        {
            inst.Root.SetActive(d.visible);
            foreach (var ps in inst.Systems)
            {
                var main = ps.main;
                main.simulationSpeed = Mathf.Max(0.01f, d.speed);
                if (d.paused)
                {
                    if (!ps.isPaused) ps.Pause(false);
                }
                else if (!ps.isPlaying) ps.Play(false);
            }
            var scale = Mathf.Max(0.01f, d.scale.x);
            inst.Glow.enabled = d.visible && d.glow > 0.001f;
            inst.Glow.intensity = d.glow;
            inst.Glow.color = d.color;
            inst.Glow.range = 1.2f * scale;
        }

        // ================================================================ 種類ごと

        static void BuildFire(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 2f;
            // 炎の本体: 下から上へ、細りながら消える
            var flame = NewSystem(inst, "Flame", soft, Blend.Additive);
            var m = flame.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = Tint(c, 1f);
            m.maxParticles = 400;
            Emission(flame, 70f * amount);
            var sh = flame.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 8f;
            sh.radius = 0.09f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            ColorOverLife(flame, new[] { (0f, new Color(1f, 1f, 0.85f)), (0.35f, new Color(1f, 0.75f, 0.5f)), (1f, new Color(0.6f, 0.2f, 0.1f)) },
                new[] { (0f, 0f), (0.12f, 0.9f), (0.6f, 0.6f), (1f, 0f) });
            SizeOverLife(flame, new Keyframe(0f, 0.8f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.15f));
            Noise(flame, 0.35f, 2.2f, 0.6f);

            // 火の粉
            var embers = NewSystem(inst, "Embers", spark, Blend.Additive);
            m = embers.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.035f);
            m.startColor = Tint(c, 1.2f);
            m.maxParticles = 100;
            Emission(embers, 12f * amount);
            sh = embers.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 18f;
            sh.radius = 0.1f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            ColorOverLife(embers, new[] { (0f, Color.white), (1f, new Color(1f, 0.4f, 0.1f)) }, new[] { (0f, 1f), (0.7f, 1f), (1f, 0f) });
            Noise(embers, 0.6f, 1.5f, 0.5f);
        }

        static void BuildFireball(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 2f;
            // 芯: その場で明るく光る
            var core = NewSystem(inst, "Core", soft, Blend.Additive);
            var m = core.main;
            m.simulationSpace = ParticleSystemSimulationSpace.Local;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.3f);
            m.startColor = Tint(Color.Lerp(c, Color.white, 0.6f), 1f);
            m.maxParticles = 60;
            Emission(core, 40f);
            var sh = core.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.02f;
            ColorOverLife(core, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.3f, 0.8f), (1f, 0f) });

            // 炎のゆらぎ: 球のまわりから立ちのぼる。手に持たせて腕を大きく動かしても炎が置き去りにならないよう、火球と一緒に動く
            var flames = NewSystem(inst, "Flames", soft, Blend.Additive);
            m = flames.main;
            m.simulationSpace = ParticleSystemSimulationSpace.Local;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.25f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = Tint(c, 1f);
            m.maxParticles = 400;
            Emission(flames, 90f * amount);
            sh = flames.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.08f;
            var force = flames.forceOverLifetime;
            force.enabled = true;
            force.space = ParticleSystemSimulationSpace.World;
            force.x = new ParticleSystem.MinMaxCurve(0f);
            force.y = new ParticleSystem.MinMaxCurve(1.2f);
            force.z = new ParticleSystem.MinMaxCurve(0f);
            ColorOverLife(flames, new[] { (0f, new Color(1f, 1f, 0.85f)), (0.4f, new Color(1f, 0.7f, 0.45f)), (1f, new Color(0.55f, 0.15f, 0.08f)) },
                new[] { (0f, 0f), (0.1f, 0.9f), (0.6f, 0.5f), (1f, 0f) });
            SizeOverLife(flames, new Keyframe(0f, 1f), new Keyframe(1f, 0.2f));
            Noise(flames, 0.3f, 2.5f, 0.8f);

            // 火の粉
            var sparks = NewSystem(inst, "Sparks", spark, Blend.Additive);
            m = sparks.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.9f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
            m.startColor = Tint(c, 1.3f);
            m.maxParticles = 100;
            Emission(sparks, 18f * amount);
            sh = sparks.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.1f;
            ColorOverLife(sparks, new[] { (0f, Color.white), (1f, new Color(1f, 0.4f, 0.1f)) }, new[] { (0f, 1f), (1f, 0f) });
            Noise(sparks, 0.5f, 2f, 0.5f);
        }

        static void BuildWater(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 2f;
            // しずく: 上へはね上がって落ちる。速さの向きに伸ばして線にする
            var drops = NewSystem(inst, "Drops", soft, Blend.Alpha);
            var m = drops.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.2f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
            m.startColor = Tint(c, 1f, 0.85f);
            m.gravityModifier = 1f;
            m.maxParticles = 600;
            Emission(drops, 140f * amount);
            var sh = drops.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 22f;
            sh.radius = 0.06f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            ColorOverLife(drops, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.05f, 1f), (0.8f, 0.8f), (1f, 0f) });
            var r = drops.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.04f;
            r.lengthScale = 1.5f;

            // しぶきのもや
            var mist = NewSystem(inst, "Mist", soft, Blend.Alpha);
            m = mist.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.3f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = Tint(c, 1f, 0.25f);
            m.gravityModifier = 0.3f;
            m.maxParticles = 200;
            Emission(mist, 25f * amount);
            sh = mist.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 30f;
            sh.radius = 0.08f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            ColorOverLife(mist, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.2f, 1f), (1f, 0f) });
            SizeOverLife(mist, new Keyframe(0f, 0.6f), new Keyframe(1f, 1.4f));
        }

        static void BuildBubbles(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 5f;
            var b = NewSystem(inst, "Bubbles", ring, Blend.Alpha);
            var m = b.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.09f);
            m.startColor = Tint(c, 1f, 0.9f);
            m.maxParticles = 300;
            Emission(b, 14f * amount);
            var sh = b.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.35f;
            var v = b.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f);
            v.y = new ParticleSystem.MinMaxCurve(0.15f);
            v.z = new ParticleSystem.MinMaxCurve(0f);
            ColorOverLife(b, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.1f, 1f), (0.85f, 1f), (1f, 0f) });
            Noise(b, 0.15f, 0.8f, 0.3f);
        }

        static void BuildWind(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 2f;
            // 風の筋: 箱の中から +Z へ流れる細長い線
            var streaks = NewSystem(inst, "Streaks", soft, Blend.Alpha);
            var m = streaks.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.025f);
            m.startColor = Tint(c, 1f, 0.55f);
            m.maxParticles = 500;
            Emission(streaks, 45f * amount);
            var sh = streaks.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(1.6f, 1.6f, 0.2f);
            sh.position = new Vector3(0f, 0f, -1.3f);
            var v = streaks.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f);
            v.y = new ParticleSystem.MinMaxCurve(0f);
            v.z = new ParticleSystem.MinMaxCurve(2.6f, 3.6f);
            ColorOverLife(streaks, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.25f, 1f), (0.75f, 1f), (1f, 0f) });
            Noise(streaks, 0.25f, 0.7f, 0.2f);
            var r = streaks.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.12f;
            r.lengthScale = 2f;

            // 舞う小さなちり
            var dust = NewSystem(inst, "Dust", soft, Blend.Alpha);
            m = dust.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.2f);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.02f);
            m.startColor = Tint(c, 1f, 0.6f);
            m.maxParticles = 200;
            Emission(dust, 20f * amount);
            sh = dust.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(1.6f, 1.6f, 0.2f);
            sh.position = new Vector3(0f, 0f, -1.3f);
            v = dust.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f);
            v.y = new ParticleSystem.MinMaxCurve(0f);
            v.z = new ParticleSystem.MinMaxCurve(2f, 3f);
            ColorOverLife(dust, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.2f, 1f), (0.8f, 1f), (1f, 0f) });
            Noise(dust, 0.4f, 1f, 0.4f);
        }

        /// <summary>木の葉・花びら: 上の広い範囲から、くるくる回りながらゆっくり落ち、向き（+Z）へ流される</summary>
        static void BuildFalling(Instance inst, Color c, float amount, Texture2D tex, float minSize, float maxSize, float drift)
        {
            inst.Prewarm = 9f;
            var f = NewSystem(inst, "Falling", tex, Blend.Alpha);
            var m = f.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(6f, 9f);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            m.startRotation3D = true;
            m.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = new ParticleSystem.MinMaxGradient(c, Color.Lerp(c, new Color(c.r * 0.6f + 0.25f, c.g * 0.75f, c.b * 0.4f), 0.6f));
            m.maxParticles = 400;
            Emission(f, 9f * amount);
            var sh = f.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(2.4f, 0.2f, 2.4f);
            sh.position = new Vector3(0f, 1.4f, -0.4f);
            var v = f.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f);
            v.y = new ParticleSystem.MinMaxCurve(-0.45f, -0.3f);
            v.z = new ParticleSystem.MinMaxCurve(drift * 0.6f, drift * 1.2f);
            var rot = f.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
            rot.y = new ParticleSystem.MinMaxCurve(-2f, 2f);
            rot.z = new ParticleSystem.MinMaxCurve(-2f, 2f);
            ColorOverLife(f, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.06f, 1f), (0.9f, 1f), (1f, 0f) });
            Noise(f, 0.35f, 0.4f, 0.2f);
            var r = f.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = quad;
            r.alignment = ParticleSystemRenderSpace.World;
        }

        static void BuildSnow(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 9f;
            var s = NewSystem(inst, "Snow", soft, Blend.Alpha);
            var m = s.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(6f, 9f);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
            m.startColor = Tint(c, 1f, 0.95f);
            m.maxParticles = 1500;
            Emission(s, 80f * amount);
            var sh = s.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(3f, 0.2f, 3f);
            sh.position = new Vector3(0f, 1.6f, 0f);
            var v = s.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f);
            v.y = new ParticleSystem.MinMaxCurve(-0.5f, -0.3f);
            v.z = new ParticleSystem.MinMaxCurve(0f);
            ColorOverLife(s, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.05f, 1f), (0.9f, 1f), (1f, 0f) });
            Noise(s, 0.2f, 0.5f, 0.2f);
        }

        static void BuildSmoke(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 5f;
            var s = NewSystem(inst, "Smoke", soft, Blend.Alpha);
            var m = s.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 4.5f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.4f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = Tint(c, 1f, 0.45f);
            m.maxParticles = 300;
            Emission(s, 14f * amount);
            var sh = s.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 12f;
            sh.radius = 0.12f;
            sh.rotation = new Vector3(-90f, 0f, 0f);
            var rot = s.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            ColorOverLife(s, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.15f, 1f), (0.6f, 0.6f), (1f, 0f) });
            SizeOverLife(s, new Keyframe(0f, 0.5f), new Keyframe(1f, 2.6f));
            Noise(s, 0.25f, 0.6f, 0.2f);
        }

        static void BuildSparkles(Instance inst, Color c, float amount)
        {
            inst.Prewarm = 3f;
            var s = NewSystem(inst, "Sparkles", spark, Blend.Additive);
            var m = s.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(1f, 2f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.1f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.startColor = new ParticleSystem.MinMaxGradient(c, Color.Lerp(c, Color.white, 0.7f));
            m.maxParticles = 300;
            Emission(s, 28f * amount);
            var sh = s.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.45f;
            var rot = s.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
            ColorOverLife(s, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.3f, 1f), (0.7f, 1f), (1f, 0f) });
            SizeOverLife(s, new Keyframe(0f, 0f), new Keyframe(0.4f, 1f), new Keyframe(1f, 0f));
            Noise(s, 0.1f, 1f, 0.3f);
        }

        // ================================================================ 共通の部品

        static ParticleSystem NewSystem(Instance inst, string name, Texture2D tex, Blend blend)
        {
            var go = new GameObject(name) { layer = inst.Root.layer };
            go.transform.SetParent(inst.Root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.playOnAwake = false;
            m.loop = true;
            m.duration = 5f;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            // 大きさ（拡大縮小）で、範囲も粒も一緒に大きくする
            m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            ps.useAutoRandomSeed = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = MaterialFor(tex, blend);
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.maxParticleSize = 2f;
            inst.Systems.Add(ps);
            return ps;
        }

        static void Emission(ParticleSystem ps, float rate)
        {
            var e = ps.emission;
            e.enabled = true;
            e.rateOverTime = rate;
        }

        static ParticleSystem.MinMaxGradient Tint(Color c, float brightness, float alpha = 1f) =>
            new ParticleSystem.MinMaxGradient(new Color(c.r * brightness, c.g * brightness, c.b * brightness, alpha));

        static void ColorOverLife(ParticleSystem ps, (float t, Color c)[] colors, (float t, float a)[] alphas)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            var ck = new GradientColorKey[colors.Length];
            for (var i = 0; i < colors.Length; i++) ck[i] = new GradientColorKey(colors[i].c, colors[i].t);
            var ak = new GradientAlphaKey[alphas.Length];
            for (var i = 0; i < alphas.Length; i++) ak[i] = new GradientAlphaKey(alphas[i].a, alphas[i].t);
            g.SetKeys(ck, ak);
            col.color = new ParticleSystem.MinMaxGradient(g);
        }

        static void SizeOverLife(ParticleSystem ps, params Keyframe[] keys)
        {
            var s = ps.sizeOverLifetime;
            s.enabled = true;
            s.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(keys));
        }

        static void Noise(ParticleSystem ps, float strength, float frequency, float scroll)
        {
            var n = ps.noise;
            n.enabled = true;
            n.strength = strength;
            n.frequency = frequency;
            n.scrollSpeed = scroll;
            n.quality = ParticleSystemNoiseQuality.Medium;
        }

        static Material MaterialFor(Texture2D tex, Blend blend)
        {
            if (materials.TryGetValue((tex, blend), out var mat) && mat != null) return mat;
            mat = new Material(shader) { name = $"Effect {tex.name} {blend}", mainTexture = tex };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", blend == Blend.Additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.renderQueue = (int)RenderQueue.Transparent;
            materials[(tex, blend)] = mat;
            return mat;
        }

        // ================================================================ テクスチャ（起動時に描く）

        static void Init()
        {
            if (shader != null) return;
            shader = Resources.Load<Shader>("Shaders/StudioParticle");
            soft = Draw("Soft", (x, y) =>
            {
                var r = Mathf.Sqrt(x * x + y * y);
                var a = Mathf.Clamp01(1f - r);
                return new Color(1f, 1f, 1f, a * a);
            });
            spark = Draw("Spark", (x, y) =>
            {
                var r = Mathf.Sqrt(x * x + y * y);
                var core = Mathf.Pow(Mathf.Clamp01(1f - r * 2.2f), 2f);
                var rays = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(x) * 14f), 2f) * Mathf.Clamp01(1f - Mathf.Abs(y)) +
                           Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(y) * 14f), 2f) * Mathf.Clamp01(1f - Mathf.Abs(x));
                var glow = Mathf.Clamp01(1f - r) * 0.35f;
                return new Color(1f, 1f, 1f, Mathf.Clamp01(core + rays * 0.9f + glow * glow));
            });
            leaf = Draw("Leaf", (x, y) =>
            {
                // 縦長の葉: 先がとがり、真ん中に葉脈
                var t = (y + 1f) * 0.5f;
                var width = 0.62f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(t)), 0.85f) * (1f - 0.25f * t);
                var inside = width - Mathf.Abs(x);
                var stem = y < -0.8f && Mathf.Abs(x) < 0.05f ? 1f : 0f;
                var a = Mathf.Max(Mathf.Clamp01(inside * 18f), stem);
                var vein = Mathf.Abs(x) < 0.035f || Mathf.Abs(Mathf.Abs(x) * 1.6f - (y - Mathf.Round(y * 3f) / 3f + 0.2f)) < 0.04f && inside > 0.06f ? 0.72f : 1f;
                var shade = Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(inside * 4f)) * vein;
                return new Color(shade, shade, shade, a);
            });
            petal = Draw("Petal", (x, y) =>
            {
                // 桜の花びら: まるい形の先に切れこみ
                var e = (x / 0.62f) * (x / 0.62f) + ((y + 0.05f) / 0.92f) * ((y + 0.05f) / 0.92f);
                var notch = y > 0.55f && Mathf.Abs(x) < (y - 0.55f) * 0.6f;
                var a = notch ? 0f : Mathf.Clamp01((1f - e) * 10f);
                var shade = Mathf.Lerp(1f, 0.86f, Mathf.Clamp01((y + 1f) * 0.5f));
                return new Color(shade, shade, shade, a);
            });
            ring = Draw("Ring", (x, y) =>
            {
                // 泡: ふちが明るく、中はうっすら、左上に光
                var r = Mathf.Sqrt(x * x + y * y);
                var rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) * 9f);
                var fill = r < 0.82f ? 0.12f : 0f;
                var hx = x + 0.35f;
                var hy = y - 0.35f;
                var hl = Mathf.Clamp01(1f - Mathf.Sqrt(hx * hx + hy * hy) * 5f);
                return new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Max(rim, fill) + hl));
            });

            quad = new Mesh { name = "Effect Quad" };
            quad.SetVertices(new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) });
            quad.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) });
            quad.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
            quad.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            quad.RecalculateBounds();
        }

        /// <summary>-1〜1 の座標で色を決めて 64×64 のテクスチャを描く</summary>
        static Texture2D Draw(string name, System.Func<float, float, Color> f)
        {
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[N * N];
            for (var j = 0; j < N; j++)
            for (var i = 0; i < N; i++)
            {
                var x = (i + 0.5f) / N * 2f - 1f;
                var y = (j + 0.5f) / N * 2f - 1f;
                px[j * N + i] = f(x, y);
            }
            tex.SetPixels(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}
