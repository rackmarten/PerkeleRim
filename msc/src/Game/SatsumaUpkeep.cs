using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma doesn't wear out (SatsumaWear): every couple of seconds, while the car exists, its tyres, its damaged
    // parts and its front wheels' toe are put back the way Fleetari's jobs leave them, since his shop isn't on the
    // island. Bent body panels and bent suspension stay as they are. Logs only what it changed.
    public class SatsumaUpkeep
    {
        readonly Action<string> log;
        float next, nextScan;
        readonly List<Rim> rims = new List<Rim>();
        readonly List<Part> parts = new List<Part>();
        GameObject database;  // MSC's Database root, as PartLink finds it

        class Rim
        {
            public PlayMakerFSM Use;
            public FsmFloat Health;
            public FsmInt Type;
            public FsmString Corner;
            public bool Mended;  // its flat was cleared at the last look: check the wheel let go of it
        }

        class Part
        {
            public string Name;
            public PlayMakerFSM Data;
            public FsmBool Damaged;
            public bool Repairs;  // its FSM takes REPAIR (the engine parts)
            public float Logged = float.MinValue;  // when its last line was logged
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
                FindRims();
                FindParts();
            }
            Tyres(car);
            Damage();
            Toe();
        }

        // Every rim with a tyre slot (a Use FSM with TireHealth): on the car and loose.
        void FindRims()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int had = rims.Count;
            var mended = new HashSet<PlayMakerFSM>();
            foreach (var r in rims) if (r.Mended && r.Use != null) mended.Add(r.Use);
            rims.Clear();
            foreach (PlayMakerFSM f in UnityEngine.Object.FindObjectsOfType(typeof(PlayMakerFSM)))
            {
                if (f.FsmName != "Use") continue;
                var vars = f.FsmVariables;
                var health = vars.FindFsmFloat("TireHealth");
                if (health == null) continue;
                rims.Add(new Rim { Use = f, Health = health, Type = vars.FindFsmInt("TireType"), Corner = vars.FindFsmString("Corner"), Mended = mended.Contains(f) });
            }
            if (rims.Count != had) log($"satsuma upkeep: {rims.Count} rims found in {watch.ElapsedMilliseconds} ms");
        }

        // Every database entry with a Damaged bool. The root through a section: an empty object elsewhere is also
        // named Database (PartLink.Find).
        void FindParts()
        {
            if (database == null)
            {
                var body = GameObject.Find("Database/" + SatsumaWear.DatabaseSections[0]);
                if (body != null && body.transform.parent != null) database = body.transform.parent.gameObject;
            }
            if (database == null) { parts.Clear(); return; }
            int had = parts.Count;
            var logged = new Dictionary<PlayMakerFSM, float>();
            foreach (var p in parts) if (p.Data != null) logged[p.Data] = p.Logged;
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
                        float when;
                        parts.Add(new Part { Name = child.name, Data = f, Damaged = damaged, Repairs = HasEvent(f, SatsumaWear.Repair),
                            Logged = logged.TryGetValue(f, out when) ? when : float.MinValue });
                        break;
                    }
                }
            }
            if (parts.Count != had) log($"satsuma upkeep: {parts.Count} parts that can be damaged");
        }

        void Tyres(Transform car)
        {
            foreach (var r in rims)
            {
                if (r.Use == null) continue;  // destroyed since the scan
                bool fitted = r.Use.transform.IsChildOf(car);
                if (r.Mended)
                {
                    r.Mended = false;
                    if (fitted && StillFlat(r.Use.transform))
                    {
                        r.Use.SendEvent(SatsumaWear.ChangeTire);
                        log(SatsumaWear.RefitLine(CornerOf(r, fitted)));
                    }
                }
                int type = r.Type != null ? r.Type.Value : SatsumaWear.BareRim;
                float was = r.Health.Value;
                if (!SatsumaWear.TyreWorn(type, was)) continue;
                if (!SatsumaWear.RimKept(fitted, r.Use.name)) continue;
                bool flat = SatsumaWear.Flat(was);
                r.Health.Value = SatsumaFluids.TyreHealth;
                // The wheel's Condition FSM lets go of a flat by itself once the health is over 1.1; the rim's own
                // Use FSM checks its corner and wear again on RESETWHEEL, as after a refit.
                if (flat && fitted)
                {
                    r.Use.SendEvent(SatsumaWear.ResetWheel);
                    r.Mended = true;
                }
                log(SatsumaWear.TyreLine(CornerOf(r, fitted), was, flat));
            }
        }

        static string CornerOf(Rim r, bool fitted) =>
            fitted && r.Corner != null && r.Corner.Value.Length > 0 ? r.Corner.Value : r.Use.name;

        // The wheel above a fitted rim (its Condition FSM) still running a flat tyre.
        static bool StillFlat(Transform rim)
        {
            for (var t = rim.parent; t != null; t = t.parent)
                foreach (var f in t.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == SatsumaWear.ConditionFsm) return f.ActiveStateName == SatsumaWear.FlatState;
            return false;
        }

        static bool HasEvent(PlayMakerFSM fsm, string name)
        {
            foreach (var e in fsm.FsmEvents) if (e.Name == name) return true;
            return false;
        }

        void Damage()
        {
            foreach (var p in parts)
            {
                if (p.Data == null || !p.Damaged.Value) continue;
                p.Damaged.Value = false;
                if (p.Repairs) p.Data.SendEvent(SatsumaWear.Repair);
                // A part MSC keeps marking damaged (worn out, say) is mended every look, but logged once a minute.
                float now = Time.realtimeSinceStartup;
                if (now - p.Logged < SatsumaWear.RepeatLog) continue;
                p.Logged = now;
                log(SatsumaWear.DamageLine(p.Name));
            }
        }

        void Toe()
        {
            Toe("FL", SatsumaFluids.SteeringRodLeftPath);
            Toe("FR", SatsumaFluids.SteeringRodRightPath);
        }

        void Toe(string wheel, string path)
        {
            var entry = GameObject.Find(path);
            if (entry == null) return;
            foreach (var f in entry.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != "Data") continue;
                var alignment = f.FsmVariables.FindFsmFloat("Alignment");
                if (alignment == null || !SatsumaWear.ToeOff(alignment.Value)) return;
                var was = SatsumaReady.ZeroToe(path);
                if (was != null) log(SatsumaWear.ToeLine(wheel, was.Value));
                return;
            }
        }
    }
}
