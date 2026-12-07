using System;
using System.Collections.Generic;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Sea battle effects (port addition, not in the original). The original draws a gun shot as 4 small white puffs ("cancloud", every other shot), a hit on a
/// hull as the script's "blast" and a water hit as BallSplash. Here every shot gets a muzzle flash, a short tongue of fire and sparks, and a big cloud of
/// powder smoke that rolls out of the port, grows to 8..12 m, drifts with the wind and hangs over the water for 10..15 s (a broadside leaves a bank of
/// smoke along the ship); hull hits throw splinters, sparks and a puff of dust; water hits add spray and mist to the original column; island / fort hits
/// a cloud of dust. The puffs are soft (they fade where they cut the water or a hull) and lit by the weather's sun from the side it shines on.
/// "cancloud" is not drawn while this is on. settings.ini [game] BattleFx = 0 or env SEADOGS_NOBATTLEFX=1: the original look.
/// </summary>
public partial class BattleFx : Node3D
{
    public static bool Enabled = System.Environment.GetEnvironmentVariable("SEADOGS_NOBATTLEFX") != "1";
    const int MaxPuffs = 4000;

    enum Layer { Smoke, Glow }

    struct Puff
    {
        public Vector3 Pos, Vel;
        public float Seed, Age, Life, Size0, Size1, Rot, RotV, Alpha, Drag, Grav, Rise, WindK, FadeIn;
        public Color Col;
        public Layer L;
        public bool Streak, Flame;
    }

    readonly Interp it;
    readonly List<Puff> puffs = new();
    readonly Random rnd = new();
    MultiMeshInstance3D? smokeMi, glowMi;
    float[] smokeBuf = Array.Empty<float>(), glowBuf = Array.Empty<float>();
    public int Shots, Hits, Splashes;

    public static BattleFx? Instance;
    public BattleFx(Interp it) { this.it = it; Name = "BattleFx"; Instance = this; }
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    // ------------------------------------------------------------------ burning fire places (they move with the ship)
    sealed class Emitter { public int Id; public Node3D Attach = null!; public Vector3 Local; public float Flame, Smoke, Ember, Glow, Age; public bool Dying; public float DieT; }
    readonly List<Emitter> emitters = new();
    int nextEmitter = 1;

    /// <summary>A fire place of a ship starts burning: flames, rising embers and a column of black smoke trailing behind the ship. Returns its id.</summary>
    public int AddFire(Node3D attach, Vector3 local)
    {
        if (!Enabled) return 0;
        var e = new Emitter { Id = nextEmitter++, Attach = attach, Local = local };
        emitters.Add(e);
        return e.Id;
    }

    /// <summary>The fire dies down (flames shrink over 2 s, the smoke still rises a while).</summary>
    public void StopFire(int id, bool fade = true)
    {
        var e = emitters.Find(x => x.Id == id);
        if (e == null) return;
        if (!fade) emitters.Remove(e); else e.Dying = true;
    }

