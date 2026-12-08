using System.Collections.Generic;
using System.Linq;

namespace PerkeleRim
{
    // The bookkeeping of the spike command "satsuma full" (Game/SatsumaParts): which of the car's places (a trigger
    // with an Assembly FSM, by its instance id) got its part, which didn't and why, so the build always ends and says
    // what is missing. Unity-free, so the tests cover it.
    //
    // A place is tried once a pass while its part lies loose. One whose part went on and that is empty again later
    // lost it (it clipped into something under the car and fell off, MSC took it back off): it gets one more try
    // (what it hangs on may be bolted by now), and after a second fall none, or the build would put it on forever.
    // One that didn't take its part (MSC dropped it: what it hangs on isn't on or
    // bolted yet) is tried again next pass, after the bolts were tightened.
    public sealed class SatsumaBuild
    {
        public enum Outcome
        {
            On,            // the part left the hand onto the car (or onto a loose block)
            Dropped,       // out of the hand onto nothing: MSC's Requirements (what it hangs on isn't bolted)
            StayedInHand,  // the FSM never took it (the detail says in which state it stayed)
            Waiting,       // not tried: what it hangs on (the detail) isn't on and bolted yet
        }

        // A place still empty when the build ended: its trigger and the part it wants.
        public struct Empty
        {
            public int Id;
            public string Trigger;
            public string Part;
        }

        public const string NoPart = "no part lies near the car";

        sealed class Place
        {
            public int Ons;      // times its part went on
            public bool FellOff;
            public string Why;  // the last try's failure, null = never failed
        }

        readonly Dictionary<int, Place> places = new Dictionary<int, Place>();

        public int PutOn { get; private set; }

        // Whether to put a part on place id this pass (its part lies loose): once more after its part fell off, not
        // after it fell off twice.
        // Whether a place already has its part, whatever its trigger shows: its part's database entry reads installed
        // (trusted only when that entry is this place's alone: places sharing one would all read full after the first),
        // or the part it names (Part, Part1) hangs on the car. MSC leaves some triggers active with their part in (the
        // battery's), so an active trigger alone isn't an empty place; such a place is neither tried again nor reset.
        public static bool AlreadyOn(bool? installed, int placesWithThatEntry, bool partOnCar) =>
            (installed == true && placesWithThatEntry == 1) || partOnCar;

        // A part that hangs under the car but that MSC counts as off: tagged PART (a loose part's tag; MSC's Assemble
        // sets Untagged), with a body of its own and no joint holding it. MSC's battery Remove part leaves the battery so,
        // in its tray: the joint gone, Installed false, its trigger on again, but still under pivot_battery. Such a part
        // is loose (fitted again like one lying on the floor), and its place is empty whatever the part's parent says.
        public static bool LyingOnCar(bool taggedPart, bool hasBody, bool hasJoint) => taggedPart && hasBody && !hasJoint;

        // How far a rigidly fitted part may sit from its place's pivot (MSC puts it right on it: resetLocalPosition).
        public const float OffPivotMeters = 0.5f;

        // A part MSC's database counts as on that isn't where its place puts it: half mounted (the playtest's headlights,
        // installed and bolted in the database but hanging in the air 2 m behind the car after a handover). Only a
        // rigidly fitted part (no body of its own: the headlights, the dashboard) and only an entry this place has
        // alone; parts on a joint swing about by design. Taken off through MSC's own Remove part and fitted again.
        public static bool OffItsPlace(bool installed, int placesWithThatEntry, bool rigid, bool underPivot, float metersFromPivot) =>
            installed && placesWithThatEntry == 1 && rigid && (!underPivot || metersFromPivot > OffPivotMeters);

        // Whether the camshaft gear's angle (its database entry's Angle) is what MSC's Combustion wants: 0, give or take
        // the 1 its FloatCompare allows. At 5 it spits and at -5 it backfires; anything else is "Break", the valves on the
        // pistons, and every combustion cycle takes 5.5 off the rocker shaft's wear until Powertrain shuts the engine off.
        public static bool CamshaftTimed(float angle) => System.Math.Abs(angle) <= 1f;

        // Turns of the gear (5 degrees a turn) before timing gives up: a whole round and some.
        public const int CamshaftTurns = 80;

        // The valve clearances (the rocker shaft's database entry: cyl1intake .. cyl4exhaust), as MSC's Engine/Valves reads
        // them: an intake under 6 spits and over 8 backfires, an exhaust likewise outside 5 to 7, each taking power and
        // wearing its piston. Set to the middle by their ValveAdjust bolts, whose TIGHTEN takes 0.3 off and UNTIGHTEN adds
        // 0.3: the turn toward it, or null within half a turn (or for a name that's neither).
        public const float ValveStep = 0.3f;
        public const int ValveTurns = 30;  // the bolt's whole range (3 to 9) and some

