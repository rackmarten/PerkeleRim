using System;
using System.Collections;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma's attached parts for Skyrim (PartSet, rules in Link/SatsumaModel): every part that
    // is on the car right now, each drawn from a model of its own (ModelSender.IdFor, read in steps like
    // an item's, with the van's glass rules) and posed relative to the body every frame. The body's own
    // model (VehicleLink, "Satsuma") leaves every part out, on or not. Parts that are off are loose
    // items (ItemLink) as before.
    //
    // A part's moving pieces (SatsumaModel.IsPiece: its bolts, a seat's back, the glovebox lid) are
    // entries of their own with the part as their parent, their meshes left out of the part's model,
    // so turning a bolt or folding a seat moves only that piece's node in Skyrim and never makes the
    // part a new model. Bolts that look the same share one model. The bolt MSC's wrench is on is
    // sent with its highlight (its lit model), so Skyrim lights that bolt's own node.
    //
    // The parts are looked for every half second (a part going on or coming off shows within that);
    // their content keys are asked a few a frame, so a fully built car coming up never asks for 150 at
    // once, and again in turn, so a part that changed its look (painted, a bulb in, its bolts showing
    // once it is on) gets its new model. A new look is a new read (a door is 20 MB with its textures)
    // and a new node in Skyrim that is never freed, so a part is asked again at most every RekeyEvery
    // seconds, that times its changes, and not after MaxLooks changes: one whose material keeps
    // changing (MSC fading it) stays as it last looked.
    // On every part satsuma full puts on, and every part on the car hung on a joint (a player's too): logs its joint breaking (Unity's OnJointBreak) with the force, and its coming
    // off the car or MSC switching it off, each once, with the time and what full was doing then (Doing). Parts that
    // fell off after going on (the seats, the bootlid, the rear bumper, a fender, all in one build) say what shoved them.
    // What hit it last (Unity's OnCollisionEnter on its body) goes with a break into the log, from the frame after (a step's
    // collisions may come after its joint breaks), with the car body's speed then.
    public class JointBreakLog : MonoBehaviour
    {
        public Action<string> Log;
        public Func<string> Doing;
        public Transform Car;
        bool off;
        bool onCar;  // under the car when first seen: parts fitted onto the loose engine block aren't, until it goes in

        string When => $"t={Time.realtimeSinceStartup:0.0}, full {(Doing != null ? Doing() : "?")}";

        const int Hits = 6;
        readonly string[] hitWhat = new string[Hits];
        readonly float[] hitAt = new float[Hits];
        int hitNext;
        float brokeAt = -1f;

        void OnCollisionEnter(Collision c)
        {
            if (c == null || c.collider == null) return;
            var other = c.collider;
            var body = other.attachedRigidbody;
            hitWhat[hitNext] = $"{other.name}{(body != null && body.transform != other.transform ? " of " + body.name : "")}" +
                $"{(Car != null && other.transform.IsChildOf(Car) ? " (on the car)" : "")} at {c.relativeVelocity.magnitude:0.0} m/s";
            hitAt[hitNext] = Time.realtimeSinceStartup;
            hitNext = (hitNext + 1) % Hits;
        }

        void OnJointBreak(float force)
        {
            brokeAt = Time.realtimeSinceStartup;
            if (Log != null) Log($"satsuma: {name}: its joint broke at {force:0} ({When})");
        }

        void Update()
        {
            Report();
            if (Car != null && transform.IsChildOf(Car)) { onCar = true; return; }
            if (off || Car == null || !onCar) return;
            off = true;
            if (Log != null) Log($"satsuma: {name}: came off the car ({When})");
        }

        void Report()
        {
            if (brokeAt >= 0f && Log != null)
            {
                var hits = new List<string>();
                for (int i = 0; i < Hits; i++)
                {
                    int k = (hitNext + i) % Hits;
                    if (hitWhat[k] != null && brokeAt - hitAt[k] <= 1f) hits.Add($"{hitWhat[k]} ({hitAt[k] - brokeAt:+0.00;-0.00} s)");
                }
                var car = Car != null ? Car.GetComponent<Rigidbody>() : null;
                Log($"satsuma: {name}: hit before its joint broke: {(hits.Count == 0 ? "nothing" : string.Join(", ", hits.ToArray()))}" +
                    $"{(car != null ? $"; the car {car.velocity.magnitude:0.00} m/s, {car.angularVelocity.magnitude:0.00} rad/s{(car.isKinematic ? ", kinematic" : "")}" : "")}");
                brokeAt = -1f;
            }
        }

        void OnDisable()
        {
            Report();  // MSC switched it off the frame its joint broke: said now, not when it next comes on
            if (off || Car == null || Log == null || !onCar) return;
            off = true;
            Log($"satsuma: {name}: switched off on the car ({When})");
        }
    }

    public sealed class SatsumaParts
    {
        const float ScanEvery = 0.5f;
        const int KeysPerFrame = 8;   // while parts haven't been asked yet (a bolt's key is a mesh or two)
        const int RekeysPerFrame = 3; // once they all were: each in turn, for a changed look (several hundred with the pieces)
        const float RekeyEvery = 10f; // seconds between a part's asks, times the looks it had
        const int MaxLooks = 4;       // a part object's models at most (rekeys stop there)

        readonly Action<string> log;
        readonly List<Transform> parts = new List<Transform>();  // on the car, in hierarchy order
        string doing = "idle";  // what full is doing now, for JointBreakLog
        float doingAt;
        void Doing(string what) { doing = what; doingAt = Time.realtimeSinceStartup; }
        string DoingNow() => $"{doing} (since t={doingAt:0.0})";

        // A part full put on gets the break and come-off log (once).
        void Watch(Transform part)
        {
            if (part == null || car == null || part.GetComponent<JointBreakLog>() != null) return;
            var watch = part.gameObject.AddComponent<JointBreakLog>();
            watch.Log = log;
            watch.Doing = DoingNow;
            watch.Car = car;
        }
        readonly HashSet<Transform> partSet = new HashSet<Transform>();
        // A part's model id, 0 = nothing to draw of its own (all its meshes belong to nested parts, or
        // are off): left out of the set. Not in here = not asked yet.
        readonly Dictionary<Transform, uint> models = new Dictionary<Transform, uint>();
        readonly Dictionary<Transform, Predicate<Transform>> includes = new Dictionary<Transform, Predicate<Transform>>();
        readonly Dictionary<Transform, bool> isPart = new Dictionary<Transform, bool>();  // every object below the car seen so far
        readonly Dictionary<Transform, bool> isPiece = new Dictionary<Transform, bool>();  // by its FSMs (SatsumaModel.IsPiece), likewise
        // The moving pieces on the car (in parts too) and the part each belongs to, as of the last scan.
        readonly Dictionary<Transform, uint> pieceOf = new Dictionary<Transform, uint>();
        // Objects inside a part seen moving (SatsumaModel.Moved: a needle's pivot, a knob, the handbrake lever's mesh),
        // pieces from then on; rest has each object's local pose as first seen at a scan (a body object's as last seen moving).
        readonly HashSet<Transform> movers = new HashSet<Transform>();
        readonly Dictionary<Transform, Rest> rest = new Dictionary<Transform, Rest>();
        readonly HashSet<Transform> meshless = new HashSet<Transform>();  // seen moving inside a part, nothing of its own to draw
        int reshapes;  // owners asked again for a mover so far (each a new model, its node in Skyrim never freed)
        // Parts and pieces a new mover took meshes from: asked again first, the new shape not counted as a look.
        readonly HashSet<Transform> reshaped = new HashSet<Transform>();
        struct Rest
        {
            public Vector3 Position;
            public Quaternion Rotation;
        }
        // With MSC's highlight. Its own key, apart from ItemLink's lit bolt: the two read from different roots (a
        // piece's root, ItemLink's the highlighted mesh itself), and a content key holds no offset below the root.
        static readonly ModelSender.Look LitBolt = new ModelSender.Look { Key = "litpiece", Lit = true };
        Transform litPiece;  // the bolt piece MSC's wrench is on, and its lit model
        uint litModel;
        bool litSent;        // this frame's set carried the lit model, already sent to Skyrim
        int litIndex;        // its entry's index this frame
        Transform litPieceAsked;  // the piece litModel was asked for
        // A piece whose lit read came out with nothing: not asked again before then (each ask would queue the read
        // anew, every other frame while the wrench stays on it).
        readonly Dictionary<Transform, float> litRetry = new Dictionary<Transform, float>();
        static readonly Func<Transform, Transform> Parent = t => t.parent;
        // A part's looks so far (models it had) and when it may be asked again.
        sealed class Looks
        {
            public int Count;
            public float Next;
        }
        readonly Dictionary<Transform, Looks> looks = new Dictionary<Transform, Looks>();
        Transform lastPlayer;
        // When a spike command putting parts on or taking them off last stepped (PartSetBuilding while
        // within a second): a coroutine stopped from outside never runs its finally, so no counter.
        float buildingAt = -10f;
        int buildingFrame;  // Time.frameCount as buildingAt was set (a hitch stalls the clock's frames too)
        int idEpoch;
        List<AttachedParts.Entry> entries = new List<AttachedParts.Entry>();
        List<AttachedParts.Entry> lastEntries = new List<AttachedParts.Entry>();
        Transform car;
        float nextScan;
        int keyCursor;
        bool wasEmpty = true;

        public SatsumaParts(Action<string> log) { this.log = log; }

        public int Count => parts.Count;

        // Whether t is a part object (on or not): named like one or with a Removal FSM. Cached per object.
        bool IsPartObject(Transform t)
        {
            bool part;
            if (isPart.TryGetValue(t, out part)) return part;
            bool removal = false;
            foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                if (fsm.FsmName == "Removal") removal = true;
            part = SatsumaModel.IsPart(t.name, removal);
            isPart[t] = part;
            return part;
        }

        // Whether t may be a moving piece (by its FSMs, SatsumaModel.IsPiece): one when below a part. Cached per object.
        bool IsPieceObject(Transform t)
        {
            bool piece;
            if (isPiece.TryGetValue(t, out piece)) return piece;
            piece = movers.Contains(t) || !IsPartObject(t) && SatsumaModel.IsPiece(FsmNames(t), t.parent != null ? FsmNames(t.parent) : null, t.GetComponent<MeshRenderer>() != null);
            isPiece[t] = piece;
            return piece;
        }

        static List<string> FsmNames(Transform t)
        {
            var names = new List<string>();
            foreach (var fsm in t.GetComponents<PlayMakerFSM>()) names.Add(fsm.FsmName);
            return names;
        }

        // The part t belongs to (the nearest part object at or above it below the car), or null for the body.
        Transform PartOf(Transform t) => SatsumaModel.PartOf(t, car, Parent, IsPartObject);

        // Whose model draws t: its moving piece, else its part, else null (the body).
        Transform OwnerOf(Transform t) => SatsumaModel.Owner(t, car, Parent, IsPartObject, IsPieceObject);

        // For the body's model: everything of a part, on or not, is drawn by the parts.
        public bool Excluded(Transform t) => car != null && PartOf(t) != null;

        // Whether bolt (BoltFocus's highlighted mesh) is drawn lit on its own piece's node this frame, so
        // ItemLink needn't draw it as an item of its own.
        public bool DrawsLit(Transform bolt) => bolt != null && litSent && litPiece != null && bolt.IsChildOf(litPiece);

        public void Attach(Transform car)
        {
            if (car == this.car) return;
            this.car = car;
            parts.Clear();
            partSet.Clear();
            models.Clear();
            includes.Clear();
            isPart.Clear();
            isPiece.Clear();
            pieceOf.Clear();
            movers.Clear();
            rest.Clear();
            meshless.Clear();
            reshapes = 0;
            reshaped.Clear();
            litRetry.Clear();
            litPiece = null;
            litModel = 0;
            looks.Clear();
            nextScan = 0f;
        }

        // Every frame the Satsuma is on the island: finds the parts, asks for their models, and writes
        // the PartSet; with onIsland false (or no car) an empty set that is nobody's. bolt: the bolt mesh
        // MSC's wrench is on (BoltFocus), null for none.
        public void Update(Link link, bool onIsland, uint generation, ModelSender sender, Transform player, Transform bolt)
        {
            if (link == null) return;
            var set = new PartSet();
            litSent = false;
            if (!onIsland || car == null)
            {
                litModel = 0;
                link.WritePartSet(ref set);
                return;
            }
            lastPlayer = player;
            Watch();
            if (Time.realtimeSinceStartup >= nextScan)
            {
                nextScan = Time.realtimeSinceStartup + ScanEvery;
                Find(parts, player, pieceOf);
                partSet.Clear();
                foreach (var t in parts)
                {
                    partSet.Add(t);
                    // Every part hung on a joint gets the break log, the ones a player fits by hand too.
                    if (t != null && t.GetComponent<Joint>() != null) Watch(t);
                }
                var gone = new List<Transform>();
                foreach (var t in models.Keys) if (t == null || !partSet.Contains(t)) gone.Add(t);
                foreach (var t in gone)
                {
                    models.Remove(t);
                    includes.Remove(t);
                }
                gone.Clear();
                foreach (var t in isPiece.Keys) if (t == null) gone.Add(t);  // destroyed: the caches go too
                foreach (var t in gone)
                {
                    isPiece.Remove(t);
                    isPart.Remove(t);
                    movers.Remove(t);
                }
                gone.Clear();
                foreach (var t in rest.Keys) if (t == null) gone.Add(t);
                foreach (var t in gone)
                {
                    rest.Remove(t);
                    meshless.Remove(t);
                }
                // A part off for a while keeps its looks (the cap is per part object); a destroyed one goes.
                var dead = new List<Transform>();
                foreach (var t in looks.Keys) if (t == null) dead.Add(t);
                foreach (var t in dead) looks.Remove(t);
            }
            AskModels(sender);
            AskLit(sender, bolt);
            entries.Clear();
            var carScale = car.lossyScale;
            foreach (var t in parts)
            {
                // Come off since the last scan (a door unhung): its pose isn't the car's any more.
                if (t == null || !t.IsChildOf(car)) continue;
                uint model;
                bool asked = models.TryGetValue(t, out model);
                if (asked && (model == 0 || sender.Dropped(model))) continue;  // nothing of its own to draw (or its read found nothing), asked again in turn
                Quaternion r;
                var c = RelativeTo(t, carScale, out r);
                var p = Coords.UnityToSkyrim(new Vec3(c.x, c.y, c.z));
                uint parent;
                pieceOf.TryGetValue(t, out parent);
                // Only once the lit model is in Skyrim: until then the plain bolt stays (and ItemLink lights it).
                bool lit = litModel != 0 && model != 0 && t == litPiece && sender.Sent(litModel);
                if (lit) litIndex = entries.Count;
                litSent |= lit;
                entries.Add(new AttachedParts.Entry
                {
                    Part = unchecked((uint)t.GetInstanceID()),
                    Model = model,
                    LitModel = lit ? litModel : 0u,
                    Parent = parent,
                    Visible = t.gameObject.activeInHierarchy,
                    Rotation = Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w)),
                    Translation = p,
                });
            }
            int left = AttachedParts.Encode(entries, Wire.VehicleSatsuma, generation, (uint)Time.frameCount, ref set);
            if (litSent && litIndex >= set.count) litSent = false;  // left out past the capacity: nothing lit drawn
            if (Time.realtimeSinceStartup - buildingAt < 1f) set.flags |= Wire.PartSetBuilding;
            link.WritePartSet(ref set);
            if (!AttachedParts.SameSet(entries, lastEntries))
            {
                int pending = 0, pieces = 0;
                foreach (var e in entries)
                {
                    if (e.Model == 0) pending++;
                    if (e.Parent != 0) pieces++;
                }
                if (pending == 0 || entries.Count != lastEntries.Count || wasEmpty)
                    log($"satsuma: {entries.Count - pieces} parts on the car and {pieces} moving pieces{(pending > 0 ? $", {pending} models still to ask" : "")}{(left > 0 ? $", {left} left out" : "")}");
                wasEmpty = entries.Count == 0;
                var swap = lastEntries;
                lastEntries = entries;
                entries = swap;
            }
        }

        // Where ModelSender.RelativeTo puts t (its origin in the car's frame, the car's scale applied) and how
        // it is turned there, from local transforms like it (world ones kilometers out on the island are
        // noisy, and a body awake on its wheels would change their last bits every frame, so Skyrim would
        // pose every node again), without a matrix per level: the pieces make several hundred entries a frame.
        Vector3 RelativeTo(Transform t, Vector3 carScale, out Quaternion rotation)
        {
            var v = Vector3.zero;
            rotation = Quaternion.identity;
            for (var p = t; p != null && p != car; p = p.parent)
            {
                var local = p.localRotation;
                v = p.localPosition + local * Vector3.Scale(p.localScale, v);
                rotation = local * rotation;
            }
            return Vector3.Scale(carScale, v);
        }

        // The parts on the car right now into list: active part objects below it, not the player or what
        // he holds (a part in the hand of a player sitting in it). With pieces given, each part's moving
        // pieces too, after it, and each piece's part (its instance id) goes there.
        void Find(List<Transform> list, Transform player, Dictionary<Transform, uint> pieces = null)
        {
            list.Clear();
            if (pieces != null) pieces.Clear();
            foreach (var t in car.GetComponentsInChildren<Transform>())  // active ones only
            {
                if (t == car) continue;
                if (IsPartObject(t))
                {
                    if (player == null || !t.IsChildOf(player)) list.Add(t);
                    continue;
                }
                if (pieces == null || (player != null && t.IsChildOf(player))) continue;
                if (!IsPieceObject(t) && !Moves(t)) continue;
                var part = PartOf(t.parent);
                if (part == null) continue;  // the body's own bolts: its model moves them
                list.Add(t);
                pieces[t] = unchecked((uint)part.GetInstanceID());
            }
        }

        // Whether t (below the car, not a part or a piece) has just become a mover: inside a part, moved relative to its
        // parent from the pose it was first seen in, with a mesh of its own to draw (one not already a piece's, so a bolt's
        // BoltPM turning in with its piece isn't one), and not one of MSC's items put in a part (ItemLink draws those). Its
        // owner (the part, or the piece it is in) gets asked again without it.
        bool Moves(Transform t)
        {
            // In metres whatever its parent's scale (an imported model's parent can be scaled 100).
            var now = new Rest { Position = Vector3.Scale(t.localPosition, t.parent != null ? t.parent.lossyScale : Vector3.one), Rotation = t.localRotation };
            Rest was;
            if (!rest.TryGetValue(t, out was))
            {
                rest[t] = now;
                return false;
            }
            if (!SatsumaModel.Moved(new Vec3(was.Position.x, was.Position.y, was.Position.z), new Quat(was.Rotation.x, was.Rotation.y, was.Rotation.z, was.Rotation.w),
                    new Vec3(now.Position.x, now.Position.y, now.Position.z), new Quat(now.Rotation.x, now.Rotation.y, now.Rotation.z, now.Rotation.w)))
                return false;
            rest[t] = now;  // the body's own (a wheel, a pedal) and what owns no mesh are checked again from here
            if (meshless.Contains(t) || PartOf(t.parent) == null) return false;
            if (!OwnsMesh(t))
            {
                meshless.Add(t);  // a bare pivot turning every scan (a BoltPM's) isn't looked through again
                return false;
            }
            for (var p = t; p != null && p != car; p = p.parent)
                if (p.name.Contains("(itemx)")) return false;
            var owner = OwnerOf(t.parent);
            movers.Add(t);
            isPiece[t] = true;
            if (owner != null) reshaped.Add(owner);
            log($"satsuma: {ModelSender.PathBelow(car, t)} moves inside {(owner != null ? owner.name : "?")}: a moving piece from now on");
            return true;
        }

        // Whether a mesh at or below t that a part's model draws (an enabled MeshRenderer with a mesh, or a SkinnedMeshRenderer:
        // ModelSender.SharedMesh with VehicleModel.Plain; not a particle, trail or line) would be t's to draw as a piece:
        // none of the parts or pieces between them has it.
        bool OwnsMesh(Transform t)
        {
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                if (r is MeshRenderer)
                {
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                }
                else if (!(r is SkinnedMeshRenderer) || ((SkinnedMeshRenderer)r).sharedMesh == null) continue;
                bool own = true;
                for (var p = r.transform; p != null && p != t; p = p.parent)
                    if (IsPartObject(p) || IsPieceObject(p)) { own = false; break; }
                if (own) return true;
            }
            return false;
        }

        // The bolt piece MSC's wrench is on gets its model read with MSC's highlight, sent instead of
        // its plain one while the wrench stays on it (bolts that look the same share it: read once).
        void AskLit(ModelSender sender, Transform bolt)
        {
            Transform piece = bolt != null && bolt.IsChildOf(car) ? OwnerOf(bolt) : null;
            Predicate<Transform> include;
            if (piece == null || !pieceOf.ContainsKey(piece) || !includes.TryGetValue(piece, out include))
            {
                litPiece = null;
                litModel = 0;
                return;
            }
            litPiece = piece;
            float now = Time.realtimeSinceStartup, retry;
            if (litRetry.TryGetValue(piece, out retry) && now < retry)
            {
                litModel = 0;  // its last lit read found nothing: the plain bolt until then
                return;
            }
            if (litModel == 0 || sender.NeedsAsking(litModel) || piece != litPieceAsked)
            {
                litModel = sender.IdFor(piece, include, LitBolt);
                litPieceAsked = piece;
            }
            if (sender.Dropped(litModel))
            {
                litRetry[piece] = now + RekeyEvery;
                litModel = 0;
            }
        }

        // A few content keys a frame: parts without a model first, then each in turn.
        void AskModels(ModelSender sender)
        {
            if (sender.IdEpoch != idEpoch)  // every id given out anew: the same looks, other ids, asked afresh
            {
                idEpoch = sender.IdEpoch;
                looks.Clear();
                models.Clear();
            }
            int asked = 0;
            // A mover's owner first, whatever its looks (frozen too): its model still has the mover's meshes in it,
            // which Skyrim would draw twice, once standing still.
            foreach (var t in reshaped)
                if (t != null && models.ContainsKey(t))
                {
                    uint before = models[t];
                    Ask(sender, t, false);
                    asked++;
                    reshapes++;
                    log($"satsuma: {t.name} read again without its moving pieces (model {before:X8} -> {models[t]:X8}), {reshapes} such reads this session");
                }
            reshaped.Clear();
            foreach (var t in parts)
            {
                if (asked >= KeysPerFrame) return;
                uint model;
                // Never asked, or its model has to go out again (the link came back, its read failed):
                // whatever its looks, frozen or not.
                if (t == null || (models.TryGetValue(t, out model) && !sender.NeedsAsking(model))) continue;
                Ask(sender, t);
                asked++;
            }
            if (asked > 0 || parts.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < parts.Count && asked < RekeysPerFrame; i++)
            {
                keyCursor = (keyCursor + 1) % parts.Count;
                var t = parts[keyCursor];
                Looks l;
                if (t == null) continue;
                uint model;
                // Frozen (MaxLooks) stays as it last looked, unless that last read found nothing: then it
                // is asked again on its cooldown, so it isn't left out for good (a dropped read built no node).
                bool frozen = looks.TryGetValue(t, out l) && l.Count >= MaxLooks && !(models.TryGetValue(t, out model) && sender.Dropped(model));
                if (frozen || (l != null && now < l.Next)) continue;
                Ask(sender, t);
                asked++;
            }
        }

        // look false: asked for a new shape (a mover taken out of it), not a changed look, so it doesn't count toward MaxLooks.
        void Ask(ModelSender sender, Transform part, bool look = true)
        {
            Predicate<Transform> include;
            if (!includes.TryGetValue(part, out include))
            {
                var root = part;
                include = t => OwnerOf(t) == root;
                includes[part] = include;
            }
            uint before;
            bool had = models.TryGetValue(part, out before);
            uint id = sender.IdFor(part, include, VehicleModel.Plain);
            models[part] = id;
            Looks l;
            if (!looks.TryGetValue(part, out l)) looks[part] = l = new Looks { Count = 1 };
            if (look && had && id != before && before != 0 && id != 0)  // nothing to draw for a moment isn't a look
            {
                l.Count++;
                log(l.Count >= MaxLooks
                    ? $"satsuma: {part.name} looks different again (model {before:X8} -> {id:X8}), {l.Count} looks: kept as it is from now on"
                    : $"satsuma: {part.name} looks different now (model {before:X8} -> {id:X8}), look {l.Count}");
            }
            l.Next = Time.realtimeSinceStartup + RekeyEvery * l.Count;
        }

        // Every part asked again soon, its looks counted from scratch: the repair changed their meshes all at once,
        // which isn't a part's look changing over and over (MaxLooks).
        public void LookAgain() => looks.Clear();

        // Spike command "satsuma": every part on the car with its model.
        public void Dump()
        {
            if (car == null) { log("satsuma: not found"); return; }
            var on = new List<Transform>();
            Find(on, lastPlayer);
            log($"satsuma: {on.Count} parts on the car at {car.position}");
            foreach (var t in on)
            {
                uint model;
                models.TryGetValue(t, out model);
                log($"satsuma: part {ModelSender.PathBelow(car, t)} model {model:X8}");
            }
        }

        // Spike command "satsuma half": puts the parts of SatsumaModel.HalfBuilt on as a player does,
        // through each trigger's own Assembly FSM: the loose part (its HandChild) into the hand
        // (ItemPivot), the FSM to its Find correct part state, then its ASSEMBLE event, one part a few
        // frames. MSC does the rest (its copy switched on or the part hung on its pivot, the loose one
        // gone). A part that didn't go on goes back where it lay.
        // The car is held for it (UnderHold), as for a full build: a fender put on a car on its belly met the floor.
        public IEnumerator Assemble(string[] triggers)
        {
            probing = false;
            return Building(UnderHold(AssembleSteps(triggers)));
        }

        // Spike command "fit <trigger> ...": the same, one part or a few, the car left as it is (not held: a player fitting
        // a part doesn't lift the car either, and a car on the stand a build left it on stays there until its fourth
        // wheel goes on, HoldStep).
        public IEnumerator Fit(string[] triggers)
        {
            probing = false;
            return Building(AssembleSteps(triggers));
        }

        // Spike command "satsuma take <part>, <part>; <part> ...": only those loose parts (by name: "crankshaft(Clone)",
        // "main bearing1(Clone)"), each onto its place, a group at a time (the groups split by ";"): a loose engine block
        // built up part by part, as a player does on the floor before its build (the block stays loose: nothing lifts it
        // in). The parts of a group on a loose block are bolted before the next group goes on, as a player does with the
        // wrench (the pistons want the crankshaft's bearings bolted); the last group stays as it went on.
        public IEnumerator Take(string[] groups)
        {
            probing = false;
            return Building(UnderHold(TakeSteps(groups)));
        }

        // Spike command "satsuma hang": the loose engine block hung on the hoist's hook (held still, under the hook as MSC's Hook
        // parents it), for the build with the engine built up on the hoist (HungBlock).
        public void Hang(Transform satsumaCar)
        {
            var items = GameObject.Find("ITEMS");
            var hoist = items != null ? items.transform.Find(HoistItem) : null;
            Transform hook = null;
            if (hoist != null) foreach (var t in hoist.GetComponentsInChildren<Transform>(true)) if (t.name == "Hoist") hook = t;
            Transform block = null;
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
                if (body.name == EngineBlock && body.CompareTag("PART") && (satsumaCar == null || !body.transform.IsChildOf(satsumaCar))) block = body.transform;
            if (hook == null || block == null) { log($"satsuma: hang: no {(hook == null ? "hoist hook" : "loose block")}"); return; }
            block.GetComponent<Rigidbody>().isKinematic = true;
            block.SetParent(hook, true);
            log($"satsuma: hang: {block.name} hangs on {hook.name}");
        }

        IEnumerator TakeSteps(string[] groups)
        {
            var carparts = GameObject.Find("CARPARTS");
            var own = GarageMover.PlayersOwn();
            for (int g = 0; g < groups.Length && car != null; g++)
            {
                var take = new Dictionary<string, int>();
                var loose = LooseParts();
                foreach (var n in groups[g].Split(','))
                {
                    var name = n.Trim();
                    if (name.Length == 0) continue;
                    foreach (var known in loose.Keys)  // the spike line comes in lower case
                        if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase)) { name = known; break; }
                    int have;
                    take.TryGetValue(name, out have);
                    take[name] = have + 1;
                }
                var steps = AssembleAllSteps(false, false, take);
                while (steps.MoveNext()) yield return steps.Current;
                if (g == groups.Length - 1) break;
                var counts = new int[2];
                foreach (var step in Turn(Bolts(carparts, p => false, b => b.name == EngineBlock && own(b.position)), "TIGHTEN", counts)) yield return step;
                log($"satsuma: take: group {g + 1} on, {counts[0]} bolts of the block's parts turned in");
            }
        }

        // The parts MSC has hung on the car on a joint of their own (the doors, the bumpers, the muffler), for a Skyrim
        // save's snapshot (SaveSync): their bolts all the way in or not.
        public List<Snapshot.Hung> Hung()
        {
            var list = new List<Snapshot.Hung>();
            if (car == null) return list;
            var own = car.GetComponent<Rigidbody>();
            foreach (var body in car.GetComponentsInChildren<Rigidbody>())
            {
                var t = body.transform;
                if (body == own || t.GetComponent<Joint>() == null || !IsPartObject(t)) continue;
                var bolts = OwnBolts(t);
                bool tight = bolts.Count > 0;
                foreach (var b in bolts) if (b.Stage.Value < 8) tight = false;
                list.Add(new Snapshot.Hung { Id = t.GetInstanceID(), Name = t.name, Tight = tight });
            }
            return list;
        }

        // A part's own bolts: not those of a part hung on it (a mudflap on a fender), which go with that part.
        static List<Bolt> OwnBolts(Transform part)
        {
            var bolts = new List<Bolt>();
            AddBolts(part, null, bolts);
            bolts.RemoveAll(b => b.Screw == null || Owner(b.Screw.transform, part) != part);
            return bolts;
        }

        // After a Skyrim load (SaveSync): the parts that were hung on the car at the save and lie loose now (their joint
        // broke since, and MSC doesn't go back with Skyrim's load) go on again through their place's own Assembly, as
        // "fit" puts one on, the very same body; the ones bolted up then get their bolts turned all the way in again. One
        // MSC won't take goes onto its slot in the bay (toSlot, GarageMover.PutOnSlot) rather than lying where it fell.
        // goOn: checked before each part (MSC still has Kumpo, no newer load came); false stops the refit there.
        public IEnumerator Refit(List<Snapshot.Hung> saved, Func<Rigidbody, bool> toSlot, Func<bool> goOn)
        {
            probing = false;
            return Building(UnderHold(RefitSteps(saved, toSlot, goOn), true));
        }

        IEnumerator RefitSteps(List<Snapshot.Hung> saved, Func<Rigidbody, bool> toSlot, Func<bool> goOn)
        {
            if (car == null) { log("satsuma: refit: no Satsuma"); yield break; }
            var byId = new Dictionary<int, Transform>();
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
                byId[body.transform.GetInstanceID()] = body.transform;
            var names = new Dictionary<int, string>();
            foreach (var h in saved) names[h.Id] = h.Name;
            // Loose: lying on its own off the car (GarageMover.IsLoosePart), or lying on the car without its joint (the
            // battery in its tray after it came off, LyingOnCar).
            Func<Transform, bool> loose = t => t != null && t.GetComponent<Rigidbody>() != null &&
                (t.IsChildOf(car) ? LyingOnCar(t) : GarageMover.IsLoosePart(t.GetComponent<Rigidbody>()));
            var off = Snapshot.FellOff(saved, id =>
            {
                Transform t;
                bool found = byId.TryGetValue(id, out t) && t != null;
                return Snapshot.OnCarNow(found, found && t.name == names[id], found && loose(t));
            });
            if (off.Count == 0) yield break;
            var pivotVar = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("ItemPivot");
            var pivot = pivotVar != null && pivotVar.Value != null ? pivotVar.Value.transform : null;
            if (pivot == null) { log("satsuma: refit: no ItemPivot"); yield break; }
            holdWanted = true;  // parts go on: the car held for them from here (UnderHold)
            yield return null;
            loosenedFor.Clear();
            loosened.Clear();
            int on = 0;
            var left = new List<string>();
            foreach (var h in off)
            {
                if (car == null || (goOn != null && !goOn())) { left.Add("the rest (stopped: Kumpo handed back, something in his hand, or another load)"); break; }
                var part = byId[h.Id];
                if (part == null) continue;
                // Again just before it's tried: one refitted with the part before (a part on it) is on now, one picked up
                // or hung on the hoist since isn't loose.
                if (!loose(part))
                {
                    if (part.IsChildOf(car)) on++;
                    else left.Add($"{h.Name} (no longer lying loose)");
                    continue;
                }
                // Its empty place: an Assembly on the car (on again since the part came off; looked up for each part, as
                // one refitted before may carry the next one's) that wants a part of its name.
                PlayMakerFSM place = null;
                foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>())
                    if (f.FsmName == "Assembly" && !SatsumaModel.IsAftermarketChoice(f.name) && Wanted(f) == part.name && !HasItsPart(f)) { place = f; break; }
                var tried = new Try();
                if (place != null)
                {
                    // Only this body: not another of its name lying nearer (a spare muffler on a shelf).
                    var only = new Dictionary<string, List<Transform>> { { part.name, new List<Transform> { part } } };
                    loosened.Clear();
                    foreach (var step in Put(place, pivot, tried, only)) yield return step;
                    // What the place turned out first to take it (the battery's cable clamps): back in, on or not.
                    if (loosened.Count > 0)
                    {
                        var back = new int[2];
                        foreach (var step in Turn(new List<Bolt>(loosened), "TIGHTEN", back)) yield return step;
                        loosened.Clear();
                    }
                }
                if (tried.Outcome != SatsumaBuild.Outcome.On || tried.Part == null)
                {
                    var body = part != null ? part.GetComponent<Rigidbody>() : null;
                    bool slotted = body != null && car != null && loose(part) && toSlot != null && toSlot(body);
                    left.Add($"{h.Name} ({(place == null ? "no empty place for it" : tried.Outcome.ToString())}{(slotted ? ", put in the bay instead" : ", left where it lies")})");
                    continue;
                }
                on++;
                if (!h.Tight) continue;
                var counts = new int[2];
                foreach (var step in Turn(OwnBolts(tried.Part), "TIGHTEN", counts)) yield return step;
            }
            log($"satsuma: refit after the load: {on} of {off.Count} parts that came off since the save back on" +
                (left.Count > 0 ? ", not: " + string.Join(", ", left.ToArray()) : ""));
            nextScan = 0f;
        }

        // The car as built, for a Skyrim save's snapshot (SaveSync): the parts on it and every bolt on it with its stage, by
        // their path below the car (SatsumaPlan), so a load in another MSC run can put it back (Restore).
        public void CaptureBuild(Snapshot s)
        {
            // An inactive car finds no parts (Find sees active ones only): no build rather than an empty one.
            if (car == null || !car.gameObject.activeInHierarchy) return;
            var on = new List<Transform>();
            Find(on, lastPlayer);
            s.Parts.AddRange(PathsOf(on));
            var bolts = new List<Bolt>();
            AddBolts(car, null, bolts);
            var paths = BoltPaths(bolts);
            for (int i = 0; i < bolts.Count; i++)
                s.Bolts.Add(new Snapshot.BoltStage { Path = paths[i], Stage = bolts[i].Stage.Value });
            s.Build = true;
        }

        List<string> PathsOf(List<Transform> parts)
        {
            var paths = new List<string>();
            foreach (var t in parts) paths.Add(ModelSender.PathBelow(car, t));
            return SatsumaPlan.Numbered(paths);
        }

        List<string> BoltPaths(List<Bolt> bolts)
        {
            var paths = new List<string>();
            foreach (var b in bolts) paths.Add(ModelSender.PathBelow(car, b.Screw.transform));
            return SatsumaPlan.Numbered(paths);
        }

        const string EngineBlock = "block(Clone)";

        // Each place's fitted copy (what its Assemble switches on: ActivateThis, "discbrake(flxxx)", on the car) with the
        // loose part it takes ("disc brake(Clone)"), for SatsumaPlan.PlaceNames. A place that takes one of two parts
        // (HandChild1 and HandChild2: the gear stick or the GT centre console) says nothing: Wanted gives the stock one,
        // which the copy may not be, so those go by name.
        Dictionary<string, string> PlaceNames()
        {
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (var fsm in Places(GameObject.Find("CARPARTS"), GarageMover.PlayersOwn(), true))
            {
                if (fsm == null || car == null) continue;
                var second = fsm.FsmVariables.FindFsmString("HandChild2");
                if (second != null && !string.IsNullOrEmpty(second.Value)) continue;
                var wanted = Wanted(fsm);
                var copy = fsm.FsmVariables.FindFsmGameObject("ActivateThis");
                if (wanted != null && copy != null && copy.Value != null && copy.Value.transform.IsChildOf(car))
                    pairs.Add(new KeyValuePair<string, string>(copy.Value.name, wanted));
            }
            return SatsumaPlan.PlaceNames(pairs);
        }

        // A part's own way off the car: its Removal FSM's "Remove part" state, as MSC's right click there takes it off.
        HutongGames.PlayMaker.FsmState RemovePart(Transform t)
        {
            var fsm = Fsm(t, "Removal");
            return fsm != null ? fsm.Fsm.GetState("Remove part") : null;
        }

        // After a Skyrim load in another MSC run (SaveSync): MSC started from its own save, so the car is as MSC last saved
        // it, not as the Skyrim save had it. Put back as saved (SatsumaPlan): the parts on it now that the save didn't have
        // come off (their bolts out first, as "satsuma bare" takes them off, then MSC's Remove part), the ones it had go on
        // through their places' own Assembly as "satsuma full" puts them on (only those, from the player's own loose parts,
        // the engine in only when the save had it in), and then every bolt turns to its saved stage, a stage a turn as
        // MSC's wrench turns it. goOn: checked before each part put on (MSC still has Kumpo, his hand empty, no newer load
        // came); false leaves the rest for the next run (RestoreUnfinished). keepOn: no newer load came, checked before each
        // part taken off and each round of bolt turns (neither needs Kumpo's hand), so a restore that stops putting parts on
        // still turns the bolts of what's on to their saved stage and never leaves an extra part on with its bolts out.
        // last: no pass comes after this one, so a stop doesn't hold back the bolts that turn out (see RestoreSteps).
        public IEnumerator Restore(Snapshot saved, Func<bool> goOn, Func<bool> keepOn, bool last = false)
        {
            probing = false;
            RestoreUnfinished = false;
            return Building(UnderHold(Guarded(RestoreSteps(saved, goOn, keepOn, last)), true));
        }

        // The last Restore stopped putting parts on (goOn false) with a newer load not the reason: run it again once Kumpo
        // is free (PlayerLink.AfterLoad), and it carries on from the car as it is.
        public bool RestoreUnfinished { get; private set; }

        IEnumerator RestoreSteps(Snapshot saved, Func<bool> goOn, Func<bool> keepOn, bool last)
        {
            if (car == null || !car.gameObject.activeInHierarchy) { log("satsuma: restore: no Satsuma (or not active)"); yield break; }
            if (saved.Parts.Count == 0)
            {
                // A bare car at the save (MSC's new game) or one not seen: taking everything off a built car is never wanted.
                log("satsuma: restore after the load: the save had no parts on the Satsuma: left as MSC has it");
                yield break;
            }
            var on = new List<Transform>();
            Find(on, lastPlayer);
            var paths = PathsOf(on);
            if (!SatsumaPlan.SameCar(saved.Parts, paths))
            {
                log($"satsuma: restore after the load: none of the {saved.Parts.Count} saved parts' places is on this car ({paths.Count} parts on it): left as MSC has it");
                yield break;
            }
            var looseOf = PlaceNames();
            var plan = SatsumaPlan.Compare(saved.Parts, paths, looseOf);
            if (plan.Remove.Count > 0 || plan.Missing.Count > 0)
            {
                // Parts come off or go on: the car held from here (UnderHold), before the first comes off. Only bolts to turn:
                // left as it is (a turn moves no part).
                holdWanted = true;
                yield return null;
            }
            var left = new List<string>();
            int off = 0;
            if (plan.Remove.Count > 0)
            {
                var byPath = new Dictionary<string, Transform>();
                for (int i = 0; i < paths.Count; i++) byPath[paths[i]] = on[i];
                // A part that can't come off (the block: held by _Motor's bolts, no Removal of its own) keeps what's on it
                // too: stripping it would leave a bare block in the car and its parts loose. The parts it sits on stay (the
                // sub frame: off, it switched its copy off with the block in it, lost to the restores after; SatsumaPlan.Removal).
                var staying = new List<string>();
                var holding = new List<string>();
                Func<string, string, bool> under = (child, parent) =>
                    byPath[child] != null && byPath[parent] != null && byPath[child].IsChildOf(byPath[parent]);
                var removal = SatsumaPlan.Removal(plan.Remove.FindAll(p => byPath[p] != null), p => RemovePart(byPath[p]) != null,
                    under, staying, holding, p => SatsumaPlan.LastName(p) == EngineBlock);
                foreach (var p in staying) left.Add($"{SatsumaPlan.LastName(p)} and what's on it (stays on: no Remove part)");
                foreach (var p in holding) left.Add($"{SatsumaPlan.LastName(p)} (stays on: a part that stays sits on it)");
                var removing = new List<Transform>();
                var bolts = new List<Bolt>();
                foreach (var p in removal)  // deepest first
                {
                    removing.Add(byPath[p]);
                    bolts.AddRange(OwnBolts(byPath[p]));
                }
                var counts = new int[2];
                foreach (var step in Turn(bolts, "UNTIGHTEN", counts)) yield return step;
                var taken = new HashSet<string>();
                foreach (var t in removing)  // deepest first
                {
                    if (car == null) yield break;
                    if (keepOn != null && !keepOn()) { left.Add("the rest of the extra parts (stopped: another load)"); break; }
                    if (t == null || !t.IsChildOf(car) || !t.gameObject.activeInHierarchy) continue;  // came off with one before it
                    var fsm = Fsm(t, "Removal");
                    var state = RemovePart(t);
                    if (state == null || SaveSync.SwitchState == null) { left.Add($"{t.name} (stays on: no Remove part)"); continue; }
                    SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                    string loose;
                    taken.Add(looseOf.TryGetValue(t.name, out loose) && loose != null ? loose : LooseName(t.name));
                    yield return null;
                    yield return null;
                }
                foreach (var step in ASecond()) yield return step;
                if (car == null) yield break;
                // What did come off, and what is still on besides the parts named as staying with what's on them: one
                // below a part that couldn't come off, or whose Remove part didn't take it off, by the highest still on.
                var stillOn = new List<string>();
                int stayed = 0;
                foreach (var p in plan.Remove)
                {
                    var t = byPath[p];
                    if (t == null || !t.IsChildOf(car) || !t.gameObject.activeInHierarchy) continue;
                    if (holding.Contains(p) || staying.Exists(st => p == st || under(p, st))) stayed++;
                    else stillOn.Add(p);
                }
                off = plan.Remove.Count - stayed - stillOn.Count;
                if (stayed > staying.Count + holding.Count) left.Add($"those {staying.Count} stay on with {stayed - staying.Count - holding.Count} more on them");
                if (stillOn.Count > 0)
                {
                    var tops = SatsumaPlan.Tops(stillOn, under);
                    var named = new List<string>();
                    foreach (var top in tops)
                        if (named.Count < 12) named.Add(SatsumaPlan.LastName(top.Key) + (top.Value > 0 ? $" and {top.Value} on it" : ""));
                    left.Add($"{stillOn.Count} more extra parts still on: {string.Join(", ", named.ToArray())}{(tops.Count > named.Count ? $", {tops.Count - named.Count} more" : "")}");
                }
                Rehome(GameObject.Find("CARPARTS"), GarageMover.PlayersOwn(), taken);
            }
            int missing = plan.Missing.Count;
            bool stopped = false;  // goOn said no once: Kumpo may be free again by the end, the rest still waits
            Func<bool> going = () => { if (goOn != null && !goOn()) stopped = true; return !stopped; };
            if (missing > 0 && going())
            {
                var take = new Dictionary<string, int>(plan.Fit);
                var steps = AssembleAllSteps(false, take.ContainsKey(EngineBlock), take, going);
                while (steps.MoveNext()) yield return steps.Current;
                if (car == null) yield break;
            }
            // What is on now: the parts still missing, and the bolts to turn.
            for (int i = 0; i < 5; i++) yield return null;
            if (car == null) yield break;
            Find(on, lastPlayer);
            var after = SatsumaPlan.Compare(saved.Parts, PathsOf(on), looseOf);
            // Stopped with parts still to go on: another pass comes. Stopped once the last one was on: nothing waits.
            stopped = stopped && after.Missing.Count > 0;
            if (stopped) left.Add("stopped putting parts on (Kumpo handed back, something in his hand, or another load)");
            var notOn = new List<string>();
            foreach (var p in after.Missing) if (notOn.Count < 12) notOn.Add(SatsumaPlan.LastName(p));
            int set = 0, notThere = 0, unknown = 0;
            if (keepOn == null || keepOn())
            {
                var bolts = new List<Bolt>();
                AddBolts(car, null, bolts);
                var boltPaths = BoltPaths(bolts);
                var byPath = new Dictionary<string, Bolt>();
                for (int i = 0; i < bolts.Count; i++) byPath[boltPaths[i]] = bolts[i];
                var found = new List<Bolt>();
                var now = new List<int>();
                var target = new List<int>();
                var partOf = new List<string>();
                var hangs = new HashSet<string>();
                foreach (var b in saved.Bolts)
                {
                    Bolt bolt;
                    if (!byPath.TryGetValue(b.Path, out bolt)) { unknown++; continue; }  // on a part not put back
                    var owner = Owner(bolt.Screw.transform, car);
                    string id = owner.GetInstanceID().ToString();
                    if (owner.GetComponent<Joint>() != null) hangs.Add(id);
                    found.Add(bolt);
                    now.Add(bolt.Stage.Value);
                    target.Add(b.Stage);
                    partOf.Add(id);
                }
                // A door, a seat or a fender saved on with every bolt out would drop as its bolts came out.
                int kept = SatsumaPlan.KeepHanging(now, target, partOf, hangs.Contains);
                if (kept > 0) left.Add($"{kept} parts saved with every bolt out keep their tightest bolt (MSC drops them as their bolts come out)");
                // Stopped with parts still to go on: their bolts only turn in for now. A seat loosened to its saved stage
                // was knocked off as the next pass put the other seat on beside it; the pass that finishes turns them out, and
                // so does the last one tried (none comes after it to do that).
                var todo = new List<KeyValuePair<Bolt, int>>();
                int later = 0;
                for (int i = 0; i < found.Count; i++)
                {
                    if (now[i] == target[i]) continue;
                    if (stopped && !last && target[i] < now[i]) { later++; continue; }
                    todo.Add(new KeyValuePair<Bolt, int>(found[i], target[i]));
                }
                if (later > 0) left.Add($"{later} bolts turn out to their saved stage once every part is on");
                else if (stopped && last) left.Add("the last pass tried: every bolt turned to its saved stage");
                int before = todo.Count;
                Doing("turning bolts to their saved stages");
                turning = true;
                for (int i = 0; i < MaxTurns && todo.Count > 0 && (keepOn == null || keepOn()); i++)
                {
                    foreach (var kv in todo)
                    {
                        var turn = SatsumaPlan.Turn(kv.Key.Stage.Value, kv.Value);
                        if (turn != null) TurnBolt(kv.Key.Screw, turn);
                    }
                    for (float next = Time.realtimeSinceStartup + TurnEvery; Time.realtimeSinceStartup < next; ) yield return null;
                    todo.RemoveAll(kv => kv.Key.Screw == null || kv.Key.Stage.Value == kv.Value);
                }
                turning = false;
                set = before - todo.Count;
                notThere = todo.Count;
            }
            if (missing == 0 && plan.Remove.Count == 0 && set == 0 && notThere == 0 && left.Count == 0 && after.Missing.Count == 0)
                // MSC's own save had the car as at Skyrim's save (it saved itself when Skyrim went away): nothing to do.
                log($"satsuma: restore after the load: nothing to put back, the Satsuma is as at the save ({plan.Kept} parts on" +
                    $"{(unknown > 0 ? $", {unknown} saved bolts not on the car" : "")})");
            else log($"satsuma: restore after the load: {Math.Max(0, missing - after.Missing.Count)} of {missing} parts put on, {off} of {plan.Remove.Count} taken off, " +
                $"{plan.Kept} on already; {set} bolts turned to their saved stage{(notThere > 0 ? $", {notThere} didn't get there" : "")}" +
                $"{(unknown > 0 ? $", {unknown} saved bolts not on the car" : "")}" +
                (notOn.Count > 0 ? $"; not on: {string.Join(", ", notOn.ToArray())}{(after.Missing.Count > notOn.Count ? ", ..." : "")}" : "") +
                (left.Count > 0 ? "; " + string.Join(", ", left.ToArray()) : ""));
            RestoreUnfinished = stopped && (keepOn == null || keepOn()) && after.Missing.Count > 0;
            nextScan = 0f;
        }

        // A spike command's steps with PartSetBuilding set meanwhile, however it ends ("satsuma ready" wraps all of
        // its own in it, so the test kit's pr.satsuma answers once the fill is done too).
        public IEnumerator Building(IEnumerator steps)
        {
            buildingAt = Time.realtimeSinceStartup;
            buildingFrame = Time.frameCount;
            while (steps.MoveNext())
            {
                buildingAt = Time.realtimeSinceStartup;
                buildingFrame = Time.frameCount;
                yield return steps.Current;
            }
            buildingAt = -10f;
        }

        IEnumerator AssembleSteps(string[] triggers)
        {
            if (car == null) { log("satsuma: not found"); yield break; }
            var pivotVar = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("ItemPivot");
            var pivot = pivotVar != null && pivotVar.Value != null ? pivotVar.Value.transform : null;
            if (pivot == null) { log("satsuma: no ItemPivot"); yield break; }
            int on = 0;
            var loosePart = LooseParts();
            loosenedFor.Clear();
            loosened.Clear();
            foreach (var name in triggers)
            {
                var trigger = FindBelow(car, name);
                var fsm = trigger != null ? Fsm(trigger, "Assembly") : null;
                if (fsm == null || !trigger.gameObject.activeInHierarchy)
                {
                    log($"satsuma: {name}: {(trigger == null ? "no such trigger" : fsm == null ? "no Assembly FSM" : "off (on already)")}");
                    continue;
                }
                var tried = new Try();
                foreach (var step in Put(fsm, pivot, tried, loosePart)) yield return step;
                if (tried.Outcome == SatsumaBuild.Outcome.On) on++;
            }
            log($"satsuma: {on} of {triggers.Length} parts put on");
            nextScan = 0f;
        }

        const int MaxPasses = 20;       // a stock car goes together in about 8 (each pass bolts what the next hangs on)
        const float Settle = 0.5f;      // seconds a part has to stay hung before it counts as on
        const float TurnEvery = 0.35f;  // seconds between a bolt's turns (MSC's wrench turns one a stage every 0.28 s)
        const int MaxTurns = 12;        // a bolt has 8 stages; a few turns more for one that missed a TIGHTEN mid-turn

        // Spike command "satsuma full": a whole stock car, built and bolted. Each pass puts every part lying loose on,
        // trigger by trigger as in "satsuma half", then tightens every bolt of the fitted parts all the way, as MSC's
        // wrench does (its TIGHTEN, a stage a turn), and goes again until a pass puts nothing on: what hangs on a
        // bolted part (the suspension and the steering on the subframe, the wheels on the brakes) and a part's own
        // places (the cylinder head's on the block) only take their parts once that is on and tight. The triggers
        // are the car's and the loose parts' (CARPARTS), so the engine is built on its block before the block goes in.
        // Stock only: the aftermarket choice of a place that has a stock one stays empty (SatsumaModel), and a part
        // comes only from MSC's home or Skyrim's island (the bay), never a shop's or the junkyard's.
        // The car is held for the whole build where it is, upright and lifted over the ground under its wheel places
        // (HoldUp), and let down onto its wheels at the end (EndHold). A part that went on and fell off again isn't put
        // on twice (SatsumaBuild), so the build always ends; it logs every empty place and why. leaveLoose: every
        // bolt turned all the way out again at the end, the parts still on (for testing the bolting).
        // probe: the watch and probe lines below (costly each frame: for finding out why a part won't stay on).
        // withEngine false: the engine is built on its block but the block stays loose (for the hoist to put it in).
        public IEnumerator AssembleAll(bool leaveLoose = false, bool probe = false, bool withEngine = true)
        {
            probing = probe;
            return Building(UnderHold(Guarded(AssembleAllSteps(leaveLoose, withEngine))));
        }

        IEnumerator Guarded(IEnumerator steps)
        {
            try { while (steps.MoveNext()) yield return steps.Current; }
            finally { guarding = false; }
        }

        // A build's steps under the hold: the car taken at the top (HoldUp; lazy: only once the steps say parts will come
        // off or go on, holdWanted, so a refit or a restore with nothing to put on leaves the car as it is) and set down
        // onto its wheels, or left on its stand, at the end (EndHold); stopped from inside (an exception, a load), let go
        // of where it is. A build run inside another's (Ready's AssembleAll, and its battery through Assemble) runs under
        // that one's hold. Held: "satsuma half/full/ready", a refit and a restore after a load (not with Kumpo in the
        // driver's seat: Seated). Not held: "satsuma bare" (it takes parts off, the car stays on what it stands on),
        // "satsuma tip" (it throws the car on purpose), "fit".
        int heldDepth;
        bool holdWanted;

        public IEnumerator UnderHold(IEnumerator steps, bool lazy = false)
        {
            if (heldDepth > 0)
            {
                while (steps.MoveNext()) yield return steps.Current;
                yield break;
            }
            bool took = false, seated = false;
            holdWanted = false;
            try
            {
                if (!lazy)
                {
                    took = true;
                    foreach (var step in HoldUp()) yield return step;
                }
                while (true)
                {
                    if (!took && !seated && holdWanted)
                    {
                        if (Seated()) seated = true;
                        else
                        {
                            took = true;
                            foreach (var step in HoldUp()) yield return step;
                        }
                    }
                    bool more;
                    heldDepth++;
                    try { more = steps.MoveNext(); }
                    finally { heldDepth--; }
                    if (!more) break;
                    yield return steps.Current;
                }
                if (took) foreach (var step in EndHold()) yield return step;  // set down, or left on its stand with a wheel off
            }
            finally { if (took) LetGoAtEnd(); }
        }

        // Kumpo sits in the driver's seat (a quickload on a road, the refit putting a lost bumper back on): a load's refit
        // or restore goes on without the hold, as it did before it, rather than lifting the car with him in it. The debug
        // builds (half, full, ready) hold it all the same.
        public Func<bool> PlayerIn;

        bool Seated()
        {
            if (PlayerIn == null || !PlayerIn()) return false;
            log("satsuma: hold: Kumpo sits in the car: the build goes on without holding it");
            return true;
        }

        // guarding: a full build (satsuma full/ready), not a load's restore, which keeps its old ways: the lids shut first
        // and a part's place cleared are for a build that puts every part on at once. Both hold the car (UnderHold).
        bool guarding;

        // How long the build may go without a step before the hold takes it as stopped from outside (MSC's pause aside:
        // its physics steps every few minutes there). Long enough for a hitch, short enough that a car driven off after a
        // stopped build isn't held long.
        const float GuardIdle = 5f;

        // A build (or bare) is running: a second one at once would take the hand and the parts from it.
        public bool Busy => Time.realtimeSinceStartup - buildingAt < 1f;

        bool probing;

        sealed class Placed
        {
            public PlayMakerFSM Place;
            public string Wanted;  // the loose part's name, as take counts it
            public Transform Part;
        }

        sealed class Try
        {
            public SatsumaBuild.Outcome Outcome = SatsumaBuild.Outcome.StayedInHand;
            public string State;
            public Transform Part;  // the part as it is on (hung, or the copy MSC switched on), null = not found
        }

        // The probe of "satsuma full" (why fitted parts come off again): every place that took its part is watched each
        // frame until its trigger comes back on, logged with how long after, the pass, whether bolts were turning, the
        // part's Removal state and the body's speed; the body's speed once a second while building, too.
        sealed class Fitted
        {
            public PlayMakerFSM Trigger;
            public Transform Part;
            public float At;
            public int Pass;
            public string Removal = "-";
            public string Seen;  // a probed place's last state line
        }

        // Probed closely (the copy-type places that don't stay on, the dashboard that falls off after 4 s): their
        // trigger's states from ASSEMBLE on, then for ProbeFor seconds every change of the trigger, its copy, its
        // database entry and every FSM on the part.
        static readonly string[] Probed = { "subframe", "trailarm", "dashboard" };
        const float ProbeFor = 10f;

        static string ProbeKey(string trigger)
        {
            foreach (var k in Probed) if (trigger.Replace("_", "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return k;
            return null;
        }

        // A probed place now: its trigger's FSM state, its copy, the database entries named like it, the part's FSMs.
        string ProbeLine(PlayMakerFSM trigger, Transform part, string wanted)
        {
            var key = ProbeKey(trigger.name);
            var sb = new System.Text.StringBuilder();
            sb.Append($"trigger {(trigger.gameObject.activeInHierarchy ? "on" : "off")} in {trigger.ActiveStateName}");
            if (wanted != null && car != null)
            {
                var copy = CopyOf(trigger, wanted, true);
                sb.Append($", copy {(copy == null ? "none" : copy.gameObject.activeInHierarchy ? "on" : copy.gameObject.activeSelf ? "on but its parent off" : "off")}");
            }
            var db = GameObject.Find("Database");
            if (db != null)
                foreach (var t in db.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Replace(" ", "").Replace("_", "").IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var data = Fsm(t, "Data");
                    var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
                    if (installed != null) sb.Append($", {t.name} installed {installed.Value} ({data.ActiveStateName})");
                }
            if (part != null)
                foreach (var f in part.GetComponents<PlayMakerFSM>())
                    sb.Append($", {f.FsmName} {(f.enabled ? f.ActiveStateName : "off")}");
            return sb.ToString();
        }

        const float WatchAfter = 60f;  // seconds the fitted parts stay watched after the build
        readonly List<Fitted> fitted = new List<Fitted>();
        int buildPass;
        bool turning;
        float nextBodyLog, watchUntil;

        void Watch()
        {
            if (fitted.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            if (car == null || (now - buildingAt > 1f && now > watchUntil)) { fitted.Clear(); return; }  // a build stopped from outside never resets buildingAt
            var body = car.GetComponent<Rigidbody>();
            string Motion() => body == null ? "no body" : $"body {body.velocity.magnitude:0.00} m/s, {body.angularVelocity.magnitude:0.00} rad/s{(body.isKinematic ? ", kinematic" : "")}, y {car.position.y:0.00}";
            if (buildingAt > 0f && now >= nextBodyLog)
            {
                nextBodyLog = now + 1f;
                log($"satsuma: watch: pass {buildPass}{(turning ? ", bolts turning" : "")}: {Motion()}");
            }
            for (int i = fitted.Count - 1; i >= 0; i--)
            {
                var f = fitted[i];
                if (f.Trigger == null) { fitted.RemoveAt(i); continue; }
                if (ProbeKey(f.Trigger.name) != null && now - f.At < ProbeFor)
                {
                    var line = ProbeLine(f.Trigger, f.Part, Wanted(f.Trigger));
                    if (line != f.Seen) log($"satsuma: probe: {f.Trigger.name} +{now - f.At:0.00} s: {line}");
                    f.Seen = line;
                }
                if (f.Part != null)
                {
                    var removal = Fsm(f.Part, "Removal");
                    var state = removal != null ? (removal.enabled ? removal.ActiveStateName : "off") : "none";
                    if (state != f.Removal && state.IndexOf("Remove", StringComparison.OrdinalIgnoreCase) >= 0)
                        log($"satsuma: watch: {f.Trigger.name}: Removal {f.Removal} -> {state} {now - f.At:0.00} s after it went on");
                    f.Removal = state;
                }
                if (!f.Trigger.gameObject.activeInHierarchy) continue;
                log($"satsuma: watch: {f.Trigger.name} back on {now - f.At:0.00} s after its part went on (pass {f.Pass}, now pass {buildPass}" +
                    $"{(turning ? ", bolts turning" : "")}), its part {(f.Part == null ? "gone" : f.Part.IsChildOf(car) ? "still on the car" : "off at " + f.Part.position)}" +
                    $", its Removal last in {f.Removal}, {Motion()}");
                fitted.RemoveAt(i);
            }
        }

        // take: only these loose parts (by name, how many of each), for Restore: the places that want another are passed
        // over, any place may take one (aftermarket ones too, NotStock), and the car isn't tuned (valves, spark) or
        // reported place by place after. goOn (Restore's): checked before each place and each pass; false ends the build there.
        IEnumerator AssembleAllSteps(bool leaveLoose, bool withEngine, Dictionary<string, int> take = null, Func<bool> goOn = null)
        {
            if (car == null) { log("satsuma: not found"); yield break; }
            var pivotVar = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("ItemPivot");
            var pivot = pivotVar != null && pivotVar.Value != null ? pivotVar.Value.transform : null;
            if (pivot == null) { log("satsuma: no ItemPivot"); yield break; }
            var carparts = GameObject.Find("CARPARTS");
            var own = GarageMover.PlayersOwn();
            var build = new SatsumaBuild();
            guarding = take == null;
            fitted.Clear();
            lidsStuck.Clear();
            loosenedFor.Clear();
            loosened.Clear();
            turning = false;
            int pass = 0, turned = 0;
            engineIn = !withEngine;  // left out: as if in, so it's never tried
            engineTries = 0;
            camshaftTried = false;
            awayStock = null;
            loggedAway.Clear();
            var stuck = new HashSet<int>();
            bool anyPlace = take != null;
            entryPlaces = new Dictionary<GameObject, int>();
            foreach (var fsm in Places(carparts, own, anyPlace))
            {
                var entry = fsm != null ? ThisPart(fsm) : null;
                if (entry == null) continue;
                int n;
                entryPlaces.TryGetValue(entry, out n);
                entryPlaces[entry] = n + 1;
            }
            bool wheelsAnyway = false;  // a pass with nothing else to do lets the wheels on one by one
            var recovered = new HashSet<int>();  // places whose half-mounted part was taken off this build (once each)
            // A restore's parts that went on: one that came off again (a bumper knocked off as its own bolts went in, the
            // car settling) gives its count back to take, or no later pass fits it again.
            var placed = new List<Placed>();
            Func<bool> stopped = () => goOn != null && !goOn();
            // The car is held for the whole build by the build around this (UnderHold), upright and lifted over the ground under
            // its wheel places: a door shut on a car on its roof met the car's own frame, a fender put on a car on its belly
            // met the floor, a wheel fitted onto a car on its belly threw that corner up.
            if (car == null) yield break;
            while (++pass <= MaxPasses && car != null && !stopped())
            {
                buildPass = pass;
                bool wheelsWaited = false;
                Doing($"pass {pass}, looking for half-mounted parts");
                foreach (var step in TakeOffHalfMounted(carparts, own, recovered)) yield return step;
                if (car == null) break;
                if (guarding) foreach (var step in ShutLids()) yield return step;
                if (car == null) break;
                Doing($"pass {pass}, choosing places");
                for (int i = placed.Count - 1; i >= 0; i--)
                {
                    // Off again only when both say so: the radiator's place reads empty with its part on (its database entry).
                    var p = placed[i];
                    bool partOn = p.Part != null && p.Part.gameObject.activeInHierarchy && !LyingOnCar(p.Part) && (car != null && p.Part.IsChildOf(car) || OnAPart(p.Part));
                    if (partOn || (p.Place != null && HasItsPart(p.Place))) continue;
                    placed.RemoveAt(i);
                    take[p.Wanted]++;
                    log($"satsuma: restore: {p.Wanted} came off {(p.Place != null ? p.Place.name : "its place")} again, tried once more");
                }
                var near = own;
                var loosePart = LooseParts(near);  // once a pass: a lookup per trigger was hundreds of scene scans a frame
                StockFromAway(loosePart);
                int on = 0, tried = 0;
                var places = Places(carparts, near, anyPlace);
                var heldBy = HeldBack(places, loosePart, build, stuck);
                foreach (var fsm in places)
                {
                    if (stopped()) break;
                    if (fsm == null || !fsm.gameObject.activeInHierarchy) continue;
                    var wanted = Wanted(fsm);
                    if (wanted == null || Loose(loosePart, wanted) == null) continue;
                    int left;
                    if (take != null && (!take.TryGetValue(wanted, out left) || left <= 0)) continue;
                    int id = fsm.GetInstanceID();
                    if (!build.ShouldTry(id) || stuck.Contains(id) || HasItsPart(fsm)) continue;
                    var waits = WaitsFor(fsm);
                    if (waits == null) { var ownPart = ThisPart(fsm); string first; if (ownPart != null && heldBy.TryGetValue(ownPart, out first)) waits = first; }
                    if (waits == null && fsm.name == CamshaftChainPlace && !CamshaftGearBolted(fsm)) waits = "the camshaft gear on and bolted, to time it";
                    if (waits == null && fsm.name == TimingCoverPlace)
                    {
                        var chainPlace = places.Find(f => f != null && f.name == CamshaftChainPlace && f.gameObject.activeInHierarchy);
                        if (chainPlace != null && !HasItsPart(chainPlace) && !CamshaftTimed(chainPlace) && !camshaftTried) waits = "the camshaft timed (the cover closes in its gear)";
                    }
                    bool wheel = fsm.name.StartsWith(WheelPlace, StringComparison.Ordinal);
                    if (waits == null && wheel && !wheelsAnyway && !WheelsReady(places))
                    {
                        waits = "every wheel's brake on and bolted, to fit the four on one lift";
                        wheelsWaited = true;
                    }
                    if (waits == null && !wheelsAnyway && Array.IndexOf(OffTheGround, fsm.name) >= 0 && OnItsBelly(places))
                    {
                        waits = "the car on its wheels or held up (lying on its belly, it reaches the ground)";
                        wheelsWaited = true;
                    }
                    if (waits != null) { build.Tried(id, SatsumaBuild.Outcome.Waiting, waits); continue; }
                    if (fsm.name == CamshaftChainPlace && !CamshaftTimed(fsm)) foreach (var step in TimeCamshaft(fsm)) yield return step;
                    if (Array.IndexOf(BoltUpFirst, fsm.name) >= 0)
                    {
                        var before = new int[2];
                        foreach (var step in Turn(PassBolts(carparts, near, take != null, !engineIn), "TIGHTEN", before)) yield return step;
                        if (before[0] > 0) log($"satsuma: full: {before[0]} bolts turned in before {fsm.name} closes them in");
                    }
                    tried++;
                    var t = new Try();
                    foreach (var step in Put(fsm, pivot, t, loosePart)) yield return step;
                    build.Tried(id, t.Outcome, t.State != null ? "its FSM in " + t.State : null);
                    // An action of its Assemble fails: trying again only costs Put's 3 s every pass.
                    if (t.Outcome == SatsumaBuild.Outcome.StayedInHand && t.State != null && t.State.StartsWith("Assemble")) stuck.Add(id);
                    if (t.Outcome == SatsumaBuild.Outcome.On && probing)
                        fitted.Add(new Fitted { Trigger = fsm, Part = t.Part, At = Time.realtimeSinceStartup, Pass = pass });
                    if (t.Outcome == SatsumaBuild.Outcome.On) on++;
                    if (t.Outcome == SatsumaBuild.Outcome.On && take != null) { take[wanted]--; placed.Add(new Placed { Place = fsm, Wanted = wanted, Part = t.Part }); }
                    // A part MSC hangs on a joint (the fenders, the bumpers, the bootlid, the doors, the seats) holds by its
                    // InitialAttachForce until its bolts are in: 200 for a fender, which broke as its own mudflap went on
                    // and the next parts went on beside it. Bolted up at once, as a player does before going on (BoltCheck
                    // then holds it at 100 a turn of tightness).
                    if (t.Outcome == SatsumaBuild.Outcome.On && t.Part != null && t.Part.GetComponent<Joint>() != null)
                    {
                        var itsBolts = new List<Bolt>();
                        AddBolts(t.Part, null, itsBolts);
                        var counts = new int[2];
                        foreach (var step in Turn(itsBolts, "TIGHTEN", counts)) yield return step;
                        turned += counts[0];
                    }
                }
                if (car == null || stopped()) break;  // a load mid-pass
                var bolts = new int[2];
                foreach (var step in Turn(PassBolts(carparts, near, take != null, !engineIn), "TIGHTEN", bolts)) yield return step;
                turned += bolts[0];
                // The camshaft timed as soon as its gear is bolted, not when its chain's turn comes: the timing cover went on
                // over the gear in between (the chain waiting for its own parts), and the gear's bolt then turned it no more.
                foreach (var chainPlace in places)
                    if (chainPlace != null && chainPlace.name == CamshaftChainPlace && chainPlace.gameObject.activeInHierarchy && !HasItsPart(chainPlace)
                        && CamshaftGearBolted(chainPlace) && !CamshaftTimed(chainPlace))
                        foreach (var step in TimeCamshaft(chainPlace)) yield return step;
                log($"satsuma: full, pass {pass}: {on} of {tried} parts put on, {bolts[0]} bolts tightened{(bolts[1] > 0 ? $", {bolts[1]} still loose" : "")}");
                if (!engineIn && engineTries < MaxEngineTries)
                {
                    var engine = new int[2];
                    foreach (var step in EngineIn(near, engine)) yield return step;
                    if (car == null) break;
                    turned += engine[1];
                    bolts[0] += engine[1];
                    if (engine[0] == 1) { engineIn = true; on++; }  // hung on the car: what goes on the engine comes next pass
                }
                if (on == 0 && bolts[0] == 0)  // nothing went on and nothing new got bolted: nothing more will
                {
                    if (!wheelsWaited || wheelsAnyway) break;
                    wheelsAnyway = true;  // but a wheel waited for another's brake that never came: each on its own then
                }
            }
            if (car == null) yield break;
            if (take != null)
            {
                log($"satsuma: restore: {build.PutOn} parts put on in {Math.Min(pass, MaxPasses)} passes, {turned} bolts tightened");
                // The places still empty that wanted one of the save's parts, and why (waiting, no loose part, refused).
                var still = new List<SatsumaBuild.Empty>();
                foreach (var fsm in Places(carparts, own, true))
                {
                    var wanted = fsm != null ? Wanted(fsm) : null;
                    int want;
                    if (wanted != null && take.TryGetValue(wanted, out want) && want > 0 && fsm.gameObject.activeInHierarchy && !HasItsPart(fsm))
                        still.Add(new SatsumaBuild.Empty { Id = fsm.GetInstanceID(), Trigger = fsm.name, Part = wanted });
                }
                foreach (var line in build.Summary(still)) log($"satsuma: restore: empty, {line}");
                nextScan = 0f;
                yield break;
            }
            foreach (var step in TuneValves()) yield return step;
            if (car == null) yield break;
            foreach (var step in TimeSpark()) yield return step;
            if (car == null) yield break;
            if (leaveLoose)
            {
                var bolts = new int[2];
                foreach (var step in Turn(Bolts(carparts, own), "UNTIGHTEN", bolts)) yield return step;
                if (car == null) yield break;
                log($"satsuma: full, loose: {bolts[0]} bolts turned out again");
            }
            Doing("done, between passes and ready's steps");
            nextScan = 0f;
            for (int i = 0; i < 5; i++) yield return null;
            if (car == null) yield break;
            var onCar = new List<Transform>();
            Find(onCar, lastPlayer);
            watchUntil = Time.realtimeSinceStartup + WatchAfter;
            log($"satsuma: full: {build.PutOn} parts put on in {Math.Min(pass, MaxPasses)} passes, {turned} bolts tightened, {onCar.Count} parts on the car");
            WheelGaps(LooseParts(own), build);
            var empty = new List<SatsumaBuild.Empty>();
            foreach (var fsm in Places(carparts, own))
            {
                var wanted = Wanted(fsm);
                if (fsm.gameObject.activeInHierarchy && wanted != null && !HasItsPart(fsm))
                    empty.Add(new SatsumaBuild.Empty { Id = fsm.GetInstanceID(), Trigger = fsm.name, Part = wanted });
            }
            foreach (var line in build.Summary(empty)) log($"satsuma: full: empty, {line}");
            // A stock part a place waited for that nothing loose matched: where objects of that name are, and why each isn't
            // taken (only the stock car's own: the wheels, the engine's parts).
            var missing = new HashSet<string>();
            foreach (var e in empty)
                if (build.WhyEmpty(e.Id) == SatsumaBuild.NoPart && (e.Trigger.StartsWith("TriggerWheel") || e.Trigger.StartsWith("Trigger_motor"))) missing.Add(e.Part);
            var shown = new Dictionary<string, int>();
            if (missing.Count > 0)
                foreach (Transform t in Resources.FindObjectsOfTypeAll(typeof(Transform)))
                {
                    if (!missing.Contains(t.name) || t.gameObject.hideFlags != HideFlags.None || GameObject.Find("/" + t.root.name) == null) continue;  // not prefabs (their roots aren't in the scene)
                    int n;
                    shown.TryGetValue(t.name, out n);
                    if (n >= 8) continue;
                    shown[t.name] = n + 1;
                    var mount = t.parent;
                    while (mount != null && !mount.CompareTag("PART")) mount = mount.parent;
                    log($"satsuma: full: {t.name} at {t.position} under {(t.parent != null ? ModelSender.PathBelow(t.root, t.parent) : "nothing")} ({t.root.name}): " +
                        $"{(t.gameObject.activeInHierarchy ? "active" : "inactive")}, tag {t.tag}, {(t.GetComponent<Rigidbody>() != null ? "a body" : "no body")}, " +
                        $"{(own(t.position) ? "the player's" : "not the player's")}{(mount != null ? ", mounted on " + mount.name : "")}{(t.IsChildOf(car) ? ", on the car" : "")}");
                }
        }

        const int MaxEngineTries = 3;
        bool engineIn;
        int engineTries;

        // The engine into the car, as MSC's hoist lowers it in: the car's Trigger_motor1..3 (on the subframe's copy, so
        // only once that is on) each wait for a point on the block (their FSM's Trigger: the block's _Trigger1..3) within
        // their DistanceTolerance (0.1 m), then show their mount bolt; the bolts tight, the block's database entry is
        // Bolted. So the built block (CARPARTS, loose) is turned and moved so its three points meet the car's, held still
        // (kinematic) there, and the mount bolts tightened. A scripted line-up for "satsuma full": the hoist a player uses
        // is another matter. done[0]: the block's database entry says bolted.
        IEnumerable EngineIn(Predicate<Vector3> own, int[] result)
        {
            var held = new BlockHeld { Car = car, Released = Released };
            try { foreach (var step in EngineInSteps(own, result, held)) yield return step; }
            finally { held.Undo(); }
        }

        // What a line-up changed on the block that must go back however it ends (a build stopped mid-turn disposes it
        // here): its colliders on, and a block not hung on the car back as it lay (one taken out switched off goes back
        // under its old parent, switched off again); one hung on the car gets its own body back (Released).
        sealed class BlockHeld
        {
            public Transform Car, Block, Parent, Lost, LostParent;
            public bool LostOn = true, Kinematic;
            public Vector3 Position;
            public Quaternion Rotation;
            public Rigidbody Body;
            public readonly List<Collider> Colliders = new List<Collider>();
            public Action<Transform, Rigidbody, bool> Released;
            bool done;

            // True: the block hangs on the car.
            public bool Undo()
            {
                var b = Block != null ? Block : Lost;
                bool hung = b != null && Car != null && b.IsChildOf(Car);
                if (done) return hung;
                done = true;
                foreach (var c in Colliders) if (c != null) c.enabled = true;
                if (hung && Block != null) Released?.Invoke(Block, Body, Kinematic);
                if (b == null || hung) return hung;
                b.SetParent(b == Lost ? LostParent : Parent, true);
                if (Block != null)
                {
                    Block.position = Position;
                    Block.rotation = Rotation;
                    if (Body != null) Body.isKinematic = Kinematic;
                }
                if (b == Lost && !LostOn) b.gameObject.SetActive(false);
                return false;
            }
        }

        IEnumerable EngineInSteps(Predicate<Vector3> own, int[] result, BlockHeld held)
        {
            result[0] = result[1] = 0;
            Doing("lining the engine up on its mounts");
            var mounts = new List<PlayMakerFSM>();
            for (int n = 1; n <= 3; n++)
            {
                var t = FindActiveBelow(car, "Trigger_motor" + n);
                var f = t != null ? Fsm(t, "Assembly") : null;
                if (f == null) yield break;  // the subframe (and its _Motor) isn't on yet: not a try
                mounts.Add(f);
            }
            var points = new List<Transform>();
            foreach (var f in mounts)
            {
                var p = f.FsmVariables.FindFsmGameObject("Trigger");
                if (p == null || p.Value == null) { log($"satsuma: full: engine: {f.name} names no point of the block"); yield break; }
                points.Add(p.Value.transform);
            }
            // The block on the car but switched off: an older restore took the sub frame off with the block in it (MSC
            // still has it fitted), and the sub frame went on again without it. Taken out where it is and switched on, it
            // goes in as a loose one would; put back as it was, switched off on the car, if it doesn't. The log says which
            // of it was off (itself, or a part above it) and why one is left there, for a playtest to tell which case it was.
            if (points[0].IsChildOf(car))
            {
                var fitted = points[0];
                while (fitted != null && fitted != car && fitted.name != EngineBlock) fitted = fitted.parent;
                if (fitted == null || fitted == car || fitted.gameObject.activeInHierarchy) { result[0] = 1; yield break; }  // the block is in already
                engineTries++;
                var off = new List<string>();
                if (!fitted.gameObject.activeSelf) off.Add("itself off");
                for (var a = fitted.parent; a != null && a != car; a = a.parent)
                    if (!a.gameObject.activeSelf) { off.Add($"{a.name} above it off"); break; }
                if (off.Count == 0) off.Add("the car's own part above it off");
                var where = $"{fitted.name} switched off on the car under {ModelSender.PathBelow(car, fitted.parent)} ({string.Join(", ", off.ToArray())})";
                bool tagged = fitted.CompareTag("PART"), hasBody = fitted.GetComponent<Rigidbody>() != null;
                if (!tagged || !hasBody || !own(fitted.position))
                {
                    log($"satsuma: full: engine: {where}: left there ({(!tagged ? "tagged " + fitted.tag + ", not a part" : !hasBody ? "no body of its own" : "not the player's")})");
                    yield break;
                }
                // Its joint to the car (a fitted block hangs on one) stays on it switched off: switched on again out of
                // the car it would tie the car to the block held still below, and a second one MSC adds as it hangs it
                // again would leave Released reading the stale one. Gone before it is switched on.
                int joints = 0, stale = 0;
                foreach (var j in fitted.GetComponents<Joint>())
                {
                    joints++;
                    if (j.connectedBody != null && j.connectedBody.transform.IsChildOf(fitted)) continue;
                    UnityEngine.Object.DestroyImmediate(j);
                    stale++;
                }
                log($"satsuma: full: engine: {where}: taken out and switched on to go in again ({joints} joints on it, {stale} to the car or the world taken off)");
                held.Lost = fitted;
                held.LostParent = fitted.parent;
                held.LostOn = fitted.gameObject.activeSelf;
                fitted.SetParent(null, true);
                fitted.gameObject.SetActive(true);  // held still below before a physics step drops it
            }
            else engineTries++;
            var block = LooseBody(points[0]);
            if (block == null || !own(block.position))
            {
                log($"satsuma: full: engine: no loose block of the player's ({(block == null ? "none" : block.name + " at " + block.position)})");
                yield break;
            }
            // Held still with its colliders off while it moves (a solid block put into the bay shoves the body), and put
            // back as it lay if it doesn't end up hung on the car (BlockHeld).
            held.Block = block;
            held.Parent = block.parent;
            held.Position = block.position;
            held.Rotation = block.rotation;
            var body = block.GetComponent<Rigidbody>();
            held.Body = body;
            held.Kinematic = body != null && body.isKinematic;
            foreach (var c in block.GetComponentsInChildren<Collider>())
                if (c.enabled && !c.isTrigger) { c.enabled = false; held.Colliders.Add(c); }
            if (body != null) { body.isKinematic = true; body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            // A frame on each set of three points: origin the first, forward to the second, up off the plane of the three.
            Quaternion Frame(Vector3 a, Vector3 b, Vector3 c) => Quaternion.LookRotation(b - a, Vector3.Cross(b - a, c - a));
            var to = Frame(mounts[0].transform.position, mounts[1].transform.position, mounts[2].transform.position);
            var from = Frame(points[0].position, points[1].position, points[2].position);
            block.rotation = to * Quaternion.Inverse(from) * block.rotation;
            block.position += mounts[0].transform.position - points[0].position;
            float miss = 0f;
            for (int i = 0; i < 3; i++) miss = Mathf.Max(miss, Vector3.Distance(mounts[i].transform.position, points[i].position));
            log($"satsuma: full: engine: {block.name} lined up with the car's mounts, {miss * 100f:0.0} cm off at most");
            float until = Time.realtimeSinceStartup + 2f;
            while (Time.realtimeSinceStartup < until && mounts.Exists(f => f != null && f.ActiveStateName != "Ready" && f.ActiveStateName != "Show bolts"))
                yield return null;
            var states = new List<string>();
            foreach (var f in mounts) states.Add(f != null ? f.name + " " + f.ActiveStateName : "gone");
            var bolts = new List<Bolt>();
            var roots = new HashSet<Transform>();  // the mounts share their parent (_Motor): its bolts once
            foreach (var f in mounts) if (f != null && f.transform.parent != null && roots.Add(f.transform.parent)) AddBolts(f.transform.parent, null, bolts);
            var counts = new int[2];
            foreach (var step in Turn(bolts, "TIGHTEN", counts)) yield return step;
            result[1] = counts[0];
            // Hung on the car, it gets its own body back as MSC's hoist leaves it: held kinematic in the dynamic car, it
            // shoved what sits beside it hard enough to break the battery's joint (1.1e9).
            bool hung = held.Undo();
            bool lost = held.Lost != null && held.Lost == block;
            result[0] = hung ? 1 : 0;
            var dbBlock = mounts[0] != null ? mounts[0].FsmVariables.FindFsmGameObject("db_Block") : null;
            var data = dbBlock != null && dbBlock.Value != null ? Fsm(dbBlock.Value.transform, "Data") : null;
            var bolted = data != null ? data.FsmVariables.FindFsmBool("Bolted") : null;
            var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
            log($"satsuma: full: engine (t={Time.realtimeSinceStartup:0.0}): mounts {string.Join(", ", states.ToArray())}; {counts[0]} of {bolts.Count} mount bolts tightened; block " +
                $"installed {(installed != null && installed.Value)}, bolted {(bolted != null && bolted.Value)}, {(hung ? "hung on the car under " + block.parent.name : lost ? "not hung on the car: put back switched off where it was" : "not hung on the car: put back where it lay")}, " +
                $"{(block != null ? block.GetComponents<Joint>().Length : 0)} joints on it, its body {(body == null ? "none" : body.isKinematic ? "kinematic" : "dynamic")}");
        }

        // The loose part a point belongs to: the nearest object at or above it tagged PART with a body (the loose block).
        static Transform LooseBody(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("PART") && t.GetComponent<Rigidbody>() != null) return t;
            return null;
        }

        // The places a part goes (Assembly FSMs, active ones) on the car and on the loose parts near it, less the
        // places a stock build leaves empty (SatsumaModel.NotStock: aftermarket choices and extras).
        // anyPlace: those too (Restore puts back what the save had, aftermarket or not).
        List<PlayMakerFSM> Places(GameObject carparts, Predicate<Vector3> near, bool anyPlace = false)
        {
            var fsms = new List<PlayMakerFSM>();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>())
                if (f.FsmName == "Assembly" && (anyPlace || !SatsumaModel.NotStock(f.name))) fsms.Add(f);
            if (carparts != null)
                foreach (var f in carparts.GetComponentsInChildren<PlayMakerFSM>())
                    if (f.FsmName == "Assembly" && (anyPlace || !SatsumaModel.NotStock(f.name)) && near(f.transform.position)) fsms.Add(f);
            var hung = HungBlock();
            if (hung != null)
                foreach (var f in hung.GetComponentsInChildren<PlayMakerFSM>())
                    if (f.FsmName == "Assembly" && (anyPlace || !SatsumaModel.NotStock(f.name)) && near(f.transform.position)) fsms.Add(f);
            return fsms;
        }

        const string HoistItem = "motor hoist(itemx)";

        // The engine block while it hangs on the hoist's hook: MSC's Hook parents it to the hoist (ITEMS/motor hoist(itemx)/Hoist),
        // not below CARPARTS with the loose parts. A player builds the engine up there as well as on the floor, and without
        // it the build saw none of the block's own places (the oil pan, the engine plate, the cylinder head, the flywheel's
        // below its crankshaft) and none of its parts' bolts until the block was in the car, so the first pass put the parts
        // that hang on loose ones (the inspection cover onto the loose gearbox) before the places that hold them back were
        // in sight, and the pistons stayed unbolted under the oil pan.
        static Transform HungBlock()
        {
            var items = GameObject.Find("ITEMS");
            var hoist = items != null ? items.transform.Find(HoistItem) : null;
            if (hoist == null) return null;
            foreach (var t in hoist.GetComponentsInChildren<Transform>())
                if (t.name == EngineBlock && t.CompareTag("PART") && t.gameObject.activeInHierarchy) return t;
            return null;
        }

        // The bolts of the fitted parts (their Screw FSMs, active ones: a loose part's bolts are hidden): every one on
        // the car, and on the loose parts near it those of a part fitted onto another (the head on the block), not a
        // loose part's own.
        struct Bolt
        {
            public PlayMakerFSM Screw;
            public FsmInt Stage;
        }

        // The bolts a build pass tightens: on the car and on loose parts near it (a head on a loose block), but for a restore,
        // which leaves the player's loose parts as they are, only on the car and, while it builds the engine, on the loose
        // engine block it builds it on before it goes in (what the restore put on it, the block's own mounting bolts aside).
        List<Bolt> PassBolts(GameObject carparts, Predicate<Vector3> near, bool restoring, bool buildingEngine)
        {
            if (!restoring) return Bolts(carparts, near);
            return Bolts(carparts, p => false, buildingEngine ? (Predicate<Transform>)(block => block.name == EngineBlock && near(block.position)) : null);
        }

        List<Bolt> Bolts(GameObject carparts, Predicate<Vector3> near, Predicate<Transform> also = null)
        {
            var bolts = new List<Bolt>();
            AddBolts(car, null, bolts);
            if (carparts != null)
                foreach (Transform group in carparts.transform)
                    foreach (Transform loose in group)
                        if (loose.gameObject.activeInHierarchy && (near(loose.position) || (also != null && also(loose))))
                            AddBolts(loose, loose, bolts);
            var hung = HungBlock();  // the block on the hoist's hook: its parts' bolts as a block lying loose has them
            if (hung != null && (near(hung.position) || (also != null && also(hung)))) AddBolts(hung, hung, bolts);
            return bolts;
        }

        static void AddBolts(Transform root, Transform skipOwner, List<Bolt> bolts)
        {
            foreach (var f in root.GetComponentsInChildren<PlayMakerFSM>())
            {
                if (f.FsmName != "Screw" || !SatsumaModel.IsTightened(f.name)) continue;
                if (skipOwner != null && Owner(f.transform, skipOwner) == skipOwner) continue;
                var stage = f.FsmVariables.FindFsmInt("Stage");
                if (stage != null) bolts.Add(new Bolt { Screw = f, Stage = stage });
            }
        }

        // The part a bolt belongs to: the nearest object at or above it with a BoltCheck FSM, up to root.
        static Transform Owner(Transform bolt, Transform root)
        {
            for (var t = bolt.parent; t != null; t = t.parent)
            {
                foreach (var f in t.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "BoltCheck") return t;
                if (t == root) break;
            }
            return root;
        }

        // Every bolt turned all the way in (TIGHTEN, to stage 8) or out (UNTIGHTEN, to 0) through its own Screw FSM,
        // all together a stage a turn, as MSC's wrench turns one. counts[0]: bolts turned, counts[1]: still not there.
        IEnumerable Turn(List<Bolt> bolts, string turn, int[] counts)
        {
            bool tighten = turn == "TIGHTEN";
            Doing($"turning bolts ({turn})");
            Predicate<Bolt> there = b => b.Screw == null || (tighten ? b.Stage.Value >= 8 : b.Stage.Value <= 0);
            var todo = bolts.FindAll(b => !there(b));
            int before = todo.Count;
            turning = true;
            for (int i = 0; i < MaxTurns && todo.Count > 0; i++)
            {
                foreach (var b in todo) TurnBolt(b.Screw, turn);
                // Real time: MSC's pause (PauseClock) leaves the game clock at a crawl, and the build must go on.
                for (float next = Time.realtimeSinceStartup + TurnEvery; Time.realtimeSinceStartup < next; ) yield return null;
                todo.RemoveAll(there);
            }
            counts[0] = before - todo.Count;
            turning = false;
            counts[1] = todo.Count;
            if (todo.Count > 0 && car != null)
            {
                var names = new List<string>();
                foreach (var b in todo) if (names.Count < 10) names.Add(ModelSender.PathBelow(car, b.Screw.transform));
                log($"satsuma: full: {todo.Count} bolts didn't turn all the way {(tighten ? "in" : "out")}: {string.Join(", ", names.ToArray())}{(todo.Count > 10 ? ", ..." : "")}");
            }
        }

        // A bolt turned a stage through its own Screw FSM. A BoltPM takes TIGHTEN and UNTIGHTEN as global events; the oil
        // filter's Screw (on the filter itself, turned by hand) has none and turns only while it's looked at and the mouse
        // wheel turns, so full sent it TIGHTEN for nothing and left the filter loose (it leaked the oil out). Such a Screw
        // is put into its own Screw or Unscrew state, which turns it a stage as one click of the wheel does.
        static void TurnBolt(PlayMakerFSM screw, string turn)
        {
            foreach (var t in screw.FsmGlobalTransitions ?? new FsmTransition[0])
                if (t.EventName == turn) { screw.SendEvent(turn); return; }
            var state = screw.Fsm.GetState(turn == "TIGHTEN" ? "Screw" : "Unscrew");
            if (state == null || SaveSync.SwitchState == null) { screw.SendEvent(turn); return; }
            SaveSync.SwitchState.Invoke(screw.Fsm, new object[] { state });
        }

        // MSC times the camshaft by its gear, and only while the timing chain is off: the gear's bolt turned on past
        // tight (its Screw's Rotate sends BoltCheck ADJUST) turns the gear 5 degrees, and Combustion wants it at 0
        // (SatsumaBuild.CamshaftTimed). Set the player's way once the gear is bolted on, before its chain goes on: the starter save's gear sat
        // at 95, and the engine ran half a second before the worn-through rocker shaft shut it off.
        const string CamshaftChainPlace = "trigger_timing chain";
        const string TimingCoverPlace = "trigger_timing cover";
        bool camshaftTried;  // this build: a cover waits for one try, not for a timing that never comes

        // The chain's place sits on the gear, so it takes the chain while the gear still lies loose (the first try put the
        // chain on there, and the gear went on after it, untimed): it waits for the gear on the camshaft and bolted.
        static bool CamshaftGearBolted(PlayMakerFSM chainPlace)
        {
            var data = CamshaftGearData(chainPlace);
            var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
            var bolted = data != null ? data.FsmVariables.FindFsmBool("Bolted") : null;
            return installed != null && installed.Value && bolted != null && bolted.Value;
        }

        // The camshaft gear's database entry (its BoltCheck's db_ThisPart), whose Data holds its Angle.
        static PlayMakerFSM CamshaftGearData(PlayMakerFSM chainPlace)
        {
            var gear = chainPlace.transform.parent;
            var check = gear != null ? Fsm(gear, "BoltCheck") : null;
            var entry = check != null ? check.FsmVariables.FindFsmGameObject("db_ThisPart") : null;
            return entry != null && entry.Value != null ? Fsm(entry.Value.transform, "Data") : null;
        }

        static bool CamshaftTimed(PlayMakerFSM chainPlace)
        {
            var data = CamshaftGearData(chainPlace);
            var angle = data != null ? data.FsmVariables.FindFsmFloat("Angle") : null;
            return angle != null && SatsumaBuild.CamshaftTimed(angle.Value);
        }

        IEnumerable TimeCamshaft(PlayMakerFSM chainPlace)
        {
            camshaftTried = true;  // whatever comes of it: the cover waits for one try, never for good
            var gear = chainPlace.transform.parent;
            var data = CamshaftGearData(chainPlace);
            var angle = data != null ? data.FsmVariables.FindFsmFloat("Angle") : null;
            var bolt = gear != null ? gear.Find("Bolts/MaskedCamshaftGear/BoltPM") : null;
            var screw = bolt != null ? Fsm(bolt, "Screw") : null;
            if (angle == null || screw == null)
            {
                log($"satsuma: full: the camshaft gear's {(angle == null ? "angle" : "bolt")} not found, left untimed");
                yield break;
            }
            float from = angle.Value;
            int turns = 0;
            turning = true;
            Doing("timing the camshaft");
            // Up to 8 turns to bring the bolt tight, then a stage a turn on past it.
            for (; turns < 8 + SatsumaBuild.CamshaftTurns && !SatsumaBuild.CamshaftTimed(angle.Value) && car != null; turns++)
            {
                screw.SendEvent("TIGHTEN");
                for (float next = Time.realtimeSinceStartup + TurnEvery; Time.realtimeSinceStartup < next; ) yield return null;
            }
            turning = false;
            log(SatsumaBuild.CamshaftTimed(angle.Value)
                ? $"satsuma: full: camshaft timed, its gear from {from} to {angle.Value} in {turns} turns of its bolt"
                : $"satsuma: full: camshaft gear still at {angle.Value} after {turns} turns of its bolt (from {from}): the engine won't run long");
        }

        // Before a pass puts parts on: every door, the hood and the bootlid hung on the car shut and bolted (BuildGuard.Open).
        // A door left open, or hung on its hinge unbolted, swung into the fender beside it as parts went on and broke its
        // joint twice; then the door's own place took the door inside that loose fender and the car blew up (86 m/s). Its
        // latch that holds it open (MSC's Use FSM's FixedJoint) is taken off, the lid put back to its shut pose (where its
        // place hung it, its hinge's 0), and its Use FSM sent to its "Close ..." state, which latches it as a player's click does.
        // Waits in real time (MSC's pause steps physics every few minutes). A lid whose bolts wouldn't turn in isn't bolted
        // again in later passes (lidsStuck): each try costs the turns' time.
        readonly HashSet<int> lidsStuck = new HashSet<int>();

        IEnumerable ShutLids()
        {
            if (car == null) yield break;
            var hinges = new List<HingeJoint>();
            foreach (var h in car.GetComponentsInChildren<HingeJoint>())
                if (h != null && BuildGuard.IsLid(h.name)) hinges.Add(h);
            foreach (var h in hinges)
            {
                if (h == null || car == null) continue;
                var lid = h.transform;
                var bolts = new List<Bolt>();
                AddBolts(lid, null, bolts);
                bolts.RemoveAll(b => b.Screw == null || Owner(b.Screw.transform, lid) != lid);
                int boltsIn = bolts.FindAll(b => b.Stage.Value >= 8).Count;
                float angle = h.angle;
                bool bolting = BuildGuard.NeedsBolting(boltsIn, bolts.Count) && !lidsStuck.Contains(lid.GetInstanceID());
                if (!BuildGuard.NeedsShutting(angle) && !bolting) continue;
                Doing($"pass {buildPass}, shutting {lid.name}");
                string latched = "";
                if (BuildGuard.NeedsShutting(angle))
                {
                    foreach (var j in lid.GetComponents<Joint>())
                        if (j != null && j != h) UnityEngine.Object.Destroy(j);
                    yield return null;  // the latch gone (at the frame's end) before the lid moves
                    if (lid == null || car == null) continue;
                    lid.localPosition = Vector3.zero;
                    lid.localRotation = Quaternion.identity;
                    var body = lid.GetComponent<Rigidbody>();
                    if (body != null && !body.isKinematic) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
                    latched = ", left unlatched (no Close state)";
                    foreach (var use in lid.GetComponentsInChildren<PlayMakerFSM>())
                    {
                        if (use.FsmName != "Use" || SaveSync.SwitchState == null) continue;
                        HutongGames.PlayMaker.FsmState close = null;
                        foreach (var s in use.FsmStates) if (s.Name.StartsWith("Close ", StringComparison.Ordinal)) { close = s; break; }
                        if (close == null) continue;
                        // Its Close state sets the hinge's limits: with the hinge gone (its joint broke) it throws, which ended
                        // the whole build.
                        try
                        {
                            SaveSync.SwitchState.Invoke(use.Fsm, new object[] { close });
                            latched = $", its Use FSM to {close.Name}";
                        }
                        catch (Exception e) { latched = $", its Use FSM's {close.Name} failed: {(e.InnerException ?? e).Message}"; }
                        break;
                    }
                }
                var counts = new int[2];
                if (bolting) foreach (var step in Turn(bolts, "TIGHTEN", counts)) yield return step;
                if (counts[1] > 0 && lid != null) lidsStuck.Add(lid.GetInstanceID());
                for (float until = Time.realtimeSinceStartup + 0.25f; Time.realtimeSinceStartup < until; ) yield return null;  // settled on its hinge
                if (h == null || lid == null) { log("satsuma: full: a lid went away as it was shut"); continue; }
                log($"satsuma: full: {lid.name} shut before the pass's parts (its hinge {angle:0} -> {h.angle:0} degrees{latched}), " +
                    $"bolts {boltsIn}/{bolts.Count} in{(counts[0] > 0 ? $", {counts[0]} turned in" : "")}{(counts[1] > 0 ? $", {counts[1]} still loose" : "")}");
            }
        }

        // A loose body lying where a part snaps in (the fender the door broke off, a bottle on the seat): moved out of the
        // part's place before the part goes on, horizontally away from what it goes onto, else the part, jointed in inside
        // it, flings both. The place's pose: where its Assembly hangs the part ("Parent", its local pose reset), else the copy
        // it switches on ("ActivateThis"), else the trigger. box: the part's colliders in its own frame.
        void ClearPlace(PlayMakerFSM fsm, Transform part, Transform onto, Transform pivot, Bounds box)
        {
            if (fsm == null || car == null || box.size == Vector3.zero) return;
            var at = fsm.FsmVariables.FindFsmGameObject("Parent");
            var copy = fsm.FsmVariables.FindFsmGameObject("ActivateThis");
            var target = at != null && at.Value != null ? at.Value.transform : copy != null && copy.Value != null ? copy.Value.transform : fsm.transform;
            var place = Corners(box, target.position, target.rotation);
            place.Expand(0.1f);  // 5 cm a side
            var from = onto != null ? onto.position : car.position;
            var seen = new HashSet<Rigidbody>();
            foreach (var c in Physics.OverlapSphere(place.center, place.extents.magnitude))
            {
                var b = c != null ? c.attachedRigidbody : null;
                if (b == null || !seen.Add(b)) continue;
                var t = b.transform;
                if (t == part || t.IsChildOf(part) || part.IsChildOf(t)) continue;
                if (onto != null && onto != car && t.IsChildOf(onto)) continue;  // on the loose block it goes onto
                // On the car: under it and not lying loose there (a fender whose joint broke is still under the car until
                // the next pass takes it off, and is just what lies in the way).
                bool onCar = t.IsChildOf(car) && !LyingOnCar(t);
                if (!BuildGuard.Clearable(t.name, b.mass, b.isKinematic, onCar, t.IsChildOf(pivot)) || PartOfAToolOrVehicle(t) || b.GetComponent<Joint>() != null) continue;
                Bounds its = new Bounds();
                bool any = false;
                foreach (var col in t.GetComponentsInChildren<Collider>())
                {
                    if (col == null || !col.enabled || col.isTrigger || col.attachedRigidbody != b) continue;
                    if (!any) { its = col.bounds; any = true; } else its.Encapsulate(col.bounds);
                }
                if (!any) continue;
                var d = its.center - from;
                float push = BuildGuard.PushOut(V(place.min), V(place.max), V(its.min), V(its.max), d.x, d.z, 0.05f);
                if (push <= 0f) continue;
                push = Mathf.Min(push, 3f);
                var dir = new Vector3(d.x, 0f, d.z);
                dir = dir.sqrMagnitude < 1e-8f ? Vector3.right : dir.normalized;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
                b.position += dir * push + Vector3.up * 0.05f;
                t.position = b.position;
                log($"satsuma: full: {fsm.name}: moved {t.name} {push:0.00} m out of its place before {part.name} went in");
            }
        }

        static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);

        // MSC's floor jack or engine hoist or a piece of one (the hoist's hook), or a vehicle (the moped is light): never
        // pushed out of a part's place.
        static bool PartOfAToolOrVehicle(Transform t)
        {
            for (var a = t; a != null; a = a.parent)
                if (BuildGuard.IsTool(a.name) || a.GetComponent("CarDynamics") != null) return true;
            return false;
        }

        // A part's colliders' world bounds, in its own frame (at its pose then). With `own`, only the colliders on that body
        // (the car's own and its bolted parts', never a loose part still under it or one hanging on a joint).
        static Bounds LocalBox(Transform part, Rigidbody own = null)
        {
            var box = new Bounds();
            bool any = false;
            foreach (var c in part.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger || (own != null && c.attachedRigidbody != own)) continue;
                var b = c.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = part.InverseTransformPoint(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; } else box.Encapsulate(p);
                }
            }
            return box;
        }

        // A local box placed at a pose, as a world box around its corners.
        static Bounds Corners(Bounds local, Vector3 at, Quaternion turn)
        {
            var box = new Bounds(at + turn * local.center, Vector3.zero);
            for (int i = 0; i < 8; i++)
                box.Encapsulate(at + turn * new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z));
            return box;
        }

        // After a pass's wheels went on and the car came down: each wheel place still empty and why, so a car on three
        // wheels says what the fourth waited for (its place off, its brake, no wheel near the car, a try that failed).
        // Inactive places too (a pass's place list has only active ones, and the right front's never showed in it).
        void WheelGaps(Dictionary<string, List<Transform>> loose, SatsumaBuild build)
        {
            if (car == null) return;
            int fitted;
            WheelsTouching(out fitted);
            if (fitted >= 4) return;
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (f == null || f.FsmName != "Assembly" || !f.name.StartsWith(WheelPlace, StringComparison.Ordinal)) continue;
                var part = f.FsmVariables.FindFsmGameObject("Part");
                if (part != null && part.Value != null && part.Value.activeInHierarchy && part.Value.transform.IsChildOf(car)) continue;
                if (f.gameObject.activeInHierarchy && HasItsPart(f)) continue;  // a wheel's place leaves Part empty: its database says
                var wanted = Wanted(f);
                var waits = WaitsFor(f);
                string why = !f.gameObject.activeInHierarchy
                        ? $"its place is off ({(HasItsPart(f) ? "MSC's database has its wheel on" : "its hub or brake not on, or MSC switched it off")}{(waits != null ? ", it waits for " + waits : "")})"
                    : waits != null ? $"it waits for {waits} to be on and bolted"
                    : wanted == null || Loose(loose, wanted) == null ? $"no loose {wanted ?? "wheel"} near the car"
                    : build.WhyEmpty(f.GetInstanceID());
                log($"satsuma: full: {ModelSender.PathBelow(car, f.transform)} without its wheel: {why}");
            }
        }

        // One owner holds the car for the whole build (satsuma full/ready, a load's restore): HoldUp, before the first pass,
        // stands it upright (upY 1, its heading kept) and lifts it until its lowest hub is a tyre and HubClearance over the
        // ground under its wheel places, then the BuildHold on its body keeps it kinematic there every physics step (MSC's
        // own Assemble of the seats, the bootlid and the bumpers sets the car dynamic: held again before the next step) and
        // looks at its height and upright again every HoldCheck; at the end SetDown lets it down onto its wheels. Before
        // this, a jack lifted it only for its wheels, with a blowup guard catching it between: a wheel fitted onto a car on
        // its belly threw that corner up, a door shut on a car on its roof broke its joint, a fender put on a car on its
        // belly met the floor, and a car let down kinematically with no wheel sank its fenders into the floor.
        const string WheelPlace = "TriggerWheel";
        const float JackLift = 0.35f;     // m: how far under its height it may be let down onto its wheels at most
        const float JackSeconds = 2f;     // up, eased in and out, a third of the path: what hangs on the body follows by its
                                          // joints (the battery's held at about 400: a lift from rest to 0.66 m/s in one step broke it)
        const float JackAccel = 0.5f;     // m/s2 down, and down to rest
        const float JackSpeed = 0.25f;    // m/s down at most
        const float JackCreep = 0.03f;    // m/s down over the last stretch (the battery's joint, 400 until its cables are
                                          // bolted, broke as the car dropped the last 1.8 cm onto its springs)
        const float StockTireRadius = 0.2715f;  // the wheel places' TireRadius for the stock rim
        const float HoldCheck = 0.5f;     // s between the hold's looks at its height, upright, and (on the stand) its wheels

        sealed class Hold
        {
            public Rigidbody Body;
            public BuildHold Hook;
            public Vector3 At;        // where the build wants it
            public Quaternion Turn;   // and turned so
            public Vector3 Moved;     // where the hold last moved it
            public Vector3 From;      // never let down below this (where it lay, or its belly over the floor it lay on)
            public bool Lifted;       // up at its height (not when no ground was found under it)
            public bool Moving;       // a coroutine moves At (the lift, the set-down): no height check meanwhile
            public bool Stand;        // the build ended with no wheel on: held up there until all four are or a build takes it
            public string BareHub;    // the last thing a wheel on a bare hub was said to wait for (WheelsWaitFor), said once
            public bool GaveUp;       // a let-down ran out of steps: kept on its stand until a build or a load takes it
            public bool FromGuessed;  // From a jack's lift below where it was (no ground found yet): set again once there is
            public float NextCheck;
            public int GroundUp, Tilted;  // looks in a row that found the ground under its wheels higher, or sloped otherwise
            public int HeldAgain, PutBack, Carried;
        }
        Hold hold;
        int holdLines;  // the hold's repeated lines this build (BuildGuard.SayRepeat)

        // The build holds the car (VehicleLink's own hold and its rescue of a sunk car stay out meanwhile).
        public bool Holding => hold != null && hold.Body != null;
        // The Satsuma's VehicleLink (PlayerLink): YieldHold has it give up its own hold (the island not all there) to the
        // build, true when it held the car; KeepHeld has it take the car back as the build lets go, true when it wants it.
        public Func<bool> YieldHold;
        public Func<bool> KeepHeld;
        // TakeKept: a body the vehicle link held still (lying loose on the car) taken from it as it goes on the car, true
        // when it held it; it leaves any body given here be for half a second (VehicleLink.Release).
        public Func<Rigidbody, bool> TakeKept;

        // The car up on the stand a build left it on (SaveSync saves it, and a load puts it up there again: Restand).
        public bool OnStand => hold != null && hold.Body != null && hold.Stand;

        // Off its stand, let go of where it is ("satsuma tip" throws it; a load of a save without one).
        // Returns how high the stand had it over where it lay (0 off a stand), so `satsuma tip` throws it from where it would
        // stand: thrown from the stand's height too, it landed on its roof in the bay's pit hard enough to go through it.
        public float LeaveStand()
        {
            var h = hold;
            if (h == null || !h.Stand) return 0f;
            float up = h.Body != null ? Mathf.Max(0f, h.Body.position.y - h.From.y) : 0f;
            LetGo(h, $"the car let go of off its stand ({HoldCounts(h)})");
            return up;
        }

        // After a load (SaveSync): the car put up on its stand again where the load put it (the lifted spot it was saved
        // at), as the build left it; a stand the save didn't have let go of. Without it the car fell onto its belly. A build
        // holding it keeps it.
        public void Restand(bool stand)
        {
            if (!stand) { LeaveStand(); return; }
            var body = car != null ? car.GetComponent<Rigidbody>() : null;
            if (body == null) return;
            if (hold != null && hold.Body == body && !hold.Stand)
            {
                log("satsuma: hold: the save had the car on its stand, a build holds it now: left to the build");
                return;
            }
            hold = null;
            foreach (var hook in car.GetComponents<BuildHold>()) { hook.Step = null; UnityEngine.Object.Destroy(hook); }
            if (body.isKinematic && YieldHold != null) YieldHold();
            FindWheels(true);
            holdLines = 0;
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            var at = body.position;
            var h = new Hold { Body = body, At = at, Turn = body.rotation, Moved = at, From = at - Vector3.up * JackLift, Lifted = true, Stand = true };
            float groundY;
            bool ground = GroundUnder(at, out groundY);
            if (ground) h.From = StandFloor(at, groundY);
            else h.FromGuessed = true;  // the island may still be filling in under it: HoldStep sets it once ground is found
            h.Hook = car.gameObject.AddComponent<BuildHold>();
            h.Hook.Step = () => HoldStep(h);
            hold = h;
            log($"satsuma: hold: the car put back up on the stand it was saved on{(ground ? $", its lowest part {LowestPoint() - groundY:0.00} m over the ground" : ", no ground under it")}, until all four wheels are on");
        }

        // How low the stand may let the car down: its belly over the ground under it (BuildGuard.UprightFloor).
        Vector3 StandFloor(Vector3 at, float groundY) => new Vector3(at.x, BuildGuard.UprightFloor(at.y, JackLift, groundY, LowestPoint() - at.y), at.z);

        void HoldLine(string line)
        {
            if (BuildGuard.SayRepeat(holdLines++)) log($"satsuma: hold: {line}");
        }

        string HoldCounts(Hold h) => h == null ? "" : $"held again {h.HeldAgain} times, put back {h.PutBack}, carried off {h.Carried}";

        int FittedWheels()
        {
            int fitted;
            if (car != null) WheelsTouching(out fitted); else fitted = 0;
            return fitted;
        }

        // What a fitted wheel's place still waits for (WaitsFor, installed only: its brake on, as MSC's own place reads it), or
        // null when all four can carry the car; looked at once a second at most. Only the spike's "fit" puts a wheel on a bare
        // hub (a player's wheel goes on a brake that is on): a half build from bare has no brakes, struts or wishbones, and let down onto wheels hung so the
        // car sank 25 cm through them, its body through the island's ground until the front bumper hit it, and the fenders
        // and the bumper broke off. The stand holds it up until they are on.
        string bareHub;
        float bareHubAt = -1f;
        string WheelsWaitFor()
        {
            if (bareHubAt >= 0f && Time.time - bareHubAt < 1f) return bareHub;
            bareHubAt = Time.time;
            bareHub = null;
            FindWheels(false);
            foreach (var t in wheelPlaces)
            {
                var f = t != null ? Fsm(t, "Assembly") : null;
                if (f == null) continue;  // every place, not only a build's: after a load nothing says which part is whose
                var waits = WaitsFor(f, true);
                if (waits != null) { bareHub = $"{t.name} waits for {waits}"; break; }
            }
            return bareHub;
        }

        // Off its stand with all four wheels on, each able to carry it (its brake on: only bolted later, a player's car
        // isn't left hovering on a loose bolt); a wheel on a bare hub said once. Not after a let-down that gave up.
        bool OffTheStand(Hold h, int fitted)
        {
            if (h.GaveUp || !BuildGuard.OffTheStand(fitted)) return false;
            var waits = WheelsWaitFor();
            if (waits == null) return true;
            if (waits != h.BareHub) log($"satsuma: hold: all four wheels on, but on hubs not ready for them ({waits}): the car left up on its stand until they can carry it");
            h.BareHub = waits;
            return false;
        }

        bool WheelsReady(List<PlayMakerFSM> places)
        {
            foreach (var f in places)
                if (f != null && f.gameObject.activeInHierarchy && f.name.StartsWith(WheelPlace, StringComparison.Ordinal) && !HasItsPart(f) && WaitsFor(f) != null)
                    return false;
            return true;
        }

        // Takes the car for the build: over from whoever held it (said so), upright and lifted. A car already held by a
        // build's stand is taken over from it.
        IEnumerable HoldUp()
        {
            var body = car != null ? car.GetComponent<Rigidbody>() : null;
            if (body == null) yield break;
            Doing("holding the car up for the build");
            while (Paused && car != null) yield return null;  // MSC's pause: a physics step every few minutes
            if (car == null || body == null) yield break;
            holdLines = 0;
            bareHubAt = -1f;
            var old = hold;
            hold = null;
            foreach (var hook in car.GetComponents<BuildHold>()) { hook.Step = null; UnityEngine.Object.Destroy(hook); }
            string over = null;
            if (old != null && old.Body == body)
                over = old.Stand ? "the stand the last build left it on" : "the last build's hold (stopped from outside)";
            else if (body.isKinematic)
                over = YieldHold != null && YieldHold() ? "the island's hold (the ground around it not all there)"
                    : "something else (kinematic already)";
            log($"satsuma: hold: the car taken for the build{(over != null ? ", over from " + over : "")}");
            FindWheels(true);
            var fromAt = body.position;
            var fromTurn = body.rotation;
            var u = fromTurn * Vector3.up;
            bool rolled = BuildGuard.UprightFirst(u.y);
            var toTurn = Heading(fromTurn);
            var h = new Hold { Body = body, At = fromAt, Turn = fromTurn, Moved = fromAt, From = fromAt };
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            hold = h;  // set before anything moves: a build stopped from here on lets go of it (HoldStep, Guarded)
            h.Hook = car.gameObject.AddComponent<BuildHold>();
            h.Hook.Step = () => HoldStep(h);
            float groundY;
            if (!GroundUnder(fromAt, out groundY))
            {
                log($"satsuma: hold: no ground under the car at {fromAt}: held where it is, not lifted");
                yield break;
            }
            // Never its belly below the floor it lay on (lying: its body's own lowest point, or the ground under it if lower:
            // on a lid or a fender hanging on a joint its own colliders stay a few cm over the floor).
            float lying = Mathf.Min(LowestPoint(), groundY);
            // The ground where its wheels will stand (over the bay's pit the ray from its middle finds the pit's floor), and
            // turned as that ground slopes (the bay's ramp), its four tyres over it alike (HeldOn).
            float tilt;
            float jackY = HeldOn(fromAt, toTurn, groundY, out toTurn, out tilt);
            // Its belly in its own frame: from its colliders' world boxes as it lies when upright, a first guess turned back
            // into its frame when rolled (measured again once it stands).
            float belly = rolled ? LocalBox(car, body).min.y : LowestPoint() - fromAt.y;
            var toAt = new Vector3(fromAt.x, BuildGuard.HoldHeight(jackY, lying, belly, fromAt.y, rolled), fromAt.z);
            // Never let down below the floor it lay on: rolled, its belly over that floor; on its wheels, where it stood; up on
            // a stand (taken over from one), that floor under it rather than the stand's height.
            float floor = BuildGuard.UprightFloor(toAt.y, JackLift, lying, belly);
            h.From = new Vector3(toAt.x, rolled ? floor : Mathf.Min(fromAt.y, floor), toAt.z);
            float rise = rolled ? BuildGuard.UprightRise : BuildGuard.LevelRise(Vector3.Dot(u, toTurn * Vector3.up));
            // By physics steps, not real time: the body moves only on those, and fewer of them than frames made it jump. Up,
            // turned upright up there, then down to its height (a car already level goes straight up).
            h.Moving = true;
            int steps = Mathf.Max(10, Mathf.CeilToInt(JackSeconds / Time.fixedDeltaTime)) * 3;
            for (int i = 1; i <= steps; i++)
            {
                while (Paused && hold == h) yield return null;
                if (hold != h || car == null) yield break;
                float y, turn;
                BuildGuard.TurnPath(i / (float)steps, fromAt.y, toAt.y, rise, out y, out turn);
                h.At = new Vector3(fromAt.x, y, fromAt.z);
                h.Turn = Quaternion.Slerp(fromTurn, toTurn, turn);
                yield return new WaitForFixedUpdate();  // BuildHold moves it there before the next step
            }
            if (hold != h || car == null) yield break;
            h.At = new Vector3(h.At.x, toAt.y, h.At.z);
            h.Turn = toTurn;
            h.Moving = false;
            h.Lifted = true;
            if (rolled)
            {
                // Its belly again, now it stands upright: measured as it lay it came from its colliders' world boxes turned
                // back into its frame, too low by up to a few metres on a car lying at a slant (on its side against a door
                // edge, on its roof nose down), which put the floor that high and let it drop the rest onto its wheels.
                float upBelly = LowestPoint() - body.position.y;
                h.From = new Vector3(h.At.x, BuildGuard.UprightFloor(h.At.y, JackLift, lying, upBelly), h.At.z);
            }
            string slope = tilt >= 0.5f ? $", tilted {tilt:0.0} degrees as the ground under its wheels slopes" : "";
            log(rolled
                ? $"satsuma: hold: the car lay rolled {Roll(fromTurn):0}, pitched {Pitch(fromTurn):0}: stood upright for the build, {toAt.y - fromAt.y:0.00} m up from where it lay{slope}"
                : $"satsuma: hold: the car lifted {toAt.y - fromAt.y:0.00} m for the build, its lowest hub {BuildGuard.HubClearance:0.00} m and a tyre over the ground under its wheels (it stood rolled {Roll(fromTurn):0}, pitched {Pitch(fromTurn):0}){slope}");
        }

        // Every physics step, before it (BuildHold): lets go once the build stops stepping (unless on the stand), holds the
        // car again if something set it dynamic, puts it back if something moved it (held where it went if carried off),
        // and moves it where the build wants it: along the lift's and the set-down's own paths while they move it, else eased
        // there at HoldEase and HoldTurnEase (a put-back or a lift with the ground of up to 0.5 m in one step jerked what
        // hangs on it).
        void HoldStep(Hold h)
        {
            var body = h.Body;
            if (hold != h || body == null || car == null || body.transform != car)
            {
                if (h.Hook != null) { h.Hook.Step = null; UnityEngine.Object.Destroy(h.Hook); }
                if (hold == h) hold = null;
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (!h.Stand && !BuildGuard.HoldOn(now, buildingAt, GuardIdle, Time.frameCount - buildingFrame, Paused))
            {
                LetGo(h, $"the build stopped stepping ({DoingNow()}): let go of the car where it is ({HoldCounts(h)})");
                return;
            }
            if (!body.isKinematic)
            {
                h.HeldAgain++;
                HoldLine($"the car let go of by something else ({DoingNow()}, t={now:0.0}), at {body.velocity.magnitude:0.00} m/s, " +
                    $"{body.angularVelocity.magnitude:0.00} rad/s: held again");
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
            }
            var off = body.position - h.Moved;
            var drift = BuildGuard.Moved(off.x, off.y, off.z);
            if (drift == BuildGuard.Drift.Rebase)
            {
                // Carried off (the bay's move, a call): held where it went, at its height over the ground there.
                h.Carried++;
                var to = body.position;
                float groundY, y = to.y;
                if (GroundUnder(to, out groundY))
                {
                    Quaternion turn;
                    float tilt;
                    y = Mathf.Max(to.y, HeldOn(to, Heading(h.Turn), groundY, out turn, out tilt));
                    h.Turn = turn;
                }
                h.From += new Vector3(to.x - h.At.x, y - h.At.y, to.z - h.At.z);
                h.At = new Vector3(to.x, y, to.z);
                HoldLine($"the car carried off by something else ({DoingNow()}), {new Vector2(off.x, off.z).magnitude:0.00} m: held where it went, at {y:0.00}");
            }
            else if (drift == BuildGuard.Drift.PutBack)
            {
                h.PutBack++;
                HoldLine($"the car moved {off.magnitude:0.00} m by something else ({DoingNow()}): put back");
            }
            // Not after a let-down that gave up (GaveUp): lowered part way, its ground would read as come up and lift it back.
            if (!h.Moving && !h.GaveUp && now >= h.NextCheck)
            {
                h.NextCheck = now + HoldCheck;
                // Its height over the ground under its wheel places, and its turn with that ground: looked at again while it
                // is held, acted on once two looks in a row say so (the player walking under a wheel place read as the ground
                // come up), and eased there.
                float groundY;
                if (h.Lifted && GroundUnder(h.At, out groundY))
                {
                    if (h.FromGuessed)
                    {
                        // Put back up on its stand with no ground under it yet (Restand): its floor from the ground found now.
                        h.FromGuessed = false;
                        h.From = StandFloor(h.At, groundY);
                        HoldLine($"ground found under it at last, its lowest part {LowestPoint() - groundY:0.00} m over it: let down no lower than {h.From.y - groundY:0.00} m over it");
                    }
                    Quaternion turn;
                    float tilt;
                    float want = HeldOn(h.At, Heading(h.Turn), groundY, out turn, out tilt);
                    float turned = Quaternion.Angle(turn, h.Turn);
                    h.GroundUp = want > h.At.y + BuildGuard.DriftDistance ? h.GroundUp + 1 : 0;
                    h.Tilted = turned > BuildGuard.TurnDegrees ? h.Tilted + 1 : 0;
                    if (BuildGuard.Steady(h.Tilted))
                    {
                        HoldLine($"the ground under its wheels sloped {turned:0.0} degrees off how it was held ({tilt:0.0} off level): turned with it");
                        h.Turn = turn;
                        h.Tilted = 0;
                    }
                    if (BuildGuard.Steady(h.GroundUp))
                    {
                        HoldLine($"the ground under its wheels came up to {want - h.At.y:0.00} m over where it was held: lifted with it");
                        h.From += Vector3.up * (want - h.At.y);
                        h.At = new Vector3(h.At.x, want, h.At.z);
                        h.GroundUp = 0;
                    }
                }
                else h.GroundUp = h.Tilted = 0;
                if (h.Stand && OffTheStand(h, FittedWheels()))
                {
                    h.Moving = true;
                    // On a host of its own: letting go destroys the hold's hook, which would stop it before its last line. Its
                    // own two lines (let down, where it ended), outside the build's (BuildGuard.HoldLines).
                    var host = car.gameObject.AddComponent<BuildHold>();
                    host.StartCoroutine(Run(SetDown(h, "all four wheels on, off its stand: "), () => { LogLowestPart(); if (host != null) UnityEngine.Object.Destroy(host); }));
                }
            }
            float dt = Time.fixedDeltaTime;
            var from = drift != BuildGuard.Drift.None ? body.position : h.Moved;
            var at = Vector3.MoveTowards(from, h.At, (h.Moving ? Vector3.Distance(h.At, h.Moved) : 0f) + BuildGuard.HoldEase * dt);
            body.MovePosition(at);
            body.MoveRotation(h.Moving ? h.Turn : Quaternion.RotateTowards(body.rotation, h.Turn, BuildGuard.HoldTurnEase * dt));
            h.Moved = at;
        }

        // Its heading alone, level: a turn tilted with the ground untilted first (the heading it was tilted from comes back
        // exactly), one lying far off upright by Upright.Heading.
        static Quaternion Heading(Quaternion q)
        {
            var u = q * Vector3.up;
            var f = q * Vector3.forward;
            if (u.y < BuildGuard.UprightCos) return Quaternion.Euler(0f, Upright.Heading(f.x, f.z, u.x, u.z), 0f);
            var g = Quaternion.FromToRotation(u, Vector3.up) * f;
            return Quaternion.Euler(0f, Mathf.Atan2(g.x, g.z) * Mathf.Rad2Deg, 0f);
        }

        static IEnumerator Run(IEnumerable steps, Action then)
        {
            foreach (var step in steps) yield return step;
            then();
        }

        // Lets go of the car (to VehicleLink's hold if it wants it, the island not all there), why logged unless null.
        void LetGo(Hold h, string why)
        {
            if (hold == h) hold = null;
            if (h.Hook != null) { h.Hook.Step = null; UnityEngine.Object.Destroy(h.Hook); }
            bool kept = false;
            if (h.Body != null)
            {
                kept = KeepHeld != null && KeepHeld();
                if (!kept) h.Body.isKinematic = false;
            }
            if (why != null) log($"satsuma: hold: {why}{(kept ? ", left held by its vehicle link (the island not all there, or put away)" : "")}");
        }

        // The end of the build: set down onto its wheels with all four on (BuildGuard.OffTheStand); with fewer it stays up on
        // its stand (let down onto its belly, the fenders on their joints met the floor; on three, a bare hub's corner)
        // until the last goes on (HoldStep) or a build takes it over.
        IEnumerable EndHold()
        {
            var h = hold;
            if (h == null) yield break;
            bareHubAt = -1f;  // what the build just fitted, not a second-old look
            int fitted = FittedWheels();
            if (!h.Lifted || h.Body == null) LetGo(h, $"the build done, the car let go of where it is ({HoldCounts(h)})");
            else if (OffTheStand(h, fitted)) foreach (var step in SetDown(h)) yield return step;
            else
            {
                h.Stand = true;
                log(fitted >= BuildGuard.StandWheels
                    ? $"satsuma: hold: the build done with all four wheels on, on hubs not ready for them: the car left up on its stand until they can carry it ({HoldCounts(h)})"
                    : $"satsuma: hold: the build done with {fitted} of {BuildGuard.StandWheels} wheels on: the car left up on its stand until all four are on ({HoldCounts(h)})");
            }
            LogLowestPart();
        }

        // Where the build left the car: its lowest part's bottom over the ground under its wheel places (a part sunk into
        // the floor, a fender let down onto it on its joint, shows under 0), and how upright it stands.
        void LogLowestPart()
        {
            var after = settled;
            settled = "";
            if (car == null) return;
            float groundY;
            if (!GroundUnder(car.position, out groundY)) return;  // its layer: the ground under its middle (the pit's floor over the bay)
            // The ground under its wheel places: a plane on a slope (each part measured against the ground under it), else the
            // highest found.
            float ground = WheelGround(car.position, Heading(car.rotation), groundY), a, b, gc;
            bool plane = WheelPlane(out a, out b, out gc);
            var own = car.GetComponent<Rigidbody>();
            float low = float.MaxValue;
            Collider lowest = null;
            foreach (var c in car.GetComponentsInChildren<Collider>())
            {
                if (!OnTheGround(c, own)) continue;
                var m = c.bounds.center;
                float over = c.bounds.min.y - (plane ? a + b * m.x + gc * m.z : ground);
                if (over < low) { low = over; lowest = c; }
            }
            if (lowest != null)
                log($"satsuma: hold: at the end the lowest part, {lowest.name} ({LayerMask.LayerToName(lowest.gameObject.layer)}), {low:+0.00;-0.00} m " +
                    $"over the ground under its wheels, the car up {car.up.y:0.000}{(own != null && !own.isKinematic ? $", {own.velocity.magnitude:0.00} m/s, {own.angularVelocity.magnitude:0.00} rad/s" : ", held")}{after}");
        }

        // A build stopped from inside (an exception, a load): the car let go of rather than left held (never the stand,
        // which a build left on purpose).
        void LetGoAtEnd()
        {
            var h = hold;
            if (h != null && !h.Stand) LetGo(h, $"the build ended with the car held: let go of it there ({HoldCounts(h)})");
        }

        // The ground under a point: the nearest collider below it (from 1 m over it, under a garage's roof) that isn't the
        // car's or a loose body's.
        bool GroundUnder(Vector3 at, out float y)
        {
            y = 0f;
            float best = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * 1f, Vector3.down, 20f))
            {
                var c = hit.collider;
                if (c == null || c.isTrigger || c.attachedRigidbody != null || (car != null && c.transform.IsChildOf(car)) || IsPlayer(c)) continue;
                if (hit.distance < best) { best = hit.distance; y = hit.point.y; groundLayer = c.gameObject.layer; }
            }
            return best < float.MaxValue;
        }

        int groundLayer;  // the layer of the ground GroundUnder last found

        // The player (MSC's PLAYER and its CharacterController): walking under a wheel place it read as the ground come up.
        static int playerLayer = -2;

        static bool IsPlayer(Collider c)
        {
            if (playerLayer == -2) playerLayer = LayerMask.NameToLayer("Player");
            if (c is CharacterController || (playerLayer >= 0 && c.gameObject.layer == playerLayer)) return true;
            for (var t = c.transform; t != null; t = t.parent) if (t.name == "PLAYER") return true;
            return false;
        }

        // The car's wheel places and its wheels (MSC's Wheel, onGroundDown read by reflection), found once a hold rather
        // than walking all its children every look, and again for another car.
        Transform wheelsFor;
        Transform[] wheelPlaces = new Transform[0];
        Component[] wheelParts = new Component[0];
        System.Reflection.FieldInfo onGroundDown;

        void FindWheels(bool again)
        {
            if (!again && wheelsFor == car && car != null) return;
            wheelsFor = car;
            var places = new List<Transform>();
            var parts = new List<Component>();
            if (car != null)
            {
                foreach (var t in car.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith(WheelPlace, StringComparison.Ordinal)) places.Add(t);
                foreach (var c in car.GetComponentsInChildren<Component>(true))
                    if (c != null && c.GetType().Name == "Wheel") parts.Add(c);
            }
            wheelPlaces = places.ToArray();
            wheelParts = parts.ToArray();
            onGroundDown = parts.Count > 0 ? parts[0].GetType().GetField("onGroundDown") : null;
        }

        // A wheel's rim (wheel_regula or wheel_offset) when one is on it.
        static Transform Rim(Component wheel)
        {
            foreach (var t in wheel.GetComponentsInChildren<Transform>())
                if (t.name == "wheel_regula" || t.name == "wheel_offset") return t;
            return null;
        }

        // The ground under each wheel place with the car stood at `turn` over `at`: the places in its own frame, and where
        // the ground was found under them. groundLayer stays the one under its middle.
        readonly List<Vector3> wheelLocal = new List<Vector3>();
        readonly List<Vector3> wheelGround = new List<Vector3>();

        void WheelPoints(Vector3 at, Quaternion turn)
        {
            FindWheels(false);
            wheelLocal.Clear();
            wheelGround.Clear();
            if (car == null) return;
            int layer = groundLayer;
            float y;
            foreach (var t in wheelPlaces)
            {
                if (t == null) continue;
                var local = car.InverseTransformPoint(t.position);
                var p = at + turn * local;
                if (!GroundUnder(new Vector3(p.x, at.y, p.z), out y)) continue;
                wheelLocal.Add(local);
                wheelGround.Add(new Vector3(p.x, y, p.z));
            }
            groundLayer = layer;
        }

        // The ground WheelPoints last found as a plane, y = a + b x + c z (BuildGuard.GroundPlane), when it is one.
        bool WheelPlane(out float a, out float b, out float c)
        {
            int n = wheelGround.Count;
            var x = new float[n];
            var y = new float[n];
            var z = new float[n];
            for (int i = 0; i < n; i++) { x[i] = wheelGround[i].x; y[i] = wheelGround[i].y; z[i] = wheelGround[i].z; }
            return BuildGuard.GroundPlane(x, y, z, out a, out b, out c);
        }

        // How the car is held over `at`, heading `heading`: turned with the ground under its wheel places where that is a
        // plane (a slope: its four tyres come down onto it together, where held level the uphill one touched first and the
        // car was let go on it), level otherwise (a pit's edge, places not found); returned, its height, every hub a tyre and
        // HubClearance over the ground under it. fallback: the ground under its middle, for no place found. tilt: the
        // plane's degrees off level.
        float HeldOn(Vector3 at, Quaternion heading, float fallback, out Quaternion turn, out float tilt)
        {
            turn = heading;
            tilt = 0f;
            WheelPoints(at, heading);
            float a, b, c;
            if (WheelPlane(out a, out b, out c))
            {
                turn = Quaternion.FromToRotation(Vector3.up, new Vector3(-b, 1f, -c).normalized) * heading;
                tilt = BuildGuard.PlaneDegrees(b, c);
                int n = wheelGround.Count;
                var ground = new float[n];
                var hubs = new float[n];
                for (int i = 0; i < n; i++) { ground[i] = wheelGround[i].y; hubs[i] = (turn * wheelLocal[i]).y; }
                return BuildGuard.JackHeight(ground, hubs, StockTireRadius);
            }
            float best = float.MinValue;
            foreach (var p in wheelGround) best = Mathf.Max(best, p.y);
            return BuildGuard.JackHeight(best > float.MinValue ? best : fallback, LowestHub(), StockTireRadius);
        }

        // A collider of the car that rests on the ground: not one the ground's layer passes through (the player's own
        // PlayerColl hangs below the floor), nor one on another kinematic body (a piece held still, not resting on anything).
        bool OnTheGround(Collider c, Rigidbody own) =>
            c != null && c.enabled && !c.isTrigger && !Physics.GetIgnoreLayerCollision(c.gameObject.layer, groundLayer) &&
            (c.attachedRigidbody == null || c.attachedRigidbody == own || !c.attachedRigidbody.isKinematic);

        // The ground under the car's wheel places with it stood upright at `turn` over `at`: the highest found (its wheels
        // stand on the higher of the floor and a pit's edge), else `fallback` (the ground under its middle).
        float WheelGround(Vector3 at, Quaternion turn, float fallback)
        {
            float best = float.MinValue;
            WheelPoints(at, turn);
            foreach (var p in wheelGround) best = Mathf.Max(best, p.y);
            return best > float.MinValue ? best : fallback;
        }

        // The car's lowest point as it lies: the lowest world height of its body's own colliders (the floor it lies on). A
        // fender broken off and still under the car, or a door lagging on its hinge, would put it on the floor wherever the
        // car is, and the car would be let go with its tyres in the air.
        float LowestPoint()
        {
            float low = float.MaxValue;
            var own = car != null ? car.GetComponent<Rigidbody>() : null;
            if (car != null)
                foreach (var c in car.GetComponentsInChildren<Collider>())
                    if (OnTheGround(c, own) && (own == null || c.attachedRigidbody == own)) low = Mathf.Min(low, c.bounds.min.y);
            return low < float.MaxValue ? low : car != null ? car.position.y : 0f;
        }

        // The room under the body's lowest collider (LowestPoint's) to the ground under it; +inf with no ground found.
        // Its body's own colliders, found once per set-down (BellyColliders), not every physics step.
        readonly List<Collider> belly = new List<Collider>();
        void BellyColliders()
        {
            belly.Clear();
            var own = car != null ? car.GetComponent<Rigidbody>() : null;
            if (own == null) return;
            foreach (var c in car.GetComponentsInChildren<Collider>())
                if (OnTheGround(c, own) && c.attachedRigidbody == own) belly.Add(c);
        }

        float BellyRoom()
        {
            Collider lowest = null;
            // Looked at again each step: a part taken off or turned off since set-down start no longer counts.
            var own = car != null ? car.GetComponent<Rigidbody>() : null;
            foreach (var c in belly)
                if (c != null && c.enabled && c.gameObject.activeInHierarchy && c.attachedRigidbody == own && (lowest == null || c.bounds.min.y < lowest.bounds.min.y)) lowest = c;
            float ground;
            if (lowest == null) return float.PositiveInfinity;
            var b = lowest.bounds;
            return GroundUnder(new Vector3(b.center.x, b.min.y, b.center.z), out ground) ? b.min.y - ground : float.PositiveInfinity;
        }

        // The lowest wheel place's height in the car's own frame (its hubs; the places are there with or without a wheel).
        float LowestHub()
        {
            float low = float.MaxValue;
            FindWheels(false);
            if (car != null)
                foreach (var t in wheelPlaces)
                    if (t != null) low = Mathf.Min(low, car.InverseTransformPoint(t.position).y);
            return low < float.MaxValue ? low : -0.2f;
        }

        // MSC's pause (PauseClock, a Skyrim menu open) leaves the game clock at a crawl.
        static bool Paused => Time.timeScale < 0.5f;

        static float Roll(Quaternion q) { var z = q.eulerAngles.z; return z > 180f ? z - 360f : z; }
        static float Pitch(Quaternion q) { var x = q.eulerAngles.x; return x > 180f ? x - 360f : x; }

        // Let down onto its wheels by its tyres' room over the ground (a raycast from each fitted rim, TyreRooms); MSC's own
        // flags (Wheel.onGroundDown, by reflection as GarageMover reads it) count only where too few tyres are read
        // (BuildGuard.NextLetDown: they lagged, four flagged with the tyres 48 cm up). First up, slowly, while a tyre is near
        // the ground (its spring pressed: let go there the car shot up at over 1 m/s and the battery's joint broke); then
        // turned level with the ground under its tyres, their rooms as a plane (LevelWithTyres: a tyre sunk 3 cm while
        // another hung in the air tipped the car onto it as it was let go); then down, creeping over the last few cm, until
        // three tyres are within TyreContact of the ground, turned level again if one sinks in before that, then let go: it
        // sinks onto its springs. With its tyres read it may go PastFloor below From, never further. The hold moves it (At,
        // Turn), so it stays kinematic all the way down; how hard it moved over the next Settling seconds goes in
        // LogLowestPart's line (a tip shows as a spin there, while it may still end upright).
        IEnumerable SetDown(Hold h, string why = "")
        {
            if (h == null || h.Body == null || car == null) yield break;
            h.Moving = true;
            settled = "";
            BellyColliders();
            Doing("letting the car down onto its wheels");
            int fitted, touching = WheelsTouching(out fitted);
            int firstTouching = touching;
            float clear = TyreRooms(), up = h.At.y - h.From.y;
            string firstRooms = RoomsText();
            float speed = 0f, raised = 0f;
            // By physics steps (never a clock that runs on through MSC's pause: let go mid-air, it would drop onto its wheels).
            for (int i = 0; i < 1500 && raised < 0.5f && BuildGuard.RaiseFirst(tyreRooms.ToArray(), fitted, touching); i++)
            {
                while (Paused && hold == h) yield return null;
                if (hold != h || car == null) yield break;
                float step = 0.1f * Time.fixedDeltaTime;  // 10 cm/s
                h.At += Vector3.up * step;
                raised += step;
                yield return new WaitForFixedUpdate();
                if (hold != h || car == null) yield break;
                touching = WheelsTouching(out fitted);
                clear = TyreRooms();
            }
            foreach (var step in LevelWithTyres(h)) yield return step;
            if (hold != h || car == null) yield break;
            float firstLevel = levelled;
            int relevels = 0;
            var rule = BuildGuard.LetDown.Lower;
            for (int i = 0; i < 3000; i++)
            {
                while (Paused && hold == h) yield return null;
                if (hold != h || car == null) yield break;
                touching = WheelsTouching(out fitted);
                clear = TyreRooms();
                float overFloor = h.At.y - h.From.y;
                rule = BuildGuard.NextLetDown(tyreRooms.ToArray(), fitted, touching, overFloor, relevels);
                if (rule == BuildGuard.LetDown.Relevel)
                {
                    relevels++;
                    speed = 0f;
                    foreach (var step in LevelWithTyres(h)) yield return step;
                    if (hold != h || car == null) yield break;
                    // Not a plane, or hardly turned (twisted ground, a tyre hanging lower than the rest: it would sink the same
                    // tyre again): let go there.
                    if (levelled < LevelEnough) { rule = BuildGuard.LetDown.LetGoSunk; break; }
                    continue;
                }
                if (rule != BuildGuard.LetDown.Lower) break;
                if (overFloor < 0f && BellyRoom() < BellyClear) { rule = BuildGuard.LetDown.LetGoBelly; break; }
                // Speeding up, and creeping once the tyres are near: what hangs on it never feels a jerk.
                float dt = Time.fixedDeltaTime;
                float room = Mathf.Max(BuildGuard.RoomToLower(tyreRooms.Count, fitted, overFloor), 0f);
                float near = float.IsNaN(clear) ? room : Mathf.Max(clear, 0f);
                speed = Mathf.Min(speed + JackAccel * dt, JackSpeed, Mathf.Max(JackCreep, Mathf.Sqrt(2f * JackAccel * Mathf.Max(near - 0.03f, 0f))));
                h.At += Vector3.down * Mathf.Min(room, speed * dt);
                yield return new WaitForFixedUpdate();
            }
            // Out of steps (still lowering or levelling after a minute of them): kept up on its stand where it is, not let go
            // wherever that is, said once; a build takes it over from there.
            if (BuildGuard.GaveUp(rule))
            {
                h.Stand = true;
                h.GaveUp = true;
                h.Moving = false;
                log($"satsuma: hold: {why}the car not let down: out of steps {(rule == BuildGuard.LetDown.Relevel ? "levelling" : "lowering")} it, " +
                    $"{h.At.y - h.From.y:+0.00;-0.00} m over its floor, the tyres {RoomsText()} off the ground, {fitted} wheels on: " +
                    $"left up on its stand until a build or a load takes it ({HoldCounts(h)})");
                yield break;
            }
            // Onto its springs: on from tyre contact a little further under the hold, not let go with them hanging at full
            // droop (let go there with all four tyres 1 cm off, it dropped at over 1 m/s and the battery's joint broke).
            // Stops early once a tyre reads TyreSink in (its rim not rising: its spring at its end) or the body nears the ground.
            float pressed = 0f;
            if (rule == BuildGuard.LetDown.LetGoTyres)
                for (int i = 0; i < 1500 && pressed < OntoSprings; i++)
                {
                    while (Paused && hold == h) yield return null;
                    if (hold != h || car == null) yield break;
                    TyreRooms();
                    bool sunk = false;
                    foreach (var r in tyreRooms) sunk |= r <= -BuildGuard.TyreSink;
                    if (sunk || BellyRoom() < BellyClear) break;
                    float step = Mathf.Min(OntoSprings - pressed, JackCreep * Time.fixedDeltaTime);
                    h.At += Vector3.down * step;
                    pressed += step;
                    yield return new WaitForFixedUpdate();
                }
            if (hold != h || car == null) yield break;
            touching = WheelsTouching(out fitted);
            TyreRooms();
            while (Paused && hold == h) yield return null;
            if (hold != h || h.Body == null) yield break;
            var body = h.Body;
            LetGo(h, null);
            if (!body.isKinematic) SoftLanding.Begin(body);
            string because =
                rule == BuildGuard.LetDown.LetGoTyres ? $"{BuildGuard.TyresDown(fitted)} tyres down by their raycasts, pressed {pressed * 100f:0.0} cm onto its springs" :
                rule == BuildGuard.LetDown.LetGoFlags ? $"MSC's flags, {tyreRooms.Count} tyres read" :
                rule == BuildGuard.LetDown.LetGoSunk ? $"a tyre sunk in with fewer down, levelled {relevels} times" :
                rule == BuildGuard.LetDown.LetGoFloor ? "down at its floor" :
                $"its body {BellyClear * 100f:0} cm over the ground, below its floor";
            log($"satsuma: hold: {why}the car let down onto its {fitted} wheels{(fitted < 4 ? " (the others' corners on bare hubs)" : "")} from {up:0.00} m up, let go on {because} " +
                $"(at first {(firstTouching < 0 ? "contact unread" : firstTouching + " touching")}, the tyres {firstRooms} off the ground; " +
                $"raised {raised:0.00} m, {(firstLevel < 0f ? "not levelled with its tyres" : $"turned {firstLevel:0.0} degrees level with its tyres")}; " +
                $"at the end {(touching < 0 ? "contact unread" : touching + " touching")}, the tyres {RoomsText()} off the ground by their rims, " +
                $"{body.position.y - h.From.y:+0.00;-0.00} m over its floor; {HoldCounts(h)})");
            // Settled before the next part, its peak speed and spin meanwhile (left held by its vehicle link: none), and how
            // far it tipped: its up from the let-go on (a tip onto its wheels shows here, its spin damped by SoftLanding).
            float peakSpeed = 0f, peakSpin = 0f, peakTilt = 0f;
            var upAtLetGo = body.rotation * Vector3.up;
            for (float until = Time.realtimeSinceStartup + Settling; Time.realtimeSinceStartup < until && car != null; )
            {
                if (body != null && !body.isKinematic)
                {
                    peakSpeed = Mathf.Max(peakSpeed, body.velocity.magnitude);
                    peakSpin = Mathf.Max(peakSpin, body.angularVelocity.magnitude);
                }
                if (body != null) peakTilt = Mathf.Max(peakTilt, Vector3.Angle(upAtLetGo, body.rotation * Vector3.up));
                yield return null;
            }
            settled = $", at most {peakSpeed:0.00} m/s and {peakSpin:0.00} rad/s in the {Settling:0} s after it was let down, tipped at most {peakTilt:0.0} degrees from how it was let go";
        }

        const float Settling = 3f;  // s
        string settled = "";        // the last set-down's peak speed and spin, for LogLowestPart's line
        float levelled;             // degrees LevelWithTyres last turned the car, -1 when its tyres' rooms weren't a plane
        const float LevelEnough = 0.1f;  // degrees: a turn less than this is level already
        const float BellyClear = 0.03f;  // m: lowered past its floor, never closer than this over the ground by its body
        const float OntoSprings = 0.04f; // m: on down past tyre contact before letting go (its static sag is about 5 cm)

        // The car turned level with the ground under its tyres (BuildGuard.Relevel: their rooms as a plane over the rims),
        // about its middle, eased at HoldTurnEase with the descent paused, and raised as far as that leaves every tyre in
        // the ground. levelled: the degrees turned, -1 when the rooms weren't a plane (fewer than four read, a pit's edge).
        IEnumerable LevelWithTyres(Hold h)
        {
            levelled = -1f;
            TyreRooms();
            float b, c, mid;
            var pivot = h.Body.position;
            if (!BuildGuard.Relevel(tyreX.ToArray(), tyreRooms.ToArray(), tyreZ.ToArray(), pivot.x, pivot.z, out b, out c, out mid)) yield break;
            var to = Quaternion.FromToRotation(Vector3.up, new Vector3(b, 1f, c).normalized) * h.Turn;
            levelled = Quaternion.Angle(to, h.Turn);
            float rise = Mathf.Max(0f, -mid), risen = 0f;
            bool turned = levelled < LevelEnough;  // Quaternion.Angle reads a few hundredths of a degree between near-equal turns
            for (int i = 0; i < 1500 && (!turned || risen < rise); i++)
            {
                while (Paused && hold == h) yield return null;
                if (hold != h || car == null) yield break;
                float dt = Time.fixedDeltaTime, ease = BuildGuard.HoldTurnEase * dt;
                turned = turned || Quaternion.Angle(h.Turn, to) <= ease;
                h.Turn = turned ? to : Quaternion.RotateTowards(h.Turn, to, ease);
                float step = Mathf.Min(rise - risen, 0.1f * dt);  // 10 cm/s, as the raise
                h.At += Vector3.up * step;
                risen += step;
                yield return new WaitForFixedUpdate();
            }
        }

        // How many of the wheels with a rim on touch the ground (MSC's Wheel.onGroundDown), -1 when unreadable; fitted: those
        // with a rim on.
        int WheelsTouching(out int fitted)
        {
            fitted = 0;
            int touching = 0;
            bool read = false;
            FindWheels(false);
            foreach (var c in wheelParts)
            {
                if (c == null || !c.gameObject.activeInHierarchy || Rim(c) == null) continue;
                fitted++;
                var on = onGroundDown != null ? onGroundDown.GetValue(c) as bool? : null;
                if (on == null) continue;
                read = true;
                if (on.Value) touching++;
            }
            return read ? touching : -1;
        }

        // The room under each fitted rim's tyre (its centre less the stock tyre radius, down to the first collider that isn't
        // the car's), with the rim's world x and z, for each the ray found ground under; tyreRooms empty with none. Returns
        // the least, NaN with none.
        readonly List<float> tyreRooms = new List<float>();
        readonly List<float> tyreX = new List<float>();
        readonly List<float> tyreZ = new List<float>();

        float TyreRooms()
        {
            tyreRooms.Clear();
            tyreX.Clear();
            tyreZ.Clear();
            float least = float.NaN;
            FindWheels(false);
            foreach (var c in wheelParts)
            {
                var t = c != null && c.gameObject.activeInHierarchy ? Rim(c) : null;
                if (t == null) continue;
                var from = t.position + Vector3.up * 0.5f;
                float ground = float.NaN;
                foreach (var hit in Physics.RaycastAll(from, Vector3.down, 3f))
                {
                    // The ground: never a body (a loose part lying under the car read as ground 33 cm too high, and the car was
                    // let go there and dropped onto its wheels).
                    if (hit.collider == null || hit.collider.isTrigger || hit.collider.attachedRigidbody != null || hit.collider.transform.IsChildOf(car) || IsPlayer(hit.collider)) continue;
                    if (float.IsNaN(ground) || hit.distance < ground) ground = hit.distance;
                }
                if (float.IsNaN(ground)) continue;
                float room = ground - 0.5f - StockTireRadius;
                tyreRooms.Add(room);
                tyreX.Add(t.position.x);
                tyreZ.Add(t.position.z);
                if (float.IsNaN(least) || room < least) least = room;
            }
            return least;
        }

        string RoomsText()
        {
            var cm = new List<string>();
            foreach (var r in tyreRooms) cm.Add((r * 100f).ToString("0.0"));
            return cm.Count > 0 ? string.Join(", ", cm.ToArray()) + " cm" : "none read";
        }

        // The valve clearances set as a player sets them with the wrench on the rocker shaft's adjusting bolts (each
        // ValveAdjust/BoltPM's Screw: TIGHTEN takes 0.3 off the clearance its Valve names, UNTIGHTEN adds 0.3), toward the
        // middle of what MSC's Engine/Valves wants (SatsumaBuild.ValveTurn): the starter save's sat where it left them.
        IEnumerable TuneValves()
        {
            var valves = new List<PlayMakerFSM>();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>())
                if (f.FsmName == "Screw" && f.transform.parent != null && f.transform.parent.name == "ValveAdjust") valves.Add(f);
            if (valves.Count == 0) { log("satsuma: full: no valve adjusting bolts on the car (the rocker shaft off?), valves left as they are"); yield break; }
            var names = new List<string>();
            var clearances = new List<FsmFloat>();
            var from = new List<float>();
            foreach (var f in valves)
            {
                var valve = f.FsmVariables.FindFsmString("Valve");
                var entry = f.FsmVariables.FindFsmGameObject("db_PartRequired");
                var data = entry != null && entry.Value != null ? Fsm(entry.Value.transform, "Data") : null;
                var clearance = data != null && valve != null ? data.FsmVariables.FindFsmFloat(valve.Value) : null;
                names.Add(valve != null ? valve.Value : "?");
                clearances.Add(clearance);
                from.Add(clearance != null ? clearance.Value : float.NaN);
            }
            Doing("setting the valves");
            turning = true;
            int turns = 0;
            for (; turns < SatsumaBuild.ValveTurns && car != null; turns++)
            {
                bool any = false;
                for (int i = 0; i < valves.Count; i++)
                {
                    var turn = valves[i] != null && clearances[i] != null ? SatsumaBuild.ValveTurn(names[i], clearances[i].Value) : null;
                    if (turn == null) continue;
                    valves[i].SendEvent(turn);
                    any = true;
                }
                if (!any) break;
                for (float next = Time.realtimeSinceStartup + 0.1f; Time.realtimeSinceStartup < next; ) yield return null;
            }
            turning = false;
            var set = new List<string>();
            for (int i = 0; i < valves.Count; i++)
                set.Add($"{names[i]} {(clearances[i] == null ? "unread" : $"{from[i]:0.00} -> {clearances[i].Value:0.00}")}");
            log($"satsuma: full: valves set in {turns} turns: {string.Join(", ", set.ToArray())}");
        }

        // The spark timing set as a player sets it, turning the distributor by hand (its HandRotate's Clockwise and
        // Counterwise states: 0.2 a scroll, written to its database entry's SparkAngle) toward SatsumaBuild.SparkTarget.
        IEnumerable TimeSpark()
        {
            Transform distributor = FindActiveBelow(car, "distributor(Clone)");
            var hand = distributor != null ? Fsm(distributor, "HandRotate") : null;
            var check = distributor != null ? Fsm(distributor, "BoltCheck") : null;
            var entry = check != null ? check.FsmVariables.FindFsmGameObject("db_ThisPart") : null;
            var data = entry != null && entry.Value != null ? Fsm(entry.Value.transform, "Data") : null;
            var angle = data != null ? data.FsmVariables.FindFsmFloat("SparkAngle") : null;
            if (hand == null || angle == null || SaveSync.SwitchState == null)
            {
                log($"satsuma: full: the distributor's {(distributor == null ? "part" : hand == null ? "HandRotate" : "SparkAngle")} not found, spark timing left as it is");
                yield break;
            }
            float from = angle.Value;
            int turns = 0;
            string turn = null;
            Doing("timing the spark");
            for (; turns < SatsumaBuild.SparkTurns && car != null && hand != null && (turn = SatsumaBuild.SparkTurn(angle.Value)) != null; turns++)
            {
                var state = hand.Fsm.GetState(turn == "CLOCKWISE" ? "Clockwise" : "Counterwise");
                if (state == null) break;
                SaveSync.SwitchState.Invoke(hand.Fsm, new object[] { state });
                for (float next = Time.realtimeSinceStartup + 0.05f; Time.realtimeSinceStartup < next; ) yield return null;
            }
            log(SatsumaBuild.SparkTurn(angle.Value) == null
                ? $"satsuma: full: spark timing from {from:0.00} to {angle.Value:0.00} in {turns} turns of the distributor"
                : $"satsuma: full: spark timing still at {angle.Value:0.00} after {turns} turns of the distributor (from {from:0.00})");
        }

        // Places whose part closes in bolts of the parts before it, so every bolt showing is turned in first, as a player
        // bolts up before closing up (the pass-end turn came too late: the camshaft gear went on over the camshaft's two,
        // the oil pan under the pistons', the gearbox over the clutch cover plate's six, and the car revved in gear
        // without moving).
        static readonly string[] BoltUpFirst = { "trigger_camshaft gear", "trigger_oilpan", "trigger_gearbox" };

        // Places whose part hangs below the sills at a front wheel arch: on a car lying on its belly without wheels it
        // reaches into the ground there (the island's ground under the bay), and its joint broke the step it went on (the
        // left fender three times, the front left mudflap with it). They wait until the car stands on a wheel or is held
        // up, as a player fits them, unless nothing else is left to do (OnItsBelly).
        static readonly string[] OffTheGround = { "trigger_fender_left", "trigger_fender_right", "trigger_mudflap_fl", "trigger_mudflap_fr" };

        // The car lying on its belly: no wheel on any of its wheel places, and not held up by the build.
        bool OnItsBelly(List<PlayMakerFSM> places)
        {
            if (hold != null && hold.Lifted) return false;
            foreach (var f in places)
                if (f != null && f.gameObject.activeInHierarchy && f.name.StartsWith(WheelPlace, StringComparison.Ordinal) && HasItsPart(f))
                    return false;
            return true;
        }

        // Parts that must wait for another to go on first, by their database object, with that other's name: a place
        // whose Assembly has db_NotInstalled* variables refuses its part once those are installed (the flywheel once the
        // gearbox and the inspection cover are, the clutch cover plate once the drive gear is, the pressure plate once
        // the cover plate is), so while its own part is still off, lies loose and can still go on, they're held back.
        Dictionary<GameObject, string> HeldBack(List<PlayMakerFSM> places, Dictionary<string, List<Transform>> loosePart, SatsumaBuild build, HashSet<int> stuck)
        {
            var held = new Dictionary<GameObject, string>();
            foreach (var fsm in places)
            {
                if (fsm == null || !fsm.gameObject.activeInHierarchy) continue;
                var wanted = Wanted(fsm);
                if (wanted == null || Loose(loosePart, wanted) == null) continue;
                int id = fsm.GetInstanceID();
                if (!build.ShouldTry(id) || stuck.Contains(id)) continue;
                var own = ThisPart(fsm);
                var data = own != null ? Fsm(own.transform, "Data") : null;
                var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
                if (installed != null && installed.Value) continue;
                foreach (var v in fsm.FsmVariables.GameObjectVariables)
                    if (v != null && v.Name.StartsWith("db_NotInstalled", StringComparison.Ordinal) && v.Value != null && !held.ContainsKey(v.Value))
                        held[v.Value] = own != null ? own.name : wanted;
            }
            return held;
        }

        // Whether a place already has its part (SatsumaBuild.AlreadyOn): its database entry installed, or the part its
        // Part/Part1 names on the car. The battery's trigger stays active with the battery in; reset to its start state
        // ("Check Assembly") it writes the battery out of MSC's database.
        Dictionary<GameObject, int> entryPlaces;  // how many places each database entry belongs to, counted once a full
        bool HasItsPart(PlayMakerFSM place)
        {
            var own = ThisPart(place);
            int sharing = 0;
            if (own != null && entryPlaces != null) entryPlaces.TryGetValue(own, out sharing);
            var data = own != null ? Fsm(own.transform, "Data") : null;
            var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
            bool onCar = false;
            foreach (var name in new[] { "Part", "Part1" })
            {
                var v = place.FsmVariables.FindFsmGameObject(name);
                if (v != null && v.Value != null && v.Value.activeInHierarchy && car != null && v.Value.transform.IsChildOf(car) && !LyingOnCar(v.Value.transform)) onCar = true;
            }
            return SatsumaBuild.AlreadyOn(installed != null ? installed.Value : (bool?)null, sharing, onCar);
        }

        // The database object of the part a place puts on (db_ThisPart, or db_ThisPart1 where it takes a choice).
        static GameObject ThisPart(PlayMakerFSM place)
        {
            var v = place.FsmVariables.FindFsmGameObject("db_ThisPart") ?? place.FsmVariables.FindFsmGameObject("db_ThisPart1");
            return v != null ? v.Value : null;
        }

        // What a place wants on and bolted before its part goes on, or null: every database entry its Assembly FSM reads
        // Bolted of (its Check bolts state: db_Required01 for the meters, the subframe for the steering rack and rods), not
        // its own. Tried earlier, its FSM's Drop part sets the Detach of the part it hangs on and MSC takes that one off
        // (the steering rack and rods threw the subframe off so, the meters the dashboard).
        // installedOnly (the stand): a db_PartRequired* only on, not bolted too, as MSC's own place reads it; a Bolted the
        // place's FSM reads itself still counts.
        static string WaitsFor(PlayMakerFSM place, bool installedOnly = false)
        {
            var own = place.FsmVariables.FindFsmGameObject("db_ThisPart");
            // A place whose Requirements state reads its db_PartRequired* Installed (a wheel's: its drum or disc brake). Full
            // switches the FSM past that state, so it waits here instead, for the part bolted too, as a player fits the wheel
            // on a bolted brake. Unchecked, the rims went on in the first pass onto bare hubs, and the car then stood on its
            // wheels while the wishbones, struts and spindles went on under it: each one jolted it, and the fenders, the
            // bootlid, the rear bumper and the battery came off at about 1.1e9 (the rim hitting the fender as it rose).
            foreach (var v in place.FsmVariables.GameObjectVariables)
            {
                if (v == null || v.Value == null || !v.Name.StartsWith("db_PartRequired", StringComparison.Ordinal) || (own != null && own.Value == v.Value)) continue;
                var data = Fsm(v.Value.transform, "Data");
                var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
                var bolted = data != null ? data.FsmVariables.FindFsmBool("Bolted") : null;
                if ((installed != null && !installed.Value) || (!installedOnly && bolted != null && !bolted.Value)) return v.Value.name;
            }
            try
            {
                foreach (var state in place.FsmStates)
                    foreach (var action in state.Actions ?? new HutongGames.PlayMaker.FsmStateAction[0])
                    {
                        var get = action as HutongGames.PlayMaker.Actions.GetFsmBool;
                        if (get == null || get.variableName == null || get.variableName.Value != "Bolted") continue;
                        if (MustBeOff(state, get)) continue;
                        var target = place.Fsm.GetOwnerDefaultTarget(get.gameObject);
                        if (target == null || (own != null && own.Value == target)) continue;
                        var data = Fsm(target.transform, "Data");
                        if (data == null) continue;
                        var installed = data.FsmVariables.FindFsmBool("Installed");
                        var bolted = data.FsmVariables.FindFsmBool("Bolted");
                        if ((installed != null && !installed.Value) || (bolted != null && !bolted.Value)) return target.name;
                    }
            }
            catch (Exception) { }  // actions not loaded: nothing to wait for
            return null;
        }

        // A Bolted read that the state wants false (a BoolNoneTrue over it): the battery's place takes the battery only
        // while neither battery cable's clamp is bolted (its Check shoes), as a player fits it before bolting them.
        static bool MustBeOff(HutongGames.PlayMaker.FsmState state, HutongGames.PlayMaker.Actions.GetFsmBool get)
        {
            if (get.storeValue == null || string.IsNullOrEmpty(get.storeValue.Name)) return false;
            foreach (var action in state.Actions)
            {
                var none = action as HutongGames.PlayMaker.Actions.BoolNoneTrue;
                if (none == null || none.boolVariables == null) continue;
                foreach (var b in none.boolVariables)
                    if (b != null && b.Name == get.storeValue.Name) return true;
            }
            return false;
        }

        // SatsumaBuild.LyingOnCar for an object: under the car, but loose by MSC's tag, its body and no joint.
        static bool LyingOnCar(Transform t) =>
            t != null && SatsumaBuild.LyingOnCar(t.CompareTag("PART"), t.GetComponent<Rigidbody>() != null, t.GetComponent<Joint>() != null);

        // The database entries a place wants unbolted before it takes its part, and that are bolted now: the Bolted reads
        // its states want false (MustBeOff: the battery's Check shoes, while neither cable's clamp is bolted).
        static List<GameObject> BoltedButMustBeOff(PlayMakerFSM place)
        {
            var entries = new List<GameObject>();
            try
            {
                foreach (var state in place.FsmStates)
                    foreach (var action in state.Actions ?? new HutongGames.PlayMaker.FsmStateAction[0])
                    {
                        var get = action as HutongGames.PlayMaker.Actions.GetFsmBool;
                        if (get == null || get.variableName == null || get.variableName.Value != "Bolted" || !MustBeOff(state, get)) continue;
                        var target = place.Fsm.GetOwnerDefaultTarget(get.gameObject);
                        var data = target != null ? Fsm(target.transform, "Data") : null;
                        var bolted = data != null ? data.FsmVariables.FindFsmBool("Bolted") : null;
                        if (bolted != null && bolted.Value && !entries.Contains(target)) entries.Add(target);
                    }
            }
            catch (Exception) { }  // actions not loaded: nothing to loosen
            return entries;
        }

        // A place that takes its part only while some parts aren't bolted (BoltedButMustBeOff: the battery's, with a cable's
        // clamp bolted) gets their bolts turned out first, as a player loosens the clamps to set a battery in. MSC's battery
        // place otherwise never takes it (Check shoes sends it back to waiting), and a battery taken off with its clamps
        // bolted stayed out for good. The bolting after (full's, or ready's Tighten) turns them in again.
        // Each place once a build (loosenedFor, cleared as a build or fit starts): a battery that still won't go on would have
        // its clamps turned out before every pass's try and in again by the pass's bolting, and full, counting those as new
        // bolts, would never end early.
        readonly HashSet<int> loosenedFor = new HashSet<int>();
        readonly List<Bolt> loosened = new List<Bolt>();  // the bolts LoosenFirst turned out (Refit turns them in again)

        IEnumerable LoosenFirst(PlayMakerFSM place)
        {
            if (car == null || place == null || loosenedFor.Contains(place.GetInstanceID())) yield break;
            var entries = BoltedButMustBeOff(place);
            if (entries.Count == 0) yield break;
            loosenedFor.Add(place.GetInstanceID());
            var bolts = new List<Bolt>();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>())
            {
                if (f.FsmName != "Screw" || !SatsumaModel.IsTightened(f.name)) continue;
                var check = Fsm(Owner(f.transform, car), "BoltCheck");
                var entry = check != null ? check.FsmVariables.FindFsmGameObject("db_ThisPart") : null;
                if (entry == null || entry.Value == null || !entries.Contains(entry.Value)) continue;
                var stage = f.FsmVariables.FindFsmInt("Stage");
                if (stage != null) bolts.Add(new Bolt { Screw = f, Stage = stage });
            }
            loosened.AddRange(bolts.FindAll(b => b.Stage.Value > 0));
            var counts = new int[2];
            foreach (var step in Turn(bolts, "UNTIGHTEN", counts)) yield return step;
            if (place == null) yield break;
            var names = entries.ConvertAll(e => e != null ? e.name : "?");
            var still = BoltedButMustBeOff(place).ConvertAll(e => e != null ? e.name : "?");
            log($"satsuma: {place.name}: takes its part only with {string.Join(" and ", names.ToArray())} unbolted: {counts[0]} bolts turned out first" +
                (still.Count > 0 ? $", {string.Join(" and ", still.ToArray())} still bolted (MSC won't take it)" : ""));
        }

        // Parts left half mounted (a handover mid-build in the playtest: the battery lost, the headlights in the air), found at
        // the start of every pass of "satsuma full" and so of "satsuma ready":
        //  - a part MSC's database has on that hangs off its place (SatsumaBuild.OffItsPlace: not under its place's Parent
        //    pivot, or far from it) is taken off through its own Remove part, so the pass fits it again from where it lies;
        //  - a part lying on the car that MSC counts as off (LyingOnCar: the battery in its tray after its Remove part) is
        //    said; the pass fits it like any loose part (Loose takes it, HasItsPart doesn't count it as on).
        // Each place once a build (recovered), so a part that won't sit right isn't taken off forever. Not the places a stock
        // build leaves empty (SatsumaModel.NotStock): full wouldn't fit their part again, so a half mounted extra stays as it is.
        IEnumerable TakeOffHalfMounted(GameObject carparts, Predicate<Vector3> near, HashSet<int> recovered)
        {
            if (car == null) yield break;
            var all = new List<PlayMakerFSM>();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>(true))
                if (f.FsmName == "Assembly" && !SatsumaModel.NotStock(f.name)) all.Add(f);
            if (carparts != null)
                foreach (var f in carparts.GetComponentsInChildren<PlayMakerFSM>(true))
                    if (f.FsmName == "Assembly" && !SatsumaModel.NotStock(f.name) && near(f.transform.position)) all.Add(f);
            // Places per entry over every place, on or not (entryPlaces counts the active ones only: a fitted part's trigger
            // is off).
            var sharing = new Dictionary<GameObject, int>();
            foreach (var f in all)
            {
                var e = ThisPart(f);
                if (e == null) continue;
                int n;
                sharing.TryGetValue(e, out n);
                sharing[e] = n + 1;
            }
            var takeOff = new List<KeyValuePair<PlayMakerFSM, Transform>>();
            foreach (var place in all)
            {
                if (place == null || recovered.Contains(place.GetInstanceID())) continue;
                var entry = ThisPart(place);
                var data = entry != null ? Fsm(entry.transform, "Data") : null;
                var installed = data != null ? data.FsmVariables.FindFsmBool("Installed") : null;
                var thisPart = data != null ? data.FsmVariables.FindFsmGameObject("ThisPart") : null;
                var pivot = place.FsmVariables.FindFsmGameObject("Parent");
                if (installed != null && installed.Value && thisPart != null && thisPart.Value != null && thisPart.Value.activeInHierarchy
                    && pivot != null && pivot.Value != null)
                {
                    var part = thisPart.Value.transform;
                    int n;
                    sharing.TryGetValue(entry, out n);
                    float off = Vector3.Distance(part.position, pivot.Value.transform.position);
                    bool under = part.IsChildOf(pivot.Value.transform);
                    if (SatsumaBuild.OffItsPlace(true, n, part.GetComponent<Rigidbody>() == null, under, off))
                    {
                        recovered.Add(place.GetInstanceID());
                        log($"satsuma: full: {place.name}: {part.name} half mounted: installed in MSC's database but {(under ? "" : "not under " + pivot.Value.name + ", ")}" +
                            $"{off:0.00} m from it (under {(part.parent != null ? part.parent.name : "nothing")}, tag {part.tag}); taken off to fit again");
                        takeOff.Add(new KeyValuePair<PlayMakerFSM, Transform>(place, part));
                        continue;
                    }
                }
                if (!place.gameObject.activeInHierarchy) continue;
                foreach (var name in new[] { "Part", "Part1" })
                {
                    var v = place.FsmVariables.FindFsmGameObject(name);
                    if (v == null || v.Value == null || !v.Value.activeInHierarchy || !v.Value.transform.IsChildOf(car) || !LyingOnCar(v.Value.transform)) continue;
                    recovered.Add(place.GetInstanceID());
                    var t = v.Value.transform;
                    log($"satsuma: full: {place.name}: {t.name} lies on the car loose (under {(t.parent != null ? t.parent.name : "nothing")}, tag PART, " +
                        $"no joint{(installed != null ? $", Installed {installed.Value}" : "")}): MSC counts it off, fitted again");
                    break;
                }
            }
            foreach (var kv in takeOff)
            {
                var removal = kv.Value != null ? Fsm(kv.Value, "Removal") : null;
                var state = removal != null ? removal.Fsm.GetState("Remove part") : null;
                if (state == null || SaveSync.SwitchState == null)
                {
                    log($"satsuma: full: {(kv.Key != null ? kv.Key.name : "?")}: {(kv.Value != null ? kv.Value.name : "its part")} has no Remove part, left as it is");
                    continue;
                }
                // Its bolts out first, as a player takes it off (and as "satsuma bare" does): Remove part takes a part off
                // whatever its bolts, and one taken off tight goes on again with its bolts read as in.
                var itsBolts = new List<Bolt>();
                AddBolts(kv.Value, null, itsBolts);
                var counts = new int[2];
                foreach (var step in Turn(itsBolts, "UNTIGHTEN", counts)) yield return step;
                if (removal == null || car == null) continue;
                SaveSync.SwitchState.Invoke(removal.Fsm, new object[] { state });
                yield return null;
                yield return null;
            }
            if (takeOff.Count > 0) foreach (var step in ASecond()) yield return step;  // the removals that wait a moment before they let go
        }

        // Spike command "satsuma halfmount <words>", for testing the recovery: each part on the car named like that left as a
        // handover left them in the playtest. One on a joint (the battery) goes through its own Remove part, which leaves it
        // in its tray, loose by MSC's tag, its joint gone and Installed false; one fitted rigidly (a headlight) is moved 2 m
        // behind the car into the air and unhung from its pivot, MSC's database still saying installed.
        public void HalfMount(string words)
        {
            if (car == null) { log("satsuma halfmount: not found"); return; }
            var want = words.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (want.Length == 0) { log("satsuma halfmount: which part?"); return; }
            var done = new List<string>();
            foreach (var fsm in car.GetComponentsInChildren<PlayMakerFSM>(false))
            {
                if (fsm.FsmName != "Removal" || !SatsumaFluids.NameHas(fsm.name, want)) continue;
                var part = fsm.transform;
                if (part.GetComponent<Joint>() != null)
                {
                    var state = fsm.Fsm.GetState("Remove part");
                    if (state == null || SaveSync.SwitchState == null) continue;
                    SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                    done.Add($"{part.name} (its Remove part: left under {(part.parent != null ? part.parent.name : "nothing")})");
                }
                else if (part.GetComponent<Rigidbody>() == null)
                {
                    part.SetParent(null, true);
                    part.position = car.position - car.forward * 2f + Vector3.up * 1f;
                    done.Add($"{part.name} (moved into the air 2 m behind the car, its database entry still installed)");
                }
            }
            log(done.Count > 0 ? $"satsuma halfmount: {string.Join(", ", done.ToArray())}" : $"satsuma halfmount: no part on the car named like '{words}'");
        }

        // A place that switches on a copy of its part (ActivateThis, or "<part>(xxxxx)" below the car: the subframe, the
        // trail arms) has a Removal FSM on that copy whose Detach can still be set from when the part last came off: the
        // copy then goes straight to Remove part as it comes on (a new loose part spawned, the trigger on again, the copy
        // off), all in one frame. Cleared before the part goes on, as MSC's own Remove part leaves it.
        void ClearDetach(PlayMakerFSM place, string wanted)
        {
            var copy = CopyOf(place, wanted, true);
            if (copy == null) return;
            foreach (var f in copy.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != "Removal") continue;
                var detach = f.FsmVariables.FindFsmBool("Detach");
                if (detach == null || !detach.Value) continue;
                detach.Value = false;
                log($"satsuma: {place.name}: its copy {copy.name} still had Detach set (MSC would take it straight off again), cleared");
            }
        }

        // A part that left the hand onto a joint (MSC's Assemble added a FixedJoint to the car: the battery) gets its own
        // body back as MSC's hand lets go of it; held kinematic, the joint holding it to the moving car broke at once and
        // its Removal, seeing no joint, took it straight back out. Parts MSC hangs without a joint are left as it sets them.
        void Released(Transform part, Rigidbody body, bool kinematic)
        {
            var joint = part.GetComponent<Joint>();
            if (body == null || kinematic || !body.isKinematic || joint == null) return;
            body.isKinematic = false;
            Watch(part);
            log($"satsuma: {part.name}: on its joint (breaks at {joint.breakForce}/{joint.breakTorque}), its body let go of as MSC's hand does (t={Time.realtimeSinceStartup:0.0})");
        }

        // The loose part itself carries a stale Detach the same way (the starter save's battery: in its tray, its Removal
        // went straight to Remove part, and its place back to Check Assembly, which wrote it out of MSC's database).
        void ClearDetach(PlayMakerFSM place, Transform part)
        {
            if (part == null) return;
            foreach (var f in part.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != "Removal") continue;
                var detach = f.FsmVariables.FindFsmBool("Detach");
                if (detach == null || !detach.Value) continue;
                detach.Value = false;
                log($"satsuma: {place.name}: {part.name} still had Detach set (MSC would take it straight off again), cleared");
            }
        }

        // The loose part a place wants: its HandChild, else the name its Find correct part asks the hand for (the
        // subframe's Assembly has "sub frame(Clone)" written into its GetChild). Null: neither.
        static string Wanted(PlayMakerFSM fsm)
        {
            var handChild = fsm.FsmVariables.FindFsmString("HandChild");
            if (handChild != null && !string.IsNullOrEmpty(handChild.Value)) return handChild.Value;
            // HandChild1 and HandChild2 where the place takes the stock part or another (the gear stick or the GT
            // centre console): the first. Unread, the place was skipped without a word, and MSC's Transmission read no
            // gear stick and drove no wheel (its final drive 100000: the engine revved in gear on the spot).
            var handChild1 = fsm.FsmVariables.FindFsmString("HandChild1");
            if (handChild1 != null && !string.IsNullOrEmpty(handChild1.Value)) return handChild1.Value;
            // The wheels have no "Find correct part": "Find correct part 2" asks for "wheel_regula" (the stock rim) first.
            var find = fsm.Fsm.GetState("Find correct part") ?? fsm.Fsm.GetState("Find correct part 2");
            try
            {
                if (find != null && find.Actions != null)
                    foreach (var action in find.Actions)
                    {
                        var get = action as HutongGames.PlayMaker.Actions.GetChild;
                        if (get != null && get.childName != null && !get.childName.UseVariable && !string.IsNullOrEmpty(get.childName.Value))
                            return get.childName.Value;
                    }
            }
            catch (Exception) { }  // actions not loaded: as no name
            // A place that takes one of several (Part1..Part4: the steering wheel's GT, rally, sport and stock): the
            // stock one, the car's own (the GT one was asked for, and none lay at home).
            for (int i = 1; i <= 9; i++)
            {
                var choice = fsm.FsmVariables.FindFsmGameObject("Part" + i);
                if (choice == null) break;
                if (choice.Value != null && choice.Value.name.StartsWith("stock ", StringComparison.Ordinal)) return choice.Value.name;
            }
            // A place whose Find correct part takes whatever PART is in the hand and compares it with its Part1 (the
            // stock one) and Part2 (the flywheel on the crankshaft): the stock part's name.
            var part1 = fsm.FsmVariables.FindFsmGameObject("Part1");
            if (part1 != null && part1.Value != null) return part1.Value.name;
            return null;
        }

        // One part on through its trigger's Assembly FSM: the loose part (HandChild) into the hand, the
        // FSM to Find correct part, then ASSEMBLE. On: it left the hand (destroyed, its copy switched on,
        // or hung on its pivot); else it goes back where it lay.
        // What a try changed that must go back however it ends (an exception through the coroutine disposes it here):
        // MSC's hand in front of the player, the held part colliding with the car again.
        sealed class Held
        {
            public Transform Pivot;
            public Vector3 HandAt;
            public readonly List<KeyValuePair<Collider, Collider>> Ignored = new List<KeyValuePair<Collider, Collider>>();
            public bool HandBack;
            public Transform Car;  // the car the ignores are with (braced before they end), null for a loose part's body

            public void Undo()
            {
                if (!HandBack && Pivot != null) Pivot.localPosition = HandAt;
                HandBack = true;
                Collide();
            }

            // Collisions back for every pair still there (a collider switched off since forgets its ignores anyway, and Unity
            // refuses the call for it).
            public void Collide()
            {
                // The car's shapes filtered again put a spike through the joints hanging parts on it: a fender just put on
                // broke at 1.1e9 as its bolts turned, hitting nothing (VehicleTune.Brace).
                if (Ignored.Count > 0 && Car != null) VehicleTune.BraceFor(Car, "a fitted part meets it again");
                foreach (var pair in Ignored)
                    if (Live(pair.Key) && Live(pair.Value)) Physics.IgnoreCollision(pair.Key, pair.Value, false);
                Ignored.Clear();
            }

            static bool Live(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;
        }

        IEnumerable Put(PlayMakerFSM fsm, Transform pivot, Try result, Dictionary<string, List<Transform>> loose)
        {
            var held = new Held();
            try { foreach (var step in PutSteps(fsm, pivot, result, loose, held)) yield return step; }
            finally { held.Undo(); }
        }

        IEnumerable PutSteps(PlayMakerFSM fsm, Transform pivot, Try result, Dictionary<string, List<Transform>> loose, Held guard)
        {
            var wanted = Wanted(fsm);
            var part = wanted != null ? Loose(loose, wanted) : null;
            Doing($"putting on {fsm.name}");
            if (part == null)
            {
                log($"satsuma: {fsm.name}: no loose {wanted ?? "part"}");
                yield break;
            }
            // Only with a loose part to fit: a fitted battery's trigger stays active, and "fit trigger_battery" on it turned
            // its clamps out for nothing.
            foreach (var step in LoosenFirst(fsm)) yield return step;
            if (fsm == null || car == null || part == null) yield break;
            var parent = part.parent;
            var position = part.position;
            var rotation = part.rotation;
            var body = part.GetComponent<Rigidbody>();
            bool kinematic = body != null && body.isKinematic;
            if (body != null) body.isKinematic = true;
            // Every part is held right at its place, as a player holds it there to fit it: MSC's hand (ItemPivot, the part
            // on it) is moved onto the trigger for the try. Places check how near: the dashboard and headlights want their
            // part within 10 cm (DistanceTolerance), the hubcaps the hand itself, the mudflaps and xmas lights the part
            // within 0.5 or 1 m (or their Wait for assembly drops straight back to Check for Part collision and ASSEMBLE
            // goes unheard). Meanwhile the part ignores collisions with what it goes onto (the body its place is on, and
            // all that hangs there), so a solid kinematic part held inside the car never shoves it. Its colliders are left
            // as they are: switched off and back on, they overrode what MSC's Assemble and the FSMs it starts set on them
            // (built so, the car stuck leaving the pit with a front wheel in the air).
            // The whole car when the place is on it (a mudflap's place is on a fender, a body of its own, and the mudflap
            // held there shoved the car itself), else the loose part's body it is on (the block in CARPARTS).
            Transform onto = car != null && fsm.transform.IsChildOf(car) ? car : null;
            if (onto == null) { var b = fsm.GetComponentInParent<Rigidbody>(); onto = b != null ? b.transform : null; }
            var ontoColliders = onto != null ? onto.GetComponentsInChildren<Collider>() : new Collider[0];
            if (onto == car && car != null) { guard.Car = car; VehicleTune.BraceFor(car, "a part to fit ignores it"); }
            if (onto != null)
                foreach (var mine in part.GetComponentsInChildren<Collider>())
                {
                    if (!mine.enabled || mine.isTrigger) continue;
                    foreach (var theirs in ontoColliders)
                    {
                        if (!theirs.enabled || theirs.isTrigger || theirs.transform.IsChildOf(part)) continue;
                        Physics.IgnoreCollision(mine, theirs, true);
                        guard.Ignored.Add(new KeyValuePair<Collider, Collider>(mine, theirs));
                    }
                }
            var handAt = pivot.localPosition;
            var handTurned = pivot.localRotation;
            guard.Pivot = pivot;
            guard.HandAt = handAt;
            var box = LocalBox(part);
            part.SetParent(pivot, false);
            part.localPosition = Vector3.zero;
            pivot.position = fsm.transform.position;
            // Where its FSM checks the hand (and keeps what it found for Assemble): "Find correct part", or the wheels'
            // "Find correct part 2"; else straight to waiting for the click.
            var state = fsm.Fsm.GetState("Find correct part") ?? fsm.Fsm.GetState("Find correct part 2") ?? fsm.Fsm.GetState("Wait for assembly");
            if (state != null && SaveSync.SwitchState != null) SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
            yield return null;
            // Put back where it lay, as it was: whenever it didn't go on (or its place went away meanwhile).
            void Restore()
            {
                pivot.localPosition = handAt;
                if (part == null) return;
                part.SetParent(parent, true);
                part.position = position;
                part.rotation = rotation;
                if (body != null) body.isKinematic = kinematic;
            }
            if (fsm == null) { Restore(); yield break; }  // its trigger went (a load): nothing to put it on
            if (part != null && guarding && hold != null && !hold.Stand) ClearPlace(fsm, part, onto, pivot, box);  // a full build's (a stopped one leaves guarding set)
            ClearDetach(fsm, wanted);
            ClearDetach(fsm, part);
            bool probed = probing && ProbeKey(fsm.name) != null;
            string states = probed ? fsm.ActiveStateName : null;
            // The part its Assemble works on (its FSM's Part): a wheel's "Find correct part 2" asks the hand for wheel_regula
            // and then for wheel_offset into the same variable, which leaves it empty, and Assemble then fails on its first
            // action. Set to the part in the hand when empty.
            var held = fsm != null ? fsm.FsmVariables.FindFsmGameObject("Part") : null;
            if (held != null && held.Value == null && part != null) held.Value = part.gameObject;
            if (fsm != null) fsm.SendEvent("ASSEMBLE");
            if (probed) states += " -ASSEMBLE-> " + fsm.ActiveStateName;
            // Until it left the hand or its FSM is back to waiting for a part: some go through Wait states
            // (the bootlid, the rear seat and panels) for longer than a few frames. 3 s at most.
            float until = Time.realtimeSinceStartup + 3f;
            for (int i = 0; ; i++)
            {
                yield return null;
                if (fsm != null && part != null && part.IsChildOf(pivot)) pivot.position = fsm.transform.position;  // should MSC's hand have moved it
                if (probed && fsm != null && !states.EndsWith(fsm.ActiveStateName)) states += " -> " + fsm.ActiveStateName;
                if (part != null && !part.IsChildOf(pivot))
                {
                    // Held still by the vehicle link (lying loose on the car, the island not all there): the build's now.
                    if (TakeKept != null && TakeKept(body)) kinematic = false;  // and left be half a second as it goes in (KeepLoose)
                    Released(part, body, kinematic);
                    break;
                }
                if (part == null || fsm == null) break;
                if (i >= 10 && (fsm.ActiveStateName == "Check for Part collision" || Time.realtimeSinceStartup >= until)) break;
            }
            // On: destroyed (its copy switched on) or hung somewhere (a pivot of the car or of a loose block).
            // Out of the hand onto nothing is MSC dropping it (its Requirements: what it hangs on isn't bolted).
            // MSC may hang a part and let it go again a few frames later (what it hangs on isn't bolted): on
            // only once it still is after Settle.
            // A copy-type part (the loose one destroyed, its copy switched on) has to stay so too: its trigger off and
            // the copy on after Settle (a stale Detach or a Drop part takes it straight off again).
            bool copied = part == null;
            bool went = part == null || (!part.IsChildOf(pivot) && part.parent != null);
            for (float settled = Time.realtimeSinceStartup + Settle; went && Time.realtimeSinceStartup < settled; )
            {
                yield return null;
                went = copied || (part != null && !part.IsChildOf(pivot) && part.parent != null);
            }
            if (copied)
            {
                var copy = fsm != null ? CopyOf(fsm, wanted, false) : null;
                went = (fsm == null || !fsm.gameObject.activeInHierarchy) && (copy != null || fsm == null);
            }
            result.Outcome = went ? SatsumaBuild.Outcome.On
                : part != null && part.IsChildOf(pivot) ? SatsumaBuild.Outcome.StayedInHand : SatsumaBuild.Outcome.Dropped;
            result.State = fsm != null ? fsm.ActiveStateName : null;
            if (probed && fsm != null) log($"satsuma: probe: {fsm.name} states {states}; now {ProbeLine(fsm, part, wanted)}");
            // As it is on: the hung part, or the copy MSC switched on for it ("sub frame(Clone)" -> "sub frame(xxxxx)").
            result.Part = part != null ? part : fsm != null ? CopyOf(fsm, wanted, false) : null;
            if (went) Watch(result.Part);
            if (!went && part != null && result.Outcome == SatsumaBuild.Outcome.StayedInHand && result.State != null && result.State.StartsWith("Assemble"))
            {
                // Stuck in its Assemble (an action failed): what the part is made of, and where it lay.
                var kinds = new List<string>();
                foreach (var c in part.GetComponents<Component>()) if (c != null) kinds.Add(c.GetType().Name + (c is PlayMakerFSM ? ":" + ((PlayMakerFSM)c).FsmName : ""));
                log($"satsuma: {fsm.name}: stuck in {result.State} with {part.name} [{string.Join(", ", kinds.ToArray())}], it lay under {(parent != null ? ModelSender.PathBelow(parent.root, parent) + " (" + parent.root.name + ")" : "nothing")}");
            }
            if (!went) Restore();
            // A place left in its Assemble (an action of it failed) waits there for good: back to its start, so the part
            // can still go on later by hand.
            if (!went && fsm != null && fsm.ActiveStateName != null && fsm.ActiveStateName.StartsWith("Assemble") && SaveSync.SwitchState != null && !HasItsPart(fsm))
            {
                var start = fsm.Fsm.GetState(fsm.Fsm.StartState);
                if (start != null) SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { start });
            }
            pivot.localPosition = handAt;  // the hand back in front of the player
            pivot.localRotation = handTurned;
            guard.HandBack = true;
            guard.Collide();  // as it is now, on or put back: it collides with the car again
            log($"satsuma: {(fsm != null ? fsm.name : "trigger")}: {wanted} {(went ? "on" : (result.Outcome == SatsumaBuild.Outcome.Dropped ? "dropped" : "didn't go on") + " (FSM in " + result.State + ")")}");
        }

        // Spike command "satsuma bare": takes every part with a Removal FSM off as MSC's Remove part state
        // does (the copy switched off and the loose part back, or the part unhung), deepest first. Unlike a restore
        // (SatsumaPlan.Removal's anchors) it takes the sub frame off with the block in it too: a bare car is the point,
        // and the next `full` puts the sub frame on again (its copy switched on, the block with it, or EngineIn takes the
        // block out and lines it up again).
        public IEnumerator Strip() => Building(StripSteps());

        IEnumerator StripSteps()
        {
            if (car == null) { log("satsuma: not found"); yield break; }
            var carparts = GameObject.Find("CARPARTS");
            var own = GarageMover.PlayersOwn();
            // Every bolt turned out first, as `full loose` does: Remove part takes a part off whatever its bolts, and a
            // part taken off tight would go on again tight (a scenario that bolts it finds its bolts in already).
            var loosened = new int[2];
            foreach (var step in Turn(Bolts(carparts, own), "UNTIGHTEN", loosened)) yield return step;
            if (car == null) yield break;
            var on = new List<Transform>();  // its own list: the half-second scan refills parts meanwhile
            Find(on, lastPlayer);
            int off = 0;
            var taken = new HashSet<string>();  // the loose parts' names ("(Clone)"), for Rehome
            for (int i = on.Count - 1; i >= 0; i--)
            {
                var t = on[i];
                if (t == null || car == null || !t.IsChildOf(car) || !t.gameObject.activeInHierarchy) continue;
                var fsm = Fsm(t, "Removal");
                var state = fsm != null ? fsm.Fsm.GetState("Remove part") : null;
                if (state == null || SaveSync.SwitchState == null) continue;
                SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                taken.Add(LooseName(t.name));
                off++;
                yield return null;
                yield return null;
            }
            // MSC's Remove part leaves the loose part at the scene's root; the starter save keeps them under CARPARTS, so the
            // ones taken off go back there and a scenario's strip leaves the bay as a fresh session has it (the board and
            // the keeper find a part at the root too, GarageMover.IsSatsumaPart; a second for the removals that wait a
            // moment before they let their part go).
            foreach (var step in ASecond()) yield return step;
            int homed = Rehome(carparts, own, taken);
            // And what is fitted onto a loose part of the player's (the engine built on its block, `full noengine`; never
            // a shop's or the junkyard's), deepest first, so a scenario's strip leaves every part loose whatever was built
            // before.
            int offLoose = 0;
            if (carparts != null)
            {
                var fitted = new List<PlayMakerFSM>();
                foreach (var fsm in carparts.GetComponentsInChildren<PlayMakerFSM>())  // active ones only
                {
                    if (fsm.FsmName != "Removal") continue;
                    var body = LooseBody(fsm.transform.parent);
                    if (body != null && own(body.position)) fitted.Add(fsm);
                }
                for (int i = fitted.Count - 1; i >= 0; i--)
                {
                    var fsm = fitted[i];
                    if (fsm == null || !fsm.gameObject.activeInHierarchy || LooseBody(fsm.transform.parent) == null) continue;
                    var state = fsm.Fsm.GetState("Remove part");
                    if (state == null || SaveSync.SwitchState == null) continue;
                    SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                    taken.Add(LooseName(fsm.gameObject.name));
                    offLoose++;
                    yield return null;
                    yield return null;
                }
            }
            if (offLoose > 0)
            {
                foreach (var step in ASecond()) yield return step;
                homed += Rehome(carparts, own, taken);
            }
            nextScan = 0f;
            for (int i = 0; i < 5; i++) yield return null;
            if (car == null) yield break;
            Find(on, lastPlayer);
            int stillFitted = 0;  // on a loose part of the player's: the next scenario's parts would be missing from their slots
            if (carparts != null)
                foreach (var fsm in carparts.GetComponentsInChildren<PlayMakerFSM>())
                {
                    if (fsm.FsmName != "Removal") continue;
                    var body = LooseBody(fsm.transform.parent);
                    if (body != null && own(body.position)) { stillFitted++; log($"satsuma: bare: {fsm.gameObject.name} still on the loose {body.name}"); }
                }
            log($"satsuma: {loosened[0]} bolts turned out, took {off} parts off, {on.Count} still on (without a Removal FSM: wiring, the halfshafts, as MSC has them), {offLoose} off loose parts, {stillFitted} still on loose parts, {homed} put back under CARPARTS");
        }

        // A second of frames, so a coroutine waiting on Building sees it busy throughout.
        static IEnumerable ASecond()
        {
            float until = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        // A fitted copy's name as its loose part has it: "sub frame(xxxxx)" -> "sub frame(Clone)".
        static string LooseName(string name) => SatsumaPlan.LooseName(name);

        // The player's loose Satsuma parts that lie at the scene's root, where MSC's Remove part leaves them (the ones the
        // strip took off, by name, and any the bay has a slot for: the engine MSC let fall off its mounts as their bolts
        // came out), moved under CARPARTS/PartsCar, where they lie in the starter save, their pose kept. Not anything else
        // at the root (a thrown bottle is a "(Clone)" tagged PART too). Returns how many.
        static int Rehome(GameObject carparts, Predicate<Vector3> own, HashSet<string> taken)
        {
            var group = carparts != null ? carparts.transform.Find("PartsCar") : null;
            if (group == null) return 0;
            int moved = 0;
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())  // active ones only
            {
                var t = body.transform;
                if (t.parent != null || !(taken.Contains(t.name) || SatsumaBay.Listed(t.name)) || !t.CompareTag("PART") || !own(t.position)) continue;
                t.SetParent(group, true);
                moved++;
            }
            return moved;
        }

        static PlayMakerFSM Fsm(Transform t, string name)
        {
            foreach (var f in t.GetComponents<PlayMakerFSM>())
                if (f.FsmName == name) return f;
            return null;
        }

        // The copy MSC switches on for a place's part ("sub frame(Clone)" -> "sub frame(xxxxx)"): looked for next to the
        // place first (the subframe's beside trigger_subframe), then on the whole car; null without a "(Clone)" name.
        Transform CopyOf(PlayMakerFSM place, string wanted, bool inactiveToo)
        {
            var activate = place.FsmVariables.FindFsmGameObject("ActivateThis");
            if (activate != null && activate.Value != null)
                return inactiveToo || activate.Value.activeInHierarchy ? activate.Value.transform : null;
            if (car == null || wanted == null || !wanted.EndsWith("(Clone)")) return null;
            var name = wanted.Substring(0, wanted.Length - "(Clone)".Length) + "(xxxxx)";
            var near = place.transform.parent;
            var copy = near != null ? (inactiveToo ? FindBelow(near, name) : FindActiveBelow(near, name)) : null;
            if (copy != null) return copy;
            Transform best = null;  // the nearest of that name on the car (left and right copies may share it)
            foreach (var t in car.GetComponentsInChildren<Transform>(inactiveToo))
                if (t.name == name && (best == null || (t.position - place.transform.position).sqrMagnitude < (best.position - place.transform.position).sqrMagnitude))
                    best = t;
            return best;
        }

        static Transform FindActiveBelow(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>())
                if (t.name == name) return t;
            return null;
        }

        static Transform FindBelow(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        // Parts the stock car has that don't start at the player's home, taken from where they lie when none of the player's
        // own does: the stock rims (wheel_regula) and the stock steering wheel lie in MSC's map away from home in the starter save (CARPARTS/PartsCar);
        // never the junkyard's (PartsGT). Only these, so nothing else for sale anywhere is fitted.
        static readonly string[] StockAway = { "wheel_regula", "stock steering wheel(Clone)" };

        Dictionary<string, List<Transform>> awayStock;  // looked up once a build
        readonly HashSet<string> loggedAway = new HashSet<string>();

        void StockFromAway(Dictionary<string, List<Transform>> loose)
        {
            if (awayStock == null)
            {
                awayStock = new Dictionary<string, List<Transform>>();
                var all = LooseParts();
                foreach (var name in StockAway)
                {
                    List<Transform> found;
                    if (!all.TryGetValue(name, out found)) continue;
                    var stock = found.FindAll(t => t.root.name == "CARPARTS" && t.parent != null && t.parent.name == "PartsCar");
                    if (stock.Count > 0) awayStock[name] = stock;
                }
            }
            foreach (var kv in awayStock)
            {
                List<Transform> have;
                if (loose.TryGetValue(kv.Key, out have) && have.Exists(t => t != null && t.gameObject.activeInHierarchy)) continue;
                if (!kv.Value.Exists(t => t != null && car != null && !t.IsChildOf(car))) continue;  // all on the car already
                if (loggedAway.Add(kv.Key)) log($"satsuma: full: none of the player's {kv.Key} near: the {kv.Value.Count} stock ones at {kv.Value[0].position} instead");
                loose[kv.Key] = kv.Value;
            }
        }

        // The loose parts by name (tagged PART; where near says, if given), looked up once per pass (Loose checks each
        // is still loose when taken).
        Dictionary<string, List<Transform>> LooseParts(Predicate<Vector3> near = null)
        {
            var byName = new Dictionary<string, List<Transform>>();
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                var t = body.transform;
                if (!t.CompareTag("PART") || (near != null && !near(t.position))) continue;
                List<Transform> list;
                if (!byName.TryGetValue(t.name, out list)) byName[t.name] = list = new List<Transform>();
                list.Add(t);
            }
            return byName;
        }

        // Mounted on another part (the engine's parts on a loose block).
        static bool OnAPart(Transform t)
        {
            for (var p = t.parent; p != null; p = p.parent) if (p.CompareTag("PART")) return true;
            return false;
        }

        // A loose part by name: active, tagged PART, not on the car (unless it only lies there, LyingOnCar) and not mounted
        // on another part (the engine's parts on its block in CARPARTS: two triggers wanting the same part mustn't take it
        // from each other).
        Transform Loose(Dictionary<string, List<Transform>> loose, string name)
        {
            List<Transform> list;
            if (loose == null || !loose.TryGetValue(name, out list)) return null;
            foreach (var t in list)
            {
                if (t == null || !t.gameObject.activeInHierarchy || t.name != name || (car != null && t.IsChildOf(car) && !LyingOnCar(t))) continue;
                if (!OnAPart(t)) return t;
            }
            return null;
        }
    }
}