    void TickEmitters(float dt, Vector3 wind)
    {
        for (int i = emitters.Count - 1; i >= 0; i--)
        {
            var e = emitters[i];
            if (!GodotObject.IsInstanceValid(e.Attach) || !e.Attach.IsInsideTree()) { emitters.RemoveAt(i); continue; }
            e.Age += dt;
            float k = 1f;
            if (e.Dying) { e.DieT += dt; k = 1f - e.DieT / 2.5f; if (k <= 0f) { emitters.RemoveAt(i); continue; } }
            var at = e.Attach.GlobalTransform * e.Local;
            var lean = wind * 0.25f;
            e.Flame += dt * 34f * k; e.Smoke += dt * 5f * k; e.Ember += dt * 9f * k; e.Glow += dt * 6f * k;
            for (; e.Flame >= 1f; e.Flame -= 1f)
            {
                var off = new Vector3(R2(), 0f, R2()) * 1.0f;
                Add(new Puff { L = Layer.Glow, Flame = true, Pos = at + off, Vel = Vector3.Up * (1.5f + 2f * R()) + lean + RandDir() * 0.3f, Drag = 0.8f, Life = 0.5f + 0.4f * R(),
                    Size0 = (1.6f + 1.1f * R()) * (0.5f + 0.5f * k), Size1 = 0.5f, Alpha = 0.85f, Col = new Color(1f, 0.38f + 0.25f * R(), 0.08f) });
            }
            for (; e.Glow >= 1f; e.Glow -= 1f)
                Add(new Puff { L = Layer.Glow, Pos = at + Vector3.Up * 0.6f, Life = 0.25f + 0.15f * R(), Size0 = 3.2f * k, Size1 = 3.8f * k, Alpha = 0.35f, Col = new Color(1f, 0.38f, 0.1f), Rot = R() * 6f });
            for (; e.Ember >= 1f; e.Ember -= 1f)
                Add(new Puff { L = Layer.Glow, Streak = true, Pos = at + new Vector3(R2(), 0.5f, R2()) * 0.8f, Vel = Vector3.Up * (3f + 4f * R()) + RandDir() * 1.5f + lean, Grav = -1.5f, Drag = 0.8f,
                    Life = 1f + 1.2f * R(), Size0 = 0.12f, Size1 = 0.06f, Alpha = 1f, Col = new Color(1f, 0.55f, 0.2f) });
            for (; e.Smoke >= 1f; e.Smoke -= 1f)
            {
                float g = 0.16f + 0.1f * R();
                Add(new Puff { L = Layer.Smoke, Pos = at + Vector3.Up * (1.5f + R()) + new Vector3(R2(), 0f, R2()) * 0.6f, Vel = Vector3.Up * (2f + R()), Drag = 0.6f, Rise = 1.6f + R(), WindK = 1f,
                    Life = 10f + 5f * R(), Size0 = 2f + R(), Size1 = 11f + 6f * R(), Alpha = 0.72f, FadeIn = 0.4f, Col = new Color(g, g * 0.97f, g * 0.94f), Rot = R() * 6f, RotV = R2() * 0.2f });
            }
        }
    }

    /// <summary>A powder room blows up (Ship_Serious_Boom): a flash, a fireball, burning debris and sparks flying out and a tall cloud of black smoke.</summary>
    public void Explosion(Vector3 enginePos)
    {
        if (!Enabled) return;
        var p = G(enginePos);
        GD.Print($"[battlefx] explosion at ({enginePos.X:0},{enginePos.Y:0},{enginePos.Z:0})");
        Add(new Puff { L = Layer.Glow, Pos = p, Life = 0.3f, Size0 = 9f, Size1 = 18f, Alpha = 1f, Col = new Color(1f, 0.85f, 0.6f), Rot = R() * 6f });
        for (int i = 0; i < 18; i++)
        {
            var d = (RandDir() + Vector3.Up * 0.5f).Normalized();
            Add(new Puff { L = Layer.Glow, Pos = p + d * 0.8f, Vel = d * (7f + 10f * R()), Drag = 3f, Rise = 1.5f, Life = 0.7f + 0.6f * R(), Size0 = 3f + 2f * R(), Size1 = 6.5f, Alpha = 0.9f,
                Col = new Color(1f, 0.45f + 0.25f * R(), 0.12f), Rot = R() * 6f, RotV = R2() });
        }
        for (int i = 0; i < 45; i++)
            Add(new Puff { L = Layer.Glow, Streak = true, Pos = p, Vel = (RandDir() + Vector3.Up * 0.7f).Normalized() * (18f + 25f * R()), Grav = 9.8f, Drag = 0.7f, Life = 1f + 1.2f * R(),
                Size0 = 0.22f, Size1 = 0.1f, Alpha = 1f, Col = new Color(1f, 0.6f, 0.25f) });
        for (int i = 0; i < 30; i++)
        {
            float c = 0.12f + 0.1f * R();
            Add(new Puff { L = Layer.Smoke, Pos = p, Vel = (RandDir() + Vector3.Up * 0.9f).Normalized() * (9f + 18f * R()), Grav = 9.8f, Drag = 0.3f, Life = 2.5f + 1.5f * R(),
                Size0 = 0.35f + 0.5f * R(), Size1 = 0.4f, Alpha = 1f, Col = new Color(c * 1.3f, c, c * 0.7f), Rot = R() * 6f, RotV = R2() * 8f });
        }
        for (int i = 0; i < 14; i++)
        {
            float g = 0.12f + 0.1f * R();
            var d = (RandDir() + Vector3.Up * 0.8f).Normalized();
            Add(new Puff { L = Layer.Smoke, Pos = p + d * 1.5f, Vel = d * (4f + 6f * R()), Drag = 1.2f, Rise = 1.8f + R(), WindK = 0.9f, Life = 12f + 8f * R(), Size0 = 4f, Size1 = 14f + 8f * R(),
                Alpha = 0.85f, FadeIn = 0.25f, Col = new Color(g, g * 0.96f, g * 0.92f), Rot = R() * 6f, RotV = R2() * 0.2f });
        }
        if (p.Y < 6f)          // near the water: a ring of spray thrown out
            for (int i = 0; i < 24; i++)
            {
                float a = R() * MathF.Tau;
                var d = new Vector3(MathF.Cos(a), 1.2f + R(), MathF.Sin(a)).Normalized();
                Add(new Puff { L = Layer.Smoke, Pos = new Vector3(p.X, 0.3f, p.Z) + new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * 3f, Vel = d * (8f + 8f * R()), Grav = 9.8f, Drag = 0.5f,
                    Life = 1.3f + R(), Size0 = 0.5f, Size1 = 1.2f, Alpha = 0.6f, Col = new Color(0.92f, 0.94f, 0.96f), Rot = R() * 6f, RotV = R2() });
            }
    }

