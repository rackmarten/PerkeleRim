using System;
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

        // The events a rim's Use FSM takes: RESETWHEEL checks its corner and wear again (a flat one comes back
        // round once its health is up), CHANGETIRE puts a new tyre on it (MSC's tyre change, Use :: Reset).
        public const string ResetWheel = "RESETWHEEL";
        public const string ChangeTire = "CHANGETIRE";

        // The wheel's Condition FSM (on wheelFL..wheelRR, above the rim) sits in this state while its tyre is flat,
        // and goes back to State 1 by itself once the rim's TireHealth is over 1.1. Still there a look after the
        // health went back up, the rim gets CHANGETIRE.
        public const string ConditionFsm = "Condition";
        public const string FlatState = "Flat friction";

        // A part's database entry (Database/DatabaseBody|DatabaseMotor|DatabaseMechanics/<Name> :: Data) and its
        // Damaged bool, cleared the way MSC's own repairs clear it: Damaged set false, then REPAIR sent to the
        // entry, which the engine parts take (Block, Headgasket, Waterpump, the pistons ...) to swap their damaged
        // model back for the new one. The cooling leaks through the block, the head gasket and the water pump being
        // damaged; the radiator's own Damaged is only saved and loaded.
        public static readonly string[] DatabaseSections = { "DatabaseBody", "DatabaseMotor", "DatabaseMechanics" };
        public const string DataFsm = "Data";
        public const string Repair = "REPAIR";

        // A front wheel's toe (its steering rod's database Alignment, in degrees) put back at 0 once it is off by
        // more than this; Fleetari's ToeAdjust leaves 0.
        public const float ToeSlack = 0.05f;
        public static bool ToeOff(float alignment) => Math.Abs(alignment) > ToeSlack;

        static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public static string TyreLine(string corner, float was, bool flat) =>
            $"satsuma upkeep: {corner} tyre {N(was)} -> {N(SatsumaFluids.TyreHealth)}" + (flat ? ", flat cleared" : "");

        public static string ToeLine(string wheel, float was) => $"satsuma upkeep: {wheel} toe {N(was)} -> 0";

        public static string DamageLine(string part) => $"satsuma upkeep: {part} damage cleared";

        public static string RefitLine(string corner) => $"satsuma upkeep: {corner} still flat, tyre changed";
    }
}
