using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma doesn't wear out (SatsumaWear): every couple of seconds while MSC plays, its tyres, its damaged
    // parts (and their wear) and its front wheels' toe are put back the way Fleetari's jobs leave them, since his shop
    // isn't on the island. Bent body panels and bent suspension stay as they are. Logs only what it changed.
    public class SatsumaUpkeep
    {
        readonly Action<string> log;
        float next, nextScan;
        readonly List<Rim> rims = new List<Rim>();
        readonly List<Part> parts = new List<Part>();
        readonly List<Toe> toes = new List<Toe>();
        GameObject database;  // MSC's Database root, as PartLink finds it

        class Rim
        {
            public PlayMakerFSM Use;
            public FsmFloat Health;
            public FsmInt Type;
            public FsmString Corner;
        }

        class Part
        {
            public string Name;
            public PlayMakerFSM Data;
            public FsmBool Damaged;
            public FsmFloat Wear;  // its MechanicalWear float, null for a part that doesn't wear
            public bool Repairs;   // its FSM takes REPAIR (the engine parts)
            public SatsumaWear.Mend Mend;
        }

        class Toe
        {
            public string Wheel, Path;
            public FsmFloat Alignment;
        }

        public SatsumaUpkeep(Action<string> log) { this.log = log; }

        public void Update(Transform car)
        {
            if (!SatsumaWear.Enabled || car == null) return;
            float now = Time.realtimeSinceStartup;
            if (now < next) return;
            next = now + SatsumaWear.Interval;
            if (now >= nextScan)
            {
                nextScan = now + SatsumaWear.RimScan;
                FindRims(car);
                FindParts(car);
                FindToes();
            }
            Tyres(car);
            Damage(now);
            Toes();
        }

        // Every rim with a tyre slot (a Use FSM with TireHealth): the ones on the car, found under it, and the loose
        // stock ones (SatsumaWear.RimKept), found by their bodies rather than among every FSM in the scene.
        void FindRims(Transform car)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int had = rims.Count;
            rims.Clear();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>()) AddRim(f);
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                if (!SatsumaWear.RimKept(false, body.name) || body.transform.IsChildOf(car)) continue;
                foreach (var f in body.GetComponents<PlayMakerFSM>()) AddRim(f);
            }
            if (rims.Count != had) log($"satsuma upkeep: {rims.Count} rims found in {watch.ElapsedMilliseconds} ms");
        }

        void AddRim(PlayMakerFSM f)
        {
            if (f.FsmName != "Use") return;
            var vars = f.FsmVariables;
            var health = vars.FindFsmFloat("TireHealth");
            if (health == null) return;
            rims.Add(new Rim { Use = f, Health = health, Type = vars.FindFsmInt("TireType"), Corner = vars.FindFsmString("Corner") });
        }

        // Every database entry with a Damaged bool, with its wear float if it has one. The root through a section: an
        // empty object elsewhere is also named Database (PartLink.Find).
        void FindParts(Transform car)
        {
            if (database == null)
            {
                var body = GameObject.Find("Database/" + SatsumaWear.DatabaseSections[0]);
                if (body != null && body.transform.parent != null) database = body.transform.parent.gameObject;
            }
            if (database == null) { parts.Clear(); return; }
            int had = parts.Count, wearing = 0;
            var mends = new Dictionary<PlayMakerFSM, SatsumaWear.Mend>();
            foreach (var p in parts) if (p.Data != null) mends[p.Data] = p.Mend;
            var wear = WearFloats(car);
            parts.Clear();
            foreach (var section in SatsumaWear.DatabaseSections)
            {
                var root = database.transform.Find(section);
                if (root == null) continue;
                for (int i = 0; i < root.childCount; i++)
                {
                    var child = root.GetChild(i);
                    foreach (var f in child.GetComponents<PlayMakerFSM>())
                    {
                        if (f.FsmName != SatsumaWear.DataFsm) continue;
                        var damaged = f.FsmVariables.FindFsmBool("Damaged");
                        if (damaged == null) break;
                        SatsumaWear.Mend mend;
                        var name = SatsumaWear.WearVariable(child.name, wear.Keys);
                        var p = new Part { Name = child.name, Data = f, Damaged = damaged, Repairs = HasEvent(f, SatsumaWear.Repair),
                            Wear = name != null ? wear[name] : null, Mend = mends.TryGetValue(f, out mend) ? mend : new SatsumaWear.Mend() };
                        if (p.Wear != null) wearing++;
                        parts.Add(p);
                        break;
                    }
                }
            }
            if (parts.Count != had) log($"satsuma upkeep: {parts.Count} parts that can be damaged, {wearing} of them wearing");
        }

        // MechanicalWear's floats by name (WearHeadgasket, ...), none when it isn't found.
        static Dictionary<string, FsmFloat> WearFloats(Transform car)
        {
            var floats = new Dictionary<string, FsmFloat>();
            var t = car.Find(SatsumaWear.WearDatabase);
            if (t == null) return floats;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != SatsumaWear.DataFsm) continue;
                foreach (var v in f.FsmVariables.FloatVariables) floats[v.Name] = v;
            }
            return floats;
        }

        void FindToes()
        {
            toes.Clear();
            AddToe("FL", SatsumaFluids.SteeringRodLeftPath);
            AddToe("FR", SatsumaFluids.SteeringRodRightPath);
        }

        void AddToe(string wheel, string path)
        {
            var entry = GameObject.Find(path);
            if (entry == null) return;
            foreach (var f in entry.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != SatsumaWear.DataFsm) continue;
                var alignment = f.FsmVariables.FindFsmFloat("Alignment");
                if (alignment != null) toes.Add(new Toe { Wheel = wheel, Path = path, Alignment = alignment });
                return;
            }
        }

        void Tyres(Transform car)
        {
            foreach (var r in rims)
            {
                if (r.Use == null) continue;  // destroyed since the scan
                int type = r.Type != null ? r.Type.Value : SatsumaWear.BareRim;
                float was = r.Health.Value;
                if (!SatsumaWear.TyreWorn(type, was)) continue;
                bool fitted = r.Use.transform.IsChildOf(car);  // taken off or fitted since the scan, maybe
                if (!SatsumaWear.RimKept(fitted, r.Use.name)) continue;
                bool flat = SatsumaWear.Flat(was);
                r.Health.Value = SatsumaFluids.TyreHealth;
                // The wheel's Condition FSM lets go of a flat by itself once the health is over 1.1; the rim's own Use
                // FSM checks its corner and wear again on RESETWHEEL, as after a refit.
                if (flat && fitted) r.Use.SendEvent(SatsumaWear.ResetWheel);
                log(SatsumaWear.TyreLine(fitted && r.Corner != null && r.Corner.Value.Length > 0 ? r.Corner.Value : r.Use.name, was, flat));
            }
        }

        static bool HasEvent(PlayMakerFSM fsm, string name)
        {
            foreach (var e in fsm.FsmEvents) if (e.Name == name) return true;
            return false;
        }

        // As the parts salesman's repair does it: its wear fresh, Damaged false, then REPAIR.
        void Damage(float now)
        {
            foreach (var p in parts)
            {
                if (p.Data == null) continue;
                var step = SatsumaWear.OnLook(p.Mend, p.Damaged.Value, now);
                if (step == SatsumaWear.MendStep.Leave) continue;
                if (step == SatsumaWear.MendStep.GiveUp) { log(SatsumaWear.GiveUpLine(p.Name)); continue; }
                float? wore = null;
                if (p.Wear != null && p.Wear.Value < SatsumaWear.FreshWear)
                {
                    wore = p.Wear.Value;
                    p.Wear.Value = SatsumaWear.FreshWear;
                }
                p.Damaged.Value = false;
                if (p.Repairs) p.Data.SendEvent(SatsumaWear.Repair);
                if (step == SatsumaWear.MendStep.MendAndLog) log(SatsumaWear.DamageLine(p.Name, wore));
            }
        }

        void Toes()
        {
            foreach (var t in toes)
            {
                if (!SatsumaWear.ToeOff(t.Alignment.Value)) continue;
                var was = SatsumaReady.ZeroToe(t.Path);
                if (was != null) log(SatsumaWear.ToeLine(t.Wheel, was.Value));
            }
        }
    }
}