    float R() => (float)rnd.NextDouble();
    float R2() => (float)rnd.NextDouble() * 2f - 1f;
    Vector3 RandDir() { Vector3 v; do v = new Vector3(R2(), R2(), R2()); while (v.LengthSquared() > 1f || v.LengthSquared() < 1e-4f); return v.Normalized(); }
    static Vector3 G(Vector3 engine) => new(engine.X, engine.Y, -engine.Z);

    // ------------------------------------------------------------------ events (engine coordinates in, as the sea code has them)

    /// <summary>A gun fires: engine position of the muzzle, heading and elevation of the ball.</summary>
    public void Shot(Vector3 enginePos, float dir, float elev)
    {
        if (!Enabled) return;
        Shots++;
        var p = G(enginePos);
        var f = new Vector3(MathF.Sin(dir) * MathF.Cos(elev), MathF.Sin(elev), -MathF.Cos(dir) * MathF.Cos(elev)).Normalized();
        var m = p + f * 1.2f;
        // flash and fire tongue
        Add(new Puff { L = Layer.Glow, Pos = m, Life = 0.09f, Size0 = 2.6f, Size1 = 4.2f, Alpha = 1f, Col = new Color(1f, 0.82f, 0.5f), Rot = R() * 6f });
        for (int i = 0; i < 4; i++)
            Add(new Puff { L = Layer.Glow, Pos = m + f * (0.4f * i), Vel = f * (18f + 10f * R()) + RandDir() * 2f, Drag = 6f, Life = 0.14f + 0.08f * R(), Size0 = 1.4f - 0.2f * i, Size1 = 2.4f, Alpha = 0.9f, Col = new Color(1f, 0.55f + 0.2f * R(), 0.2f), Rot = R() * 6f });
        for (int i = 0; i < 7; i++)
            Add(new Puff { L = Layer.Glow, Streak = true, Pos = m, Vel = (f + RandDir() * 0.35f).Normalized() * (25f + 20f * R()), Grav = 9.8f, Drag = 1.5f, Life = 0.35f + 0.35f * R(), Size0 = 0.22f, Size1 = 0.12f, Alpha = 1f, Col = new Color(1f, 0.7f, 0.3f) });
        // powder smoke: shot out of the port, braked by the air, then rising slowly and drifting with the wind
        int n = 7;
        for (int i = 0; i < n; i++)
        {
            float k = (float)i / (n - 1);
            float g = 0.70f + 0.12f * R();
            Add(new Puff
            {
                L = Layer.Smoke, Pos = m + RandDir() * 0.4f, Vel = f * (3f + 16f * k * R() + 4f) + RandDir() * 1.2f + Vector3.Up * 0.6f, Drag = 1.6f + R(), Rise = 0.25f + 0.2f * R(),
                WindK = 0.5f + 0.4f * R(), Life = 9f + 6f * R(), Size0 = 2.6f + R(), Size1 = 8f + 5f * R(), Alpha = 0.55f + 0.15f * R(), FadeIn = 0.08f,
                Col = new Color(g, g, g * 0.98f), Rot = R() * 6f, RotV = R2() * 0.15f,
            });
        }
    }

