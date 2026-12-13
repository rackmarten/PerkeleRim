using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerkeleRim
{
    // The Satsuma doesn't wear out (Game/SatsumaUpkeep): MSC repairs its tyres, its damaged parts and its toe only
    // at Fleetari's, which isn't on the island, so every few seconds the car is put back the way his jobs leave it.
    // What counts as worn and the log lines are here, Unity-free, so the tests cover them; the FSM names are MSC's.
    public static class SatsumaWear
    {
        // On for everyone in 0.3, with no menu; a later Workshop menu turns it off.
        public static bool Enabled = true;

        // How often the car is looked over (seconds of real time), and how often the rims are looked for again
        // (they come and go as the player fits and takes off wheels).
        public const float Interval = 2f;
        public const float RimScan = 30f;
        // A part mended again within this long (seconds) isn't logged again, so one that keeps coming back damaged
        // doesn't fill the log.
        public const float RepeatLog = 60f;
        // A part damaged again within BackSoon of being mended, TriesBack times running, is left damaged for HoldOff
        // (one line said), rather than mended every look while MSC breaks it again (an engine kept overheating).
        public const float BackSoon = 10f;
        public const int TriesBack = 2;
        public const float HoldOff = 300f;

        // A rim's tyre (its Use :: TireHealth, 0 to 100; the wheel's Condition wears it with slip, and under 1 it
        // goes flat): put back at SatsumaFluids.TyreHealth once it drops under TyreFloor, so the little wear of a
        // drive is caught every minute or so rather than logged every look. A bare rim (TireType 0) has no tyre
        // and stays at 0.
        public const float TyreFloor = 99f;
        public const float FlatBelow = 1f;
        public const int BareRim = 0;

        public static bool TyreWorn(int tireType, float health) => tireType != BareRim && health < TyreFloor;
        public static bool Flat(float health) => health < FlatBelow;

        // The rims kept: every one on the car, and the loose stock ones (wheel_regula); not the ones in the shop's
        // wheelset boxes, nor loose aftermarket rims.
        public static bool RimKept(bool onCar, string name) => onCar || SatsumaBay.IsRim(name);

        // The loose stock rims lie under LooseRims (CARPARTS/PartsCar), as a save loads them; one the player took off
        // or dropped lies at the scene's root until it is fitted again, and is looked after from then on, as part of
        // the car. A Use FSM there belongs to the rim it sits on or under: the first of its object and its parents
        // (nearest first, up to the folder) named like a stock rim, null when none is.
        public const string LooseRims = "CARPARTS/PartsCar";
        public static string LooseRim(IEnumerable<string> upward)
        {
            foreach (var name in upward) if (SatsumaBay.IsRim(name)) return name;
            return null;
        }

        // A fitted rim's Use FSM takes RESETWHEEL, which checks its corner and wear again, as after a refit. The
        // wheel's Condition FSM (above the rim) lets go of a flat by itself once the rim's TireHealth is over 1.1.
        public const string ResetWheel = "RESETWHEEL";

        // A part's database entry (Database/DatabaseBody|DatabaseMotor|DatabaseMechanics/<Name> :: Data) and its
        // Damaged bool, cleared the way MSC's own repairs clear it: Damaged set false, then REPAIR sent to the
        // entry, which the engine parts take (Block, Headgasket, Waterpump, the pistons ...) to swap their damaged
        // model back for the new one. The cooling leaks through the block, the head gasket and the water pump being
        // damaged; the radiator's own Damaged is only saved and loaded.
        public static readonly string[] DatabaseSections = { "DatabaseBody", "DatabaseMotor", "DatabaseMechanics" };
        public const string DataFsm = "Data";
        public const string Repair = "REPAIR";

        // An engine part also wears (CarSimulation/MechanicalWear :: Data, a float Wear<Part> per part, 100 new),
        // and once worn out MSC damages it again. The parts salesman's repair sets it to a fresh value before it
        // clears Damaged; the upkeep puts it back at FreshWear, as Fleetari's work leaves a part (MSC clamps it to 99).
        // MechanicalWear wears these 13 and nothing else: Alternator, ClutchPlate (WearClutch), Crankshaft, Fuelpump,
        // Gearbox, Headgasket, Piston1..4, RockerShaft, Starter, Waterpump, each matched below. The other parts that
        // take REPAIR (Block, Oilpan) have no wear: they are only damaged by other causes (heat, a knock, no oil),
        // so clearing Damaged is all a mend needs. A worn-out gearbox also picks GearboxDamageType (1 to 3, 0 new)
        // once, there; it goes back to 0 with its wear.
        public const string WearDatabase = "CarSimulation/MechanicalWear";
        public const float FreshWear = 100f;

        public static string DamageTypeVariable(string part) => part == "Gearbox" ? "GearboxDamageType" : null;

        // A part is also made fresh before it gives trouble, while still undamaged: MSC damages one once its wear is at
        // 0 (MechanicalWear), but a piston already stops firing under 10 and the head gasket leaks at 8 or under
        // (Combustion :: Cylinders). So one under WearFloor goes back to FreshWear, well clear of those, and MSC's own
        // clamp of 99 isn't rewritten every look. One line per part a session; a damaged part is OnLook's.
        public const float WearFloor = 90f;

        public enum WearStep { Leave, TopUp, TopUpAndLog }

        public static WearStep OnWear(Mend m, bool damaged, float wear)
        {
            if (damaged || wear >= WearFloor) return WearStep.Leave;
            if (m.ToppedUp) return WearStep.TopUp;
            m.ToppedUp = true;
            return WearStep.TopUpAndLog;
        }

        // The wear float of a database entry, among MechanicalWear's floats: Wear<Part> (case aside: RockerShaft is
        // WearRockershaft), the clutch plate's WearClutch. Null: the part doesn't wear.
        public static string WearVariable(string part, IEnumerable<string> floats)
        {
            if (string.IsNullOrEmpty(part)) return null;
            string wanted = part == "ClutchPlate" ? "WearClutch" : "Wear" + part;
            foreach (var f in floats)
                if (string.Equals(f, wanted, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        // What the upkeep does with one part on a look, its Mend holding what happened before.
        public enum MendStep { Leave, Mend, MendAndLog, GiveUp }

        public sealed class Mend
        {
            public float Last = float.MinValue;    // when it was last mended
            public float Logged = float.MinValue;  // when its last line was logged
            public float Hold = float.MinValue;    // left damaged until then
            public int Back;                       // times running it came back damaged within BackSoon
            public bool Held;                      // given up on and not kept mended since: its tries go unlogged
            public bool ToppedUp;                  // its wear was topped up, and the line said
        }

        // A part that can't be kept mended logs one give-up line per hold and nothing in between: the tries after
        // a hold are quiet until the part stays mended past BackSoon.
        public static MendStep OnLook(Mend m, bool damaged, float now)
        {
            if (!damaged)
            {
                if (now >= m.Hold && now - m.Last > BackSoon) m.Held = false;  // stayed mended after a try
                return MendStep.Leave;
            }
            if (now < m.Hold) return MendStep.Leave;
            m.Back = now - m.Last <= BackSoon ? m.Back + 1 : 0;
            if (m.Back >= TriesBack)
            {
                m.Back = 0;
                m.Hold = now + HoldOff;
                m.Held = true;
                return MendStep.GiveUp;
            }
            m.Last = now;
            if (m.Held || now - m.Logged < RepeatLog) return MendStep.Mend;
            m.Logged = now;
            return MendStep.MendAndLog;
        }

        // A front wheel's toe (its steering rod's database Alignment, in degrees) put back at 0 once it is off by
        // more than this; Fleetari's ToeAdjust leaves 0.
        public const float ToeSlack = 0.05f;
        public static bool ToeOff(float alignment) => Math.Abs(alignment) > ToeSlack;

        static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public static string TyreLine(string corner, float was, bool flat) =>
            $"satsuma upkeep: {corner} tyre {N(was)} -> {N(SatsumaFluids.TyreHealth)}" + (flat ? ", flat cleared" : "");

        public static string ToeLine(string wheel, float was) => $"satsuma upkeep: {wheel} toe {N(was)} -> 0";

        public static string DamageLine(string part, float? wear = null) =>
            $"satsuma upkeep: {part} damage cleared" + (wear.HasValue ? $", wear {N(wear.Value)} -> {N(FreshWear)}" : "");

        public static string WearLine(string part, float was) => $"satsuma upkeep: {part} wear {N(was)} -> {N(FreshWear)}";

        public static string GiveUpLine(string part) =>
            $"satsuma upkeep: {part} damaged again straight after mending, left for {N(HoldOff / 60f)} min";
    }
}
