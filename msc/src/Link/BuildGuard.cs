using System;

namespace PerkeleRim
{
    // What keeps the Satsuma's full build (satsuma full/ready, a restore) from blowing the car up: a door, the hood or the
    // bootlid left open (or a door hung on its hinge unbolted, which swings) shut before a pass puts parts on beside it; a
    // loose body lying in a part's place moved out before the part snaps in there (the part, kinematic in the hand, then
    // jointed to the car inside it, threw the car at 86 m/s); the car held still, upright and lifted clear of the ground
    // for the whole build (the build's hold) and set down onto its wheels at the end. Unity-free, so the tests cover it.
    public static class BuildGuard
    {
        // The parts that hang on the car by a hinge and swing open.
        static readonly string[] Lids = { "door left(Clone)", "door right(Clone)", "hood(Clone)", "bootlid(Clone)" };

        public static bool IsLid(string name) => name != null && Array.IndexOf(Lids, name) >= 0;

        // Degrees off its hinge's shut angle (0) a lid may be and still count as shut.
        public const float ShutDegrees = 3f;

        public static bool NeedsShutting(float hingeDegrees) => Math.Abs(hingeDegrees) > ShutDegrees;

        // Hung on its hinge with its bolts not all in: MSC breaks the hinge at its Tightness x 1000, so it swings free and
        // comes off at the first knock.
        public static bool NeedsBolting(int boltsIn, int bolts) => bolts > 0 && boltsIn < bolts;

        public static bool Open(float hingeDegrees, int boltsIn, int bolts) => NeedsShutting(hingeDegrees) || NeedsBolting(boltsIn, bolts);

        // More than 30 degrees off level (the y of its up vector below cos 30): stood upright before its wheels go on. A
        // car on the bay's sloping ramp is well within this; one on its side or roof isn't, and its wheels went on upside down.
        public const float UprightCos = 0.866f;

        public static bool UprightFirst(float upY) => upY < UprightCos;

        // Standing it upright on the jack: up (rise) clear of the ground as it lay, turned upright up there, then down to
        // where its wheels hang free. k from 0 to 1; y the body's height, turn how far from its rolled pose to upright.
        public const float UprightRise = 1.2f;  // m above the higher of where it lay and where it ends

        public static void UprightPath(float k, float fromY, float toY, out float y, out float turn) =>
            TurnPath(k, fromY, toY, UprightRise, out y, out turn);

        // The same with rise metres over the higher end: a car already upright is levelled up there, rise from LevelRise.
        public static void TurnPath(float k, float fromY, float toY, float rise, out float y, out float turn)
        {
            k = Clamp01(k);
            float high = Math.Max(fromY, toY) + Math.Max(rise, 0f);
            if (k < 1f / 3f) { y = Lerp(fromY, high, Smooth(k * 3f)); turn = 0f; }
            else if (k < 2f / 3f) { y = high; turn = Smooth((k - 1f / 3f) * 3f); }
            else { y = Lerp(high, toY, Smooth((k - 2f / 3f) * 3f)); turn = 1f; }
        }

        // Levelling a car that stands tilted (up to 30 degrees: on a ramp, a wheel off) turns one end down by up to its
        // half length times the tilt's sine: it is first lifted that much more, levelled, then let down to its height.
        public const float HalfLength = 2.1f;  // m: the Satsuma's body from its middle to a bumper, and a bit
        public const float MaxLevelRise = 0.5f;

        public static float LevelRise(float upY)
        {
            float c = Math.Max(-1f, Math.Min(1f, upY));
            return Math.Min(MaxLevelRise, HalfLength * (float)Math.Sqrt(1f - c * c));
        }

        // The body's height upright on the jack: its lowest hub (its height in the body's own frame, upright) a tyre and
        // clearance above the ground.
        public const float HubClearance = 0.12f;  // m between a tyre and the ground

        public static float JackHeight(float groundY, float lowestHubLocalY, float tyreRadius) =>
            groundY + tyreRadius + HubClearance - lowestHubLocalY;

        // Stood upright: its height on the jack, from the ground under its wheel places (the highest found there: over the
        // bay's pit the ground under the car's middle is the pit's floor, 1.5 m down, while its wheels stand on the floor
        // either side), and never with its lowest point (bellyLocalY, in its own frame) below where its lowest point lay
        // (lyingLowestY: the floor it lay on), whatever the rays found.
        public static float UprightHeight(float wheelGroundY, float lowestHubLocalY, float tyreRadius, float lyingLowestY, float bellyLocalY) =>
            Math.Max(JackHeight(wheelGroundY, lowestHubLocalY, tyreRadius), lyingLowestY + HubClearance - bellyLocalY);

        // How low it may be let down from there: JackLift under it, but its lowest point never below where it lay (with
        // no wheels on, nothing else stops it).
        public static float UprightFloor(float jackY, float jackLift, float lyingLowestY, float bellyLocalY) =>
            Math.Min(jackY, Math.Max(jackY - jackLift, lyingLowestY - bellyLocalY));