    /// <summary>A ball hits a hull: splinters, sparks, a flash and a puff of dust and smoke.</summary>
    public void HullHit(Vector3 enginePos, Vector3 engineVel)
    {
        if (!Enabled) return;
        Hits++;
        var p = G(enginePos);
        var v = G(engineVel); var f = v.LengthSquared() > 1e-4f ? v.Normalized() : Vector3.Up;
        Add(new Puff { L = Layer.Glow, Pos = p - f * 0.5f, Life = 0.12f, Size0 = 1.6f, Size1 = 3.2f, Alpha = 0.9f, Col = new Color(1f, 0.75f, 0.45f), Rot = R() * 6f });
        for (int i = 0; i < 8; i++)
            Add(new Puff { L = Layer.Glow, Streak = true, Pos = p, Vel = (-f * 0.6f + RandDir()).Normalized() * (10f + 12f * R()), Grav = 9.8f, Drag = 1f, Life = 0.3f + 0.3f * R(), Size0 = 0.18f, Size1 = 0.1f, Alpha = 1f, Col = new Color(1f, 0.75f, 0.35f) });
        for (int i = 0; i < 14; i++)          // splinters: small dark specks tumbling into the water
        {
            float c = 0.22f + 0.12f * R();
            Add(new Puff { L = Layer.Smoke, Pos = p, Vel = (f * 0.5f + RandDir() + Vector3.Up * 0.6f).Normalized() * (6f + 9f * R()), Grav = 9.8f, Drag = 0.4f, Life = 1.2f + R(), Size0 = 0.18f + 0.22f * R(), Size1 = 0.18f, Alpha = 1f, Col = new Color(c * 1.25f, c, c * 0.75f), Rot = R() * 6f, RotV = R2() * 12f });
        }
        for (int i = 0; i < 5; i++)
        {
            float g = 0.55f + 0.15f * R();
            Add(new Puff { L = Layer.Smoke, Pos = p + RandDir() * 0.5f, Vel = (-f * 0.3f + RandDir() * 0.5f + Vector3.Up * 0.4f) * (2f + 3f * R()), Drag = 1.5f, Rise = 0.3f, WindK = 0.5f, Life = 3.5f + 2f * R(), Size0 = 1f, Size1 = 4f + 2f * R(), Alpha = 0.7f, FadeIn = 0.05f, Col = new Color(g * 1.08f, g, g * 0.9f), Rot = R() * 6f, RotV = R2() * 0.3f });
        }
    }

    /// <summary>A ball falls into the sea: spray thrown up around the original column and a drifting veil of mist.</summary>
    public void Splash(Vector3 enginePos)
    {
        if (!Enabled) return;
        Splashes++;
        var p = G(enginePos); p.Y = 0.2f;
        for (int i = 0; i < 16; i++)
        {
            var d = new Vector3(R2() * 0.45f, 1f, R2() * 0.45f).Normalized();
            Add(new Puff { L = Layer.Smoke, Pos = p + new Vector3(R2(), 0, R2()) * 0.8f, Vel = d * (7f + 8f * R()), Grav = 9.8f, Drag = 0.6f, Life = 1.1f + 0.6f * R(), Size0 = 0.3f + 0.25f * R(), Size1 = 0.7f, Alpha = 0.55f, Col = new Color(0.93f, 0.95f, 0.97f), Rot = R() * 6f, RotV = R2() });
        }
        for (int i = 0; i < 5; i++)
            Add(new Puff { L = Layer.Smoke, Pos = p + new Vector3(R2() * 1.5f, 1.5f + 3f * R(), R2() * 1.5f), Vel = new Vector3(R2(), 0.8f, R2()) * 1.5f, Drag = 1f, WindK = 0.8f, Life = 2.5f + 1.5f * R(), Size0 = 2f, Size1 = 6f + 3f * R(), Alpha = 0.38f, FadeIn = 0.1f, Col = new Color(0.9f, 0.93f, 0.95f), Rot = R() * 6f, RotV = R2() * 0.2f });
    }

