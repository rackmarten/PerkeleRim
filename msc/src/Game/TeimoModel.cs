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
    // around where he stands (StandFrame: his pelvis over the ground, his hips' front) with his
    // feet at 0, wherever in his shop MSC has him. Read from the running game, nothing shipped.
    // Skyrim hangs it on its Teimo at the stall in Riverwood (skse/src/teimo/Teimo.cpp).
    public static class TeimoModel
    {
        public const string Name = "PerkeleRim.Teimo";

        // The clip and the time in it his pose is baked from; empty bakes him as he stands now. Set by
        // the spike's "teimo pose <clip> <seconds>".
        public static string PoseClip = "";
        public static float PoseTime;
        // A test's shift of MSC's Teimo about his shop while he's baked (the spike's "teimo shift <right> <ahead> <turn>"):
        // his Pivot moved (metres along his root's axes) and turned (degrees clockwise) for the read, then put back.
        public static float ShiftRight, ShiftAhead, ShiftTurn;
        static bool Shifted => ShiftRight != 0f || ShiftAhead != 0f || ShiftTurn != 0f;
        // The model's key for ModelSender: a new pose (or shift) is a new model.
        public static string Key => Name + "/" + PoseClip + "/" + PoseTime + (Shifted ? $"/{ShiftRight}/{ShiftAhead}/{ShiftTurn}" : "");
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
            var shift = Shift(root, log);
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
                // Everything below is read in his stand's frame, not his root's: MSC moves him about his shop
                // (his Pivot, his clips) while his root stays, and Skyrim places and turns the model by its origin.
                var frame = Stand(root, skeleton, log, out Quaternion frameTurn);
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !r.enabled || !ActiveBelow(root, r.transform) || !Drawn(root, r.transform)) continue;
                    var skinned = r as SkinnedMeshRenderer;
                    Mesh mesh;
                    Matrix4x4 m = frame * ModelSender.RelativeTo(root, r.transform);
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
                    poses[bone] = frame * BonePose(root, bone);
                    turns[bone] = Skyrim(frameTurn * Quaternion.Inverse(root.rotation) * bone.rotation);
                }
                rig = TeimoMoves.Rig.Build(root, nodes, frame, frameTurn, log);
                Reskin(rig, parts, log);
                Unshift(shift);  // all of him read: MSC's Teimo back where he was
                shift = null;
                yield return "baking Teimo";
                if (low == float.MaxValue) low = 0f;
                // Each node at the bone's pose in his skeleton's copy (as baked, his neck and head straightened:
                // TeimoMoves.Rig), his feet raised to 0. A skinned piece sits on it as skinned on the copy (Reskin),
                // a plain mesh (his glasses, his cap) where it was on the bone.
                for (int i = 0; i < nodes.Count; i++)
                {
                    var bone = nodes[i];
                    var copy = rig.Bones[i];
                    var pose = copy != null ? rig.Pose(copy) : poses[bone];
                    var at = Coords.UnityToSkyrim(Unity(pose.GetColumn(3)));
                    var q = copy != null ? Skyrim(rig.Turn(copy)) : turns[bone];
                    model.Nodes.Add(new ModelNodeData { Name = RigidSkin.NodeName(ModelSender.PathBelow(root, bone)), Translation = new[] { at.x, at.y, at.z - low }, Rotation = new[] { q.x, q.y, q.z, q.w } });
                }
                foreach (var part in parts)
                {
                    // A part of him gone meanwhile (MSC unloading him): no Teimo rather than part of
                    // one, read whole at the next try.
                    if (part.Renderer == null) yield break;
                    int node = part.Node != null ? nodes.IndexOf(part.Node) : -1;
                    var on = node >= 0 && part.OnCopy && rig.Bones[node] != null ? rig.Pose(rig.Bones[node]) : node >= 0 ? poses[part.Node] : Matrix4x4.identity;
                    var m = node >= 0 ? on.inverse * part.M : part.M;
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
                Unshift(shift);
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

        internal static Quat Skyrim(Quaternion r) => Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w));

        // Where he stands in his root's frame (StandFrame: his pelvis over the ground, the way his hips face), as the
        // matrix that takes his root's frame into it; turn: its rotation alone. Identity when he has no pelvis to go by.
        static Matrix4x4 Stand(Transform root, HashSet<Transform> skeleton, Action<string> log, out Quaternion turn)
        {
            Transform pelvis = null, left = null, right = null;
            foreach (var b in skeleton)
            {
                if (StandFrame.IsPelvis(b.name) && (pelvis == null || b.name.Length < pelvis.name.Length)) pelvis = b;
                if (StandFrame.IsHip(b.name, true) && (left == null || b.name.Length < left.name.Length)) left = b;
                if (StandFrame.IsHip(b.name, false) && (right == null || b.name.Length < right.name.Length)) right = b;
            }
            turn = Quaternion.identity;
            if (pelvis == null)
            {
                log("teimo: no pelvis among his bones: baked around his root, as MSC placed him in his shop");
                return Matrix4x4.identity;
            }
            var stand = StandFrame.Of(Unity(ModelSender.RelativeTo(root, pelvis).GetColumn(3)),
                left != null ? Unity(ModelSender.RelativeTo(root, left).GetColumn(3)) : (Vec3?)null,
                right != null ? Unity(ModelSender.RelativeTo(root, right).GetColumn(3)) : (Vec3?)null);
            var yaw = Quaternion.Euler(0f, stand.Yaw, 0f);
            turn = Quaternion.Inverse(yaw);
            log($"teimo: stands with his pelvis {stand.Offset * Coords.UnitsPerMeter:0} units from his root ({stand.X * Coords.UnitsPerMeter:0} right, " +
                $"{stand.Z * Coords.UnitsPerMeter:0} ahead), " + (stand.Facing ? $"his hips turned {stand.Yaw:0} degrees clockwise from its front" : "no hips found: his root's front kept") +
                ": baked and moved around where he stands");
            return Matrix4x4.TRS(new Vector3(stand.X, 0f, stand.Z), yaw, Vector3.one).inverse;
        }

        // His Pivot (all of him below his root) shifted as a test asked (ShiftRight...), for one read: what to put back.
        sealed class PivotShift
        {
            public Transform Pivot;
            public Vector3 Position;
            public Quaternion Rotation;
        }

        static PivotShift Shift(Transform root, Action<string> log)
        {
            if (!Shifted) return null;
            var pivot = root.Find("Pivot");
            if (pivot == null)
            {
                log("teimo: no Pivot below his root to shift");
                return null;
            }
            var saved = new PivotShift { Pivot = pivot, Position = pivot.localPosition, Rotation = pivot.localRotation };
            float scale = root.lossyScale.x != 0f ? root.lossyScale.x : 1f;
            pivot.localPosition += new Vector3(ShiftRight, 0f, ShiftAhead) / scale;
            pivot.localRotation = Quaternion.Euler(0f, ShiftTurn, 0f) * pivot.localRotation;
            log($"teimo: shifted for this read: his Pivot {ShiftRight:0.00} m right, {ShiftAhead:0.00} m ahead, turned {ShiftTurn:0} degrees");
            return saved;
        }

        static void Unshift(PivotShift shift)
        {
            if (shift == null || shift.Pivot == null) return;
            shift.Pivot.localPosition = shift.Position;
            shift.Pivot.localRotation = shift.Rotation;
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
            var perBone = new Dictionary<int, List<int>[]>();
            int seams = 0, lost = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var triangles = mesh.GetTriangles(sub);
                var owners = RigidSkin.TrianglePieces(triangles, index, weight, bones.Length);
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
            public bool OnCopy;     // skinned again on his skeleton's copy (Reskin): M is his stand's frame
        }

        // His skinned pieces skinned again on his skeleton's copy (its neck and head straightened: TeimoMoves.Rig),
        // in his stand's frame, so his neck bends between the straightened head and his shoulders. Baked as he stands,
        // with the head turned aside, the head piece turned back straight would swing the neck it was baked with out
        // past his jaw. A renderer with a bone the copy lacks stays as baked.
        static void Reskin(TeimoMoves.Rig rig, List<Part> parts, Action<string> log)
        {
            var done = new Dictionary<SkinnedMeshRenderer, Vector3[][]>();
            foreach (var part in parts)
            {
                var r = part.Renderer as SkinnedMeshRenderer;
                if (r == null || part.Node == null) continue; // a piece on his root (past kTeimoBoneMax) stays as baked
                Vector3[][] skin;
                if (!done.TryGetValue(r, out skin))
                {
                    skin = Skin(r, rig);
                    done[r] = skin;
                    if (skin == null) log($"teimo: {r.name} has a bone his skeleton's copy lacks, or a blend shape on: left as baked");
                    else
                    {
                        // How far it moved from the bake: only his neck and head should have.
                        var baked = part.Mesh.vertices;
                        int moved = 0;
                        float most = 0f;
                        for (int v = 0; v < baked.Length && v < skin[0].Length; v++)
                        {
                            float d = Vector3.Distance(part.M.MultiplyPoint3x4(baked[v]), skin[0][v]);
                            if (d > 0.01f) moved++;
                            most = Mathf.Max(most, d);
                        }
                        log($"teimo: {r.name} skinned on his straightened skeleton: {moved} of {baked.Length} vertices moved over 1 cm from the bake, the most {most * 100f:0} cm");
                    }
                }
                if (skin == null) continue;
                part.Mesh.vertices = skin[0];
                part.Mesh.normals = skin[1];
                part.M = Matrix4x4.identity;
                part.OnCopy = true;
            }
        }

        // r's mesh skinned on the copy's bones (linear blend of each bone's frame times its bindpose), in his
        // stand's frame: positions and normals, null if a bone has no copy or a blend shape is on (the bake has it,
        // the mesh's own vertices don't). An empty bone slot is left out, as Pieces leaves it out. Normals take the
        // frames as they are, right while his bones and bindposes scale evenly.
        static Vector3[][] Skin(SkinnedMeshRenderer r, TeimoMoves.Rig rig)
        {
            var mesh = r.sharedMesh;
            var bones = r.bones;
            if (mesh == null || bones == null) return null;
            for (int s = 0; s < mesh.blendShapeCount; s++)
                if (r.GetBlendShapeWeight(s) != 0f) return null;
            var binds = mesh.bindposes;
            var weights = mesh.boneWeights;
            if (binds == null || binds.Length != bones.Length || weights == null || weights.Length != mesh.vertexCount) return null;
            var frames = new Matrix4x4?[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                var copy = rig.CopyOf(bones[i]);
                if (copy == null) return null;
                frames[i] = rig.Relative(copy) * binds[i];
            }
            var from = mesh.vertices;
            var fromNormals = mesh.normals;
            bool hasNormals = fromNormals != null && fromNormals.Length == from.Length;
            var positions = new Vector3[from.Length];
            var normals = new Vector3[from.Length];
            for (int v = 0; v < from.Length; v++)
            {
                var w = weights[v];
                Vector3 p = Vector3.zero, n = Vector3.zero;
                float total = 0f;
                Add(frames, w.boneIndex0, w.weight0, from[v], hasNormals ? fromNormals[v] : Vector3.up, ref p, ref n, ref total);
                Add(frames, w.boneIndex1, w.weight1, from[v], hasNormals ? fromNormals[v] : Vector3.up, ref p, ref n, ref total);
                Add(frames, w.boneIndex2, w.weight2, from[v], hasNormals ? fromNormals[v] : Vector3.up, ref p, ref n, ref total);
                Add(frames, w.boneIndex3, w.weight3, from[v], hasNormals ? fromNormals[v] : Vector3.up, ref p, ref n, ref total);
                positions[v] = total > 0f ? p / total : from[v];
                normals[v] = n.sqrMagnitude > 0f ? n.normalized : Vector3.up;
            }
            return new[] { positions, normals };
        }

        static void Add(Matrix4x4?[] frames, int bone, float weight, Vector3 at, Vector3 normal, ref Vector3 p, ref Vector3 n, ref float total)
        {
            if (weight <= 0f || bone < 0 || bone >= frames.Length || !frames[bone].HasValue) return;
            var frame = frames[bone].Value;
            p += weight * frame.MultiplyPoint3x4(at);
            n += weight * frame.MultiplyVector(normal);
            total += weight;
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