        // The build's hold (SatsumaParts.HoldUp): the car's height held for the build. Rolled, it stands upright at
        // UprightHeight. Upright, it is lifted to UprightHeight but never lowered (nowY: up on something already, a stand,
        // it would be pushed into it).
        public static float HoldHeight(float wheelGroundY, float lowestHubLocalY, float tyreRadius, float lyingLowestY, float bellyLocalY,
            float nowY, bool rolled)
        {
            float up = UprightHeight(wheelGroundY, lowestHubLocalY, tyreRadius, lyingLowestY, bellyLocalY);
            return rolled ? up : Math.Max(up, nowY);
        }

        // The hold lasts while the build steps (its buildingAt within idle seconds) or MSC is paused (its physics steps every
        // few minutes there): a coroutine stopped from outside never runs its finally, so the hold lets go by itself. A hitch
        // (a long load, the window dragged) stalls the frames too: the build has to miss IdleFrames frames as well.
        public const int IdleFrames = 3;

        public static bool HoldOn(float now, float buildingAt, float idle, int framesSince, bool paused) =>
            paused || now - buildingAt < idle || framesSince < IdleFrames;

        // Where the hold put the body against where it is: moved further than RebaseDistance across the ground, something
        // else carried it off (the bay's move, the call, put away far below the map): held there instead, its height measured
        // again. The same for a drop further than that (a sag of a few cm is put back). Any other gap over DriftDistance is put back.
        public const float DriftDistance = 0.02f;   // m
        public const float RebaseDistance = 0.5f;   // m across the ground

        public enum Drift { None, PutBack, Rebase }

        public static Drift Moved(float dx, float dy, float dz)
        {
            if (dx * dx + dz * dz > RebaseDistance * RebaseDistance || Math.Abs(dy) > RebaseDistance) return Drift.Rebase;
            return dx * dx + dy * dy + dz * dz > DriftDistance * DriftDistance ? Drift.PutBack : Drift.None;
        }

        // At the end of the build: set down onto its wheels once one is on; with none it stays lifted (let down onto its
        // belly, the fenders on their joints met the floor), until a later build takes it over or all StandWheels are on.
        public const int StandWheels = 4;

        public static bool SetDownAtEnd(int fittedWheels) => fittedWheels > 0;

        public static bool OffTheStand(int fittedWheels) => fittedWheels >= StandWheels;

        // The hold's log lines per build, HoldLines at most: OneOffLines said once each (taken, lifted, set down or left on its
        // stand or let go, where it ended), and the first of the repeated ones (held again, put back, carried off, the ground
        // came up, stood upright again); the rest are only counted, in the set-down's line.
        public const int HoldLines = 5;
        public const int OneOffLines = 4;

        public static bool SayRepeat(int saidSoFar) => saidSoFar < HoldLines - OneOffLines;

        // What may be pushed out of a part's place: a loose body (not on the car, not in the hand, not held still, not
        // hung on a joint), light enough to be a part or junk; never MSC's floor jack or engine hoist or a piece of them
        // (the hoist's hook hangs on a joint), which the build works with. A vehicle is never cleared either (SatsumaParts
        // checks its CarDynamics). The engine block (95 kg) is over the limit: the build lines it up itself.
        public const float MaxClearMass = 80f;  // kg: every other loose part is lighter

        static readonly string[] Tools = { "floor jack(itemx)", "motor hoist(itemx)" };

        public static bool IsTool(string name) => name != null && Array.IndexOf(Tools, name) >= 0;

        public static bool Clearable(string name, float mass, bool kinematic, bool onCar, bool held) =>
            !kinematic && !onCar && !held && mass <= MaxClearMass && !IsTool(name);

        // How far to move box b along the horizontal direction (dx, dz) so it no longer overlaps box a, plus margin; 0 when
        // they don't overlap. The shortest way out along that direction on either horizontal axis (a body lying on the car
        // only has to clear its side).
        public static float PushOut(Vec3 aMin, Vec3 aMax, Vec3 bMin, Vec3 bMax, float dx, float dz, float margin)
        {
            bool overlap = aMin.x < bMax.x && bMin.x < aMax.x && aMin.y < bMax.y && bMin.y < aMax.y && aMin.z < bMax.z && bMin.z < aMax.z;
            if (!overlap) return 0f;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-4f) { dx = 1f; dz = 0f; len = 1f; }
            dx /= len;
            dz /= len;
            float best = float.MaxValue;
            if (dx > 1e-4f) best = Math.Min(best, (aMax.x - bMin.x) / dx);
            if (dx < -1e-4f) best = Math.Min(best, (aMin.x - bMax.x) / dx);
            if (dz > 1e-4f) best = Math.Min(best, (aMax.z - bMin.z) / dz);
            if (dz < -1e-4f) best = Math.Min(best, (aMin.z - bMax.z) / dz);
            return best + margin;
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static float Smooth(float t) { t = Clamp01(t); return t * t * (3f - 2f * t); }
    }
}