    /// <summary>A ball hits land or a fort: a cloud of dust and a few stones.</summary>
    public void Dust(Vector3 enginePos)
    {
        if (!Enabled) return;
        var p = G(enginePos);
        for (int i = 0; i < 6; i++)
        {
            float g = 0.5f + 0.15f * R();
            Add(new Puff { L = Layer.Smoke, Pos = p + RandDir() * 0.8f, Vel = (RandDir() + Vector3.Up * 1.2f) * (2f + 3f * R()), Drag = 1.5f, Rise = 0.2f, WindK = 0.6f, Life = 4f + 2f * R(), Size0 = 1.5f, Size1 = 6f + 3f * R(), Alpha = 0.7f, FadeIn = 0.05f, Col = new Color(g * 1.15f, g, g * 0.8f), Rot = R() * 6f, RotV = R2() * 0.2f });
        }
        for (int i = 0; i < 10; i++)
            Add(new Puff { L = Layer.Smoke, Pos = p, Vel = (RandDir() + Vector3.Up).Normalized() * (5f + 7f * R()), Grav = 9.8f, Life = 1f + R(), Size0 = 0.25f, Size1 = 0.25f, Alpha = 1f, Col = new Color(0.3f, 0.27f, 0.24f), Rot = R() * 6f, RotV = R2() * 10f });
    }

    void Add(Puff p)
    {
        if (puffs.Count >= MaxPuffs)
        {
            // drop the oldest smoke (it is the faintest)
            int oldest = 0; float best = -1f;
            for (int i = 0; i < puffs.Count; i += 7) { float a = puffs[i].Age / puffs[i].Life; if (a > best) { best = a; oldest = i; } }
            puffs[oldest] = puffs[^1]; puffs.RemoveAt(puffs.Count - 1);
        }
        p.Seed = R() * 100f;
        puffs.Add(p);
    }

    public void Clear() { puffs.Clear(); emitters.Clear(); if (smokeMi != null) smokeMi.Multimesh.VisibleInstanceCount = 0; if (glowMi != null) glowMi.Multimesh.VisibleInstanceCount = 0; }

    // ------------------------------------------------------------------ simulation and drawing

    Vector3 Wind()
    {
        if (!it.Globals.TryGetValue("Weather", out var w) || w.Val.Attr is not { } wa) return Vector3.Zero;
        float F(string k) => wa.Find(k, false)?.Value is { Length: > 0 } v ? Conv.ParseFloatPrefix(v) : 0f;
        float ang = F("Wind.Angle"), spd = Math.Clamp(F("Wind.Speed"), 0f, 30f);
        return new Vector3(MathF.Sin(ang), 0f, -MathF.Cos(ang)) * (0.6f + spd * 0.25f);       // m/s the smoke drifts at
    }

    public void Tick(float dt)
    {
        if (!Enabled) return;
        var wind = Wind();
        TickEmitters(dt, wind);
        if (puffs.Count == 0) { if (smokeMi != null && smokeMi.Multimesh.VisibleInstanceCount > 0) Clear(); return; }
        for (int i = puffs.Count - 1; i >= 0; i--)
        {
            var p = puffs[i];
            p.Age += dt;
            if (p.Age >= p.Life) { puffs[i] = puffs[^1]; puffs.RemoveAt(puffs.Count - 1); continue; }
            p.Vel *= MathF.Exp(-p.Drag * dt);
            p.Vel.Y -= p.Grav * dt;
            var drift = wind * p.WindK + Vector3.Up * p.Rise;
            p.Pos += (p.Vel + drift * Math.Min(1f, p.Age * 0.5f)) * dt;
            if (p.Grav > 0f && p.Pos.Y < -0.3f) { p.Age = p.Life; }          // splinters and drops end in the water
            p.Rot += p.RotV * dt;
            puffs[i] = p;
        }
        var cam = GetViewport()?.GetCamera3D();
        var cp = cam?.GlobalPosition ?? Vector3.Zero;
        Upload(Layer.Smoke, ref smokeMi, ref smokeBuf, cp, false);
        Upload(Layer.Glow, ref glowMi, ref glowBuf, cp, true);
    }

    readonly List<(float d, int i)> order = new();

