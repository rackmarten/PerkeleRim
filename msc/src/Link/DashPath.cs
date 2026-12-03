using System;
using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // How far a straight dash (Whirlwind Sprint, ShoutDash) can go on the collision chunks MSC has
    // built so far. Right after a handover or a load only the chunk under the player is there and the
    // ones around it follow over a second or so: a dash into one not built yet fell through it, and
    // PlayerLink's fall check put the player back where it stood. Skyrim world units, X and Y.
    // Unity-free.
    public static class DashPath
    {
        // Distance from (x, y) along the unit direction (dx, dy), at most length, before the line
        // enters a chunk built() says isn't there: length when every chunk on the way is built, 0
        // when the one at (x, y) isn't. A line through a chunk corner counts the diagonal chunk.
        public static float Clear(float x, float y, float dx, float dy, float length, Func<long, bool> built) =>
            Clear(x, y, dx, dy, length, built, out _);

        // whole: every chunk within length is built. Said outright, not by comparing the float
        // returned with length: old Mono may keep one of the two in double precision.
        public static float Clear(float x, float y, float dx, float dy, float length, Func<long, bool> built, out bool whole)
        {
            whole = false;
            float size = Wire.CollisionChunkUnits;
            int cx = CollisionChunk.ChunkIndex(x), cy = CollisionChunk.ChunkIndex(y);
            if (!built(CollisionChunk.KeyOf(cx, cy))) return 0f;
            whole = true;
            if (length <= 0f) return Math.Max(length, 0f);

            int stepX = Math.Sign(dx), stepY = Math.Sign(dy);
            // Distance along the line to the next chunk border in X and in Y, and between borders.
            float nextX = stepX > 0 ? ((cx + 1) * size - x) / dx : stepX < 0 ? (cx * size - x) / dx : float.PositiveInfinity;
            float nextY = stepY > 0 ? ((cy + 1) * size - y) / dy : stepY < 0 ? (cy * size - y) / dy : float.PositiveInfinity;
            float everyX = stepX != 0 ? size / Math.Abs(dx) : float.PositiveInfinity;
            float everyY = stepY != 0 ? size / Math.Abs(dy) : float.PositiveInfinity;

            for (int i = 0; i < 4096; i++)
            {
                float t = Math.Min(nextX, nextY);
                if (t >= length) return length;
                if (nextX <= nextY) { cx += stepX; nextX += everyX; }
                if (nextY <= t) { cy += stepY; nextY += everyY; }
                if (!built(CollisionChunk.KeyOf(cx, cy)))
                {
                    whole = false;
                    return Math.Max(t, 0f);
                }
            }
            return length;
        }

        // The same in metres: true when a dash of `metres` from (x, y) (Skyrim units) along (dx, dy)
        // stays on built chunks all the way, with clear = metres; otherwise clear is how far it
        // gets. Compared as floats, metres turned into units and back came out a hair short and
        // every dash looked blocked.
        public static bool Metres(float x, float y, float dx, float dy, float metres, Func<long, bool> built, out float clear)
        {
            bool whole;
            float units = Clear(x, y, dx, dy, metres * (float)Coords.UnitsPerMeter, built, out whole);
            clear = whole ? metres : Math.Min(units * (float)Coords.MetersPerUnit, metres);
            return whole;
        }
    }
}
