namespace PerkeleRim
{
    // Whether a vehicle on the island is held still (kinematic) for want of ground under it: the island's chunks
    // under it dropped behind the player, or not streamed in yet. Ground under its middle alone was not enough. The
    // Satsuma stands over the bay's pit across a chunk border: driven back from afar, the chunk with its middle came
    // 6 s before the one with the floor under its other side, the car was let go on half a floor, tipped into the pit
    // and lay on its roof. It waits until the chunks under its middle and under each of its wheels are all there.
    // Unity-free, so the tests cover it.
    public static class GroundWait
    {
        // middleGround: an island surface under its middle; chunksThere: the island has the chunk under its middle
        // and under each wheel. A vehicle the player drives goes by its middle alone: the chunks come around the
        // player, and held, the player in it would stop dead.
        public static bool Hold(bool driven, bool middleGround, bool chunksThere) =>
            !middleGround || (!driven && !chunksThere);
    }
}