        public static float ValveTarget(string valve) =>
            valve == null ? float.NaN : valve.EndsWith("intake", System.StringComparison.Ordinal) ? 7f
                : valve.EndsWith("exhaust", System.StringComparison.Ordinal) ? 6f : float.NaN;

        public static string ValveTurn(string valve, float clearance)
        {
            float target = ValveTarget(valve);
            if (float.IsNaN(target) || System.Math.Abs(clearance - target) <= ValveStep / 2f + 0.01f) return null;
            return clearance > target ? "TIGHTEN" : "UNTIGHTEN";
        }

        // The distributor's spark timing (its database entry's SparkAngle), as MSC's Combustion reads it: under 5 retarded
        // (a third of the power), over 15 advanced (pinging, three quarters, and piston wear), between them angle / 15 of
        // the power. So just short of 15, where a player sets it by ear, with room for a hand's turn (0.2 a scroll of its
        // HandRotate). The turn toward it: "CLOCKWISE" adds 0.2, "COUNTERWISE" takes 0.2 off; null within half a turn.
        public const float SparkTarget = 14.6f;
        public const float SparkStep = 0.2f;
        public const int SparkTurns = 120;  // its whole range (0 to 20) and some

        public static string SparkTurn(float angle) =>
            System.Math.Abs(angle - SparkTarget) <= SparkStep / 2f + 0.01f ? null : angle < SparkTarget ? "CLOCKWISE" : "COUNTERWISE";

        // The fitted parts with a bolt not all the way in, for the log ("clutch cover plate(Clone) 0/6, ..."), or "none":
        // names[i] with tight[i] of total[i] bolts in. Bolts hidden under a later part count too: those are the ones a
        // build can't reach any more (the gearbox over the clutch cover plate's).
        public static string UnderBolted(IList<string> names, IList<int> tight, IList<int> total)
        {
            var parts = new List<string>();
            for (int i = 0; i < names.Count; i++)
                if (tight[i] < total[i]) parts.Add($"{names[i]} {tight[i]}/{total[i]}");
            return parts.Count == 0 ? "none" : string.Join(", ", parts.ToArray());
        }

        public bool ShouldTry(int id)
        {
            var p = Get(id);
            if (p.Ons > 0) p.FellOff = true;
            return p.Ons < 2;
        }

        public void Tried(int id, Outcome outcome, string detail = null)
        {
            var p = Get(id);
            p.FellOff = false;  // the latest try says why it is empty
            switch (outcome)
            {
                case Outcome.On:
                    p.Ons++;
                    p.Why = null;
                    PutOn++;
                    break;
                case Outcome.Dropped:
                    p.Why = "MSC dropped it (what it hangs on isn't on or bolted)";
                    break;
                case Outcome.Waiting:
                    p.Why = $"waits for {detail} to be on and bolted";
                    break;
                default:
                    p.Why = "it stayed in the hand" + (string.IsNullOrEmpty(detail) ? "" : $" ({detail})");
                    break;
            }
        }

        // Why an empty place is empty: it fell off (its part went on, wherever it went since), its last try failed,
        // or its part never lay near the car.
        public string WhyEmpty(int id)
        {
            Place p;
            if (places.TryGetValue(id, out p))
            {
                if (p.FellOff || (p.Ons > 0 && p.Why == null)) return "fell off after going on";
                if (p.Why != null) return p.Why;
            }
            return NoPart;
        }

        // One line per reason for the empty places, each naming its places; the parts nobody had last (a stock car
        // leaves most aftermarket places empty), named with the part they want.
        public List<string> Summary(IEnumerable<Empty> empty)
        {
            var byWhy = new Dictionary<string, List<string>>();
            foreach (var e in empty)
            {
                var why = WhyEmpty(e.Id);
                List<string> list;
                if (!byWhy.TryGetValue(why, out list)) byWhy[why] = list = new List<string>();
                list.Add(why == NoPart ? $"{e.Trigger} ({e.Part})" : e.Trigger);
            }
            return byWhy.OrderBy(kv => kv.Key == NoPart ? 1 : 0).ThenBy(kv => kv.Key, System.StringComparer.Ordinal)
                .Select(kv => $"{kv.Value.Count} {kv.Key}: {string.Join(", ", kv.Value.ToArray())}").ToList();
        }

        Place Get(int id)
        {
            Place p;
            if (!places.TryGetValue(id, out p)) places[id] = p = new Place();
            return p;
        }
    }
}
