using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma's body and suspension repaired as Fleetari's shop leaves them (SatsumaRepairPlan): every dented
    // panel on the car gets a copy of the game's own undamaged mesh, and every bent suspension corner is set
    // straight. The fitted parts' wear and damage are SatsumaUpkeep.Repair's.
    //
    // A panel's mesh is what MSC's save writes (ES2Auto, meshsave.txt), so the copy is kept through the next save.
    // Its Deformable picks the new mesh up as its own by itself (it reloads when the filter's mesh changes), and its
    // collider is given the new mesh too, as Deformable does when it dents one.
    //
    // The body's Deformables sit on the car's root and only point at its panels (a fitted panel's sits on the panel):
    // a panel counts as on the car only while its own object is under it, so one that fell off is left as it is.
    public class SatsumaRepair
    {
        readonly Action<string> log;

        // Every undamaged mesh a panel was matched to, held so an unused-asset sweep (Resources.UnloadUnusedAssets,
        // which other mods call) can't take it away before the repair needs it.
        static readonly HashSet<Mesh> kept = new HashSet<Mesh>();

        public SatsumaRepair(Action<string> log) { this.log = log; }

        // The dented panels the last Panels found no undamaged mesh for, left as they are.
        public int Unmatched { get; private set; }

        // The panels the last Panels put back so far (all of them, unless it was stopped by an error).
        public int Swapped { get; private set; }

        // The panels put back (0: nothing was dented, or nothing could be), logged by name. check: only logs what it
        // would do, and the candidates it found.
        public int Panels(Transform car, bool check = false)
        {
            Unmatched = 0;
            Swapped = 0;
            if (car == null) return 0;
            int done = 0;
            Dictionary<int, List<Mesh>> byCount = null;
            foreach (var d in car.GetComponentsInChildren<Deformable>())
            {
                var filter = d.meshFilter != null ? d.meshFilter : d.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (!filter.transform.IsChildOf(car))
                {
                    if (check) log($"satsuma repair check: {filter.name} isn't on the car, left as it is");
                    continue;
                }
                var mesh = filter.sharedMesh;
                if (!check && SatsumaRepairPlan.IsAsset(mesh.name)) continue;  // still the game's own, never dented
                if (byCount == null) byCount = AssetMeshes();
                var current = Flat(mesh.vertices);
                int triangles = mesh.triangles.Length / 3;
                var candidates = new List<SatsumaRepairPlan.Candidate>();
                var meshes = new List<Mesh>();
                List<Mesh> same;
                if (byCount.TryGetValue(mesh.vertexCount, out same))
                    foreach (var m in same)
                    {
                        if (m == mesh || m.subMeshCount != mesh.subMeshCount) continue;
                        candidates.Add(new SatsumaRepairPlan.Candidate { Name = m.name, Triangles = m.triangles.Length / 3, Vertices = Flat(m.vertices) });
                        meshes.Add(m);
                    }
                string panel = filter.name;  // the body's Deformables sit on the car itself, each with its panel's filter
                SatsumaRepairPlan.Gap gap;
                int best = SatsumaRepairPlan.Nearest(current, triangles, candidates, out gap);
                if (best >= 0) kept.Add(meshes[best]);
                if (check)
                {
                    log($"satsuma repair check: {ModelSender.PathBelow(car, filter.transform)} (Deformable on {ModelSender.PathBelow(car, d.transform)}, collider follows {d.DeformMeshCollider}{ColliderNote(d, filter)})" +
                        $" mesh '{mesh.name}' {mesh.vertexCount} vertices {triangles} triangles, {candidates.Count} candidates" +
                        (best >= 0 ? $", nearest '{candidates[best].Name}' mean {gap.Mean:0.####} max {gap.Max:0.####} moved {gap.Moved}" : ", none near"));
                    foreach (var c in candidates)
                    {
                        var g = SatsumaRepairPlan.Distance(current, c.Vertices);
                        if (g != null) log($"satsuma repair check:   '{c.Name}' triangles {c.Triangles} mean {g.Value.Mean:0.####} max {g.Value.Max:0.####}");
                    }
                    continue;
                }
                if (best < 0) { log(SatsumaRepairPlan.NoPristineLine(panel, mesh.vertexCount)); Unmatched++; continue; }
                if (SatsumaRepairPlan.Undamaged(gap)) continue;  // not dented
                Swap(d, filter, meshes[best]);
                Swapped++;
                log(SatsumaRepairPlan.PanelLine(panel, meshes[best].name, gap));
                done++;
            }
            return done;
        }

        static string ColliderNote(Deformable d, MeshFilter filter)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in d.GetComponents<MeshCollider>()) sb.Append($", its collider has '{(c.sharedMesh != null ? c.sharedMesh.name : "null")}'{(c.sharedMesh == filter.sharedMesh ? " (the panel's)" : "")}");
            if (filter.gameObject != d.gameObject)
                foreach (var c in filter.GetComponents<MeshCollider>()) sb.Append($", the panel's collider has '{(c.sharedMesh != null ? c.sharedMesh.name : "null")}'{(c.sharedMesh == filter.sharedMesh ? " (the panel's)" : "")}");
            return sb.ToString();
        }

        // The panel's mesh as a copy of pristine, its collider's too; the dented one is left to Unity's next
        // unused-asset sweep (something else may still hold it).
        static void Swap(Deformable d, MeshFilter filter, Mesh pristine)
        {
            var old = filter.sharedMesh;
            var fresh = UnityEngine.Object.Instantiate(pristine);
            fresh.name = pristine.name + " Instance";  // not taken for the game's own the next time (SatsumaRepairPlan.IsAsset)
            filter.mesh = fresh;
            foreach (var collider in Colliders(d, filter))
            {
                if (collider.sharedMesh != old) continue;  // another panel's (two Deformables on the car, one collider each)
                collider.sharedMesh = null;  // as Deformable does: the collider takes a changed mesh only like this
                collider.sharedMesh = fresh;
            }
        }

        // The colliders that may hold a panel's mesh: on the Deformable's object and on the panel's.
        static IEnumerable<MeshCollider> Colliders(Deformable d, MeshFilter filter)
        {
            foreach (var c in d.GetComponents<MeshCollider>()) yield return c;
            if (filter.gameObject != d.gameObject)
                foreach (var c in filter.GetComponents<MeshCollider>()) yield return c;
        }

        // The game's own meshes by vertex count, ones MSC made at runtime left out.
        static Dictionary<int, List<Mesh>> AssetMeshes()
        {
            var byCount = new Dictionary<int, List<Mesh>>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Mesh>())
            {
                if (m == null || !SatsumaRepairPlan.IsAsset(m.name)) continue;
                List<Mesh> list;
                if (!byCount.TryGetValue(m.vertexCount, out list)) byCount[m.vertexCount] = list = new List<Mesh>();
                list.Add(m);
            }
            return byCount;
        }

        static float[] Flat(Vector3[] v)
        {
            var f = new float[v.Length * 3];
            for (int i = 0; i < v.Length; i++)
            {
                f[i * 3] = v[i].x;
                f[i * 3 + 1] = v[i].y;
                f[i * 3 + 2] = v[i].z;
            }
            return f;
        }

        // The suspension corners set straight, as Fleetari's SuspensionRepair does (each SuspDamage Calculations FSM's
        // Corner object's local rotation to zero); the corners that were bent.
        public int Suspension(Transform car)
        {
            int done = 0;
            foreach (var corner in Corners(car))
            {
                var e = corner.Value.localEulerAngles;
                var was = new Vec3(e.x, e.y, e.z);
                if (!SatsumaRepairPlan.Bent(was)) continue;
                corner.Value.localEulerAngles = Vector3.zero;
                log(SatsumaRepairPlan.CornerLine(corner.Key, was));
                done++;
            }
            return done;
        }

        // Each corner's name (FL, FR, RL, RR) with the object MSC bends.
        static IEnumerable<KeyValuePair<string, Transform>> Corners(Transform car)
        {
            var t = car == null ? null : car.Find(SatsumaRepairPlan.SuspensionPath);
            if (t == null) yield break;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
            {
                if (Array.IndexOf(SatsumaRepairPlan.Corners, f.FsmName) < 0) continue;
                var corner = f.FsmVariables.FindFsmGameObject("Corner");
                if (corner != null && corner.Value != null) yield return new KeyValuePair<string, Transform>(f.FsmName, corner.Value.transform);
            }
        }

        // Spike command "satsuma dent": dents the panels named (all on the car when none is), as a save loads a dented
        // one (a dented copy put on the panel, so its Deformable takes it as its own), and with no panel named bends
        // the FL corner too, for testing the repair.
        public void Dent(Transform car, string words)
        {
            if (car == null) { log("satsuma dent: no Satsuma"); return; }
            int dented = 0;
            foreach (var d in car.GetComponentsInChildren<Deformable>())
            {
                var filter = d.meshFilter != null ? d.meshFilter : d.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null || !filter.transform.IsChildOf(car)) continue;
                if (words.Length > 0 && filter.name.IndexOf(words, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var old = filter.sharedMesh;
                var copy = UnityEngine.Object.Instantiate(filter.sharedMesh);
                copy.name = "";  // as ES2 loads it
                var v = copy.vertices;
                var centre = copy.bounds.center;
                float radius = copy.bounds.extents.magnitude * 0.5f;
                for (int i = 0; i < v.Length; i++)
                {
                    float r = (v[i] - centre).magnitude;
                    if (r < radius) v[i] += (centre - v[i]).normalized * 0.05f * (1f - r / radius) + Vector3.down * 0.03f * (1f - r / radius);
                }
                copy.vertices = v;
                copy.RecalculateBounds();
                filter.mesh = copy;
                foreach (var collider in Colliders(d, filter))
                {
                    if (collider.sharedMesh != old) continue;
                    collider.sharedMesh = null;
                    collider.sharedMesh = copy;
                }
                log($"satsuma dent: {filter.name} dented");
                dented++;
            }
            foreach (var corner in Corners(car))
            {
                if (words.Length > 0 || corner.Key != "FL") continue;
                corner.Value.localEulerAngles = new Vector3(0f, 4f, -3f);
                log("satsuma dent: FL suspension bent");
            }
            log($"satsuma dent: {dented} panels dented");
        }
    }
}
