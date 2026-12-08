using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // MSC's Teimo as one of MSC's own models for Skyrim (ModelSender, by name, like the death
    // overlay): the shopkeeper behind his counter, his skinned mesh baked in the pose he stands in
    // (or a frame of one of his own clips, PoseClip) and his plain meshes as they are,
    // relative to his root with his feet at 0. Read from the running game, nothing shipped. Skyrim
    // hangs it on its Teimo at the stall in Riverwood (skse/src/teimo/Teimo.cpp).
    public static class TeimoModel
    {
        public const string Name = "PerkeleRim.Teimo";

        // The clip and the time in it his pose is baked from; empty bakes him as he stands now. Set by
        // the spike's "teimo pose <clip> <seconds>".
        public static string PoseClip = "";
        public static float PoseTime;
        // The model's key for ModelSender: a new pose is a new model.
        public static string Key => Name + "/" + PoseClip + "/" + PoseTime;
        const float RetryEvery = 5f;  // seconds between looks while MSC has no Teimo to draw
        static float nextTry;
        static string failed;  // the last failure logged, so each is logged once

        // Every SkinnedMeshRenderer below an object named like Teimo, grouped by the highest such
        // object: one group per Teimo MSC has (the shop's, others it may keep elsewhere).
        static Dictionary<Transform, List<Renderer>> Groups()
        {
            var groups = new Dictionary<Transform, List<Renderer>>();
            foreach (var r in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (r == null || r.gameObject == null) continue;
                Transform top = null;
                for (var t = r.transform; t != null; t = t.parent)
                    if (t.name.IndexOf("teimo", StringComparison.OrdinalIgnoreCase) >= 0) top = t;
                if (top == null) continue;
                List<Renderer> list;
                if (!groups.TryGetValue(top, out list)) groups[top] = list = new List<Renderer>();
                list.Add(r);
            }
            return groups;
        }

        // The shop's Teimo, STORE/TeimoInShop (MSC also has TeimoInBike, him riding home, and the
        // COPS' CopTeimo1..3): standing behind his counter.
        public const string ShopTeimo = "TeimoInShop";

        public static Transform Find()
        {
            foreach (var g in Groups())
                if (g.Key.name == ShopTeimo) return g.Key;
            return null;
        }

        // Active from t up to his root: the root itself may be off (his shop closed, him out on his
        // bicycle), and he's still read then.
        static bool ActiveBelow(Transform root, Transform t)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        // His bicycle stands next to him in the shop: left out.
        static bool Drawn(Transform root, Transform t)
        {
            for (; t != null && t != root; t = t.parent)
                if (t.name.IndexOf("bicycle", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return true;
        }

        // ModelSender's read, in steps (ModelSender.IdForRead): nothing while MSC has no Teimo loaded,
        // else what it is doing after each bit of work and the model last. Every mesh of him is baked
        // in the first step, so all of him is in one pose; the steps after only read them.
        public static IEnumerable Read(ModelSender sender, Action<string> log)
        {
            // ModelSender asks again every frame until this gives a model: look only now and then.
            if (Time.realtimeSinceStartup < nextTry) yield break;
            nextTry = Time.realtimeSinceStartup + RetryEvery;
            var root = Find();
            if (root == null)
            {
                Fail("no Teimo in MSC's scene yet", log);
                yield break;
            }
            Pose(root, log);
            string path = Path(root);
            var model = new ModelData { Name = Name };
            var materials = new ModelSender.Materials();
            var baked = new List<Mesh>();
            var parts = new List<Part>();
            var nodes = new List<Transform>();  // his bones that carry a piece of him, in node order
            float low = float.MaxValue;         // his lowest vertex, Skyrim z relative to his root
            var poses = new Dictionary<Transform, Matrix4x4>();  // each bone's frame as the meshes were baked
            var turns = new Dictionary<Transform, Quat>();      // and its rotation, Skyrim's way
            TeimoMoves.Rig rig = null;          // and a copy of his skeleton then
            bool done = false;
            try
            {
                var skeleton = new HashSet<Transform>();
                foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r != null && r.bones != null)
                        foreach (var b in r.bones) if (b != null) skeleton.Add(b);
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled || !ActiveBelow(root, r.transform) || !Drawn(root, r.transform)) continue;
                    var skinned = r as SkinnedMeshRenderer;
                    Mesh mesh;
                    Matrix4x4 m = ModelSender.RelativeTo(root, r.transform);
                    string name = ModelSender.PathBelow(root, r.transform);
                    if (skinned != null)
                    {
                        if (skinned.sharedMesh == null) continue;
                        mesh = new Mesh();
                        skinned.BakeMesh(mesh);  // the renderer's own space, its scale applied
                        baked.Add(mesh);
                        var s = r.transform.lossyScale;
                        m = m * Matrix4x4.Scale(new Vector3(1f / s.x, 1f / s.y, 1f / s.z));
                        low = Mathf.Min(low, Lowest(mesh, m));
                        // A rigid piece per bone, each moved by its bone (TeimoMoves), or the whole mesh
                        // under his root when it has no bones to go by.
                        var pieces = Pieces(skinned, mesh, nodes, baked, log);
                        foreach (var piece in pieces)
                            parts.Add(new Part { Renderer = r, Mesh = piece.Value, M = m, Name = name + "|" + (piece.Key != null ? piece.Key.name : "root"), Node = piece.Key });
                        if (pieces.Count == 0) parts.Add(new Part { Renderer = r, Mesh = mesh, M = m, Name = name });
                        continue;
                    }
                    if (!(r is MeshRenderer)) continue;
                    var filter = r.GetComponent<MeshFilter>();
                    mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh == null) continue;
                    // On a bone (his glasses and cap on his head): moved with it.
                    Transform bone = null;
                    for (var t = r.transform.parent; t != null && t != root && bone == null; t = t.parent)
                        if (skeleton.Contains(t)) bone = t;
                    if (bone != null && !nodes.Contains(bone) && nodes.Count < Wire.TeimoBoneMax) nodes.Add(bone);
                    if (bone != null && !nodes.Contains(bone)) bone = null;
                    low = Mathf.Min(low, Lowest(mesh, m));
                    parts.Add(new Part { Renderer = r, Mesh = mesh, M = m, Name = name, Node = bone });
                }
                // His bones as they stood for the bake: the steps after are later frames, and he may move.
                foreach (var bone in nodes)
                {
                    poses[bone] = BonePose(root, bone);
                    turns[bone] = BoneRotation(root, bone);
                }
                rig = TeimoMoves.Rig.Build(root, nodes, log);
                yield return "baking Teimo";
                if (low == float.MaxValue) low = 0f;
                // Each node at the bone's pose in his skeleton's copy (as baked, his neck and head straightened:
                // TeimoMoves.Rig), his feet raised to 0. Its piece stays where it was baked on the bone.
                for (int i = 0; i < nodes.Count; i++)
                {
                    var bone = nodes[i];
                    var copy = rig.Bones[i];
                    var pose = copy != null ? BonePose(rig.Root, copy) : poses[bone];
                    var at = Coords.UnityToSkyrim(Unity(pose.GetColumn(3)));
                    var q = copy != null ? BoneRotation(rig.Root, copy) : turns[bone];
                    model.Nodes.Add(new ModelNodeData { Name = RigidSkin.NodeName(ModelSender.PathBelow(root, bone)), Translation = new[] { at.x, at.y, at.z - low }, Rotation = new[] { q.x, q.y, q.z, q.w } });
                }
                foreach (var part in parts)
                {
                    // A part of him gone meanwhile (MSC unloading him): no Teimo rather than part of
                    // one, read whole at the next try.
                    if (part.Renderer == null) yield break;
                    int node = part.Node != null ? nodes.IndexOf(part.Node) : -1;
                    var m = node >= 0 ? poses[part.Node].inverse * part.M : part.M;
                    int before = model.Meshes.Count;
                    foreach (var step in sender.AddMesh(model, materials, part.Renderer, part.Mesh, m, part.Name, node, null)) yield return step;
                    if (materials.Cut) yield break;
                    if (node < 0)  // under his root: raised as the nodes are
                        for (int i = before; i < model.Meshes.Count; i++)
                            for (int k = 2; k < model.Meshes[i].Positions.Length; k += 3) model.Meshes[i].Positions[k] -= low;
                }
                done = true;
            }
            finally
            {
                foreach (var mesh in baked) UnityEngine.Object.Destroy(mesh);
                if (!done && rig != null && rig.Root != null) UnityEngine.Object.Destroy(rig.Root.parent.gameObject);
            }
            if (model.Meshes.Count == 0)
            {
                if (rig != null && rig.Root != null) UnityEngine.Object.Destroy(rig.Root.parent.gameObject);
                Fail("nothing to draw on " + path, log);
                yield break;
            }
            failed = null;
            Lift = -low;
            if (Rig != null && Rig.Root != null) UnityEngine.Object.Destroy(Rig.Root.parent.gameObject);  // his last pose's copy
            Rig = rig;
            log($"teimo: {path} baked ({PoseName()}): {model.Meshes.Count} meshes, {model.VertexCount} vertices, " +
                $"{model.Textures.Count} textures, {nodes.Count} bones, feet {-low:0.0} units below his root, raised to 0");
            yield return model;
        }

        // The last model read: its feet's lift (Skyrim units, added to every node's z) and the copy of his
        // skeleton TeimoMoves plays his clips on, its bones in the model's node order.
        public static float Lift;
        public static TeimoMoves.Rig Rig;

        // A bone's frame in his root's (Unity space, no scale), as VehicleModel poses a vehicle's objects.
        internal static Matrix4x4 BonePose(Transform root, Transform bone) =>
            Matrix4x4.TRS(ModelSender.RelativeTo(root, bone).GetColumn(3), Quaternion.Inverse(root.rotation) * bone.rotation, Vector3.one);

        internal static Quat BoneRotation(Transform root, Transform bone)
        {
            var r = Quaternion.Inverse(root.rotation) * bone.rotation;
            return Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w));
        }

        internal static Vec3 Unity(Vector4 v) => new Vec3(v.x, v.y, v.z);

        // The pieces of a baked skinned mesh, one per bone that weighs most on some of its triangles
        // (RigidSkin), each a mesh of the baked vertices with only that bone's triangles; the bones join
        // nodes (up to Wire.TeimoBoneMax; a bone past it hands its triangles to its nearest ancestor that
        // is a node, or to his root (a null key): drawn, only stiffer).
        static List<KeyValuePair<Transform, Mesh>> Pieces(SkinnedMeshRenderer r, Mesh mesh, List<Transform> nodes, List<Mesh> baked, Action<string> log)
        {
            var result = new List<KeyValuePair<Transform, Mesh>>();
            var bones = r.bones;
            var weights = r.sharedMesh.boneWeights;
            if (bones == null || bones.Length == 0 || weights == null || weights.Length != mesh.vertexCount) return result;
            var index = new int[weights.Length * 4];
            var weight = new float[weights.Length * 4];
            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                index[v * 4] = w.boneIndex0; index[v * 4 + 1] = w.boneIndex1; index[v * 4 + 2] = w.boneIndex2; index[v * 4 + 3] = w.boneIndex3;
                weight[v * 4] = w.weight0; weight[v * 4 + 1] = w.weight1; weight[v * 4 + 2] = w.weight2; weight[v * 4 + 3] = w.weight3;
            }
            var boneIndex = new Dictionary<Transform, int>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null) boneIndex[bones[i]] = i;
            var parents = new int[bones.Length];  // each bone's nearest bone above it the mesh is bound to
            for (int i = 0; i < bones.Length; i++)
            {
                parents[i] = -1;
                for (var t = bones[i] != null ? bones[i].parent : null; t != null; t = t.parent)
                {
                    int p;
                    if (boneIndex.TryGetValue(t, out p)) { parents[i] = p; break; }
                }
            }
            var perBone = new Dictionary<int, List<int>[]>();
            int seams = 0, lost = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var triangles = mesh.GetTriangles(sub);
                var owners = RigidSkin.TrianglePieces(triangles, index, weight, bones.Length, parents);
                for (int t = 0; t < owners.Length; t++)
                {
                    bool placed = false;
                    foreach (int b in owners[t])
                    {
                        if (bones[b] == null) continue;
                        List<int>[] lists;
                        if (!perBone.TryGetValue(b, out lists))
                        {
                            lists = new List<int>[mesh.subMeshCount];
                            for (int k = 0; k < lists.Length; k++) lists[k] = new List<int>();
                            perBone[b] = lists;
                        }
                        lists[sub].Add(triangles[t * 3]);
                        lists[sub].Add(triangles[t * 3 + 1]);
                        lists[sub].Add(triangles[t * 3 + 2]);
                        if (placed) seams++;
                        placed = true;
                    }
                    if (!placed) lost++;
                }
            }
            if (lost > 0 || seams > 0)
                log($"teimo: {r.name} cut in pieces: {seams} seam triangles in a second piece, {lost} with no bone left out");
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            foreach (var entry in perBone)
            {
                var bone = bones[entry.Key];
                if (!nodes.Contains(bone))
                {
                    if (nodes.Count < Wire.TeimoBoneMax) nodes.Add(bone);
                    else
                    {
                        var kept = bone.parent;
                        while (kept != null && !nodes.Contains(kept)) kept = kept.parent;
                        log($"teimo: more than {Wire.TeimoBoneMax} bones: {bone.name}'s piece goes with {(kept != null ? kept.name : "his root")}");
                        bone = kept;
                    }
                }
                var piece = new Mesh { vertices = vertices, normals = normals, uv = uv, subMeshCount = mesh.subMeshCount };
                for (int sub = 0; sub < mesh.subMeshCount; sub++) piece.SetTriangles(entry.Value[sub].ToArray(), sub);
                baked.Add(piece);
                result.Add(new KeyValuePair<Transform, Mesh>(bone, piece));
            }
            return result;
        }

        // A mesh's lowest vertex in his root's space, as Skyrim's z (units).
        static float Lowest(Mesh mesh, Matrix4x4 m)
        {
            float low = float.MaxValue;
            foreach (var v in mesh.vertices)
            {
                var p = m.MultiplyPoint3x4(v);
                low = Mathf.Min(low, Coords.UnityToSkyrim(new Vec3(p.x, p.y, p.z)).z);
            }
            return low;
        }

        // One mesh of him to read: baked or his own, where it sits on him.
        sealed class Part
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public Matrix4x4 M;
            public string Name;
            public Transform Node;  // the bone it moves with, null: his root
        }

        static void Fail(string why, Action<string> log)
        {
            if (why != failed) log("teimo: " + why + $", looking again every {RetryEvery:0} s");
            failed = why;
        }

        static string PoseName() => string.IsNullOrEmpty(PoseClip) ? "as he stands now" : $"{PoseClip} at {PoseTime:0.00} s";

        // Samples PoseClip on his Animation (legacy clips, as MSC's people have), so the bake doesn't
        // catch him mid-gesture or in his bind pose while his shop is out of sight.
        static void Pose(Transform root, Action<string> log)
        {
            if (string.IsNullOrEmpty(PoseClip)) return;
            foreach (var anim in root.GetComponentsInChildren<Animation>(true))
            {
                var state = anim[PoseClip];
                if (state == null) continue;
                // Sampled alone, then every state put back as it was: he carries on in his shop.
                var saved = new List<KeyValuePair<AnimationState, Vector3>>();  // enabled, time, weight
                foreach (AnimationState s in anim)
                {
                    saved.Add(new KeyValuePair<AnimationState, Vector3>(s, new Vector3(s.enabled ? 1f : 0f, s.time, s.weight)));
                    s.enabled = false;
                }
                state.enabled = true;
                state.weight = 1f;
                state.time = PoseTime;
                anim.Sample();
                foreach (var s in saved)
                {
                    s.Key.enabled = s.Value.x > 0f;
                    s.Key.time = s.Value.y;
                    s.Key.weight = s.Value.z;
                }
                return;
            }
            log($"teimo: no clip {PoseClip} on his Animation, baked as he stands");
        }

        static string Path(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // Spike "teimo": every Teimo MSC has, what he is made of, his animation clips and FSMs.
        public static void Dump(Action<string> log)
        {
            foreach (var g in Groups())
            {
                var root = g.Key;
                log($"teimo: {Path(root)} active {root.gameObject.activeInHierarchy}, {g.Value.Count} skinned renderers, " +
                    $"at {root.position} facing {root.forward} scale {root.lossyScale}");
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var parts = new StringBuilder();
                    foreach (var c in t.GetComponents<Component>())
                    {
                        if (c == null || c is Transform) continue;
                        parts.Append(' ').Append(c.GetType().Name);
                        var fsm = c as PlayMakerFSM;
                        if (fsm != null) parts.Append(":").Append(fsm.FsmName).Append("[").Append(fsm.ActiveStateName).Append("]");
                        var r = c as Renderer;
                        if (r != null) parts.Append(r.enabled ? "" : "(off)");
                    }
                    if (parts.Length == 0 && t.childCount > 0 && Depth(root, t) > 3) continue;  // bones
                    log($"teimo:   {ModelSender.PathBelow(root, t)}{(t.gameObject.activeSelf ? "" : " (inactive)")}{parts}");
                }
                foreach (var anim in root.GetComponentsInChildren<Animation>(true))
                {
                    var clips = new List<string>();
                    foreach (AnimationState s in anim) clips.Add($"{s.name} {s.length:0.0}s{(anim.IsPlaying(s.name) ? " playing" : "")}");
                    log($"teimo:   Animation on {ModelSender.PathBelow(root, anim.transform)}: {string.Join(", ", clips.ToArray())}");
                }
                foreach (var animator in root.GetComponentsInChildren<Animator>(true))
                    log($"teimo:   Animator on {ModelSender.PathBelow(root, animator.transform)}: controller {(animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "none")}");
            }
            var shop = Find();
            log("teimo: the shop's Teimo is " + (shop != null ? Path(shop) : "not there"));
        }

        static int Depth(Transform root, Transform t)
        {
            int d = 0;
            for (; t != null && t != root; t = t.parent) d++;
            return d;
        }
    }
}