    void Upload(Layer layer, ref MultiMeshInstance3D? mi, ref float[] buf, Vector3 cp, bool add)
    {
        order.Clear();
        for (int i = 0; i < puffs.Count; i++) if (puffs[i].L == layer) order.Add((-(puffs[i].Pos - cp).LengthSquared(), i));
        if (mi == null)
        {
            if (order.Count == 0) return;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = 256 };
            mi = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = MakeMaterial(add), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = add ? "BattleGlow" : "BattleSmoke" };
            AddChild(mi);
        }
        var m = mi.Multimesh;
        if (order.Count > m.InstanceCount) { m.InstanceCount = Math.Min(MaxPuffs, Math.Max(order.Count, m.InstanceCount * 2)); }
        if (buf.Length < m.InstanceCount * 20) buf = new float[m.InstanceCount * 20];
        if (!add) order.Sort((a, b) => a.d.CompareTo(b.d));                 // far ones first
        int o = 0, n = Math.Min(order.Count, m.InstanceCount);
        Vector3 lo = new(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo; float maxS = 0f;
        for (int k = 0; k < n; k++)
        {
            var p = puffs[order[k].i];
            float t = p.Age / p.Life;
            float grow = 1f - MathF.Pow(1f - t, 3f);                        // fast at first, then slowly spreading
            float size = p.Size0 + (p.Size1 - p.Size0) * grow;
            float a = p.Alpha * (p.FadeIn > 0f ? Math.Min(1f, p.Age / p.FadeIn) : 1f) * MathF.Pow(1f - t, p.L == Layer.Glow ? 1f : 1.6f);
            buf[o] = 1; buf[o + 1] = 0; buf[o + 2] = 0; buf[o + 3] = p.Pos.X;
            buf[o + 4] = 0; buf[o + 5] = 1; buf[o + 6] = 0; buf[o + 7] = p.Pos.Y;
            buf[o + 8] = 0; buf[o + 9] = 0; buf[o + 10] = 1; buf[o + 11] = p.Pos.Z;
            buf[o + 12] = p.Col.R; buf[o + 13] = p.Col.G; buf[o + 14] = p.Col.B; buf[o + 15] = a;
            buf[o + 16] = size; buf[o + 17] = p.Rot;
            // streaks: velocity in view space gives the stretch direction (custom.z, .w = velocity x, y in world units, used by the shader)
            buf[o + 18] = p.Streak ? 1f : p.Flame ? 2f : 0f; buf[o + 19] = p.Seed;
            if (p.Streak) { buf[o + 17] = 0f; buf[o + 4] = p.Vel.X; buf[o + 5] = p.Vel.Y; buf[o + 6] = p.Vel.Z; }
            o += 20;
            lo = lo.Min(p.Pos); hi = hi.Max(p.Pos); maxS = Math.Max(maxS, size);
        }
        if (n == 0) { m.VisibleInstanceCount = 0; return; }
        if (buf.Length != m.InstanceCount * 20) Array.Resize(ref buf, m.InstanceCount * 20);
        m.Buffer = buf;
        m.VisibleInstanceCount = n;
        mi.CustomAabb = new Aabb(lo - Vector3.One * (maxS + 2f), hi - lo + Vector3.One * (2f * maxS + 4f));
    }

    static Shader? smokeShader, glowShader;

    // the instance basis carries the velocity of a streak (row 1 of the 3x4 transform; puffs keep the identity there and ignore it)
    const string Vertex = @"
