using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma doesn't wear out (SatsumaWear): every couple of seconds while MSC plays, its tyres, its worn and
    // damaged parts and its front wheels' toe are put back the way Fleetari's jobs leave them, since his shop
    // isn't on the island. Bent body panels and bent suspension wait for a repair (Repair, with SatsumaRepair's
    // body work). Logs only what it changed.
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
            public string Name;  // the rim's own name (wheel_regula), its Use FSM maybe on an object under it
            public FsmFloat Health;
            public FsmInt Type;
            public FsmString Corner;
        }

        class Part
        {
            public string Name;
            public PlayMakerFSM Data;
            public FsmBool Damaged;
            public FsmBool Installed;  // on the car (null when the entry has none)
            public FsmFloat Wear;  // its MechanicalWear float, null for a part that doesn't wear
            public FsmInt DamageType;  // the gearbox's GearboxDamageType there, null for any other part
            public bool Repairs;   // its FSM takes REPAIR (the engine parts)
            public SatsumaWear.Mend Mend;
        }

        class Toe
        {
            public string Wheel, Path;
            public FsmFloat Alignment;
        }

        public SatsumaUpkeep(Action<string> log) { this.log = log; }

        public bool Paused;  // the spike's "upkeep off", for a test of what it would mend first

        public void Update(Transform car)
        {
            if (Paused) return;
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
            Wear();
            Damage(now);
            Toes();
        }

        // Every rim with a tyre slot (a Use FSM with TireHealth): the ones on the car, found under it, and the loose
        // stock ones (SatsumaWear.LooseRims), found under their folder rather than among everything in the scene.
        void FindRims(Transform car)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int had = rims.Count;
            rims.Clear();
            foreach (var f in car.GetComponentsInChildren<PlayMakerFSM>()) AddRim(f, f.name);
            var folder = GameObject.Find(SatsumaWear.LooseRims);
            if (folder != null)
                foreach (var f in folder.GetComponentsInChildren<PlayMakerFSM>())
                {
                    if (f.FsmName != "Use") continue;
                    var rim = SatsumaWear.LooseRim(Upward(f.transform, folder.transform));
                    if (rim != null) AddRim(f, rim);
                }
            if (rims.Count != had) log($"satsuma upkeep: {rims.Count} rims found in {watch.ElapsedMilliseconds} ms");
        }

        // The names of an object and its parents, nearest first, short of the folder.
        static IEnumerable<string> Upward(Transform t, Transform folder)
        {
            for (; t != null && t != folder; t = t.parent) yield return t.name;
        }

        void AddRim(PlayMakerFSM f, string name)
        {
            if (f.FsmName != "Use") return;
            var vars = f.FsmVariables;
            var health = vars.FindFsmFloat("TireHealth");
            if (health == null) return;
            rims.Add(new Rim { Use = f, Name = name, Health = health, Type = vars.FindFsmInt("TireType"), Corner = vars.FindFsmString("Corner") });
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
            FsmInt damageType;
            var wear = WearFloats(car, out damageType);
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
                        var p = new Part { Name = child.name, Data = f, Damaged = damaged, Installed = f.FsmVariables.FindFsmBool("Installed"), Repairs = HasEvent(f, SatsumaWear.Repair),
                            Wear = name != null ? wear[name] : null, DamageType = SatsumaWear.DamageTypeVariable(child.name) != null ? damageType : null,
                            Mend = mends.TryGetValue(f, out mend) ? mend : new SatsumaWear.Mend() };
                        if (p.Wear != null) wearing++;
                        parts.Add(p);
                        break;
                    }
                }
            }
            if (parts.Count != had) log($"satsuma upkeep: {parts.Count} parts that can be damaged, {wearing} of them wearing");
        }

        // MechanicalWear's floats by name (WearHeadgasket, ...), none when it isn't found, and the gearbox's damage type.
        static Dictionary<string, FsmFloat> WearFloats(Transform car, out FsmInt gearboxDamage)
        {
            var floats = new Dictionary<string, FsmFloat>();
            gearboxDamage = null;
            var t = car.Find(SatsumaWear.WearDatabase);
            if (t == null) return floats;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != SatsumaWear.DataFsm) continue;
                foreach (var v in f.FsmVariables.FloatVariables) floats[v.Name] = v;
                gearboxDamage = f.FsmVariables.FindFsmInt(SatsumaWear.DamageTypeVariable("Gearbox"));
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
                if (!SatsumaWear.RimKept(fitted, r.Name)) continue;
                bool flat = SatsumaWear.Flat(was);
                r.Health.Value = SatsumaFluids.TyreHealth;
                // The wheel's Condition FSM lets go of a flat by itself once the health is over 1.1; the rim's own Use
                // FSM checks its corner and wear again on RESETWHEEL, as after a refit.
                if (flat && fitted) r.Use.SendEvent(SatsumaWear.ResetWheel);
                log(SatsumaWear.TyreLine(fitted && r.Corner != null && r.Corner.Value.Length > 0 ? r.Corner.Value : r.Name, was, flat));
            }
        }

        static bool HasEvent(PlayMakerFSM fsm, string name)
        {
            foreach (var e in fsm.FsmEvents) if (e.Name == name) return true;
            return false;
        }

        // Worn but undamaged parts made fresh, before MSC has a reason to damage them (SatsumaWear.WearFloor).
        void Wear()
        {
            foreach (var p in parts)
            {
                if (p.Data == null || p.Wear == null) continue;
                float was = p.Wear.Value;
                var step = SatsumaWear.OnWear(p.Mend, p.Damaged.Value, was);
                if (step == SatsumaWear.WearStep.Leave) continue;
                p.Wear.Value = SatsumaWear.FreshWear;
                if (step == SatsumaWear.WearStep.TopUpAndLog) log(SatsumaWear.WearLine(p.Name, was));
            }
        }

        // As the parts salesman's repair does it: its wear fresh, Damaged false, then REPAIR. A part without a wear
        // float doesn't wear (SatsumaWear.FreshWear): clearing Damaged is enough.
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
                    if (p.DamageType != null) p.DamageType.Value = 0;
                }
                p.Damaged.Value = false;
                if (p.Repairs) p.Data.SendEvent(SatsumaWear.Repair);
                if (step == SatsumaWear.MendStep.MendAndLog) log(SatsumaWear.DamageLine(p.Name, wore));
            }
        }

        // The repair (spike command "satsuma repair"): whether the upkeep is on or not, every part fitted to the car
        // made fresh and undamaged at once, the tyres on its rims new and its toe straight. Parts that aren't on the
        // car are left as they are. "Fitted" is the database's Installed: an engine part bolted to an engine that sits
        // on the hoist counts too. The number of parts repaired.
        public int Repair(Transform car)
        {
            if (car == null) return 0;
            FindRims(car);
            FindParts(car);
            FindToes();
            nextScan = Time.realtimeSinceStartup + SatsumaWear.RimScan;
            int repaired = 0;
            foreach (var r in rims)
            {
                if (r.Use == null || !r.Use.transform.IsChildOf(car)) continue;
                int type = r.Type != null ? r.Type.Value : SatsumaWear.BareRim;
                float was = r.Health.Value;
                if (type == SatsumaWear.BareRim || was >= SatsumaFluids.TyreHealth) continue;
                bool flat = SatsumaWear.Flat(was);
                r.Health.Value = SatsumaFluids.TyreHealth;
                if (flat) r.Use.SendEvent(SatsumaWear.ResetWheel);
                log(SatsumaRepairPlan.Said(SatsumaWear.TyreLine(r.Corner != null && r.Corner.Value.Length > 0 ? r.Corner.Value : r.Name, was, flat)));
                repaired++;
            }
            foreach (var p in parts)
            {
                if (p.Data == null) continue;
                bool damaged = p.Damaged.Value;
                float? wear = p.Wear != null ? p.Wear.Value : (float?)null;
                if (!SatsumaRepairPlan.Repairs(p.Installed != null && p.Installed.Value, damaged, wear)) continue;
                if (p.Wear != null) p.Wear.Value = SatsumaWear.FreshWear;
                if (p.DamageType != null) p.DamageType.Value = 0;
                p.Damaged.Value = false;
                if (p.Repairs && damaged) p.Data.SendEvent(SatsumaWear.Repair);
                p.Mend.Back = 0;
                p.Mend.Hold = float.MinValue;
                p.Mend.Held = false;
                log(SatsumaRepairPlan.PartLine(p.Name, damaged, wear));
                repaired++;
            }
            foreach (var t in toes)
            {
                if (!SatsumaWear.ToeOff(t.Alignment.Value)) continue;
                var was = SatsumaReady.ZeroToe(t.Path);
                if (was != null) log(SatsumaRepairPlan.Said(SatsumaWear.ToeLine(t.Wheel, was.Value)));
            }
            return repaired;
        }

        // Spike command "satsuma break <part>": the fitted database entries named like that damaged and worn low, for
        // testing the repair (with "satsuma upkeep off" first, or the upkeep mends them before it).
        public void Break(Transform car, string words)
        {
            FindParts(car);
            int broken = 0;
            foreach (var p in parts)
            {
                if (p.Data == null || p.Name.IndexOf(words, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (p.Installed == null || !p.Installed.Value) { log($"satsuma break: {p.Name} isn't on the car"); continue; }
                p.Damaged.Value = true;
                if (p.Wear != null) p.Wear.Value = 15f;
                log($"satsuma break: {p.Name} damaged" + (p.Wear != null ? ", wear 15" : ""));
                broken++;
            }
            if (broken == 0) log($"satsuma break: no fitted part named like {words}");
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
