using System;
using HutongGames.PlayMaker;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // MSC's floor jack and engine hoist as MSC has them, for Skyrim's probe and camera target (ToolState, v61). MSC moves
    // both itself: the jack's handle (ITEMS/floor jack(itemx)/Trigger :: Use) raises its lift 1.5 cm a left click, up
    // to 0.38 m, and lets it down on a right click; the hoist's handle (Pump/Trigger :: Usage) pumps its arm up a left
    // click at a time and lets it down while the right button is held; the engine block hangs on its hook once both hook
    // triggers touch the block's hoist points and the hook's two bolts are in (Hoist :: Hook, BoltCheck). docs/FSM_MAP.md,
    // "The floor jack and the engine hoist". This only reports them, four times a second while MSC has the player, what
    // changed (the lift also once it comes to rest), and both again from scratch at each handover; JackHandle keeps the
    // jack's handle from pumping while MSC's hand moves it.
    public class ToolLink
    {
        const float ReadEvery = 0.25f;
        const float FindEvery = 5f;
        const float PlacedRadius = 200f;  // meters from the player, as PartLink
        const float LoggedLiftMoved = 0.005f;  // the jack's lift logged again where it comes to rest this far from its last line

        class Entry
        {
            public uint Tool;
            public string Name;                  // under MSC's ITEMS, or at the scene's root once MSC's hand moved it (GarageMover.FindTool)
            public GameObject Root;
            public Transform Point, Handle;      // the jack's lift pad and handle; the hoist's hook
            public PlayMakerFSM Check;           // the jack's CheckLift
            public FsmFloat Angle;               // the hoist's Usage Angle
            public FsmBool Trigger1, Trigger2, HoistBolted;
            public FsmGameObject Block;
            public FsmFloat Tightness, Full;
            public ToolReport? Sent;
            public float LastLift = float.NaN;   // the read before, to tell the lift came to rest (ToolReport.AtRest)
            public uint LoggedFlags;
            public float LoggedLift = float.NaN;
            public bool LoggedMissing;
        }

        readonly Island island;
        readonly Action<string> log;
        readonly Entry[] entries =
        {
            new Entry { Tool = Wire.ToolJack, Name = SatsumaBay.FloorJack },
            new Entry { Tool = Wire.ToolHoist, Name = SatsumaBay.MotorHoist },
        };
        float nextRead, nextFind;
        bool wasPlaying;

        public ToolLink(Island island, Action<string> log)
        {
            this.island = island;
            this.log = log;
        }

        public void Update(Link link, bool playing, Vector3 feet)
        {
            if (!playing)
            {
                if (wasPlaying) foreach (var e in entries) e.Sent = null;  // from scratch at the next handover
                wasPlaying = false;
                return;
            }
            wasPlaying = true;
            float now = Time.realtimeSinceStartup;
            if (now < nextRead) return;
            nextRead = now + ReadEvery;
            if (now >= nextFind)
            {
                nextFind = now + FindEvery;
                foreach (var e in entries) if (e.Root == null || e.Point == null) Find(e);  // again until its working point is there too
            }
            foreach (var e in entries)
            {
                var report = Read(e, feet);
                float previous = e.LastLift;
                e.LastLift = report != null ? report.Value.Lift : float.NaN;
                if (report == null || !ToolReport.ShouldSend(e.Sent, report.Value, previous)) continue;
                var payload = report.Value.Encode();
                if (!link.Send(MessageType.ToolState, payload, payload.Length)) break;  // full ring: next read
                // A flag changed; or the jack's lift came to rest somewhere else (the flag changes on the way, so its line
                // has the lift still moving: let down, Raised clears at 0.008).
                var r = report.Value;
                bool restLine = e.Tool == Wire.ToolJack && ToolReport.AtRest(previous, r.Lift) &&
                                !(Math.Abs(r.Lift - e.LoggedLift) <= LoggedLiftMoved);
                if (e.Sent == null || r.Flags != e.LoggedFlags || restLine)
                {
                    log($"tools: {Name(e.Tool)} {Describe(r)}");
                    e.LoggedFlags = r.Flags;
                    e.LoggedLift = r.Lift;
                }
                e.Sent = report;
            }
        }

        // Whether the jack lifts car and whether the hoist works over it (SatsumaCall), read now from MSC's own objects.
        // half: the car's half width and half length (VehicleLink.ParkHalfSize).
        public void At(Transform car, Vector2 half, out bool onJack, out bool underHoist)
        {
            onJack = underHoist = false;
            if (car == null) return;
            foreach (var e in entries)
            {
                if (e.Root == null || e.Point == null) Find(e);
                if (e.Root == null || e.Point == null || !e.Root.activeInHierarchy) continue;
                var local = car.InverseTransformPoint(e.Point.position);
                bool atCar = SatsumaCall.AtCar(local.x, local.y, local.z, half.x, half.y);
                if (e.Tool == Wire.ToolJack)
                    onJack |= SatsumaCall.OnJack(e.Point.localPosition.y, atCar);
                else
                {
                    var block = e.Block != null ? e.Block.Value : null;
                    var hook = e.Point.parent;
                    underHoist |= SatsumaCall.UnderHoist(atCar, block != null && hook != null && block.transform.IsChildOf(hook),
                        e.Trigger1 != null && e.Trigger2 != null && e.Trigger1.Value && e.Trigger2.Value,
                        e.HoistBolted != null && e.HoistBolted.Value);
                }
            }
        }

        static string Name(uint tool) => tool == Wire.ToolJack ? "floor jack" : "engine hoist";

        static string Describe(ToolReport r)
        {
            var parts = new System.Collections.Generic.List<string>();
            parts.Add((r.Flags & Wire.ToolPlaced) != 0 ? "on the island" : "elsewhere");
            if ((r.Flags & Wire.ToolRaised) != 0) parts.Add("raised");
            if ((r.Flags & Wire.ToolHeld) != 0) parts.Add("in MSC's hand");
            if ((r.Flags & Wire.ToolAtLoad) != 0) parts.Add("its hook at the block");
            if ((r.Flags & Wire.ToolHooked) != 0) parts.Add("the block on its hook");
            if ((r.Flags & Wire.ToolHookBolted) != 0) parts.Add("hook bolted");
            return string.Join(", ", parts.ToArray()) + $", lift {r.Lift:0.###}";
        }

        void Find(Entry e)
        {
            e.Point = e.Handle = null;
            e.Check = null;
            e.Angle = e.Tightness = e.Full = null;
            e.Trigger1 = e.Trigger2 = e.HoistBolted = null;
            e.Block = null;
            e.Root = GarageMover.FindTool(e.Name, log);
            if (e.Root == null) return;
            var t = e.Root.transform;
            if (e.Tool == Wire.ToolJack)
            {
                e.Point = t.Find("Lifter/lift");
                e.Handle = t.Find("Trigger");
                e.Check = Fsm(e.Point, "CheckLift");
            }
            else
            {
                var hoist = t.Find("Hoist");
                e.Point = hoist != null ? hoist.Find("Hooks") : null;
                var usage = Fsm(t.Find("Pump/Trigger"), "Usage");
                e.Angle = usage != null ? usage.FsmVariables.FindFsmFloat("Angle") : null;
                var hook = Fsm(hoist, "Hook");
                if (hook != null)
                {
                    e.Trigger1 = hook.FsmVariables.FindFsmBool("Trigger1");
                    e.Trigger2 = hook.FsmVariables.FindFsmBool("Trigger2");
                    e.HoistBolted = hook.FsmVariables.FindFsmBool("HoistBolted");
                    e.Block = hook.FsmVariables.FindFsmGameObject("Block");
                }
                var check = Fsm(hoist, "BoltCheck");
                if (check != null)
                {
                    e.Tightness = check.FsmVariables.FindFsmFloat("Tightness");
                    e.Full = check.FsmVariables.FindFsmFloat("BoltedYES");
                }
            }
            if (e.Point != null) log($"tools: {Name(e.Tool)} found with its working point");
            else if (!e.LoggedMissing) log($"tools: {Name(e.Tool)} found, no working point yet");
            e.LoggedMissing = e.Point == null;
        }

        static PlayMakerFSM Fsm(Transform t, string name)
        {
            if (t == null) return null;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
                if (f.FsmName == name) return f;
            return null;
        }

        ToolReport? Read(Entry e, Vector3 feet)
        {
            if (e.Root == null || e.Point == null) return null;
            var t = e.Root.transform;
            bool placed = e.Root.activeInHierarchy && island.HasAnchor && (t.position - feet).sqrMagnitude < PlacedRadius * PlacedRadius;
            uint flags = placed ? Wire.ToolPlaced : 0u;
            if (JackHandle.InHand(e.Root)) flags |= Wire.ToolHeld;
            float lift;
            Vector3 toward;  // the way it points, flat
            if (e.Tool == Wire.ToolJack)
            {
                lift = e.Point.localPosition.y;
                if (e.Check != null && e.Check.ActiveStateName == "Lift UP") flags |= Wire.ToolRaised;
                toward = e.Handle != null ? e.Handle.position - e.Point.position : t.forward;
            }
            else
            {
                lift = e.Angle != null ? e.Angle.Value : 0f;
                if (e.Trigger1 != null && e.Trigger2 != null && e.Trigger1.Value && e.Trigger2.Value) flags |= Wire.ToolAtLoad;
                var block = e.Block != null ? e.Block.Value : null;
                var hook = e.Point.parent;  // Hoist: MSC hangs the block below it
                if (block != null && hook != null && block.transform.IsChildOf(hook)) flags |= Wire.ToolHooked;
                if (e.HoistBolted != null && e.HoistBolted.Value) flags |= Wire.ToolHookBolted;
                toward = e.Point.position - t.position;
            }
            toward.y = 0f;
            float heading = toward.sqrMagnitude > 1e-6f ? Coords.UnityAngleToSkyrim(Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg) : 0f;
            var r = new ToolReport
            {
                Tool = e.Tool,
                Flags = flags,
                Generation = island.Generation,
                Lift = lift,
                Heading = heading,
                Tightness = e.Tightness != null ? e.Tightness.Value : 0f,
                TightnessFull = e.Full != null ? e.Full.Value : 0f,
            };
            if (placed)
            {
                r.Position = island.IslandToSkyrim(new Vec3(t.position.x, t.position.y, t.position.z));
                var p = e.Point.position;
                r.Point = island.IslandToSkyrim(new Vec3(p.x, p.y, p.z));
            }
            return r;
        }
    }
}
