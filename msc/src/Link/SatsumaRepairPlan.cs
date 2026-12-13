using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerkeleRim
{
    // Repairing the Satsuma the way Fleetari's shop does (Game/SatsumaRepair), since the shop isn't on the island:
    // its dented body panels back to undamaged, its bent suspension straight, and every part fitted to it fresh and
    // undamaged. Parts that fell off stay where they are. Which parts it touches, which undamaged mesh a dented
    // panel goes back to and the log lines are here, Unity-free, so the tests cover them.
    //
    // MSC dents a panel through its Deformable (its mesh's vertices moved and tinted), and each panel's Save FSM
    // writes the mesh to meshsave.txt through ES2Auto (tag "<PANEL>mesh"), loading it back over the panel's own
    // mesh at the next start. So the undamaged shape isn't kept anywhere on the panel once a save is loaded:
    // the repair finds the game's own copy of it (the asset mesh with the same vertices and triangles, nearest
    // in shape) and puts a copy of that on the panel, which MSC's next save then writes.
    public static class SatsumaRepairPlan
    {
        // A fitted part (its database entry's Installed) is repaired when it is damaged or worn at all.
        public static bool Repairs(bool installed, bool damaged, float? wear) =>
            installed && (damaged || (wear.HasValue && wear.Value < SatsumaWear.FreshWear));

        // A suspension corner (SuspDamage/Calculations: FL, FR, RL, RR, its Corner object) is bent when its local
        // rotation is off zero by more than this, in degrees. MSC bends one by a few degrees at least (BendMin -5,
        // BendMax 10); Fleetari's SuspensionRepair sets all three angles back to 0.
        public static readonly string[] Corners = { "FL", "FR", "RL", "RR" };
        public const string SuspensionPath = "CarSimulation/Symptoms/SuspDamage/Calculations";
        public const float BendSlack = 0.05f;

        // An angle in degrees as Unity's euler angles give it (0 to 360), as the signed bend (-180 to 180).
        public static float Signed(float degrees)
        {
            float d = degrees % 360f;
            if (d > 180f) d -= 360f;
            else if (d < -180f) d += 360f;
            return d;
        }

        public static bool Bent(Vec3 localEuler) =>
            Math.Abs(Signed(localEuler.x)) > BendSlack || Math.Abs(Signed(localEuler.y)) > BendSlack || Math.Abs(Signed(localEuler.z)) > BendSlack;

        // Two meshes' vertices (x, y, z in a row) as far apart as their mean and largest vertex distance, in metres.
        // Null when they can't be the same mesh (different vertex counts).
        public struct Gap
        {
            public float Mean, Max;
            public int Moved;  // vertices further apart than Moves
        }

        // A vertex a dent moved further than this (metres) counts as moved; Deformable moves no vertex less than
        // this when it dents a panel, and leaves the rest where they were to the bit.
        public const float Moves = 0.0005f;

        public static Gap? Distance(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length % 3 != 0) return null;
            int count = a.Length / 3;
            if (count == 0) return new Gap();
            double sum = 0;
            float max = 0;
            int moved = 0;
            for (int i = 0; i < a.Length; i += 3)
            {
                float dx = a[i] - b[i], dy = a[i + 1] - b[i + 1], dz = a[i + 2] - b[i + 2];
                float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                sum += d;
                if (d > max) max = d;
                if (d > Moves) moved++;
            }
            return new Gap { Mean = (float)(sum / count), Max = max, Moved = moved };
        }

        // Whether a panel's mesh is its undamaged one, within tolerance (metres, on every vertex).
        public const float Tolerance = 0.001f;
        public static bool Undamaged(Gap gap) => gap.Max <= Tolerance;

        // A dented panel's undamaged mesh: among the game's meshes with its vertex and triangle counts, the one
        // nearest its shape (the least mean distance: a dent moves a part of the vertices, a different panel all of
        // them), as long as that is within Farthest. The only one with its counts may be farther, within Loosest, so
        // a badly crushed panel is put back too; past that it is more likely another mesh that happens to have the
        // same counts (its own unloaded), and what the repair puts on a panel is saved for good. -1 when there is none.
        public const float Farthest = 0.05f;
        public const float Loosest = 0.25f;

        public struct Candidate
        {
            public string Name;
            public int Triangles;
            public float[] Vertices;
        }

        public static int Nearest(float[] current, int triangles, IList<Candidate> candidates, out Gap gap)
        {
            gap = default(Gap);
            int best = -1, same = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c.Triangles != triangles) continue;
                var g = Distance(current, c.Vertices);
                if (g == null) continue;
                same++;
                if (best < 0 || g.Value.Mean < gap.Mean)
                {
                    best = i;
                    gap = g.Value;
                }
            }
            if (best >= 0 && gap.Mean > (same > 1 ? Farthest : Loosest))
            {
                gap = default(Gap);
                return -1;
            }
            return best;
        }

        // A mesh named like this is one MSC made at runtime (Unity's copy of a renderer's mesh, " Instance";
        // ES2 loading a saved one, no name), not the game's own undamaged one.
        public static bool IsAsset(string meshName) =>
            !string.IsNullOrEmpty(meshName) && !meshName.EndsWith(" Instance", StringComparison.Ordinal) && !meshName.EndsWith("(Clone)", StringComparison.Ordinal);

        static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // An upkeep line (SatsumaWear's) said by the repair.
        public static string Said(string upkeepLine) =>
            upkeepLine.StartsWith("satsuma upkeep: ", StringComparison.Ordinal) ? "satsuma repair: " + upkeepLine.Substring(16) : upkeepLine;

        public static string PanelLine(string panel, string from, Gap gap) =>
            $"satsuma repair: {panel} back to {from} ({gap.Moved} vertices moved, up to {N(gap.Max)} m)";

        public static string NoPristineLine(string panel, int vertices) =>
            $"satsuma repair: {panel} has no undamaged mesh to go back to ({vertices} vertices), left as it is";

        public static string CornerLine(string corner, Vec3 was) =>
            $"satsuma repair: {corner} suspension straightened (was {N(Signed(was.x))}, {N(Signed(was.y))}, {N(Signed(was.z))})";

        public static string PartLine(string part, bool damaged, float? wear) =>
            $"satsuma repair: {part} repaired" + (damaged ? ", damage cleared" : "") +
            (wear.HasValue && wear.Value < SatsumaWear.FreshWear ? $", wear {N(wear.Value)} -> {N(SatsumaWear.FreshWear)}" : "");

        public static string DoneLine(int panels, int corners, int parts, int unmatched = 0) =>
            $"satsuma repair: done, {panels} panels, {corners} suspension corners, {parts} parts" +
            (unmatched > 0 ? $", {unmatched} panels left dented (no undamaged mesh found)" : "");

        // The car is repaired only standing still: a panel put back can reach into what it is resting against, and
        // the physics would shove it out. Metres a second, radians a second.
        public const float StillSpeed = 0.3f;
        public const float StillSpin = 0.3f;
        public static bool Still(float speed, float spin) => speed <= StillSpeed && spin <= StillSpin;

        public static string MovingLine(float speed) =>
            $"satsuma repair: not now, the car is moving ({N(speed)} m/s); repair it standing still";

        // The lines the Workshop menu's "Repair the Satsuma" shows in Skyrim (the HUD line, FuelLink.Flash).
        public const string NoCarHudLine = "There's no Satsuma to repair.";
        public const string MovingHudLine = "The Satsuma has to stand still to be repaired.";
        public const string NothingHudLine = "Nothing on the Satsuma needed repairing.";
        public const string NothingFixedHudLine = "Nothing could be repaired:";
        public const string ErrorHudLine = "The repair stopped partway. MSC's log says why.";

        public static bool Repaired(int panels, int corners, int parts) => panels + corners + parts > 0;

        public static string HudLine(int panels, int corners, int parts, int unmatched = 0)
        {
            var left = unmatched > 0 ? $" {Count(unmatched, "panel")} {(unmatched == 1 ? "stays" : "stay")} dented." : "";
            if (!Repaired(panels, corners, parts)) return unmatched > 0 ? NothingFixedHudLine + left : NothingHudLine;
            return $"The Satsuma is repaired: {Count(panels, "panel")}, {Count(corners, "suspension corner")}, {Count(parts, "part")}." + left;
        }

        static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
    }
}
