using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma bay next to the garage (GarageBay, layout and slot map in Link/SatsumaBay):
    //  - the one-time move (BayMoveSatsuma): the Satsuma's body over the pit in the bay, on its wheels, as MSC has it built
    //    (attached parts stay on it), and every loose Satsuma part at MSC's home onto its slot;
    //  - the garage board (BayPartsHome, BayVehiclesHome): every loose Satsuma part on the island
    //    or at MSC's home back onto its slot, every vehicle to its spot by the garage (the body too);
    //  - BayStand: a save that had the move, with an MSC that hasn't placed the body this session
    //    (restarted since): the body back over the pit;
    //  - BayCheck: counts the Satsuma's parts on the island on and off their slots, for the test kit.
    // Waits for the island's ground under the whole bay (20 s at most), then does it all in one frame
    // and answers GarageDone. MSC's shops and junkyard keep their parts: only home and the island count.
    //
    // It also keeps the Satsuma's loose parts on the island where they lie in Skyrim (Keep): the
    // island is only Skyrim's ground around Kumpo, so a part left behind (on the bay's shelves while he
    // drives to Riverwood) would lose the ground under it and fall, and a new anchor would move it. A
    // kept part's Skyrim pose and space are noted while it lies on ground; without ground it is held
    // kinematic there, in another worldspace or interior it waits far below, and on each new anchor it
    // goes back to its pose. After MSC starts again its parts on the island are where its own save had
    // them for an anchor long gone (stale): held where they are until the island has an anchor, then put
    // away below until the first stand request of the session (Kumpo near the bay of a save that had the
    // move), the board or a move lays them all on their slots again. A part this MSC session saw in its
    // own map or in Kumpo's hands, or that a Skyrim save's snapshot put back, isn't stale.
    // MSC's tools for the car go with the parts and are kept the same way: the spanner set (on the floor
    // by the body's nose), the floor jack and the engine hoist (SatsumaBay.Tools).
    public unsafe class GarageMover
    {
        // A bay tool: one of SatsumaBay.Tools, a direct child of MSC's ITEMS as its scene has them, or at the scene's root,
        // where MSC's hand leaves an item it carried (Drop part unparents it, docs/FSM_MAP.md). In a playtest the spanner
        // set, once carried, lay there out of the keeper's sight, and the move after a load found no spanner set.
        public static bool IsBayTool(Transform t) =>
            SatsumaBay.IsToolPlace(t.name, t.parent != null ? t.parent.name : null, t.parent != null && t.parent.parent == null);

        // The bay tool t is part of: the tool itself or the one a body below it belongs to (the hoist's hook, a block
        // hung on it); null for anything else.
        public static Transform BayToolOf(Transform t)
        {
            for (var a = t; a != null; a = a.parent)
                if (IsBayTool(a)) return a;
            return null;
        }

        public static bool UnderBayTool(Transform t) => BayToolOf(t) != null;

        // The jack and the hoist: their moving parts drawn piece by piece (ItemLink).
        public static bool IsArticulatedTool(Transform t) => IsBayTool(t) && SatsumaBay.Tools[SatsumaBay.ToolIndex(t.name)].Upright;
        const float GroundWait = 20f;
        const float Clearance = 0.02f;   // meters between a part's bottom and the surface it's set on
        const float HomeRadius = 60f;    // meters around MSC's home (YARD/Building/Garage)
        const float IslandBelow = 300f;  // Unity y: above it is the island (at y 1000), below MSC's own map
        const float OnSlot = 0.35f;      // meters from its slot (flat) a part still counts as on it
        const float BodyDrop = 0.03f;    // meters above the floor the car is set down at
        const float LostBelow = -200f;   // Unity y: below MSC's own map, fallen (or put away by Keep)
        const float AwayHeight = -5000f; // Unity y kept parts in another space wait at
        const float KeepScan = 1f;       // seconds between looking for parts to keep
        const int KeepSlices = 8;        // a part lying still has its ground checked every this many frames
        const float SlotHeight = 0.32f;  // meters above or below a slot a part still lies on it (boards are 0.64 apart)
        const float RestNear = 0.6f;     // meters: a held part is let go once a surface is this near under it
        const float ToolDrop = 0.5f;     // meters a bay tool may drop from where it was noted before it's logged

        readonly Island island;
        readonly Func<Vector3, Vector3?> findGround;
        readonly Action<string> log;
        readonly Func<VehicleLink> satsuma;
        readonly Func<VehicleLink[]> vehicles;
        readonly Func<Transform> player;
        readonly List<GarageMessages.Request> pending = new List<GarageMessages.Request>();
        float since;
        GarageDone? unsent;  // an answer the ring had no room for
        bool bodyPlaced;  // this MSC session has set the body down over the pit (or seen it placed)
        Transform settling;    // the body just set down, logged once it has settled (SettledLog)
        float settledAt;
        bool laidOut;     // this MSC session has laid the bay out: parts on the island since are where Kumpo left them
        GarageMessages.Request? lastBay;  // the latest GarageBay: where the garage's raised floor is
        readonly HashSet<Rigidbody> fresh = new HashSet<Rigidbody>();  // seen in MSC's own map or in hand this session, or restored by a load
        readonly HashSet<Rigidbody> heldWhenTaken = new HashSet<Rigidbody>();  // kinematic by Keep when MSC's hand took it

        class Kept
        {
            public Rigidbody Body;
            public bool Known;          // Position, Rotation and the space are noted (it lay on ground)
            public Vec3 Position;       // Skyrim world space
            public Quaternion Rotation; // Unity's (the island only moves, never turns)
            public uint Worldspace, Cell;
            public bool Held;           // kinematic by Keep
            public readonly GroundWait Ground = new GroundWait();  // ground under it while held at this pose (HeldGround)
            public bool Away;           // waiting below, in another space than the island's
            public bool Stale;          // on the island from MSC's own save (restarted): away until laid out
            public string Tool;         // a bay tool's name (said when it drops out of sight), null for a part
        }

        static string ToolName(Rigidbody body) => IsBayTool(body.transform) ? body.name : null;

        static string Path(Transform t)
        {
            string path = t.name;
            for (var a = t.parent; a != null; a = a.parent) path = a.name + "/" + path;
            return path;
        }
        readonly Dictionary<Rigidbody, Kept> kept = new Dictionary<Rigidbody, Kept>();
        float nextKeepScan;
        uint keptGeneration;
        uint bayWorldspace, bayCell;  // the space the last bay request came from (PutOnSlot)
        // The bay tools Keep put back (or away) for the current anchor; any other one ItemLink carries along with the
        // other items (Placed), so a tool Keep hadn't noted yet doesn't stay behind at the old anchor's place.
        readonly HashSet<Rigidbody> placed = new HashSet<Rigidbody>();

        public GarageMover(Island island, Func<Vector3, Vector3?> findGround, Func<VehicleLink> satsuma, Func<VehicleLink[]> vehicles, Func<Transform> player, Action<string> log)
        {
            this.island = island;
            this.findGround = findGround;
            this.satsuma = satsuma;
            this.vehicles = vehicles;
            this.player = player;
            this.log = log;
        }

        public void OnMessage(byte[] payload, int size)
        {
            GarageMessages.Request r;
            if (!GarageMessages.DecodeBay(payload, size, out r))
            {
                log($"garage: bad GarageBay ({size} bytes)");
                return;
            }
            if (pending.Count == 0) since = Time.realtimeSinceStartup;
            pending.Add(r);
            lastBay = r;
            bayWorldspace = island.Worldspace;  // asked from the bay, so Kumpo is in its space
            bayCell = island.Cell;
            log($"garage: asked for {What(r.What)} for gen {r.Generation}");
        }

        // Every LateUpdate. playing: MSC owns the player and it stands on the current island.
        public void Update(Link link, bool playing)
        {
            Keep(playing);
            if (settling != null && Time.realtimeSinceStartup >= settledAt)
            {
                log($"garage: the Satsuma settled: {Settled(settling)}");
                settling = null;
            }
            if (unsent.HasValue && link != null)
            {
                // The last answer didn't fit in the ring: it goes first, nothing is done again.
                if (!Send(link, unsent.Value)) return;
                unsent = null;
            }
            if (pending.Count == 0 || link == null) return;
            if (!playing)
            {
                since = Time.realtimeSinceStartup;  // the ground wait counts from the first frame MSC plays
                return;
            }
            var r = pending[0];
            if (r.Generation != island.Generation)
            {
                log($"garage: the island moved on to gen {island.Generation}, {What(r.What)} for gen {r.Generation} dropped");
                Answer(link, GarageMessages.Done(r, false, false, 0, 0, 0, 0));
                return;
            }
            if (!BayGround(r))
            {
                if (Time.realtimeSinceStartup - since < GroundWait) return;
                log($"garage: no ground at the bay after {GroundWait} s, {What(r.What)} not done");
                Answer(link, GarageMessages.Done(r, false, false, 0, 0, 0, 0));
                return;
            }

            bool body = false;
            int slotted = 0, floor = 0, brought = 0, missed = 0;  // floor: with kBayToolsHome, tools not remade
            var car = satsuma();
            // A stand request in an MSC session that hasn't laid the bay out (it restarted: its parts on the
            // island are where its save had them, for another anchor): laid out again, as by the board, once.
            // The body goes back over the pit while this session hasn't placed it (or seen it there).
            bool stand = (r.What & Wire.BayStand) != 0;
            bool restarted = stand && !laidOut;
            // Only a body still where MSC's own save left it: one Skyrim already had this session (a save's snapshot put
            // it on the road in Whiterun, or Kumpo drove it to the ramp's foot) stays where it is; the stand comes at
            // every new anchor near the bay, and it would snap it back over the pit.
            bool standDown = stand && !bodyPlaced;
            if (standDown && car != null && car.HasHome)
            {
                standDown = false;
                bodyPlaced = true;
                log("garage: the Satsuma stands where Skyrim left it, not set down over the pit");
            }
            if ((r.What & (Wire.BayMoveSatsuma | Wire.BayVehiclesHome)) != 0 || standDown)
                body = SetBodyDown(car, r);
            if (!body && car != null && car.Car != null && OverPit(car.Car, r))
            {
                body = true;
                bodyPlaced = true;  // there already: no need to set it down at a later anchor
            }
            if ((r.What & Wire.BayMoveSatsuma) != 0 && !body && car != null && car.Car != null)
            {
                // Not the move without its body (Kumpo sits in it): Skyrim asks again in a while. With no
                // Satsuma in MSC at all, the parts still come over.
                log("garage: the move not done, the body isn't over the pit");
                Answer(link, GarageMessages.Done(r, false, false, 0, 0, 0, 0));
                return;
            }
            if ((r.What & (Wire.BayMoveSatsuma | Wire.BayPartsHome)) != 0 || restarted)
            {
                PutParts(r, (r.What & Wire.BayPartsHome) != 0 || restarted, out slotted, out floor);
                PutTools(r, (r.What & Wire.BayPartsHome) != 0 || restarted);
            }
            if ((r.What & Wire.BayVehiclesHome) != 0)
                brought = BringVehicles(r);
            if ((r.What & Wire.BayToolsHome) != 0)
                PutToolsHome(r, out slotted, out missed, out floor);
            if ((r.What & Wire.BayCheck) != 0)
                Count(r, out slotted, out missed);
            bool toolsAsked = (r.What & Wire.BayToolsHome) != 0;
            log($"garage: {What(r.What)} done: body {(body ? "over the pit" : "not there")}, {slotted} {(toolsAsked ? "tools on their spots" : "parts on their slots")}, {floor} {(toolsAsked ? "tools not made anew" : "on the floor")}, {brought} vehicles home{((r.What & Wire.BayCheck) != 0 ? $", {missed} off their slots" : "")}{(toolsAsked ? $", {missed} tools left where they are" : "")}");
            Answer(link, GarageMessages.Done(r, true, body, slotted, floor, brought, missed));
        }

        void Answer(Link link, GarageDone done)
        {
            pending.RemoveAt(0);
            since = Time.realtimeSinceStartup;
            if (Send(link, done)) return;
            log("garage: GarageDone didn't fit in the ring, sent again next frame");
            unsent = done;
        }

        bool Send(Link link, GarageDone done)
        {
            var payload = new byte[sizeof(GarageDone)];
            fixed (byte* p = payload) *(GarageDone*)p = done;
            return link.Send(MessageType.GarageDone, payload, payload.Length);
        }

        static string What(uint what)
        {
            var parts = new List<string>();
            if ((what & Wire.BayMoveSatsuma) != 0) parts.Add("the move");
            if ((what & Wire.BayPartsHome) != 0) parts.Add("parts home");
            if ((what & Wire.BayVehiclesHome) != 0) parts.Add("vehicles home");
            if ((what & Wire.BayStand) != 0) parts.Add("the stand");
            if ((what & Wire.BayToolsHome) != 0) parts.Add("tools home");
            if ((what & Wire.BayCheck) != 0) parts.Add("a check");
            return parts.Count > 0 ? string.Join(" + ", parts.ToArray()) : "nothing";
        }

        Vector3 Island(float x, float y, float z)
        {
            var at = island.SkyrimToIsland(new Vec3(x, y, z));
            return new Vector3(at.x, at.y, at.z);
        }

        // Whether the island has its ground under the whole bay: the floor under the car's wheels, every
        // shelf and the floor's corners (the hall spans more than one collision chunk).
        bool BayGround(GarageMessages.Request r)
        {
            if (!WheelFloor(r).HasValue) return false;
            foreach (var shelf in SatsumaBay.Shelves)
                if (!findGround(BayPoint(r, shelf.X, shelf.Y, SatsumaBay.BoardHeights[SatsumaBay.BoardHeights.Length - 1])).HasValue) return false;
            float fx = SatsumaBay.FloorHalfX - 40f, fy = SatsumaBay.WallY - 40f;
            foreach (var c in new[] { new Vector2(fx, fy), new Vector2(fx, -fy), new Vector2(-fx, fy), new Vector2(-fx, -fy) })
                if (!findGround(BayPoint(r, c.x, c.y, 0f)).HasValue) return false;
            return true;
        }

        Vector3 BayPoint(GarageMessages.Request r, float bx, float by, float bz)
        {
            float x, y, z;
            SatsumaBay.ToWorld(bx, by, bz, r.Position.x, r.Position.y, r.Position.z, r.Heading, out x, out y, out z);
            return Island(x, y, z);
        }

        // Unity yaw of a direction in the bay frame (radians clockwise from the bay's +X).
        static Quaternion Yaw(GarageMessages.Request r, float along) => Quaternion.Euler(0f, Coords.SkyrimAngleToUnity(r.Heading + along), 0f);

        // ---- The body ----

        bool SetBodyDown(VehicleLink link, GarageMessages.Request r)
        {
            if (link == null) return false;
            link.Find();
            var car = link.Car;
            if (car == null) { log("garage: no Satsuma in MSC"); return false; }
            var p = player();
            if (p != null && p.IsChildOf(car)) { log("garage: Kumpo sits in the Satsuma, left where it is"); return false; }
            var rotation = Yaw(r, 0f);
            var at = BayPoint(r, SatsumaBay.BodyX, SatsumaBay.BodyY, 0f);
            // The floor beside the pit, under its wheels (the highest of the four spots): its lowest drawn
            // point (a tyre, or bare, its sills or floor pan) goes BodyDrop above it, and it settles there on
            // its own, over the pit.
            float top = WheelFloor(r) ?? at.y;
            // Moved there first with everything hung on it (SetDown), so its drawn bottom can be measured, then set at
            // its height. Moving only the car's transform here left the bodies of the parts on joints behind.
            link.SetDown(at, rotation);
            float bottom;
            if (CarBottom(car, out bottom))
            {
                at.y += top + BodyDrop - bottom;
                link.SetDown(at, rotation);
            }
            bodyPlaced = true;
            settling = car;
            settledAt = Time.realtimeSinceStartup + 2f;
            log($"garage: the Satsuma set down over the pit at ({at.x:0.00},{at.y:0.00},{at.z:0.00}), floor {top:0.00}");
            return true;
        }

        // How the body sits 2 s after it was set down: its roll and pitch (signed degrees) and which wheels touch the floor
        // (MSC's Wheel.onGroundDown, by reflection: the CI's stubs don't have it). It once sat rolled 10 degrees with two
        // wheels in the air, and a driven wheel in the air takes all the drive.
        static string Settled(Transform car)
        {
            var e = car.eulerAngles;
            var wheels = new List<string>();
            foreach (var c in car.GetComponentsInChildren<Component>())
            {
                if (c == null || c.GetType().Name != "Wheel") continue;
                var f = c.GetType().GetField("onGroundDown");
                var on = f != null ? f.GetValue(c) as bool? : null;
                var corner = c.transform.parent != null && c.transform.parent.name.StartsWith("Acker") ? c.transform.parent.parent : c.transform.parent;
                wheels.Add($"{(corner != null ? corner.name : c.name)} {(on == null ? "?" : on.Value ? "on" : "OFF")}");
            }
            return $"roll {Mathf.DeltaAngle(0f, e.z):0.0}, pitch {Mathf.DeltaAngle(0f, e.x):0.0}, wheels {string.Join(", ", wheels.ToArray())}";
        }

        // The floor's height (Unity y) under the car's wheels, the highest of the four; null while the
        // island has no ground there.
        float? WheelFloor(GarageMessages.Request r)
        {
            float top = float.MinValue;
            foreach (var x in new[] { -SatsumaBay.WheelX, SatsumaBay.WheelX })
                foreach (var y in new[] { -SatsumaBay.WheelY, SatsumaBay.WheelY })
                {
                    var g = findGround(BayPoint(r, SatsumaBay.BodyX + x, SatsumaBay.BodyY + y, 0f));
                    if (!g.HasValue) return null;
                    top = Mathf.Max(top, g.Value.y);
                }
            return top;
        }

        bool OverPit(Transform car, GarageMessages.Request r)
        {
            var at = BayPoint(r, SatsumaBay.BodyX, SatsumaBay.BodyY, 0f);
            var d = car.position - at;
            d.y = 0f;
            return d.magnitude < 0.5f;
        }

        // ---- The parts ----

        // MSC's home: its garage, else the yard.
        static Vector3? Home()
        {
            var garage = GameObject.Find("YARD/Building/Garage");
            if (garage != null) return garage.transform.position;
            var yard = GameObject.Find("YARD");
            return yard != null ? yard.transform.position : (Vector3?)null;
        }

        // The Satsuma's loose parts: MSC keeps them under CARPARTS (PartsCar, PartsMotor, PartsGT, ...), or at the
        // scene's root once the player took one off or carried it (IsSatsumaPart), tagged PART while off the car,
        // named like a part (SatsumaModel.IsPart, as SatsumaParts has them); at home (within HomeRadius of it, in MSC's own map) or, with island, on the island
        // too, and the lost ones (fallen below MSC's map, or waiting below for another space). The car's own
        // stock rims (wheel_regula under CARPARTS/PartsCar) wherever they lie in MSC's map: a new game has them
        // away from home; never the junkyard's (PartsGT). Not the ones in Kumpo's hands, nor the parts' own
        // triggers.
        List<Rigidbody> LooseParts(bool island, bool withStale = false)
        {
            var list = new List<Rigidbody>();
            var rims = new List<Rigidbody>();  // the car's stock rims away from home
            var home = Home();
            var p = player();
            var car = satsuma() != null ? satsuma().Car : null;
            foreach (Rigidbody body in UnityEngine.Object.FindObjectsOfType(typeof(Rigidbody)))
            {
                var t = body.transform;
                if (!IsLoosePart(body)) continue;
                if ((p != null && t.IsChildOf(p)) || (car != null && t.IsChildOf(car))) continue;
                bool onIsland = t.position.y > IslandBelow || t.position.y < LostBelow;
                bool atHome = !onIsland && home.HasValue && Flat(t.position - home.Value) < HomeRadius;
                Kept k;
                bool stale = withStale && kept.TryGetValue(body, out k) && k.Stale;
                if (!atHome && !onIsland && SatsumaBay.IsRim(t.name) && Folder(t) == "PartsCar")
                {
                    rims.Add(body);
                    continue;
                }
                if (atHome || (island && onIsland) || stale) list.Add(body);
            }
            // The four nearest home: a car has four stock rims (more would be the shops').
            if (rims.Count > 0)
            {
                var from = home ?? Vector3.zero;
                rims.Sort((a, b) => Flat(a.transform.position - from).CompareTo(Flat(b.transform.position - from)));
                for (int i = 0; i < rims.Count && i < 4; i++)
                {
                    var r = rims[i].transform;
                    log($"garage: the stock rim {r.name} from {r.root.name}/{Folder(r)} at {r.position}, {Flat(r.position - from):0} m from home");
                    list.Add(rims[i]);
                }
            }
            // Same parts, same order: by name, then by MSC's instance id.
            list.Sort((a, b) =>
            {
                int byName = string.CompareOrdinal(a.name, b.name);
                return byName != 0 ? byName : a.GetInstanceID().CompareTo(b.GetInstanceID());
            });
            return list;
        }

        // The folder under CARPARTS a part lies in (PartsCar, PartsGT, ...).
        static string Folder(Transform t)
        {
            for (var a = t; a.parent != null; a = a.parent)
                if (a.parent == t.root) return a.name;
            return "";
        }

        // Where a Satsuma part lies loose: under CARPARTS, as a save's load puts every loose part, or at the scene's
        // root, where MSC's Remove part and its hand's drop leave one (a part the player took off or carried), known
        // there by MSC's part database or by a bay slot for its name (the stock rims have no database entry). Not
        // anything else at the root (a thrown bottle is a "(Clone)" tagged PART too).
        public static bool IsSatsumaPart(Transform t) =>
            t.root.name == "CARPARTS" ||
            (t.parent == null && t.CompareTag("PART") && (SatsumaBay.Listed(t.name) || SatsumaDatabase.Has(t.gameObject)));

        // A Satsuma part lying loose: where IsSatsumaPart has it, tagged PART, named like a part, and not bolted to
        // another loose part (the pistons or the head on a block at home go where the block goes).
        public static bool IsLoosePart(Rigidbody body)
        {
            var t = body.transform;
            if (!body.gameObject.activeInHierarchy || !t.CompareTag("PART") || !IsSatsumaPart(t)) return false;
            for (var a = t.parent; a != null && a != t.root; a = a.parent)
                if (a.GetComponent<Rigidbody>() != null || a.CompareTag("PART")) return false;
            return SatsumaModel.IsPart(t.name, HasRemoval(t));
        }

        static bool HasRemoval(Transform t)
        {
            foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                if (fsm.FsmName == "Removal") return true;
            return false;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        // Whether a place is the player's own: on Skyrim's island (the bay), at MSC's home, or below MSC's map where the
        // keeper puts the island's parts away (after an MSC restart, for another space), as the move and the board count
        // it; MSC's shops and junkyard aren't. For "satsuma full", which builds from the player's parts.
        public static Predicate<Vector3> PlayersOwn()
        {
            var home = Home();
            return p => p.y > IslandBelow || p.y < LostBelow || (home.HasValue && Flat(p - home.Value) < HomeRadius);
        }

        List<SatsumaBay.Part> Describe(List<Rigidbody> bodies)
        {
            var parts = new List<SatsumaBay.Part>();
            foreach (var b in bodies)
            {
                var size = Size(b.transform);
                parts.Add(new SatsumaBay.Part { Name = b.name, Longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z)), Height = Mathf.Min(size.x, Mathf.Min(size.y, size.z)) });
            }
            return parts;
        }

        void PutParts(GarageMessages.Request r, bool fromIsland, out int slotted, out int floor)
        {
            slotted = floor = 0;
            // The stale ones too (a restarted MSC's, put away below), wherever the request takes them from.
            var bodies = LooseParts(fromIsland, withStale: true);
            // From home only (the move): the parts lying in the bay already keep their slots.
            var taken = new List<int>();
            if (!fromIsland)
            {
                var moving = new HashSet<Rigidbody>(bodies);
                foreach (var b in LooseParts(true))
                {
                    if (moving.Contains(b)) continue;
                    int under = SlotUnder(r, b.transform);
                    if (under >= 0) taken.Add(under);
                }
            }
            Lay(r, bodies, SatsumaBay.Assign(Describe(bodies), taken), out slotted, out floor);
            laidOut = true;
            log($"garage: {bodies.Count} loose parts {(fromIsland ? "at home and on the island" : "at home")} put in the bay" +
                (taken.Count > 0 ? $", {taken.Count} slots already taken" : ""));
        }

        // A part a load's refit couldn't put back on the car (SatsumaParts.Refit): onto a free slot for it in the bay, else
        // the floor's pile, as the board lays one out. False while this MSC session knows no bay (no GarageBay yet).
        public bool PutOnSlot(Rigidbody body)
        {
            if (!lastBay.HasValue || body == null) return false;
            // Only a part lying loose (not one bolted to a loose block, nor the block on the hoist's hook), and only with
            // Kumpo in the bay's space: elsewhere the bay's coordinates land on the wrong island.
            if (!IsLoosePart(body)) { log($"garage: {body.name} not put in the bay: it isn't lying loose"); return false; }
            if (island.Worldspace != bayWorldspace || island.Cell != bayCell) { log($"garage: {body.name} not put in the bay: Kumpo isn't in its space"); return false; }
            var r = lastBay.Value;
            var taken = new List<int>();
            foreach (var b in LooseParts(true))
            {
                if (b == body) continue;
                int under = SlotUnder(r, b.transform);
                if (under >= 0) taken.Add(under);
            }
            var bodies = new List<Rigidbody> { body };
            int slotted, floor;
            Lay(r, bodies, SatsumaBay.Assign(Describe(bodies), taken), out slotted, out floor);
            Restored(body);  // kept there, held until the surface under it is on the island
            log($"garage: {body.name} put {(slotted > 0 ? "on its slot" : "on the floor")} in the bay");
            return true;
        }

        void Lay(GarageMessages.Request r, List<Rigidbody> bodies, SatsumaBay.Placement[] placed, out int slotted, out int floor)
        {
            slotted = floor = 0;
            for (int i = 0; i < bodies.Count; i++)
            {
                var t = bodies[i].transform;
                Vector3 spot;
                float along;
                if (placed[i].Slot >= 0)
                {
                    var s = SatsumaBay.Slots[placed[i].Slot];
                    spot = BayPoint(r, s.X, s.Y, s.Z);
                    along = s.Along;
                    if (SatsumaBay.SlotsFor(t.name).Contains(placed[i].Slot)) slotted++;  // its own (shelf or floor)
                    else floor++;
                }
                else
                {
                    float x, y, z;
                    SatsumaBay.PileSpot(placed[i].Pile, out x, out y, out z);
                    spot = BayPoint(r, x, y, 0f);
                    along = 0f;
                    floor++;
                    // On the floor's apron, then a layer up for each grid full.
                    var g = findGround(spot);
                    if (g.HasValue) spot = g.Value;
                    spot += Vector3.up * (z / 70f);
                }
                Place(bodies[i], spot, Yaw(r, along));
                Forget(bodies[i]);  // Keep notes its new place once it lies there
            }
        }

        // The slot a part lies on (flat within OnSlot, its bottom on that slot's surface), or -1.
        int SlotUnder(GarageMessages.Request r, Transform part)
        {
            float bottom;
            if (!Bottom(part, out bottom)) bottom = part.position.y;
            var slots = SatsumaBay.Slots;
            for (int i = 0; i < slots.Length; i++)
            {
                var spot = BayPoint(r, slots[i].X, slots[i].Y, slots[i].Z);
                if (Flat(part.position - spot) < OnSlot && Mathf.Abs(bottom - spot.y) < SlotHeight) return i;
            }
            return -1;
        }

        // The bay's tools, each at home or (fromIsland) on the island, onto its spot (SatsumaBay.Tools).
        void PutTools(GarageMessages.Request r, bool fromIsland)
        {
            var home = Home();
            foreach (var tool in SatsumaBay.Tools)
            {
                var go = FindTool(tool.Name, log);
                var body = go != null ? go.GetComponent<Rigidbody>() : null;
                // Not under ITEMS nor at the scene's root: in Kumpo's hand (under its ItemPivot), switched off or gone.
                if (body == null) { log($"garage: no {tool.Name} to put in the bay: {Whereabouts(tool.Name)}"); continue; }
                var t = go.transform;
                bool onIsland = t.position.y > IslandBelow || t.position.y < LostBelow;
                bool atHome = !onIsland && home.HasValue && Flat(t.position - home.Value) < HomeRadius;
                Kept k;
                bool stale = kept.TryGetValue(body, out k) && k.Stale;  // a restarted MSC's, put away below
                if (!atHome && !stale && !(fromIsland && onIsland))
                {
                    log($"garage: the {tool.Name} is elsewhere ({t.position}{(t.parent == null ? ", at the scene's root" : "")}{(k != null ? ", kept there" : "")}), left there");
                    continue;
                }
                // A raised jack on the island may be holding the car up: left there. One put away below (a restarted
                // MSC's, or waiting for its space) holds nothing up and goes to its spot as it is.
                bool reallyOnIsland = t.position.y > IslandBelow && !stale && !(k != null && k.Away);
                if (reallyOnIsland && BayTools.InUse(t)) { log($"garage: the {tool.Name} is in use (maybe holding the car or its engine), left there"); continue; }
                var spot = BayPoint(r, tool.X, tool.Y, 0f);
                if (tool.Upright) Stand(body, spot, Yaw(r, tool.Along), tool.TiltX);
                else Place(body, spot, Yaw(r, tool.Along));
                Forget(body);
                log($"garage: the {tool.Name} put on its spot in the bay");
            }
        }

        // The Workshop's "Get the spanner set back": every bay tool onto its spot, wherever it is, a gone one made anew.
        void PutToolsHome(GarageMessages.Request r, out int done, out int left, out int notMade)
        {
            done = left = notMade = 0;
            foreach (var tool in SatsumaBay.Tools)
            {
                var result = BringTool(tool, BayPoint(r, tool.X, tool.Y, 0f), Yaw(r, tool.Along));
                if (result == ToolResult.Brought) done++;
                else if (result == ToolResult.Left) left++;
                else notMade++;
            }
        }

        // One bay tool to spot (on the ground there), turned yaw: moved, or made anew when it's gone (BayTools); left
        // where it is when it's in Kumpo's hand or in use (ToolReturn). Also the Workshop's "Spawn car stuff", in
        // front of Kumpo.
        public ToolResult BringTool(SatsumaBay.Tool tool, Vector3 spot, Quaternion yaw)
        {
            var p = player();
            bool inHand = false;
            var go = FindTool(tool.Name, log);
            if (go == null) go = BayTools.Elsewhere(tool.Name, p, out inHand);
            // The jack and the hoist aren't parented to the hand: it drags them on a joint.
            inHand |= go != null && JackHandle.InHand(go);
            // Not one put away below (waiting for its space): it holds nothing up.
            bool inUse = go != null && !inHand && go.transform.position.y > LostBelow && BayTools.InUse(go.transform);
            var plan = ToolReturn.Decide(go != null, inHand, inUse);
            if (plan == ToolReturn.Plan.InHand) { log($"garage: the {tool.Name} is in Kumpo's hand, left to him"); return ToolResult.Left; }
            if (plan == ToolReturn.Plan.InUse) { log($"garage: the {tool.Name} is in use (maybe holding the car or its engine), left there"); return ToolResult.Left; }
            if (plan == ToolReturn.Plan.Make)
            {
                go = BayTools.Make(tool.Name, spot, log);
                if (go == null) return ToolResult.NotMade;
            }
            // Back under ITEMS, where the keeper looks, from wherever else it hung (not the root, where MSC's hand
            // leaves one).
            var items = GameObject.Find("ITEMS");
            if (go.transform.parent != null && items != null && go.transform.parent != items.transform) go.transform.parent = items.transform;
            if (!go.activeSelf) go.SetActive(true);
            var body = go.GetComponent<Rigidbody>();
            if (body == null) { log($"garage: the {tool.Name} has no body, left where it is"); return ToolResult.NotMade; }
            Forget(body);
            if (tool.Upright) Stand(body, spot, yaw, tool.TiltX);
            else Place(body, spot, yaw);
            fresh.Add(body);  // this session's: not put away as one a restarted MSC left on the island
            log($"garage: the {tool.Name} {(plan == ToolReturn.Plan.Make ? "was gone: a new one made" : "brought")} at ({spot.x:0.00},{spot.y:0.00},{spot.z:0.00})");
            return ToolResult.Brought;
        }

        // A bay tool where IsBayTool has it, active: under ITEMS, else at the scene's root (once MSC's hand dropped it).
        // Null in Kumpo's hand (under its ItemPivot), switched off or destroyed: Whereabouts says which. Should there be
        // more than one, always the same pick: the first under ITEMS in its order there, else the one at the root MSC
        // made first (the lowest instance id); said in log once for each new count of them.
        public static GameObject FindTool(string name, Action<string> log = null)
        {
            var found = new List<GameObject>();
            var items = GameObject.Find("ITEMS");
            if (items != null && items.transform.parent == null)
                foreach (Transform c in items.transform)
                    if (c.name == name && c.gameObject.activeInHierarchy) found.Add(c.gameObject);
            var roots = new List<GameObject>();
            foreach (Rigidbody b in UnityEngine.Object.FindObjectsOfType(typeof(Rigidbody)))
                if (b.transform.parent == null && b.name == name) roots.Add(b.gameObject);
            roots.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));
            found.AddRange(roots);
            int was;
            if (found.Count > 1 && log != null && (!duplicates.TryGetValue(name, out was) || was != found.Count))
            {
                var where = new List<string>();
                foreach (var go in found) where.Add($"{Path(go.transform)} at {go.transform.position}");
                log($"garage: {found.Count} objects named {name}, took the first: {string.Join("; ", where.ToArray())}");
            }
            if (log != null) duplicates[name] = found.Count;
            return found.Count > 0 ? found[0] : null;
        }

        static readonly Dictionary<string, int> duplicates = new Dictionary<string, int>();  // FindTool's last count by name

        // For the log when a bay tool isn't where the keeper looks (under ITEMS, at the scene's root): every object by
        // its name, inactive ones too, with its path, whether it's on and where it is.
        string Whereabouts(string name)
        {
            var p = player();
            var found = new List<string>();
            foreach (GameObject go in Resources.FindObjectsOfTypeAll(typeof(GameObject)))
            {
                if (go.name != name || go.hideFlags != HideFlags.None) continue;
                var t = go.transform;
                string state = go.activeInHierarchy ? "on" : go.activeSelf ? "off with its parent" : "switched off";
                if (p != null && t.IsChildOf(p)) state += ", in Kumpo's hand";
                found.Add($"{Path(t)} ({state}, at {t.position})");
                if (found.Count >= 4) break;
            }
            return "looked under ITEMS and at the scene's root; by its name " +
                   (found.Count == 0 ? "nothing (destroyed)" : string.Join("; ", found.ToArray()));
        }

        // A tool on its wheels or feet at spot: upright (its root turned tiltX degrees about X, as MSC's
        // scene stands it), heading yaw, its lowest point just above the floor.
        void Stand(Rigidbody body, Vector3 spot, Quaternion yaw, float tiltX)
        {
            var t = body.transform;
            t.position = spot;
            t.rotation = yaw * Quaternion.Euler(tiltX, 0f, 0f);
            var ground = findGround(spot);
            float bottom;
            if (Bottom(t, out bottom) && ground.HasValue) t.position += Vector3.up * (ground.Value.y + Clearance - bottom);
            body.position = t.position;
            body.rotation = t.rotation;
            foreach (var b in t.GetComponentsInChildren<Rigidbody>())
            {
                if (b.isKinematic) continue;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
            }
            if (!body.isKinematic) body.Sleep();  // still on its spot (the hook below stays awake to hang)
        }

        // Sets the part on the surface at spot (a board, the floor): lying on its flattest side (round
        // parts on their edge rolled off the boards), its long side along the slot.
        static readonly Quaternion[] Sides = { Quaternion.identity, Quaternion.Euler(90f, 0f, 0f), Quaternion.Euler(0f, 0f, 90f) };

        void Place(Rigidbody body, Vector3 spot, Quaternion yaw)
        {
            var t = body.transform;
            t.position = spot;
            var along = yaw * Vector3.forward;
            Quaternion best = yaw;
            float bestHeight = float.MaxValue, bestAlong = 0f;
            foreach (var side in Sides)
                foreach (var turn in new[] { 0f, 90f })
                {
                    var rotation = yaw * Quaternion.Euler(0f, turn, 0f) * side;
                    t.rotation = rotation;
                    var size = Size(t);
                    float a = Mathf.Abs(size.x * along.x) + Mathf.Abs(size.z * along.z);
                    // Flattest first (a centimetre's difference doesn't count), then longest along the slot.
                    if (size.y < bestHeight - 0.01f || (Mathf.Abs(size.y - bestHeight) <= 0.01f && a > bestAlong))
                    {
                        best = rotation;
                        bestHeight = Mathf.Min(bestHeight, size.y);
                        bestAlong = a;
                    }
                }
            t.rotation = best;
            var ground = findGround(spot);
            if (ground.HasValue && spot.y - ground.Value.y > 0.1f) ground = spot;  // a pile's upper layer: on the parts below
            float bottom;
            if (Bottom(t, out bottom) && ground.HasValue) t.position += Vector3.up * (ground.Value.y + Clearance - bottom);
            body.position = t.position;
            body.rotation = t.rotation;
            if (!body.isKinematic)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                // Still until something touches it: a halfshaft woken on its board rolled off onto the floor.
                body.Sleep();
            }
        }

        void Count(GarageMessages.Request r, out int on, out int off)
        {
            on = off = 0;
            // Every one on the island (and the lost ones): a part left in a dungeon is off its slot too.
            var bodies = LooseParts(true);
            var inBay = new List<Rigidbody>();
            foreach (var b in bodies)
                if (b.transform.position.y > IslandBelow || b.transform.position.y < LostBelow) inBay.Add(b);
            // On any slot listed for its name (two copies of a part may lie on each other's), not below its height: one
            // fallen off a shelf's board onto the floor under it is off; one lying on another part on the slot is on. Parts without a slot of their own (taken a free one)
            // aren't counted.
            foreach (var b in inBay)
            {
                if (!SatsumaBay.Listed(b.name)) continue;
                float nearest = float.MaxValue, above = 0f;
                int slot = -1;
                bool onIt = false;
                float bottom;
                if (!Bottom(b.transform, out bottom)) bottom = b.transform.position.y;
                foreach (var i in SatsumaBay.SlotsFor(b.name))
                {
                    var s = SatsumaBay.Slots[i];
                    var spot = BayPoint(r, s.X, s.Y, s.Z);
                    float d = Flat(b.transform.position - spot);
                    if (d < OnSlot && bottom - spot.y > -SlotHeight) { onIt = true; break; }
                    if (d < nearest) { nearest = d; slot = i; above = bottom - spot.y; }
                }
                if (onIt) on++;
                else
                {
                    off++;
                    if (off <= 12) log($"garage: {b.name} is {nearest:0.00} m off its nearest slot {slot}, {above:0.00} m above it (at {b.transform.position}{(b.transform.parent == null ? ", at the scene's root" : "")})");
                }
            }
            // The bay's tools that lie on the floor (the spanner set) on their spots too; the jack and the hoist roll
            // about the bay at work, so they aren't counted.
            foreach (var tool in SatsumaBay.Tools)
            {
                if (tool.Upright) continue;
                var go = FindTool(tool.Name, log);
                if (go == null)
                {
                    // Not on its spot either (in Kumpo's hand, gone): counted off, and said where it is.
                    off++;
                    log($"garage: the {tool.Name} isn't in the bay: {Whereabouts(tool.Name)}");
                    continue;
                }
                // On the island (or lost), as the parts: one at MSC's home isn't the bay's yet.
                if (go.transform.position.y <= IslandBelow && go.transform.position.y >= LostBelow) continue;
                var spot = BayPoint(r, tool.X, tool.Y, 0f);
                var ground = findGround(spot);
                float bottom;
                if (!Bottom(go.transform, out bottom)) bottom = go.transform.position.y;
                float flat = Flat(go.transform.position - spot), height = ground.HasValue ? bottom - ground.Value.y : 0f;
                if (flat < OnSlot && Mathf.Abs(height) < SlotHeight) on++;
                else
                {
                    off++;
                    log($"garage: the {tool.Name} is {flat:0.00} m from its spot, {height:0.00} m above the floor there (at {go.transform.position})");
                }
            }
        }

        // An island point in the bay's frame (Skyrim units).
        Vector2 ToBay(GarageMessages.Request r, Vector3 unity)
        {
            var s = island.IslandToSkyrim(new Vec3(unity.x, unity.y, unity.z));
            float dx = s.x - r.Position.x, dy = s.y - r.Position.y;
            float sh = (float)Math.Sin(r.Heading), ch = (float)Math.Cos(r.Heading);
            return new Vector2(dx * sh + dy * ch, -dx * ch + dy * sh);
        }

        // ---- Keeping the parts in Skyrim ----

        // Every LateUpdate. Parts on the island keep their place in Skyrim (see the top).
        void Keep(bool playing)
        {
            var p = player();
            var car = satsuma() != null ? satsuma().Car : null;
            if (Time.realtimeSinceStartup >= nextKeepScan)
            {
                nextKeepScan = Time.realtimeSinceStartup + KeepScan;
                BayTools.KeepTemplates(log);
                foreach (Rigidbody body in UnityEngine.Object.FindObjectsOfType(typeof(Rigidbody)))
                {
                    var t = body.transform;
                    if (kept.ContainsKey(body)) continue;
                    if (p != null && t.IsChildOf(p))
                    {
                        // In Kumpo's hands (MSC moves it under him): where he drops it is his.
                        if (playing && (t.CompareTag("PART") || SatsumaBay.ToolIndex(t.name) >= 0)) fresh.Add(body);  // in hand a tool isn't under ITEMS: by name
                        continue;
                    }
                    if (!(IsBayTool(t) && body.gameObject.activeInHierarchy) && !IsLoosePart(body)) continue;
                    if (car != null && t.IsChildOf(car)) continue;
                    if (t.position.y < IslandBelow)
                    {
                        // MSC's own map (home, shops), seen while Kumpo plays: wherever it goes from here is this
                        // session's. Or lost below.
                        if (playing && t.position.y > LostBelow) fresh.Add(body);
                        continue;
                    }
                    var added = new Kept { Body = body, Tool = ToolName(body), Stale = !laidOut && !fresh.Contains(body) };
                    // Ours held when Kumpo took it: if it's still kinematic, it's let go on its ground.
                    if (heldWhenTaken.Remove(body) && body.isKinematic) added.Held = true;
                    kept[body] = added;
                }
            }
            var gone = new List<Rigidbody>();
            bool newAnchor = playing && island.HasAnchor && island.Generation != keptGeneration;
            if (newAnchor)
            {
                keptGeneration = island.Generation;
                placed.Clear();
            }
            int slice = Time.frameCount % KeepSlices, n = 0;
            foreach (var k in kept.Values)
            {
                n++;
                var body = k.Body;
                if (body == null || !body.gameObject.activeInHierarchy)
                {
                    // A bay tool doesn't go like a fitted part does (switched off, swapped for the car's own): said.
                    if (k.Tool != null) log($"garage: the {k.Tool} kept no more: {(body == null ? "destroyed" : "switched off")}; {Whereabouts(k.Tool)}");
                    gone.Add(body);
                    continue;
                }
                var t = body.transform;
                // In Kumpo's hands, or on the car: not ours until it lies loose again.
                if ((p != null && t.IsChildOf(p)) || (car != null && t.IsChildOf(car)) || (!IsSatsumaPart(t) && !IsBayTool(t)))
                {
                    bool mscHas = (p != null && t.IsChildOf(p)) || (car != null && t.IsChildOf(car));
                    if (k.Tool != null && !mscHas) log($"garage: the {k.Tool} kept no more: under {Path(t)} now, at {t.position}");
                    if (k.Held)
                    {
                        // MSC's hand (or the car) sets isKinematic itself now: left to it, and let go on the
                        // part's next ground if it comes back still kinematic. Under another root: let go now.
                        if (mscHas) heldWhenTaken.Add(body);
                        else body.isKinematic = false;
                        k.Held = false;
                    }
                    if (playing) fresh.Add(body);
                    gone.Add(body);
                    continue;
                }
                if (!playing || !island.HasAnchor)
                {
                    // MSC on its own, or no island yet (MSC just started): held where it is.
                    if (t.position.y > IslandBelow && !k.Held) Hold(k, true);
                    continue;
                }
                if (k.Away && t.position.y > LostBelow)
                {
                    // Taken from its waiting spot (by MSC, or the spike's fetch): noted anew where it lies.
                    k.Away = false;
                    k.Known = false;
                    k.Stale = false;
                    Hold(k, false);
                }
                if (k.Stale)
                {
                    // Where MSC's own save had it, for an anchor long gone: out of the way until laid out.
                    if (!k.Away) PutAway(k);
                    if (newAnchor) placed.Add(body);
                    continue;
                }
                if (newAnchor && (k.Known || k.Away)) placed.Add(body);
                if (newAnchor && k.Known) { PutBack(k); continue; }
                if (k.Away) continue;
                // Its ground: a moving part every frame, one lying still (or held) every KeepSlices frames.
                if (k.Known && (k.Held || body.IsSleeping()) && n % KeepSlices != slice) continue;
                var ground = findGround(t.position);
                // A held part waits for the surface it lay on, not just any ground (HeldGround): the garage's floor
                // stands well above the terrain, and the terrain under a part can come before the chunk with its floor
                // tile (it fell through to the ground), the floor before a shelf's board. Any ground will do once
                // ground has been under it for a while, counted from when it came, not from when the part was held.
                if (ground.HasValue && k.Held)
                {
                    if (!k.Ground.LetGo(true, UnderHall(t.position), RestsOn(t.position, ground.Value), Time.realtimeSinceStartup)) continue;
                }
                if (ground.HasValue)
                {
                    if (k.Held)
                    {
                        // Let go over the garage onto other ground than it lay on (after HeldGround's wait): said, so a
                        // part or tool that went missing that way shows in the log.
                        if (UnderHall(t.position) && !RestsOn(t.position, ground.Value))
                            log($"garage: {body.name} let go onto ground {t.position.y - ground.Value.y:0.00} m under it after {k.Ground.For(Time.realtimeSinceStartup):0} s without its own surface, at {t.position}");
                        Hold(k, false);
                    }
                    if (!k.Known || !body.isKinematic)
                    {
                        // Where it lies in Skyrim, and in which space.
                        var now = island.IslandToSkyrim(new Vec3(t.position.x, t.position.y, t.position.z));
                        // A bay tool more than half a metre lower than where it was last noted, not carried (in hand it
                        // isn't kept): it fell (the spanner set through the garage's floor in a playtest).
                        if (k.Known && IsBayTool(t) && (k.Position.z - now.z) * Coords.MetersPerUnit > ToolDrop)
                            log($"garage: the {body.name} dropped {(k.Position.z - now.z) * Coords.MetersPerUnit:0.00} m from where it lay, now at Skyrim ({now.x:0},{now.y:0},{now.z:0}), gen {island.Generation}");
                        k.Position = now;
                        k.Rotation = t.rotation;
                        k.Worldspace = island.Worldspace;
                        k.Cell = island.Cell;
                        k.Known = true;
                    }
                }
                else if (!k.Held)
                {
                    if (k.Known) PutBack(k);  // it may have dropped a little: back where it lay
                    Hold(k, true);
                }
                else k.Ground.LetGo(false, false, false, Time.realtimeSinceStartup);  // the ground it had is gone again (a chunk dropped): its wait starts afresh
            }
            foreach (var b in gone) kept.Remove(b);
            // A destroyed body isn't found by its key any more (its Unity hash goes with it), so the one above stays
            // and would be said again every frame: the rest carried over without it.
            if (gone.Exists(b => b == null))
            {
                var rest = new List<KeyValuePair<Rigidbody, Kept>>(kept);
                kept.Clear();
                foreach (var pair in rest)
                    if (pair.Key != null) kept[pair.Key] = pair.Value;
                Prune(fresh);
                Prune(placed);
                Prune(heldWhenTaken);
            }
        }

        // The destroyed bodies out of set (rebuilt: they can't be removed one by one either).
        static void Prune(HashSet<Rigidbody> set)
        {
            var rest = new List<Rigidbody>(set);
            set.Clear();
            foreach (var body in rest)
                if (body != null) set.Add(body);
        }

        // ItemLink.Carry, on a new anchor (after Keep, the same frame): a bay tool, or a body under one (the hoist's hook,
        // the jack's lift pad, which go with their tool), is GarageMover's, never moved by ItemLink. Keep put the ones it
        // had noted back where they lay; one it hadn't (just put on its spot, dropped from Kumpo's hand, held waiting for
        // its surface) comes along by the anchor's delta here, kept held until the surface it lay on is there (HeldGround),
        // and said. Returns whether t is GarageMover's.
        public bool Carry(Transform t, Vector3 delta)
        {
            var top = BayToolOf(t);
            if (top == null) return false;
            var body = top.GetComponent<Rigidbody>();
            if (top != t || body == null || placed.Contains(body)) return true;
            if (keptGeneration != island.Generation) { log($"garage: the {t.name} not carried: Keep hasn't seen the gen {island.Generation} anchor yet"); return true; }
            Kept k;
            string state = kept.TryGetValue(body, out k) ? (k.Held ? "held, not noted yet" : "not noted yet") : "not kept";
            if (k == null)
            {
                k = new Kept { Body = body, Tool = ToolName(body) };
                kept[body] = k;
            }
            top.position += delta;
            body.position = top.position;
            k.Known = false;
            k.Stale = false;
            Hold(k, true);
            k.Ground.Restart();
            placed.Add(body);
            log($"garage: the {t.name} ({state}) carried along to the gen {island.Generation} anchor");
            return true;
        }

        // Back to its noted pose on the current island, held until its ground is there; in another
        // space, put away far below.
        void PutBack(Kept k)
        {
            if (k.Worldspace != island.Worldspace || k.Cell != island.Cell)
            {
                PutAway(k);
                return;
            }
            var t = k.Body.transform;
            k.Away = false;
            var at = island.SkyrimToIsland(k.Position);
            t.position = new Vector3(at.x, at.y, at.z);
            t.rotation = k.Rotation;
            k.Body.position = t.position;
            k.Body.rotation = t.rotation;
            Hold(k, true);
            k.Ground.Restart();  // a new pose: wait for its surface afresh
        }

        // Far below the island, held: where the board (and a stand request) finds it.
        void PutAway(Kept k)
        {
            var t = k.Body.transform;
            k.Away = true;
            t.position = new Vector3(t.position.x, AwayHeight, t.position.z);
            k.Body.position = t.position;
            Hold(k, true);
        }

        // A load's snapshot put this part back where the Skyrim save had it (ItemLink.Restore): noted
        // afresh there, not sent back to where Keep last had it.
        public bool Restored(Rigidbody body)
        {
            if (!IsBayTool(body.transform) && !IsLoosePart(body)) return false;
            Kept old;
            bool wasHeld = kept.TryGetValue(body, out old) && old.Held;
            var k = new Kept { Body = body, Tool = ToolName(body) };
            kept[body] = k;
            fresh.Add(body);
            // Its ground may not be there yet (the bay's chunks after a load): held where the save had it
            // until the surface it lay on is (the terrain far under the garage's floor isn't).
            var ground = findGround(body.transform.position);
            if (!ground.HasValue || (UnderHall(body.transform.position) && !RestsOn(body.transform.position, ground.Value))) Hold(k, true);
            else if (wasHeld || IsLoosePart(body)) body.isKinematic = false;  // not held: it lies on its ground (a part left kinematic by a refit's hand too)
            return true;
        }

        // Spike "garage restart": as after MSC restarted with parts in the bay, its own save having them
        // for an anchor long gone. Forgets this session's bay and moves every part on the island 30 m.
        public void SimulateRestart()
        {
            var p = player();
            foreach (var k in kept.Values)
                if (k.Body != null && k.Held && !(p != null && k.Body.transform.IsChildOf(p))) k.Body.isKinematic = false;
            kept.Clear();
            fresh.Clear();
            bodyPlaced = laidOut = false;
            int moved = 0;
            foreach (var body in LooseParts(true))
            {
                if (body.transform.position.y < IslandBelow) continue;
                body.transform.position += new Vector3(30f, 0.5f, 0f);
                body.position = body.transform.position;
                moved++;
            }
            log($"garage: as after a restart, {moved} parts on the island moved 30 m and forgotten");
        }

        // Whether p is over the garage's raised floor (or its ramps), where the terrain under the floor can arrive
        // first; anywhere else any ground will do. Not knowing where the garage is yet, assume it is.
        bool UnderHall(Vector3 p)
        {
            if (!lastBay.HasValue) return true;
            var b = ToBay(lastBay.Value, p);
            if (Math.Abs(b.x) < SatsumaBay.FloorHalfX + 100f && Math.Abs(b.y) < SatsumaBay.FloorHalfY + 100f) return true;
            foreach (var lane in SatsumaBay.PitY)
                if (b.x > SatsumaBay.FloorHalfX && b.x < SatsumaBay.FloorHalfX + 2300f && Math.Abs(b.y - lane) < SatsumaBay.RampHalfWidth + 100f) return true;
            return false;
        }

        // Whether that ground is the surface a part at p lies on: just under it, not the terrain far below. Only
        // the island's surfaces count, so a held part lying on a vehicle in the garage waits HeldGround.Wait.
        static bool RestsOn(Vector3 p, Vector3 ground) => p.y - ground.y < RestNear && p.y - ground.y > -RestNear;

        static void Hold(Kept k, bool hold)
        {
            if (hold && !k.Held) k.Ground.Restart();
            k.Held = hold;
            if (!hold)
            {
                k.Body.isKinematic = false;
                return;
            }
            if (!k.Body.isKinematic)
            {
                k.Body.velocity = Vector3.zero;
                k.Body.angularVelocity = Vector3.zero;
            }
            k.Body.isKinematic = true;
        }

        // A part GarageMover just put somewhere: released, and noted again once it lies there.
        void Forget(Rigidbody body)
        {
            Kept k;
            if (!kept.TryGetValue(body, out k)) return;
            var p = player();
            if (k.Held && !(p != null && body.transform.IsChildOf(p))) body.isKinematic = false;  // in hand: MSC's
            kept.Remove(body);
        }

        // ---- The vehicles ----

        // Where each goes, in the hall's frame (Skyrim units, heading from the hall's +X): the van onto its
        // pit, the rest onto their spots on the ground beside the Satsuma's ramp (SatsumaBay.VehicleSpots).
        static readonly string[] SpotNames = { "Hayosiko", "Jonnez", "Kekmet", "Gifu" };
        static readonly float[][] Spots =
        {
            new[] { SatsumaBay.VanX, SatsumaBay.VanY, 0f, 0f },
            new[] { SatsumaBay.VehicleSpots[0][0], SatsumaBay.VehicleSpots[0][1], SatsumaBay.VehicleSpots[0][2], 0f },
            new[] { SatsumaBay.VehicleSpots[1][0], SatsumaBay.VehicleSpots[1][1], SatsumaBay.VehicleSpots[1][2], 0f },
            new[] { SatsumaBay.VehicleSpots[2][0], SatsumaBay.VehicleSpots[2][1], SatsumaBay.VehicleSpots[2][2], 0f },
        };

        int BringVehicles(GarageMessages.Request r)
        {
            int n = 0;
            var p = player();
            foreach (var v in vehicles())
            {
                int i = Array.IndexOf(SpotNames, v.Name);
                if (i < 0 || v.Car == null || p == null || v.Carries(p)) continue;
                var s = Spots[i];
                float x, y, z;
                SatsumaBay.ToWorld(s[0], s[1], s[2], r.Position.x, r.Position.y, r.Position.z, r.Heading, out x, out y, out z);
                v.TowTo(p, new Vec3(x, y, z), r.Heading + s[3]);
                n++;
            }
            return n;
        }

        // ---- Shapes ----

        static Vector3 Size(Transform t)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any ? b.size : new Vector3(0.3f, 0.3f, 0.3f);
        }

        // How far the part reaches along a flat direction (renderer bounds follow a turn at once).
        static float Extent(Transform t, Vector3 along)
        {
            var size = Size(t);
            return Mathf.Abs(size.x * along.x) + Mathf.Abs(size.z * along.z);
        }

        // The lowest point of what it draws (renderer bounds follow a move at once, collider bounds
        // only after the next physics step); for the body that's its attached parts too.
        static bool Bottom(Transform t, out float bottom)
        {
            bottom = float.MaxValue;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
                if (r.enabled) bottom = Mathf.Min(bottom, r.bounds.min.y);
            return bottom != float.MaxValue;
        }

        // The car's own lowest drawn point: not a part lying loose on it on a body of its own without a joint (the battery
        // in its tray after its Remove part), nor anything more than CarBelow under the car's origin. A battery that had
        // fallen through the island lifted the car that far when it was set down, and dropped it.
        const float CarBelow = 2f;

        public static bool CarBottom(Transform car, out float bottom)
        {
            bottom = float.MaxValue;
            var own = car.GetComponent<Rigidbody>();
            foreach (var r in car.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                var b = r.GetComponentInParent<Rigidbody>();
                if (b != null && b != own && !b.isKinematic && b.GetComponent<Joint>() == null) continue;
                float y = r.bounds.min.y;
                if (y < car.position.y - CarBelow) continue;
                bottom = Mathf.Min(bottom, y);
            }
            return bottom != float.MaxValue;
        }
    }
}