varying float vstreak;
varying float vseed;
varying vec3 vvpos;
void vertex() {
    float s = INSTANCE_CUSTOM.x;
    float a = INSTANCE_CUSTOM.y;
    vstreak = INSTANCE_CUSTOM.z;
    vseed = INSTANCE_CUSTOM.w;
    vec4 c = VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0);
    vec2 v;
    if (vstreak > 0.5) {
        vec3 vel = vec3(MODEL_MATRIX[0].y, MODEL_MATRIX[1].y, MODEL_MATRIX[2].y);
        vec2 d = (mat3(VIEW_MATRIX) * vel).xy;
        float l = length(d);
        vec2 dir = l > 1e-3 ? d / l : vec2(0.0, 1.0);
        vec2 side = vec2(-dir.y, dir.x);
        v = side * VERTEX.x * s + dir * VERTEX.y * (s + l * 0.04);
    } else if (vstreak > 1.5) {
        v = vec2(VERTEX.x * s, (VERTEX.y + 0.4) * s * 2.3);           // a flame: a tall tongue standing on its point of birth
    } else {
        v = VERTEX.xy * s;
        v = vec2(v.x * cos(a) - v.y * sin(a), v.x * sin(a) + v.y * cos(a));
    }
    VERTEX = c.xyz + vec3(v, 0.0);
    vvpos = VERTEX;
    NORMAL = vec3(0.0, 0.0, 1.0);
}
";

    static Material MakeMaterial(bool add)
    {
        ShipShading.EnsureGlobals();
        Shader sh;
        if (add)
        {
            sh = glowShader ??= new Shader { Code = @"shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform, fog_disabled;
" + Vertex + @"
void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    float r = length(q);
    float core;
    vec3 col = COLOR.rgb;
    if (vstreak > 1.5) {
        float up = 1.0 - UV.y;
        float w = mix(0.95, 0.12, up) * (1.0 + 0.25 * sin(up * 9.0 + vseed * 7.0 + TIME * 11.0));
        float x = abs(q.x + 0.18 * sin(up * 5.0 + vseed + TIME * 7.0) * up) / max(w, 0.05);
        core = (1.0 - smoothstep(0.25, 1.0, x)) * smoothstep(0.0, 0.18, up) * (1.0 - smoothstep(0.55, 1.0, up));
        col = mix(col, vec3(1.0, 0.85, 0.45), (1.0 - up) * 0.7);     // hot yellow at the base, red tips
    } else if (vstreak > 0.5) core = (1.0 - smoothstep(0.0, 1.0, abs(q.x))) * (1.0 - smoothstep(0.5, 1.0, abs(q.y)));
    else core = pow(max(1.0 - r, 0.0), 1.6);
    ALBEDO = col * core * COLOR.a * 2.2;
    ALPHA = 1.0;
}" };
        }
        else
        {
            sh = smokeShader ??= new Shader { Code = @"shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;
uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
global uniform vec3 ship_amb;
global uniform vec3 ship_sun;
global uniform vec3 ship_sun_dir;
" + Vertex + @"
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
    vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
float fbm(vec2 p) { float v = 0.0, a = 0.5; for (int i = 0; i < 4; i++) { v += a * noise(p); p = p * 2.03 + 17.0; a *= 0.5; } return v; }
void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    float r2 = dot(q, q);
    if (r2 > 1.0) discard;
    vec4 t = texture(tex, UV);
    float m = max(t.r, max(t.g, t.b));
    // a sphere-ish normal facing the camera: the side towards the sun is lit, the far side and the belly fall into shade
    vec3 nv = normalize(vec3(q.x, -q.y, sqrt(max(1.0 - r2, 0.0)) + 0.35));
    vec3 nw = normalize(mat3(INV_VIEW_MATRIX) * nv);
    float lit = max(dot(nw, ship_sun_dir), 0.0);
    vec3 light = ship_amb * (0.78 + 0.22 * nw.y) + ship_sun * lit * 0.55;
    light = mix(vec3(dot(light, vec3(0.299, 0.587, 0.114))), light, 0.35);       // smoke takes the brightness of the light, little of its tint
    ALBEDO = clamp(COLOR.rgb * light * mix(0.85, 1.1, m), vec3(0.0), vec3(1.0));
    // billowing: a noise mask eats the round edge into lumps (each puff its own pattern)
    float n = fbm(q * 2.2 + vec2(vseed, vseed * 1.7));
    float edge = smoothstep(0.0, 0.55, (1.0 - sqrt(r2)) * 1.15 + (n - 0.5) * 0.9);
    float a = t.a * mix(1.0, m, 0.5) * edge * COLOR.a * mix(0.75, 1.15, n);
    ALBEDO *= mix(0.86, 1.06, n);
    // soft: fades out where the puff cuts the water, a hull or the land
    float depth = texture(depth_tex, SCREEN_UV).r;
    vec4 sv = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
    sv.xyz /= sv.w;
    a *= clamp((vvpos.z - sv.z) / 1.5, 0.0, 1.0);
    ALPHA = clamp(a, 0.0, 1.0);
}" };
        }
        var mat = new ShaderMaterial { Shader = sh };
        if (!add && GameAssets.Texture("smoke9.tga") is { } tx) mat.SetShaderParameter("tex", tx);
        return mat;
    }
}
