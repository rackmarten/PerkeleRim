using System;

namespace PerkeleRim
{
    // What keeps the Satsuma's full build (satsuma full/ready, a restore) from blowing the car up: a door, the hood or the
    // bootlid left open (or a door hung on its hinge unbolted, which swings) shut before a pass puts parts on beside it; a
    // loose body lying in a part's place moved out before the part snaps in there (the part, kinematic in the hand, then
    // jointed to the car inside it, threw the car at 86 m/s); the car held still, upright (tilted as the ground under its
    // wheels is, on a slope) and lifted clear of the ground for the whole build (the build's hold) and set down onto its
    // wheels at the end. Unity-free, so the tests cover it.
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

        // The same wheel by wheel, held tilted on a slope: each hub (hubDy, its height under the body's middle as turned) a
        // tyre and clearance over the ground under it (groundY); the body's height the highest any of them needs.
        public static float JackHeight(float[] groundY, float[] hubDy, float tyreRadius)
        {
            float y = float.MinValue;
            for (int i = 0; i < groundY.Length && i < hubDy.Length; i++) y = Math.Max(y, JackHeight(groundY[i], hubDy[i], tyreRadius));
            return y;
        }

        // The ground under the wheel places as a plane, y = a + b x + c z, least squares over the points found. The car is
        // held tilted the same way, so its four tyres come down onto it together: held level over the bay's sloping ramp
        // (7 degrees), its uphill tyre met the ramp long before the others and the car was let go on one wheel. Only with
        // PlaneWheels points (every place found), all within PlaneResidual of the plane (not one tyre over a pit's edge,
        // another over its floor) and the plane within MaxPlaneDegrees of level; else false, and the car is held level.
        // Four points: one place off by d leaves each a quarter of d off the plane, so a rough Skyrim road (a place up to
        // about 0.45 m off) still fits and a pit's edge (1.5 m: 0.37 m) doesn't. At 5 cm a rough road fell back to level
        // and the uphill tyre met the ground first again.
        public const int PlaneWheels = 4;
        public const float PlaneResidual = 0.12f;  // m
        public const float MaxPlaneDegrees = 15f;

