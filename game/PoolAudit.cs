using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Audit of the night light pools (SEADOGS_POOLAUDIT=1): every pool is registered with its REAL source (a lights.ini light of a locator group of the location, or the glass pane of a window)
/// and, once the location is up, probed with rays against the static colliders: the number of wall back faces inside its radius (surfaces turned away from the lamp, which the pool shader
/// leaves dark: the far side of a wall / gate) and of surfaces behind a wall that face the lamp (hidden by the screen-space line-of-sight test of the shader).
/// Writes "[poolaudit]" lines; tools/pool_audit.py asserts that no pool has an unknown origin.
/// </summary>
public static class PoolAudit
{
    static readonly bool On = System.Environment.GetEnvironmentVariable("SEADOGS_POOLAUDIT") != null;
    sealed class Entry { public string Kind = "", Origin = ""; public Vector3 Pos; public float Radius; }
    sealed class State { public readonly List<Entry> Entries = new(); public int Frames; public bool Done; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();

    public static void Register(LocationView loc, string kind, string origin, Vector3 pos, float radius)
    {
        if (!On) return;
        states.GetOrCreateValue(loc).Entries.Add(new Entry { Kind = kind, Origin = origin, Pos = pos, Radius = radius });
    }

    public static void Tick(LocationView loc)
    {
        if (!On || !states.TryGetValue(loc, out var st) || st.Done || st.Entries.Count == 0) return;
        if (++st.Frames < 120) return;
        st.Done = true;
        var space = loc.GetWorld3D()?.DirectSpaceState;
        if (space == null) return;
        string id = loc.Ent.Root.Get("id")?.Value ?? "?";
        int unknown = 0;
        foreach (var e in st.Entries)
        {
            int back = 0, blocked = 0, dirs = 96;
            for (int i = 0; i < dirs; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / dirs, r = MathF.Sqrt(Math.Max(0f, 1f - y * y)), a = i * 2.39996323f;
                var d = new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
                var q = PhysicsRayQueryParameters3D.Create(e.Pos, e.Pos + d * e.Radius, 1u);
                var h1 = space.IntersectRay(q);
                if (h1.Count == 0) continue;
                var p1 = h1["position"].AsVector3();
                var q2 = PhysicsRayQueryParameters3D.Create(p1 + d * 0.03f, e.Pos + d * e.Radius, 1u);
                var h2 = space.IntersectRay(q2);
                if (h2.Count == 0) continue;
                var n2 = h2["normal"].AsVector3();
                if (n2.Dot(d) > 0.2f) back++;                 // the far side of the wall: turned away from the lamp -> dark by the facing test
                else if (n2.Dot(-d) > 0.2f) blocked++;        // a surface behind the wall that faces the lamp -> hidden by the line-of-sight test
            }
            bool known = e.Origin.Length > 0 && !e.Origin.StartsWith("?");
            if (!known) unknown++;
            GD.Print(FormattableString.Invariant($"[poolaudit] {id} {e.Kind} origin='{e.Origin}' at {e.Pos.X:0.0},{e.Pos.Y:0.0},{e.Pos.Z:0.0} r={e.Radius:0.0} backfaces={back} behindwall={blocked}"));
        }
        GD.Print($"[poolaudit] {id} summary pools={st.Entries.Count} unknown_origin={unknown}");
    }
}
