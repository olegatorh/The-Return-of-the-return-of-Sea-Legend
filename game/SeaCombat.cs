using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Cannons and balls of the sea mode. The script owns the rules (ammunition: CannLoad, reload time: CannGRTime, cannon data: Characters[i].Ship.Cannons.*, damage in Shp_HullHit);
/// the engine side here fires the broadsides, flies the balls (real ballistics, g = 9.81, speed Ship.Cannons.SpeedV0 as computed by the script) and reports hits.
/// Engine coordinates: x, y (up), z; Godot position = (x, y, -z).
/// </summary>
public partial class SeaView
{
    sealed class Ball
    {
        public Vector3 P, V;
        public int Owner, Type;
        public float Life;
        public readonly HashSet<int> SailHit = new();
        public MeshInstance3D Node = null!;
    }

    readonly List<Ball> balls = new();
    readonly List<(float at, ShipRt ship, Vector3 local, string bort, float dir, float elev)> queued = new();
    readonly Dictionary<(ShipRt, Vector3), Gun> queuedGun = new();
    float clock;
    static SphereMesh? ballMesh;
    static StandardMaterial3D? ballMat;
    const float G = 9.81f;

    void ClearCombat()
    {
        foreach (var b in balls) b.Node.QueueFree();
        balls.Clear(); queued.Clear(); queuedGun.Clear();
        fx?.Clear();
    }

    BattleFx? fx;
    /// <summary>Port battle effects (muzzle flash, powder smoke, splinters, spray): BattleFx.cs.</summary>
    BattleFx Fx { get { if (fx == null) { fx = new BattleFx(it); AddChild(fx); } return fx; } }

    /// <summary>Player: fire the broadside that faces the camera direction (left mouse button).</summary>
    public void FirePlayer()
    {
        if (ships.FirstOrDefault(s => s.IsPlayer) is not { } p) return;
        // deck camera (the one with the aim circle): AIShipCannonController::Fire(camPos, dir): every bort that covers the view direction fires at ITS aim point
        // (the one the circle is drawn for), the guns of a bort that reach it shooting in proportion to their charge. Nothing fires when no gun reaches.
        if (deckCam && !freeCam && HasPlayerShip && scopeT <= 0f)
        {
            var f = -Cam.GlobalTransform.Basis.Z;
            var borts = AimBorts(p, new Vector3(f.X, f.Y, -f.Z)).Where(b => b.Reach > 0).ToList();
            if (borts.Count == 0) { GD.Print("[guns] fire pressed: no gun reaches the aim point (the circle is white)"); return; }
            foreach (var b in borts) FireBort(p, b.Bort, b.FirePos, true);
            return;
        }
        var fwd = -Cam.GlobalTransform.Basis.Z;                                    // Godot -> engine: z flips
        float aimAy = MathF.Atan2(fwd.X, -fwd.Z);
        float rel = aimAy - p.Ay;
        while (rel > MathF.PI) rel -= MathF.Tau;
        while (rel < -MathF.PI) rel += MathF.Tau;
        string bort = rel >= 0f ? "cannonr" : "cannonl";
        // aim distance: the nearest ship roughly in that direction, otherwise 70 % of the range
        float range = F(p.Chr.Find("Ship", false), "Cannons.SpeedV0", 50f);
        float dist = range * range / G * 0.7f;
        float best = float.MaxValue;
        foreach (var o in ships)
        {
            if (ReferenceEquals(o, p)) continue;
            float d = Dist(p, o), a = MathF.Atan2(o.X - p.X, o.Z - p.Z) - p.Ay + (bort == "cannonr" ? -MathF.PI / 2 : MathF.PI / 2);
            while (a > MathF.PI) a -= MathF.Tau;
            while (a < -MathF.PI) a += MathF.Tau;
            if (MathF.Abs(a) < 0.6f && d < best) { best = d; dist = d; }
        }
        // the original fires at the range of the camera elevation (AIShipCannonController::Fire(camPos, dir)); the port aims at the nearest ship in
        // that direction, capped at the range of the highest elevation (CalcMaxFireDistance)
        var sh = p.Chr.Find("Ship", false);
        float h0 = p.Cannons.Count > 0 ? p.Cannons.Average(c => c.pos.Y) : 3f;
        dist = Math.Min(dist, MaxFireDistance(h0, range, F(sh, "Cannons.FireAngMax", 0.6f)));
        FireBort(p, bort, dist, true);
    }

