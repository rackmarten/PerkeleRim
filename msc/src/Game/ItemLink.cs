using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // MSC's physics items near the player, for Skyrim to draw (ItemState, models through ModelSender).
    // MSC itself handles picking them up, carrying, dropping, throwing and using them; this only reports
    // where they are. An item is a Rigidbody object that is one of MSC's items (named "...(itemx)" or
    // kept under ITEMS) or any small loose physics object (a thrown bottle). Each direct child of an
    // item that has meshes is sent as an item of its own, posed on its own: a beer case's bottles are
    // its children, so drinking one takes just that bottle away and all bottles share one model. The
    // floor jack and the engine hoist send every mesh as a piece of its own, as their moving parts sit
    // deeper than that.
    public unsafe class ItemLink
    {
        const float KeepRadius = ItemReach.Bay;  // meters from the player's feet to let an item go: a thrown bottle flies 35 m, the island reaches 58 m
        const float ScanEvery = 0.5f;     // seconds between looking for new items
        const float HoldMax = 10f;        // seconds a carried item waits for its ground at most
        const float LooseMassMax = 30f;   // kg: heavier loose rigidbodies aren't items
        const float VehicleMassMin = 100f;  // kg: rigidbodies below a root this heavy are vehicle parts

        class Entry
        {
            public Transform Transform;
            public uint Id;
            public uint Model;
            public Renderer[] Renderers;  // the ones its model is made of
            public bool Form;             // Model is a Skyrim form id (junk, JunkLink): Skyrim draws its own model
        }

        readonly Island island;
        readonly ModelSender models;
        readonly Action<string> log;
        readonly Func<Vector3, Vector3?> findGround;  // island ground under a point, null = none yet
        readonly List<Rigidbody> holding = new List<Rigidbody>();  // carried items waiting for their ground
        float holdUntil;
        readonly List<Transform> items = new List<Transform>();  // item roots
        readonly List<Entry> entries = new List<Entry>();         // items and their pieces, in ItemReach.Compare's order
        float nextScan;
        int lastCount = -1, lastShown = -1;
        Entry focus;           // the bolt MSC's tools are on (BoltFocus), sent last while there is one
        static readonly ModelSender.Look LitBolt = new ModelSender.Look { Key = "lit", Lit = true };  // with MSC's highlight
        uint itemsGeneration;  // anchor the items' island positions are for, 0 = none yet
        Vec3 itemsAnchor;      // its Skyrim position

        public ItemLink(Island island, ModelSender models, Func<Vector3, Vector3?> findGround, Action<string> log)
        {
            this.island = island;
            this.models = models;
            this.log = log;
            this.findGround = findGround;
        }

        // Call every LateUpdate. playing: MSC owns the player and it stands on the current island. bolt: the highlighted
        // bolt's mesh (BoltFocus), drawn as one more item at its live pose with MSC's highlight; null for none.
        public void Update(Link link, bool playing, Transform player, Vector3 feet, Transform bolt = null)
        {
            var state = new ItemState { frame = (uint)Time.frameCount, generation = island.Generation };
            if (!playing || player == null)
            {
                link.WriteItems(ref state);  // items are kept, to come along to the next anchor
                return;
            }
            Release();
            if (itemsGeneration != island.Generation)
            {
                if (itemsGeneration != 0) Carry(player, feet);
                itemsGeneration = island.Generation;
                itemsAnchor = island.Anchor;
                nextScan = 0f;
            }
            if (Time.realtimeSinceStartup >= nextScan)
            {
                nextScan = Time.realtimeSinceStartup + ScanEvery;
                Scan(player, feet);
            }
            int n = 0;
            foreach (var e in entries)
            {
                if (e.Transform == null) continue;  // destroyed since the scan (a bottle drunk)
                if (bolt != null && e.Transform == bolt) continue;  // a bolt of this item with the wrench on it: drawn lit below
                if (n >= Wire.ItemCapacity - 1 && bolt != null) break;  // room for the bolt
                state.Set(n++, Pose(e, player));
            }
            if (bolt != null && n < Wire.ItemCapacity)
            {
                if (focus == null || focus.Transform != bolt)
                {
                    var only = bolt;
                    // Its own id (the mesh's instance id with the top bit set, apart from the items' own), the model read with
                    // MSC's highlight material, which keys it apart from the plain bolts.
                    focus = new Entry { Transform = bolt, Id = unchecked((uint)bolt.GetInstanceID()) | 0x80000000u,
                        Model = models.IdFor(bolt, t => t == only, LitBolt), Renderers = new[] { bolt.GetComponent<Renderer>() } };
                }
                state.Set(n++, Pose(focus, player));
            }
            else focus = null;
            state.count = (uint)n;
            link.WriteItems(ref state);
        }

        // Logs every item Skyrim gets (spike command "items").
        public void Dump()
        {
            log($"items: {entries.Count} entries from {items.Count} items");
            foreach (var e in entries)
                if (e.Transform != null)
                    log($"items: {e.Id:X8} {Path(e.Transform)} model {e.Model:X8} renderers {e.Renderers.Length} " +
                        $"layer {(e.Renderers.Length > 0 && e.Renderers[0] != null ? LayerMask.LayerToName(e.Renderers[0].gameObject.layer) : "-")}");
        }

        // The items near the player for a snapshot (SaveSync), but not the ones in the player's hands
        // (they come along with the player).
        public List<Snapshot.Body> Capture(Transform player)
        {
            var list = new List<Snapshot.Body>();
            foreach (var t in items)
            {
                if (t == null || (player != null && t.IsChildOf(player))) continue;
                if (JunkLink.FormOf(t) != 0) continue;  // Skyrim's own item: gone with the handback, in its inventory
                var body = t.GetComponent<Rigidbody>();
                bool moving = body != null && !body.isKinematic;
                var v = moving ? body.velocity : Vector3.zero;
                var a = moving ? body.angularVelocity : Vector3.zero;
                list.Add(new Snapshot.Body
                {
                    Id = t.GetInstanceID(),
                    Name = t.name,
                    Position = island.IslandToSkyrim(new Vec3(t.position.x, t.position.y, t.position.z)),
                    Rotation = new Quat(t.rotation.x, t.rotation.y, t.rotation.z, t.rotation.w),
                    Velocity = new Vec3(v.x, v.y, v.z),
                    Angular = new Vec3(a.x, a.y, a.z),
                    Bottles = BeerGift.Bottles(t),
                });
            }
            return list;
        }

        // Puts items back where a snapshot had them, on the current island, by instance id (so only
        // within the MSC session that took it). Items in the player's hands now stay there; ones
        // without ground yet are held until it arrives. Beer cases get their bottle count back.
        public Func<Rigidbody, bool> KeptRestored;  // GarageMover.Restored: takes the Satsuma's loose parts and the bay's tools
        public Func<Transform, Vector3, bool> KeptCarry;  // GarageMover.Carry: the bay's tools on a new anchor

        static int Depth(Transform t)
        {
            int d = 0;
            for (; t.parent != null; t = t.parent) d++;
            return d;
        }

        // Whether t is mounted on something now: on a vehicle (MSC's cars have CarDynamics on their root) or on another
        // part (a piston on a loose block). MSC keeps the body of some fitted parts on a joint to the car (the doors, the
        // fenders, the bumpers, docs/PROTOCOL.md), so a part that lay loose when Skyrim saved can be the same body on the
        // car now. Not the bay tools' bodies: the hoist's hook is tagged PART, and a block hung on it is restored with it.
        static bool Mounted(Transform t)
        {
            if (GarageMover.UnderBayTool(t)) return false;
            for (var a = t.parent; a != null; a = a.parent)
                if (a.GetComponent<CarDynamics>() != null || a.CompareTag("PART")) return true;
            return false;
        }

        public void Restore(List<Snapshot.Body> saved, Transform player)
        {
            var byId = new Dictionary<int, Snapshot.Body>();
            foreach (var b in saved) byId[b.Id] = b;
            int moved = 0, held = 0, mounted = 0;
            // Roots before the bodies below them (the jack's lift pad, the hoist's hook, a block hung on it), so moving a
            // root afterwards never drags a restored child off its pose.
            var bodies = new List<KeyValuePair<int, Rigidbody>>();
            foreach (Rigidbody body in UnityEngine.Object.FindObjectsOfType(typeof(Rigidbody)))
                if (byId.ContainsKey(body.transform.GetInstanceID())) bodies.Add(new KeyValuePair<int, Rigidbody>(Depth(body.transform), body));
            bodies.Sort((x, y) => x.Key.CompareTo(y.Key));
            foreach (var pair in bodies)
            {
                var body = pair.Value;
                var t = body.transform;
                Snapshot.Body b;
                if (!byId.TryGetValue(t.GetInstanceID(), out b)) continue;
                byId.Remove(b.Id);
                if (player != null && t.IsChildOf(player)) continue;
                // Fitted since the save (MSC doesn't go back with Skyrim's load): it stays where MSC has it, on its slot.
                // Set loose, its joint would tear it off the car, or leave it drawn by the wall or in the sky.
                if (Mounted(t)) { mounted++; continue; }
                var at = island.SkyrimToIsland(b.Position);
                t.position = new Vector3(at.x, at.y, at.z);
                t.rotation = new Quaternion(b.Rotation.x, b.Rotation.y, b.Rotation.z, b.Rotation.w);
                body.position = t.position;
                body.rotation = t.rotation;
                if (KeptRestored != null && KeptRestored(body))
                {
                    moved++;  // GarageMover keeps it (and holds it for its ground)
                    continue;
                }
                if (findGround(t.position).HasValue)
                {
                    if (!body.isKinematic)
                    {
                        body.velocity = new Vector3(b.Velocity.x, b.Velocity.y, b.Velocity.z);
                        body.angularVelocity = new Vector3(b.Angular.x, b.Angular.y, b.Angular.z);
                    }
                }
                else if (!body.isKinematic)
                {
                    body.isKinematic = true;
                    holding.Add(body);
                    held++;
                }
                if (b.Bottles >= 0) BeerGift.SetBottles(t, b.Bottles, log);
                moved++;
            }
            if (held > 0) holdUntil = Time.realtimeSinceStartup + HoldMax;
            nextScan = 0f;
            log($"items: {moved} of {saved.Count} saved items back, {held} held for their ground" +
                (mounted > 0 ? $", {mounted} left on the car or the part they're fitted to now" : "") +
                (byId.Count > 0 ? $", {byId.Count} gone (used up, fitted without a body of their own, or from another MSC session)" : ""));
        }

        // A new anchor moved the island under the player: move the items along so each stays where it
        // was in Skyrim's world. Only the ones that end up near the player, where the new island has
        // ground; the rest stay behind. Held items come along with the player anyway.
        void Carry(Transform player, Vector3 feet)
        {
            var d = Coords.SkyrimToUnity(new Vec3(itemsAnchor.x - island.Anchor.x, itemsAnchor.y - island.Anchor.y, itemsAnchor.z - island.Anchor.z));
            var delta = new Vector3(d.x, d.y, d.z);
            float keep = KeepRadius * KeepRadius;
            int moved = 0;
            foreach (var t in items)
            {
                if (t == null || t.IsChildOf(player) || (t.position + delta - feet).sqrMagnitude > keep) continue;
                // The Satsuma's parts keep their place in Skyrim themselves, and the bay's tools (the hoist's hook too) are
                // GarageMover's: put back, or carried along and held for their surface there.
                if (GarageMover.IsSatsumaPart(t)) continue;
                if (GarageMover.UnderBayTool(t))
                {
                    if (KeptCarry != null) KeptCarry(t, delta);
                    continue;
                }
                t.position += delta;
                var body = t.GetComponent<Rigidbody>();
                if (body != null)
                {
                    body.position = t.position;
                    if (!body.isKinematic) { body.isKinematic = true; holding.Add(body); }  // until its ground is there
                }
                moved++;
            }
            items.Clear();
            entries.Clear();
            lastCount = -1;
            holdUntil = Time.realtimeSinceStartup + HoldMax;
            log($"items: {moved} items came along to the gen {island.Generation} anchor, {holding.Count} held for their ground");
        }

        // Lets carried items fall again once the island has ground under them (or after HoldMax).
        void Release()
        {
            if (holding.Count == 0) return;
            bool timeout = Time.realtimeSinceStartup >= holdUntil;
            holding.RemoveAll(body =>
            {
                if (body == null) return true;
                if (!timeout && !findGround(body.position).HasValue) return false;
                body.isKinematic = false;
                return true;
            });
            if (holding.Count == 0) log(timeout ? "items: ground still missing, let the carried items go" : "items: carried items are on their ground");
        }

        ItemPose Pose(Entry e, Transform player)
        {
            var t = e.Transform;
            var pose = new ItemPose { id = e.Id, model = e.Model, flags = e.Form ? Wire.ItemForm : 0u };
            var p = island.IslandToSkyrim(new Vec3(t.position.x, t.position.y, t.position.z));
            pose.position[0] = p.x;
            pose.position[1] = p.y;
            pose.position[2] = p.z;
            var r = t.rotation;
            var q = Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w));
            pose.rotation[0] = q.x;
            pose.rotation[1] = q.y;
            pose.rotation[2] = q.z;
            pose.rotation[3] = q.w;
            if (t.gameObject.activeInHierarchy && (e.Form || AnyEnabled(e.Renderers))) pose.flags |= Wire.ItemVisible;
            if (t.IsChildOf(player)) pose.flags |= Wire.ItemHeld;
            return pose;
        }

        static bool AnyEnabled(Renderer[] renderers)
        {
            foreach (var r in renderers)
                if (r != null && r.enabled) return true;
            return false;
        }

        void Scan(Transform player, Vector3 feet)
        {
            float keep = KeepRadius * KeepRadius;
            items.RemoveAll(t => t == null || (t.position - feet).sqrMagnitude > keep || OnVehicle(t, player));
            var known = new HashSet<Transform>(items);
            int far = 0, held = 0;  // bay pieces picked up from beyond the usual reach, and held kinematic by the keeper
            foreach (Rigidbody body in UnityEngine.Object.FindObjectsOfType(typeof(Rigidbody)))
            {
                var t = body.transform;
                if (known.Contains(t) || !body.gameObject.activeInHierarchy) continue;
                float away = (t.position - feet).sqrMagnitude;
                if (!ItemReach.Reaches(true, away)) continue;
                bool near = ItemReach.Reaches(false, away);
                // The bay's loose parts and tools lie in a hall wider than the usual reach: every shelf is stocked from
                // wherever Kumpo stands in it. Held kinematic by the keeper until their surface is there, they lie on
                // their shelves still.
                bool bay = IsBayPiece(body, player);
                if (!near && !bay) continue;
                if (!bay && !IsItem(body, player)) continue;
                if (bay && !near) far++;
                if (bay && body.isKinematic) held++;
                items.Add(t);
                known.Add(t);
            }
            if (far > 0 || held > 0) log($"items: {far} bay parts and tools picked up from beyond {ItemReach.Near:0} m, {held} held in place by the keeper");
            // What is near Kumpo first, then the bay's far parts and tools (ItemReach.Compare): ItemState holds Wire.ItemCapacity
            // entries and the hall's parts (with their pieces) take most of them, so the far shelves mustn't be what falls off the end.
            var bayItems = new HashSet<Transform>();
            foreach (var item in items)
            {
                var body = item.GetComponent<Rigidbody>();
                if (body != null && IsBayPiece(body, player)) bayItems.Add(item);
            }
            items.Sort((a, b) => ItemReach.Compare(bayItems.Contains(a), (a.position - feet).sqrMagnitude, bayItems.Contains(b), (b.position - feet).sqrMagnitude));

            entries.Clear();
            int shown = 0;
            foreach (var item in items)
            {
                if (entries.Count >= Wire.ItemCapacity) break;
                shown++;
                uint form = JunkLink.FormOf(item);
                if (form != 0)
                {
                    entries.Add(new Entry { Transform = item, Id = unchecked((uint)item.GetInstanceID()), Model = form, Renderers = new Renderer[0], Form = true });
                    continue;
                }
                var root = item;
                if (GarageMover.IsArticulatedTool(item))
                {
                    // The floor jack and the engine hoist move inside: the jack's lift, arm and lever, the
                    // hoist's arm, piston and pump handle, its chain. Every mesh is a piece of its own, posed live;
                    // inactive ones too (the hook's bolts show only once its hook is in use).
                    foreach (var r in item.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (entries.Count >= Wire.ItemCapacity) break;
                        var mesh = r.transform;
                        if (!InsideItem(mesh, item, known)) Add(mesh, t => t == mesh);
                    }
                    continue;
                }
                // The bolts of parts fitted onto this item (the bearings and pistons on a loose engine block): each a piece
                // of its own, posed live, and left out of the models they sit in. A model has them as they were when it
                // was read, unscrewed, and nothing turns them in again, so a bolt tightened with the wrench stayed
                // sticking out of the block.
                var bolts = new HashSet<Transform>(BoltMeshes(item, known));
                Add(item, t => t == root);
                foreach (Transform child in item)
                {
                    if (entries.Count >= Wire.ItemCapacity) break;
                    if (known.Contains(child) || child.GetComponentInChildren<MeshRenderer>() == null) continue;
                    var piece = child;
                    Add(child, t => t.IsChildOf(piece) && !InsideItem(t, piece, known) && !bolts.Contains(t));
                }
                foreach (var mesh in bolts)
                {
                    if (entries.Count >= Wire.ItemCapacity) break;
                    var only = mesh;
                    Add(mesh, t => t == only);
                }
            }
            if (entries.Count != lastCount || shown != lastShown)
            {
                lastCount = entries.Count;
                lastShown = shown;
                log($"items: {entries.Count} entries from {items.Count} items near the player" +
                    (shown < items.Count ? $", the last {items.Count - shown} left out: ItemState holds {Wire.ItemCapacity} entries" : ""));
            }
        }

        // The meshes of an item's bolts that show: the active ones of the Screw FSMs MSC turns in and out by moving their
        // mesh (`<part>/Bolts/BoltPM`, its own mesh or the ones right below it), not those of another item nested in it.
        // None for an item with no part fitted on it: a loose part's own bolts are hidden.
        static List<Transform> BoltMeshes(Transform item, HashSet<Transform> known)
        {
            var meshes = new List<Transform>();
            foreach (var f in item.GetComponentsInChildren<PlayMakerFSM>())
            {
                if (!SatsumaModel.IsBoltScrew(f.FsmName, f.name) || InsideItem(f.transform, item, known)) continue;
                if (f.GetComponent<MeshRenderer>() != null) { meshes.Add(f.transform); continue; }
                foreach (Transform below in f.transform)
                    if (below.gameObject.activeInHierarchy && below.GetComponent<MeshRenderer>() != null) meshes.Add(below);
            }
            return meshes;
        }

        void Add(Transform t, Predicate<Transform> include)
        {
            var renderers = new List<Renderer>();
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
                if (include(r.transform)) renderers.Add(r);
            if (renderers.Count == 0) return;  // a root drawn only by its pieces
            entries.Add(new Entry
            {
                Transform = t,
                Id = unchecked((uint)t.GetInstanceID()),
                Model = models.IdFor(t, include),
                Renderers = renderers.ToArray(),
            });
        }

        // A Satsuma part lying loose or one of the bay's tools (GarageMover): not one in Kumpo's hands (MSC moves that).
        static bool IsBayPiece(Rigidbody body, Transform player)
        {
            var t = body.transform;
            if (t.IsChildOf(player)) return false;
            return GarageMover.IsBayTool(t) || GarageMover.IsLoosePart(body);
        }

        static bool IsItem(Rigidbody body, Transform player)
        {
            var t = body.transform;
            if (JunkLink.FormOf(t) != 0) return true;  // Skyrim's junk: its looks are Skyrim's own
            if (t == player || t.GetComponentInChildren<MeshRenderer>() == null) return false;
            // A vehicle is never one: MSC makes the parked moped light enough to lift by hand, and
            // as an item its whole model was read again (half a second) whenever its parts moved.
            if (t.GetComponent<CarDynamics>() != null) return false;
            if (t.name.Contains("(itemx)") || t.root.name == "ITEMS") return true;
            // The Satsuma's loose parts, the engine block (95 kg) too: they lie in the garage's bay.
            if (t.CompareTag("PART") && GarageMover.IsSatsumaPart(t) && !t.IsChildOf(player) && !body.isKinematic) return true;
            if (t.parent != null && t.parent.name == "ItemPivot") return true;  // in MSC's hand (an empty bottle out of the pocket never lay loose)
            if (t.IsChildOf(player) || body.isKinematic || body.mass > LooseMassMax) return false;
            var rootBody = t.root != t ? t.root.GetComponent<Rigidbody>() : null;
            return rootBody == null || rootBody.mass < VehicleMassMin;
        }

        // Whether an item taken earlier has gone onto a vehicle since: a Satsuma part carried loose and then hung on the
        // car (a headlight, a door, a wheel, the engine block). The car draws it from then on (SatsumaParts), its bolts
        // as pieces that turn; left an item, it was drawn twice, and its Bolts, shown once it is on, came along as one
        // more item with every bolt still where it sat on the loose part. A fresh scan doesn't take it (IsItem: below a
        // vehicle), save MSC's own items by name, and what is in the hands of a player sitting in the car.
        static bool OnVehicle(Transform t, Transform player)
        {
            var root = t.root;
            if (root == t || root.GetComponent<CarDynamics>() == null || t.IsChildOf(player)) return false;
            return !t.name.Contains("(itemx)");
        }

        // Whether t (below piece) belongs to another tracked item nested in the piece, drawn on its own.
        static bool InsideItem(Transform t, Transform piece, HashSet<Transform> known)
        {
            for (var p = t; p != null && p != piece; p = p.parent)
                if (known.Contains(p)) return true;
            return false;
        }

        internal static string Path(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }
    }
}