        public static bool GroundPlane(float[] x, float[] y, float[] z, out float a, out float b, out float c)
        {
            a = b = c = 0f;
            int n = x.Length;
            if (n < PlaneWheels || y.Length != n || z.Length != n) return false;
            double mx = 0, my = 0, mz = 0;
            for (int i = 0; i < n; i++) { mx += x[i]; my += y[i]; mz += z[i]; }
            mx /= n; my /= n; mz /= n;
            double sxx = 0, sxz = 0, szz = 0, sxy = 0, szy = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = x[i] - mx, dy = y[i] - my, dz = z[i] - mz;
                sxx += dx * dx; sxz += dx * dz; szz += dz * dz; sxy += dx * dy; szy += dz * dy;
            }
            double det = sxx * szz - sxz * sxz;
            if (det < 1e-6) return false;  // the points in a line: no plane
            double bb = (sxy * szz - szy * sxz) / det, cc = (szy * sxx - sxy * sxz) / det;
            double aa = my - bb * mx - cc * mz;
            for (int i = 0; i < n; i++)
                if (Math.Abs(aa + bb * x[i] + cc * z[i] - y[i]) > PlaneResidual) return false;
            if (PlaneDegrees((float)bb, (float)cc) > MaxPlaneDegrees) return false;
            a = (float)aa; b = (float)bb; c = (float)cc;
            return true;
        }

        // The plane's tilt off level, in degrees.
        public static float PlaneDegrees(float b, float c) => (float)(Math.Atan(Math.Sqrt(b * b + c * c)) * 180.0 / Math.PI);

        // Stood upright: its height on the jack (JackHeight, from the ground under its wheel places: over the bay's pit the
        // ground under the car's middle is the pit's floor, 1.5 m down, while its wheels stand on the floor either side),
        // and never with its lowest point (bellyLocalY, in its own frame) below where its lowest point lay (lyingLowestY:
        // the floor it lay on), whatever the rays found.
        public static float UprightHeight(float jackY, float lyingLowestY, float bellyLocalY) =>
            Math.Max(jackY, lyingLowestY + HubClearance - bellyLocalY);

        // How low it may be let down from there: JackLift under it, but its lowest point never below where it lay (with
        // no wheels on, nothing else stops it).
        public static float UprightFloor(float jackY, float jackLift, float lyingLowestY, float bellyLocalY) =>
            Math.Min(jackY, Math.Max(jackY - jackLift, lyingLowestY - bellyLocalY));

        // The build's hold (SatsumaParts.HoldUp): the car's height held for the build. Rolled, it stands upright at
        // UprightHeight. Upright, it is lifted to UprightHeight but never lowered (nowY: up on something already, a stand,
        // it would be pushed into it).
        public static float HoldHeight(float jackY, float lyingLowestY, float bellyLocalY, float nowY, bool rolled)
        {
            float up = UprightHeight(jackY, lyingLowestY, bellyLocalY);
            return rolled ? up : Math.Max(up, nowY);
        }

        // While it is held: the ground under its wheels found higher than it is held for, or the ground's tilt off how it is
        // turned by more than TurnDegrees, acted on only once SteadyChecks looks in a row say so (one look's ray could
        // find something passing under it), and then eased there at HoldEase (m/s) and HoldTurnEase (degrees/s), as is a
        // nudge put back: a jump of a few cm in one step was enough to break the battery's joint.
        public const int SteadyChecks = 2;
        public const float TurnDegrees = 1f;
        public const float HoldEase = 0.1f;
        public const float HoldTurnEase = 10f;

        public static bool Steady(int checksInARow) => checksInARow >= SteadyChecks;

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

        // At the end of the build, and while it stands on the stand the build left it on: set down onto its wheels once all
        // StandWheels are on. With fewer it stays lifted (let down onto its belly, the fenders on their joints met the floor;
        // on three, its bare hub's corner dropped onto the floor), until a later build takes it over or the last goes on.
        public const int StandWheels = 4;

        public static bool OffTheStand(int fittedWheels) => fittedWheels >= StandWheels;

        // The set-down onto its wheels, step by step, from each fitted tyre's room over the ground by a raycast from its rim
        // (rooms: one per tyre the ray found ground under, m, under 0 sunk in) and MSC's own contact flags (flagged, -1
        // unread). Let go once TyresDown(fitted) tyres are within TyreContact by their raycasts; whenever that many have a
        // reading the flags count for nothing (they lagged: four flagged with the tyres 48 cm up, and two flagged with a
        // third sunk 3 cm and the fourth in the air, let go there the car tipped onto it and the battery's joint broke). A
        // tyre TyreSink into the ground with fewer down: the car stood out of line with the ground, turned level with it
        // again (Relevel) up to MaxRelevels times, then let go. Lowered past its floor (overFloor, its height over From)
        // PastFloor at most while fewer are down, then let go. With fewer readings, the flags' rule as before: that many
        // flagged and no tyre clearly off the ground (TyreOffGround), or one sunk, or down at its floor.
        public const float TyreContact = 0.01f;   // m
        public const float TyreSink = 0.03f;      // m
        public const float TyreOffGround = 0.05f; // m
        public const float PastFloor = 0.15f;     // m
        public const float AtFloor = 0.002f;      // m
        public const int MaxRelevels = 2;

        public enum LetDown { Lower, Relevel, LetGoTyres, LetGoFlags, LetGoSunk, LetGoFloor, LetGoBelly }

        public static int TyresDown(int fitted) => Math.Min(3, fitted);

        // The let-down's steps ran out with it still lowering or levelling: no rule let go.
        public static bool GaveUp(LetDown rule) => rule == LetDown.Lower || rule == LetDown.Relevel;

        public static LetDown NextLetDown(float[] rooms, int fitted, int flagged, float overFloor, int relevels)
        {
            int need = TyresDown(fitted), down = 0;
            float least = float.NaN;
            foreach (var r in rooms)
            {
                if (r <= TyreContact) down++;
                if (float.IsNaN(least) || r < least) least = r;
            }
            if (need > 0 && rooms.Length >= need)
            {
                if (down >= need) return LetDown.LetGoTyres;
                if (least <= -TyreSink) return relevels < MaxRelevels ? LetDown.Relevel : LetDown.LetGoSunk;
                return overFloor <= -PastFloor + AtFloor ? LetDown.LetGoFloor : LetDown.Lower;
            }
            bool clear = !float.IsNaN(least) && least > TyreOffGround;
            if (need > 0 && flagged >= need && !clear) return LetDown.LetGoFlags;
            if (!float.IsNaN(least) && least <= -TyreSink) return LetDown.LetGoSunk;
            return overFloor <= AtFloor ? LetDown.LetGoFloor : LetDown.Lower;
        }

        // How far it may still be lowered for the rule above: past its floor by PastFloor once enough tyres have readings.
        public static float RoomToLower(int readings, int fitted, float overFloor)
        {
            int need = TyresDown(fitted);
            return need > 0 && readings >= need ? overFloor + PastFloor : overFloor;
        }

        // Before the set-down: lifted while a tyre is near or in the ground by its raycast (its spring pressed: let go there
        // the car shot up), or, with too few readings, while MSC flags one touching and none is clearly off the ground.
        public static bool RaiseFirst(float[] rooms, int fitted, int flagged)
        {
            int need = TyresDown(fitted);
            float least = float.NaN;
            foreach (var r in rooms) if (float.IsNaN(least) || r < least) least = r;
            bool clear = !float.IsNaN(least) && least > TyreOffGround;
            if (need > 0 && rooms.Length >= need) return !clear;
            return flagged > 0 && !clear;
        }

        // The car turned level with the ground under its tyres: the rooms as a plane over the rims' x, z (GroundPlane, all four
        // read, within PlaneResidual of it), tipped by at most RelevelDegrees. Turning it up onto (b, 1, c) about its middle
        // (x0, z0) moves each rim by -(b dx + c dz) and leaves every tyre the room at its middle, returned in atMiddle.
        public const float RelevelDegrees = 5f;

        public static bool Relevel(float[] x, float[] room, float[] z, float x0, float z0, out float b, out float c, out float atMiddle)
        {
            float a;
            atMiddle = 0f;
            if (!GroundPlane(x, room, z, out a, out b, out c) || PlaneDegrees(b, c) > RelevelDegrees) { b = c = 0f; return false; }
            atMiddle = a + b * x0 + c * z0;
            return true;
        }

        // The hold's log lines per build, HoldLines at most: OneOffLines said once each (taken, lifted, set down or left on its
        // stand or let go, where it ended), and the first of the repeated ones (held again, put back, carried off, the ground
        // came up, turned with the ground); the rest are only counted, in the set-down's line. The stand's own set-down, once
        // the last wheel goes on after the build, is an event of its own: two lines (let down, where it ended).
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