    /// <summary>
    /// Test hook --fire: the broadside that faces the nearest other ship, aimed at its distance. The mouse rule above picks the side by the camera, which is a
    /// coin flip while the camera sits straight behind the ship (that made the fight scenario fire at the empty side now and then).
    /// </summary>
    public void FireAtNearest()
    {
        if (ships.FirstOrDefault(s => s.IsPlayer) is not { } p) return;
        var o = ships.Where(s => !ReferenceEquals(s, p) && !s.Dying).OrderBy(s => Dist(p, s)).FirstOrDefault();
        if (o == null) { FirePlayer(); return; }
        float rel = MathF.Atan2(o.X - p.X, o.Z - p.Z) - p.Ay;
        while (rel > MathF.PI) rel -= MathF.Tau;
        while (rel < -MathF.PI) rel += MathF.Tau;
        // the test hook aims without the gunner's spread (SHIP_GET_BORT_FIRE_DELTA) so the scenario hits every time; the per-ball dispersion stays
        noSpreadOnce = true;
        string nb = rel >= 0f ? "cannonr" : "cannonl";
        // test hook SEADOGS_PARTIALFIRE=fraction: the first call sets every gun of the bort to that share of its reload, and the salvo is partial
        if (float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_PARTIALFIRE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pf))
        {
            if (!partialSet) { partialSet = true; SetTestCharge(GunsOf(p).Where(g => g.Bort == nb && !g.Damaged && g.Loaded).ToList(), pf); }
            FireBort(p, nb, Dist(p, o), true);
        }
        else FireBort(p, nb, Dist(p, o));
        noSpreadOnce = false;
    }

    bool noSpreadOnce, partialSet;

    /// <summary>
    /// Test hook: puts the guns into a known charge state. SEADOGS_GUNMIX="1;0.99;0.5;0" gives the guns (in order, cyclically) that loading progress (1 = fully charged = green, anything below is
    /// still loading and must not fire, -1 = a destroyed gun); without it the first <paramref name="share"/> of the guns are fully charged and the others are half loaded.
    /// </summary>
    static void SetTestCharge(List<Gun> guns, float share)
    {
        var mix = (System.Environment.GetEnvironmentVariable("SEADOGS_GUNMIX") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f).ToArray();
        int ready = (int)MathF.Round(share * guns.Count);
        for (int i = 0; i < guns.Count; i++)
        {
            float prog = mix.Length > 0 ? mix[i % mix.Length] : i < ready ? 1f : 0.5f;
            var g = guns[i];
            if (prog < 0f) { g.Damage = 1f; g.Recharging = false; g.Fired = false; }                  // -1 = destroyed: grey cell, no loading, never fires
            else if (prog >= 1f) { g.Recharging = false; g.Time = 0f; }
            else { g.Recharging = true; g.Time = g.Total * (1f - prog); }
        }
    }
    static float Dist(ShipRt a, ShipRt b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>
    /// Can this gun send a ball to <paramref name="target"/>: the target within ~72 degrees of the gun axis (AICannon::Fire: dot product >= 0.3) and, with
    /// <paramref name="checkRange"/>, within the range of the gun's height at the highest elevation and inside the elevation limits. The ONE test used by both the shot
    /// (FireBort) and the aim circle (SeaAim), so the circle never promises a hit that the guns cannot make.
    /// </summary>
    bool GunReaches(ShipRt s, Gun g, string bort, Vector3 target, float v0, bool checkRange)
    {
        var cp = BallStart(s, g.Pos);
        var toT = new Vector3(target.X - cp.X, target.Y - cp.Y, target.Z - cp.Z).Normalized();
        float dir = BortDir(s, bort);
        if (toT.X * MathF.Sin(dir) + toT.Z * MathF.Cos(dir) < 0.3f) return false;
        if (!checkRange) return true;
        var sh = s.Chr.Find("Ship", false);
        float hd = MathF.Sqrt((target.X - cp.X) * (target.X - cp.X) + (target.Z - cp.Z) * (target.Z - cp.Z));
        float aMin = F(sh, $"Cannons.Borts.{bort}.FireAngMin", F(sh, "Cannons.FireAngMin", -0.35f)), aMax = F(sh, $"Cannons.Borts.{bort}.FireAngMax", F(sh, "Cannons.FireAngMax", 0.6f));
        if (hd > MaxFireDistance(cp.Y, v0, aMax) * 1.02f) return false;
        float ang = HeightFireAngle(v0, cp, target);
        return ang >= aMin - 0.03f && ang <= aMax + 0.03f;
    }

    /// <summary>One broadside aimed at a point <paramref name="aimDist"/> metres away at water level in the direction of the bort.</summary>
    void FireBort(ShipRt s, string bort, float aimDist, bool partial = false)
    {
        float dir = BortDir(s, bort);
        FireBort(s, bort, new Vector3(s.X + MathF.Sin(dir) * aimDist, 0f, s.Z + MathF.Cos(dir) * aimDist), partial);
    }

    static float BortDir(ShipRt s, string bort) => bort switch
    {
        "cannonr" => s.Ay + MathF.PI / 2, "cannonl" => s.Ay - MathF.PI / 2, "cannonf" => s.Ay, _ => s.Ay + MathF.PI,
    };

    /// <summary>
    /// AICannon::CalcHeightFireAngle: the elevation that puts a ball fired at <paramref name="v0"/> from <paramref name="from"/> into <paramref name="to"/>
    /// (the flat trajectory; 0 when the point is out of reach, as in the original).
    /// </summary>
    static float HeightFireAngle(float v0, Vector3 from, Vector3 to)
    {
        double dx = to.X - from.X, dz = to.Z - from.Z, dist = Math.Sqrt(dx * dx + dz * dz), h = to.Y - from.Y, g = G;
        double a = g * g / 4.0, b = h * g - v0 * v0, c = h * h + dist * dist, d = b * b - 4 * a * c;
        if (d < 0) return 0f;
        double T = Math.Sqrt((-b - Math.Sqrt(d)) / (2.0 * a));
        if (T <= 0) return 0f;
        double alpha = Math.Acos(Math.Clamp(dist / (v0 * T), -1.0, 1.0));
        double sy0 = v0 * T * Math.Sin(alpha) - g * T * T / 2.0, sy1 = v0 * T * Math.Sin(-alpha) - g * T * T / 2.0;
        return (float)(Math.Abs(sy0 - h) < Math.Abs(sy1 - h) ? alpha : -alpha);
    }

    /// <summary>AICannon::CalcMaxFireDistance: the range of a ball fired from <paramref name="height"/> metres at the elevation <paramref name="ang"/>.</summary>
    static float MaxFireDistance(float height, float v0, float ang)
    {
        float a = -G / 2f, b = v0 * MathF.Sin(ang), d = b * b - 4f * a * height;
        float t1 = (-b - MathF.Sqrt(Math.Max(0f, d))) / (2f * a);
        return v0 * t1 * MathF.Cos(ang);
    }

    /// <summary>
    /// One broadside (or the bow / stern guns) at the point <paramref name="target"/> (engine coordinates), as AIShipCannonController::Fire2Position: the
    /// script widens the point by the gunner's accuracy (SHIP_GET_BORT_FIRE_DELTA), SHIP_BORT_FIRE reports the point and the direction, then every cannon
    /// that can be loaded (CANNON_LOAD) fires after its own script delay (CANNON_GET_FIRE_TIME, AICannon::Fire) at the elevation that reaches the point
    /// (AICannon::RealFire / CalcHeightFireAngle). Reload is per bort here (the original reloads each cannon; the ammunition counts are the same).
    /// </summary>
    void FireBort(ShipRt s, string bort, Vector3 target, bool partial = false, string? aiReason = null)
    {
        var sh = s.Chr.Find("Ship", false);
        if (sh == null) return;
        var guns = GunsOf(s).Where(g => g.Bort == bort).ToList();
        // the player's salvo does not wait for the whole bort: only the fully charged guns fire (PartialFireGuns); the AI keeps the original rule (isCharged)
        if (guns.Count == 0 || (!partial && !BortCharged(s, bort))) return;                // AISHIP_BORT::isCharged: every intact gun has finished loading
        bool enough = EnoughBalls(s, bort);
        float v0 = Math.Max(10f, F(sh, "Cannons.SpeedV0", 50f));
        float rad = Conv.ToFloat(it.FireEvent("ShpGetBortFireDelta", new List<V> { V.A(s.Chr), V.Float(target.X), V.Float(target.Y), V.Float(target.Z) }));
        rad *= ModSpread(s);
        if (noSpreadOnce) rad = 0f;
        float ra = Random.Shared.NextSingle() * MathF.Tau;
        target += new Vector3(rad * MathF.Sin(ra), 0f, rad * MathF.Cos(ra));
        var fdir = new Vector3(target.X - s.X, target.Y, target.Z - s.Z).Normalized();
        var axis = new Vector3(MathF.Sin(BortDir(s, bort)), 0f, MathF.Cos(BortDir(s, bort)));
        var shots = new List<(float at, Vector3 local, float dir, float elev, Gun gun)>();
        int chargedBefore = partial ? PartialFireCount(s, bort) : 0;
        var chosen = partial ? new HashSet<Gun>(PartialFireGuns(s, bort, target, v0, false)) : null;
        foreach (var g in guns)
        {
            if (g.Damaged) continue;
            g.CanRecharge = enough;
            if (partial ? !chosen!.Contains(g) : !g.Ready) continue;                       // AICannon::Fire: empty / loading guns do not shoot (a partial salvo takes the fully charged ones only)
            var cp = BallStart(s, g.Pos);
            if (!GunReaches(s, g, bort, target, v0, false)) continue;                      // the target must be within ~72 degrees of the gun axis
            float cdir = MathF.Atan2(target.X - cp.X, target.Z - cp.Z);
            float delay = noSpreadOnce ? 0f : Math.Max(0f, Conv.ToFloat(it.FireEvent("CannGFTime", new List<V> { V.A(s.Chr) })));
            g.Fired = true;
            shots.Add((clock + delay, g.Pos, cdir, HeightFireAngle(v0, cp, target), g));
        }
        int fired = shots.Count;
        if (partial) GD.Print($"[guns] {s.Chr.Get("id")?.Value} {bort}: {(aiReason != null ? "AI " : "")}fired {fired} of {chargedBefore} charged guns ({guns.Count(g => !g.Damaged)} intact){(aiReason != null ? $" (reason: {aiReason})" : "")}; reload restarts for these {fired} only, the others keep their progress");
        if (fired == 0) return;                                                            // the HUD learns it from SHIP_NOT_ENOUGH_BALLS (TickCombat)
        ModFired(s);
        float dist = MathF.Sqrt((target.X - s.X) * (target.X - s.X) + (target.Z - s.Z) * (target.Z - s.Z));
        GD.Print($"[sea] {s.Chr.Get("id")?.Value} fires {fired} cannons of {bort}, aim {dist:0} m (spread {rad:0} m), delays {shots.Min(q => q.at - clock):0.0}-{shots.Max(q => q.at - clock):0.0} s, {guns.Count(g => g.Damaged)} damaged");
        it.FireEvent("Ship_Bort_Fire", new List<V> { V.Int(s.Index), V.A(s.Chr), V.Str(bort), V.Float(target.X), V.Float(target.Y), V.Float(target.Z), V.Float(fdir.X), V.Float(fdir.Y), V.Float(fdir.Z) });
        foreach (var q in shots) { queued.Add((q.at, s, q.local, bort, q.dir, q.elev)); queuedGun[(s, q.local)] = q.gun; }
        if (s.IsPlayer) FireAction(s, BortDir(s, bort), v0 * v0 / G);                    // ships in the sector learn that they were fired at (SeaAI.cs)
    }

    /// <summary>
    /// AIShipCannonController::Execute for the main character: every frame SHIP_NOT_ENOUGH_BALLS "l" = some bort has more intact cannons than the
    /// current charge in the hold (SHIP_GET_CURRENT_BALLS_NUM); the script keeps it in bNotEnoughBalls for the HUD and the bort fire experience.
    /// </summary>
    void TickNotEnoughBalls()
    {
        if (ships.FirstOrDefault(s => s.IsPlayer && !s.Dying) is not { } p || p.Cannons.Count == 0) return;
        int balls = Conv.ToInt(it.FireEvent("Shp_GetCurBallsNum", new List<V> { V.A(p.Chr) }));
        bool notEnough = p.Cannons.GroupBy(c => c.bort).Any(g => IntactGuns(p, g.Key) > balls);
        it.FireEvent("Shp_NotEnoughBalls", new List<V> { V.Int(notEnough ? 1 : 0) });
    }

    Vector3 BallStart(ShipRt s, Vector3 local)
    {
        float sn = MathF.Sin(s.Ay), cs = MathF.Cos(s.Ay);
        return new Vector3(s.X + local.X * cs + local.Z * sn, local.Y, s.Z - local.X * sn + local.Z * cs);
    }

    void Launch(ShipRt s, Vector3 local, float dir, float elev)
    {
        var sh = s.Chr.Find("Ship", false);
        float v0 = Math.Max(10f, F(sh, "Cannons.SpeedV0", 50f));
        var p = BallStart(s, local);
        (v0, dir, elev) = CannonFire(s.Chr, p, v0, dir, elev);
        Fx.Shot(p, dir, elev);
        ModCannonShot(s, p, dir, elev);
        var v = new Vector3(MathF.Sin(dir) * MathF.Cos(elev), MathF.Sin(elev), MathF.Cos(dir) * MathF.Cos(elev)) * v0;
        // the ball sprite of AIBalls is AIBalls.Balls.<type>.Size (0.2 m, bombs 0.3) x SizeMultiply; drawn as a dark sphere of that radius
        ballMesh ??= new SphereMesh { Radius = 0.25f, Height = 0.5f, RadialSegments = 8, Rings = 4 };
        ballMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.12f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var n = new MeshInstance3D { Mesh = ballMesh, MaterialOverride = ballMat };
        AddChild(n);
        int type = (int)F(sh, "Cannons.Charge.Type");
        balls.Add(new Ball { P = p, V = v, Owner = s.Index, Type = type, Node = n });
    }

    /// <summary>
    /// CANNON_FIRE ("CannFire", AICannon.c Cannon_FireCannon -> Ball_AddBall): the script adds its dispersion by the gunner's accuracy (AIBalls.Dir / SpdV0 / Ang),
    /// creates the cannon smoke ("cancloud", every other shot) and plays the shot sound; the engine then flies the ball with those values.
    /// </summary>
    (float v0, float dir, float elev) CannonFire(Attr chr, Vector3 p, float v0, float dir, float elev)
    {
        it.FireEvent("CannFire", new List<V> { V.A(chr), V.Float(p.X), V.Float(p.Y), V.Float(p.Z), V.Float(v0), V.Float(dir), V.Float(elev), V.Float(dir) });
        if (it.Globals.TryGetValue("AIBalls", out var g) && g.Val.Attr is { } a)
        {
            float Get(string k, float def) => a.Get(k)?.Value is { Length: > 0 } s ? Conv.ParseFloatPrefix(s) : def;
            v0 = Math.Max(10f, Get("SpdV0", v0)); dir = Get("Dir", dir); elev = Get("Ang", elev);
        }
        return (v0, dir, elev);
    }

    float BallSpeedMultiply() => it.Globals.TryGetValue("AIBalls", out var g) && g.Val.Attr?.Get("SpeedMultiply")?.Value is { Length: > 0 } m ? Math.Max(0.1f, Conv.ParseFloatPrefix(m)) : 1f;

    // ------------------------------------------------------------------ AI partial salvos
    /// <summary>settings.ini [game] AIPartialFire (1 = AI ships may fire the charged part of a bort when it pays; 0 = only a fully charged bort, the original rule),
    /// AIPartialMinReady (the base share of the bort's guns that must be charged, default 0.4).</summary>
    public static bool AiPartialFire = true;
    public static float AiPartialMinReady = 0.4f;
    const float AiPartialInterval = 1.25f, AiSectorHalfWidth = 0.5f;
    readonly Dictionary<(ShipRt, string), float> aiLastPartial = new();
    readonly HashSet<(ShipRt, string)> aiHooked = new();

    public static void LoadAiGunSettings(IniFile.Section? gs)
    {
        AiPartialFire = !(gs?.Get("AIPartialFire")?.Trim() is { } v && (v == "0" || v.Equals("off", StringComparison.OrdinalIgnoreCase)));
        if (float.TryParse(gs?.Get("AIPartialMinReady")?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m)) AiPartialMinReady = Math.Clamp(m, 0.05f, 1f);
        if (float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_AIPARTIALMIN"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var me)) AiPartialMinReady = Math.Clamp(me, 0.05f, 1f);
        if (System.Environment.GetEnvironmentVariable("SEADOGS_AIPARTIALFIRE") is { } ev) AiPartialFire = ev != "0";
    }

    /// <summary>Test hook SEADOGS_AIPARTIAL=fraction: the first time an AI ship is about to fire a bort, every loaded gun of it is set to that share of its reload (a partly charged bort).</summary>
    void AiTestHookCharge(ShipRt s, string bort)
    {
        if (!float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_AIPARTIAL"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fr)) return;
        if (!aiHooked.Add((s, bort))) return;
        SetTestCharge(GunsOf(s).Where(g => g.Bort == bort && g.Loaded && !g.Damaged && !g.Fired).ToList(), fr);
        GD.Print($"[guns] test hook: {s.Chr.Get("id")?.Value} {bort} set to {fr:0.00} charged");
    }

    /// <summary>
    /// Is a partial salvo of this AI ship's bort worth firing now (the bort is not fully charged, at least one charged gun reaches the aim point)? The decision of WHO shoots at
    /// WHOM stays with the script and the controller; this only chooses the moment among the charged guns, so a ship does not hold fire while a good shot passes:
    ///  * the charged share of the bort must reach a threshold, AIPartialMinReady (0.4) at rest, lowered when waiting costs more than a thin salvo:
    ///    the target leaves the firing sector before the bort would be charged (0.15, "leaving sector"), the range is short (0.25, "close range"), the enemy is nearly beaten
    ///    (hull under a quarter, 0.15, "finishing"), our own crew morale is low (0.25, "low morale");
    ///  * at least 2 guns unless the target is leaving or nearly beaten (no single balls at a target that stays), and a bort fires at most every 1.25 s.
    /// </summary>
    bool AiPartialWorthIt(ShipRt s, ShipRt tgt, string bort, Vector3 aim, float v0, float dist, float rel, out string reason)
    {
        reason = "";
        var guns = GunsOf(s).Where(g => g.Bort == bort && !g.Damaged).ToList();
        if (guns.Count == 0) return false;
        var chosen = PartialFireGuns(s, bort, aim, v0, true);                                // the charged guns that really reach the aim point (the same test the shot uses)
        if (chosen.Count == 0) return false;
        if (aiLastPartial.TryGetValue((s, bort), out var last) && clock - last < AiPartialInterval) return false;
        float share = PartialFireCount(s, bort) / (float)guns.Count;
        // time until the target leaves the sector (rate of the bearing against the ship's heading) against the time until the bort is fully charged
        float vsx = MathF.Sin(s.Ay) * s.Speed * KnotsToMs, vsz = MathF.Cos(s.Ay) * s.Speed * KnotsToMs;
        float vtx = MathF.Sin(tgt.Ay) * tgt.Speed * KnotsToMs, vtz = MathF.Cos(tgt.Ay) * tgt.Speed * KnotsToMs;
        float dx = tgt.X - s.X, dz = tgt.Z - s.Z, d2 = Math.Max(1f, dx * dx + dz * dz);
        float bearingRate = (dz * (vtx - vsx) - dx * (vtz - vsz)) / d2;                      // d/dt atan2(dx, dz)
        float relRate = bearingRate - s.TurnRate;
        float dev = MathF.Abs(rel) - MathF.PI / 2, devRate = MathF.Sign(rel) * relRate;     // distance from the beam line and its change
        float tExit = MathF.Abs(devRate) < 1e-4f ? float.MaxValue : ((devRate > 0f ? AiSectorHalfWidth - dev : AiSectorHalfWidth + dev) / MathF.Abs(devRate));
        float tFull = guns.Where(g => g.Loaded && g.Recharging).Select(g => g.Time).DefaultIfEmpty(0f).Max();
        bool leaving = tExit + 1f < tFull;                                                    // waiting for the full charge would cost the shot (at least a second of margin)
        float th = AiPartialMinReady;
        reason = $"charged {share:0.00} >= {th:0.00}";
        if (leaving && th > 0.15f) { th = 0.15f; reason = $"leaving sector in {tExit:0.0} s, bort full in {tFull:0.0} s"; }
        bool beaten = TargetWeak(tgt);
        if (beaten && th > 0.15f) { th = 0.15f; reason = "finishing a weak enemy"; }
        if (dist < 120f && th > 0.25f) { th = 0.25f; reason = $"close range {dist:0} m"; }
        if (F(s.Chr.Find("Ship", false), "Crew.Morale", 100f) < 40f && th > 0.25f) { th = 0.25f; reason = "low morale, returning fire"; }
        if (share < th) return false;
        if (chosen.Count < 2 && !leaving && !beaten) return false;
        return true;
    }

    /// <summary>The enemy hull is under a quarter of the value it was first seen with.</summary>
    bool TargetWeak(ShipRt t)
    {
        var sh = t.Chr.Find("Ship", false);
        if (sh == null) return false;
        float hp = F(sh, "HP");
        if (t.MaxHp <= 0f) t.MaxHp = Math.Max(hp, 1f);
        return hp < t.MaxHp * 0.25f;
    }

    void TickCombat(float dt)
    {
        clock += dt;
        // delayed cannons of a broadside
        for (int i = queued.Count - 1; i >= 0; i--)
            if (clock >= queued[i].at)
            {
                var q = queued[i]; queued.RemoveAt(i);
                if (!ships.Contains(q.ship)) continue;
                Launch(q.ship, q.local, q.dir, q.elev);
                if (queuedGun.Remove((q.ship, q.local), out var gun)) { gun.Fired = false; gun.Loaded = false; Recharge(q.ship, gun); }      // AICannon::RealFire: empty, then Recharge
            }
        // AI ships shoot at their target when it is abeam and in range
        foreach (var s in ships)
        {
            if (s.IsPlayer || s.Task != 1 || s.TaskTarget == null) continue;
            var tgt = ships.FirstOrDefault(o => ReferenceEquals(o.Chr, s.TaskTarget));
            if (tgt == null || ModUnseen(s, tgt)) continue;                                           // a mod hides the target (lights out at night): no shooting at what is not seen
            var ssh = s.Chr.Find("Ship", false);
            float range = MaxFireDistance(s.Cannons.Count > 0 ? s.Cannons.Average(c => c.pos.Y) : 3f, F(ssh, "Cannons.SpeedV0", 50f), F(ssh, "Cannons.FireAngMax", 0.6f));
            float d = Dist(s, tgt);
            if (d > range * 0.95f) continue;
            float rel = MathF.Atan2(tgt.X - s.X, tgt.Z - s.Z) - s.Ay;
            while (rel > MathF.PI) rel -= MathF.Tau;
            while (rel < -MathF.PI) rel += MathF.Tau;
            if (MathF.Abs(MathF.Abs(rel) - MathF.PI / 2) >= 0.5f) continue;
            string bort = rel > 0 ? "cannonr" : "cannonl";
            AiTestHookCharge(s, bort);
            bool full = BortCharged(s, bort);
            if (!full && !(AiPartialFire && PartialFireCount(s, bort) >= 1)) continue;
            // AIShipCannonController::Fire(AIShip*): aim height from the script (CANNON_GET_FIRE_HEIGHT), the target led by its speed over the flight
            // and the fire delay (CANNON_GET_FIRE_TIME)
            float h = Conv.ToFloat(it.FireEvent("CannGFHeight", new List<V> { V.A(s.Chr), V.A(tgt.Chr) }));
            float ft = Conv.ToFloat(it.FireEvent("CannGFTime", new List<V> { V.A(s.Chr) }));
            float v0 = Math.Max(10f, F(s.Chr.Find("Ship", false), "Cannons.SpeedV0", 50f));
            float lead = tgt.Speed * (1853f / 3600f) * (d / (v0 * BallSpeedMultiply()) + ft);         // knots -> m/s; the ball flies SpeedMultiply x faster
            var aim = new Vector3(tgt.X + MathF.Sin(tgt.Ay) * lead, h, tgt.Z + MathF.Cos(tgt.Ay) * lead);
            if (full) { FireBort(s, bort, aim); continue; }                                           // the whole bort is charged: the original salvo, unchanged
            if (!AiPartialWorthIt(s, tgt, bort, aim, v0, d, rel, out var reason)) continue;
            aiLastPartial[(s, bort)] = clock;
            FireBort(s, bort, aim, true, reason);
        }
        TickNotEnoughBalls();
        // flight: AIBalls::Execute advances the ball time by dt x AIBalls.SpeedMultiply (AIBalls.c: 3), the trajectory is the real one
        float bdt = dt * BallSpeedMultiply();
        for (int i = balls.Count - 1; i >= 0; i--)
        {
            var b = balls[i];
            b.Life += bdt;
            var from = b.P;
            b.V.Y -= G * bdt;
            b.P += b.V * bdt;
            b.Node.Position = new Vector3(b.P.X, b.P.Y, -b.P.Z);
            bool done = false;
            foreach (var o in ships) if (o.Index != b.Owner && !o.Dying && InsideRigging(o, b.P)) RiggingPass(o, b, from);      // masts and sails it touches (SeaSails.cs)
            // ships
            foreach (var o in ships)
            {
                if (o.Index == b.Owner || o.Dying || !InsideShip(o, b.P)) continue;
                SetBallType(b);
                GD.Print($"[sea] hit on {o.Chr.Get("id")?.Value} (HP {F(o.Chr.Find("Ship", false), "HP"):0})");
                var (fpi, fpd) = NearestFirePlace(o, b.P);                                    // the script sets the ship on fire when the place is near (< 4 m)
                it.FireEvent("Shp_HullHit", new List<V> { V.A(o.Chr), V.Int(b.Owner), V.Int(o.Index), V.Float(b.P.X), V.Float(b.P.Y), V.Float(b.P.Z), V.Int(fpi), V.Float(fpd) });
                Fx.HullHit(b.P, b.V);
                done = true; break;
            }
            // AIFort::Cannon_Trace: a ball that flies through the model of a fort hits it (BALL_FORT_HIT) and leaves a mark (blots)
            if (!done && blotSets.Count > 0 && BlotsTrace(new Vector3(from.X, from.Y, -from.Z), new Vector3(b.P.X, b.P.Y, -b.P.Z), out var bh, out var bd, out var bset, out var bn) && bset != null)
            {
                SetBallType(b);
                b.P = new Vector3(bh.X, bh.Y, -bh.Z);
                BlotAdd(bset, bh, bd, bn);
                it.FireEvent("Ball_FortHit", new List<V> { V.Int(b.Owner), V.Float(b.P.X), V.Float(b.P.Y), V.Float(b.P.Z) });
                done = true;
            }
            if (!done && island != null && b.P.Y < LandHeight(b.P.X, b.P.Z) && b.P.Y > -5f)
            {
                SetBallType(b);
                Fx.Dust(b.P);
                if (NearFort(b.P.X, b.P.Z)) it.FireEvent("Ball_FortHit", new List<V> { V.Int(b.Owner), V.Float(b.P.X), V.Float(b.P.Y), V.Float(b.P.Z) });
                else it.FireEvent("Ball_IslandHit", new List<V> { V.Int(b.Owner), V.Float(b.P.X), V.Float(b.P.Y), V.Float(b.P.Z) });
                done = true;
            }
            if (!done && b.P.Y < 0f)
            {
                SetBallType(b);
                GD.Print($"[sea] ball splash at ({b.P.X:0},{b.P.Z:0}) after {b.Life:0.0} s");
                it.FireEvent("Ball_WaterHit", new List<V> { V.Int(b.Owner), V.Float(b.P.X), V.Float(0f), V.Float(b.P.Z) });
                Fx.Splash(b.P);
                done = true;
            }
            if (done || b.Life > 20f) { b.Node.QueueFree(); balls.RemoveAt(i); }
        }
    }

    void SetBallType(Ball b)
    {
        if (it.Globals.TryGetValue("AIBalls", out var g) && g.Val.Attr is { } a) a.GetOrCreate("CurrentBallType").Value = b.Type.ToString();
    }

    /// <summary>The volume of masts and sails above the deck (a coarse test before the exact mast / sail checks).</summary>
    static bool InsideRigging(ShipRt s, Vector3 p)
    {
        float dx = p.X - s.X, dz = p.Z - s.Z;
        float sn = MathF.Sin(s.Ay), cs = MathF.Cos(s.Ay);
        float fwd = dx * sn + dz * cs, side = dx * cs - dz * sn;
        return MathF.Abs(fwd) < s.Length * 0.6f && MathF.Abs(side) < Math.Max(6f, s.Length * 0.3f) && p.Y > 2f && p.Y < s.Height * 1.9f;
    }

    /// <summary>A box around the hull: length x 0.2 length wide x ship height.</summary>
    static bool InsideShip(ShipRt s, Vector3 p)
    {
        float dx = p.X - s.X, dz = p.Z - s.Z;
        float sn = MathF.Sin(s.Ay), cs = MathF.Cos(s.Ay);
        float fwd = dx * sn + dz * cs, side = dx * cs - dz * sn;
        return MathF.Abs(fwd) < s.Length * 0.46f && MathF.Abs(side) < Math.Max(3f, s.Length * 0.11f) && p.Y > -2f && p.Y < Math.Max(6f, s.Height * 0.5f);
    }
}
