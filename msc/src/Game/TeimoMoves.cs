using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Teimo at his stall moves as MSC's Teimo does (TeimoPose). His model (TeimoModel) has a node per bone,
    // each carrying the rigid piece of him that bone weighs most on; this plays his own clips on a copy of
    // his skeleton (a Rig: plain transforms, no FSMs, nothing drawn, so MSC's own Teimo in his shop is left
    // alone) and sends where its bones are: the till when Kumpo pays, anger at an insult, a gesture now and
    // then while Kumpo hangs about (TeimoGestures). Between them he stands in the pose he was baked in.
    public unsafe class TeimoMoves
    {
        const float SendEvery = 1f / 30f;  // seconds between poses while a clip plays
        const float KeepEvery = 1f;        // and while none does and Kumpo is near: Skyrim may have built him anew

        readonly Action<string> log;
        readonly System.Random random = new System.Random();
        string[] run;          // the clips playing one after another, null = none
        float[] lengths;
        float runStart, runLength;
        float nextIdle = -1f;
        float lastSent = -1e9f;
        uint lastModel;
        bool force;            // send now: a new model, or the run just ended
        int sent;
        // Reused each pose: no garbage at 30 Hz.
        readonly byte[] payload = new byte[sizeof(TeimoPose)];
        Vector3[] moved = new Vector3[0];
        Quaternion[] turned = new Quaternion[0];
        const float StaleFill = 0.25f;  // past this much of the ring used, only a forced pose goes out

        public TeimoMoves(Action<string> log)
        {
            this.log = log;
        }

        // A copy of his skeleton with his clips: the transforms below his root as he stood when baked.
        public sealed class Rig
        {
            public Transform Root;
            public Animation Animation;
            public Transform[] Bones;  // the model's node order
            Matrix4x4 frame = Matrix4x4.identity;    // his root's frame into his stand's (TeimoModel.Stand), as baked
            Quaternion frameTurn = Quaternion.identity;
            Transform[] all;
            Vector3[] restPosition;
            Quaternion[] restRotation;
            Vector3[] restScale;
            Dictionary<Transform, Transform> copies;

            // A transform of his own (below his root) in the copy, null if none.
            public Transform CopyOf(Transform source)
            {
                Transform copy;
                return source != null && copies != null && copies.TryGetValue(source, out copy) ? copy : null;
            }

            // A bone of the copy in his stand's frame, as the model was baked in it: its frame (no scale), its rotation,
            // and its frame with scale (as ModelSender.RelativeTo, for skinning).
            public Matrix4x4 Pose(Transform copy) => frame * TeimoModel.BonePose(Root, copy);
            public Quaternion Turn(Transform copy) => frameTurn * Quaternion.Inverse(Root.rotation) * copy.rotation;
            public Matrix4x4 Relative(Transform copy) => frame * ModelSender.RelativeTo(Root, copy);

            public static Rig Build(Transform source, List<Transform> bones, Matrix4x4 frame, Quaternion frameTurn, Action<string> log)
            {
                Animation clips = null;
                foreach (var a in source.GetComponentsInChildren<Animation>(true))
                    if (a[TeimoGestures.CashRegister] != null) clips = a;
                var holder = new GameObject("PerkeleRim.TeimoRig");
                UnityEngine.Object.DontDestroyOnLoad(holder);
                var map = new Dictionary<Transform, Transform>();
                Copy(source, holder.transform, map);
                map[source].localScale = source.lossyScale;  // as ModelSender.RelativeTo scales his bones
                var rig = new Rig { Root = map[source], Bones = new Transform[bones.Count], copies = map, frame = frame, frameTurn = frameTurn };
                for (int i = 0; i < bones.Count; i++) rig.Bones[i] = map[bones[i]];
                if (clips != null)
                {
                    rig.Animation = map[clips.transform].gameObject.AddComponent<Animation>();
                    rig.Animation.playAutomatically = false;
                    rig.Animation.cullingType = AnimationCullingType.AlwaysAnimate;
                    foreach (AnimationState s in clips) rig.Animation.AddClip(s.clip, s.name);
                }
                Straighten(source, map, log);
                rig.all = new Transform[map.Count];
                map.Values.CopyTo(rig.all, 0);
                rig.restPosition = new Vector3[rig.all.Length];
                rig.restRotation = new Quaternion[rig.all.Length];
                rig.restScale = new Vector3[rig.all.Length];
                for (int i = 0; i < rig.all.Length; i++)
                {
                    rig.restPosition[i] = rig.all[i].localPosition;
                    rig.restRotation[i] = rig.all[i].localRotation;
                    rig.restScale[i] = rig.all[i].localScale;
                }
                var names = new string[bones.Count];
                for (int i = 0; i < bones.Count; i++) names[i] = bones[i] != null ? bones[i].name : "?";
                log($"teimo: moves: a copy of his skeleton, {map.Count} transforms, {bones.Count} bones ({string.Join(" ", names)}), " +
                    (clips != null ? $"his clips from {ModelSender.PathBelow(source, clips.transform)}" : "no clips found: he stands still"));
                return rig;
            }

            // His neck and head in the copy as his mesh was bound to them (sharedMesh.bindposes), against the lowest
            // bound bone above them (his pelvis): upright on his hips as he was bound, his face level and to his front.
            // As he stands in his shop they may be turned aside (at whatever MSC's Teimo watches) and his upper back is
            // bent forward, so straight on his shoulders alone would leave his face pointing down at Kumpo's chest;
            // Skyrim turns them toward Kumpo from there (Teimo.cpp's look). A clip that moves them still does. Not
            // against the mesh's own frame: skinning leaves it out, so it needn't be the frame it was bound in.
            static void Straighten(Transform source, Dictionary<Transform, Transform> map, Action<string> log)
            {
                Transform body;
                if (!map.TryGetValue(source, out body)) return;
                foreach (var r in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (r == null || r.sharedMesh == null || r.bones == null) continue;
                    var binds = r.sharedMesh.bindposes;
                    if (binds == null || binds.Length != r.bones.Length) continue;
                    var index = new Dictionary<Transform, int>();
                    for (int i = 0; i < r.bones.Length; i++)
                        if (r.bones[i] != null) index[r.bones[i]] = i;
                    var straighten = new List<Transform>();
                    foreach (var bone in r.bones)
                        if (bone != null && RigidSkin.IsNeckOrHead(bone.name)) straighten.Add(bone);
                    straighten.Sort((a, b) => Depth(a).CompareTo(Depth(b)));  // a neck before the head on it
                    foreach (var bone in straighten)
                    {
                        Transform copy;
                        if (!map.TryGetValue(bone, out copy)) continue;
                        // The bound bones above it, nearest first (his head hangs on a plain transform), not a neck or head.
                        var above = new List<Transform>();
                        for (var t = bone.parent; t != null; t = t.parent)
                            if (index.ContainsKey(t) && !RigidSkin.IsNeckOrHead(t.name) && map.ContainsKey(t)) above.Add(t);
                        if (above.Count == 0)
                        {
                            log($"teimo: moves: {bone.name}: no bound bone above it: left as he stands");
                            continue;
                        }
                        // On a bone below it as bound: that bone's turn times the bone in its frame (bindposes: the
                        // mesh's frame in each bone's, so bind[a] * bind[b]^-1 is b in a's).
                        Func<Transform, Quaternion> on = a => map[a].rotation * Turn(binds[index[a]] * binds[index[bone]].inverse);
                        var hips = above[above.Count - 1];
                        var bound = on(hips);
                        // For the log: how much higher his face points than straight on the nearest one (his upper back).
                        var nearest = on(above[0]);
                        var level = body.rotation * Vector3.forward;
                        var raised = bound * Quaternion.Inverse(nearest) * level;
                        var up = Mathf.Asin(Mathf.Clamp(Vector3.Dot(raised, body.rotation * Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
                        log($"teimo: moves: {bone.name} straightened on {hips.name}, {Quaternion.Angle(copy.rotation, bound):0} degrees from how he stands, " +
                            $"his face about {up:0} degrees higher than straight on {above[0].name}");
                        copy.rotation = bound;
                    }
                }
            }

            // A matrix's rotation (its scale left out).
            static Quaternion Turn(Matrix4x4 m) => Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));

            static int Depth(Transform t)
            {
                int d = 0;
                for (; t != null; t = t.parent) d++;
                return d;
            }

            static void Copy(Transform from, Transform parent, Dictionary<Transform, Transform> map)
            {
                var t = new GameObject(from.name).transform;
                t.parent = parent;
                t.localPosition = from.localPosition;
                t.localRotation = from.localRotation;
                t.localScale = from.localScale;
                map[from] = t;
                for (int i = 0; i < from.childCount; i++) Copy(from.GetChild(i), t, map);
            }

            public bool Has(string clip) => Animation != null && Animation[clip] != null;
            public float Length(string clip) => Has(clip) ? Animation[clip].length : 0f;

            public void Rest()
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null) continue;
                    all[i].localPosition = restPosition[i];
                    all[i].localRotation = restRotation[i];
                    all[i].localScale = restScale[i];
                }
            }

            // The skeleton at time t of clip, alone (the bones it doesn't move at rest).
            public void Sample(string clip, float t)
            {
                Rest();
                var state = Has(clip) ? Animation[clip] : null;
                if (state == null) return;
                foreach (AnimationState s in Animation) s.enabled = false;
                state.enabled = true;
                state.weight = 1f;
                state.time = t;
                Animation.Sample();
                state.enabled = false;
            }
        }

        // His clips one after another, from now (TeimoGestures: a line, the till, the spike's "teimo play").
        public void Play(string[] clips, string why)
        {
            var rig = TeimoModel.Rig;
            if (rig == null || clips == null || clips.Length == 0) return;
            var keep = new List<string>();
            var times = new List<float>();
            foreach (var c in clips)
                if (rig.Has(c)) { keep.Add(c); times.Add(rig.Length(c)); }
            if (keep.Count == 0)
            {
                log($"teimo: moves: none of {string.Join(", ", clips)} on his skeleton");
                return;
            }
            run = keep.ToArray();
            lengths = times.ToArray();
            runStart = Time.time;
            runLength = 0f;
            foreach (var l in lengths) runLength += l;
            log($"teimo: moves: {why}: {string.Join(", ", run)} ({runLength:0.0} s)");
        }

        // Every LateUpdate. model: the id his model went to Skyrim under (0 = none yet); near: Kumpo is at
        // the stall (StallGoods), when idle gestures come and his pose is sent now and then.
        public void Update(Link link, uint model, bool near)
        {
            var rig = TeimoModel.Rig;
            if (rig == null || rig.Root == null || model == 0) return;
            float now = Time.time;
            if (model != lastModel)
            {
                lastModel = model;
                force = true;
                run = null;
            }
            if (!near) nextIdle = now + TeimoGestures.IdleWait(random.NextDouble());  // the first one a while after he comes
            else if (run == null && now >= nextIdle)
            {
                Play(TeimoGestures.Idle(random.NextDouble()), "while Kumpo hangs about");
                nextIdle = now + TeimoGestures.IdleWait(random.NextDouble());
            }
            float t = now - runStart;
            if (run != null && t > runLength)
            {
                run = null;
                force = true;  // back to his stance
            }
            if (force && now - lastSent < SendEvery) return;  // a forced pose that didn't go out: again at the run's rate
            if (!force)
            {
                if (run != null ? now - lastSent < SendEvery : !near || now - lastSent < KeepEvery) return;
                if (link.OutboundFill() > StaleFill) return;  // busy: this pose would be stale when read
            }
            var pose = new TeimoPose { model = model, count = (uint)Math.Min(rig.Bones.Length, (int)Wire.TeimoBoneMax) };
            float weight = 0f;
            if (run != null)
            {
                weight = TeimoGestures.Weight(t, runLength);
                float at = t;
                int i = 0;
                while (i < run.Length - 1 && at > lengths[i]) { at -= lengths[i]; i++; }
                rig.Sample(run[i], Mathf.Min(at, lengths[i]));
            }
            if (moved.Length != pose.count)
            {
                moved = new Vector3[pose.count];
                turned = new Quaternion[pose.count];
            }
            for (int i = 0; i < pose.count; i++)
            {
                var b = rig.Bones[i];
                if (b == null) continue;
                moved[i] = rig.Pose(b).GetColumn(3);
                turned[i] = rig.Turn(b);
            }
            if (weight < 1f)
            {
                rig.Rest();
                for (int i = 0; i < pose.count; i++)
                {
                    var b = rig.Bones[i];
                    if (b == null) continue;
                    var restAt = (Vector3)rig.Pose(b).GetColumn(3);
                    var restTurn = rig.Turn(b);
                    moved[i] = Vector3.Lerp(restAt, moved[i], weight);
                    turned[i] = Quaternion.Slerp(restTurn, turned[i], weight);
                }
            }
            for (int i = 0; i < pose.count; i++)
            {
                var at = Coords.UnityToSkyrim(new Vec3(moved[i].x, moved[i].y, moved[i].z));
                var q = Coords.UnityToSkyrim(new Quat(turned[i].x, turned[i].y, turned[i].z, turned[i].w));
                var bone = new TeimoBone();
                bone.translation[0] = at.x;
                bone.translation[1] = at.y;
                bone.translation[2] = at.z + TeimoModel.Lift;
                bone.rotation[0] = q.x;
                bone.rotation[1] = q.y;
                bone.rotation[2] = q.z;
                bone.rotation[3] = q.w;
                pose.Set(i, bone);
            }
            fixed (byte* p = payload) *(TeimoPose*)p = pose;
            bool went = link.Send(MessageType.TeimoPose, payload, payload.Length);
            lastSent = now;  // a failed send waits its turn like a sent one, not rebuilt every frame
            if (!went) return;
            force = false;
            if (++sent == 1) log($"teimo: moves: his first pose sent ({pose.count} bones, model {model:X8})");
        }
    }
}
