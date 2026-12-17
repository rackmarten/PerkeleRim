using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // Whether a vehicle on the island is held still (kinematic) for want of ground under it: the island's chunks
    // under it dropped behind the player, or not streamed in yet. Ground under its middle alone was not enough. The
    // Satsuma stands over the bay's pit 1.5 m from a chunk border: driven back from afar, the chunk on the far side of
    // that border came first, and its floor reaches over the border (Skyrim gives each static triangle to the chunk its
    // middle is in), so the car's middle found ground there while the floor under its own side came 6 s later. It was
    // let go on half a floor, tipped into the pit and lay on its roof. It now waits until every chunk within Margin of
    // its footprint is there. Unity-free, so the tests cover it.
    public static class IslandHold
    {
        // Meters beyond the vehicle's footprint whose chunks it waits for: a floor triangle of the chunk next door can
        // reach this far over the border (the garage's floor tiles, a road piece).
        public const float Margin = 4f;

        // middleGround: an island surface under its middle; chunksThere: the island has every chunk around it
        // (Around). A vehicle the player drives goes by its middle alone: the chunks come around the player, and held,
        // the player in it would stop dead.
        public static bool Hold(bool driven, bool middleGround, bool chunksThere) =>
            !middleGround || (!driven && !chunksThere);

        // Whether the island has every chunk around a vehicle at Skyrim x, y (Around) in the space whose interior cell is
        // cell (0 outdoors). Always in an interior: there a chunk with none of the cell's triangles in it is never sent,
        // and the vehicle would wait for ever.
        public static bool AllThere(uint cell, float x, float y, float halfX, float halfZ, Func<int, int, bool> hasChunk)
        {
            if (cell != 0) return true;
            foreach (var c in Around(x, y, halfX, halfZ))
                if (!hasChunk(c.Key, c.Value)) return false;
            return true;
        }

        // The chunks (CollisionChunk.ChunkIndex) a vehicle at Skyrim x, y waits for: every one within the circle
        // around its footprint (halfX by halfZ meters each side of its origin) grown by Margin. The square around that
        // circle is smaller than a chunk, so its four corners land in every chunk it touches.
        public static List<KeyValuePair<int, int>> Around(float x, float y, float halfX, float halfZ)
        {
            float r = (float)((Math.Sqrt(halfX * halfX + halfZ * halfZ) + Margin) * Coords.UnitsPerMeter);
            var chunks = new List<KeyValuePair<int, int>>(4);
            for (int i = 0; i < 4; i++)
            {
                var c = new KeyValuePair<int, int>(CollisionChunk.ChunkIndex(x + ((i & 1) != 0 ? r : -r)),
                    CollisionChunk.ChunkIndex(y + ((i & 2) != 0 ? r : -r)));
                if (!chunks.Contains(c)) chunks.Add(c);
            }
            return chunks;
        }
    }
}
