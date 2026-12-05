namespace PerkeleRim
{
    // When the garage's keeper (Game/GarageMover, Keep) lets a part or a bay tool it holds still in the air fall again.
    // The island is only Skyrim's ground around Kumpo, so a part far from him waits held at its pose until its ground
    // arrives. Over the garage's raised floor the first ground under it can be the wrong surface: the terrain far below
    // the floor, or the floor under a shelf, comes in a chunk before the one with the floor tile or the shelf's board.
    // There it waits for the surface it lay on, and takes any other only once ground has been under it for Wait
    // seconds. Counted from when ground first showed up, not from when it was held: a part held for minutes while
    // Kumpo drove away and back let go on the first ground that came (the spanner set under the floor, the shelves'
    // parts on the floor in a playtest). Unity-free, so the tests cover it.
    public static class HeldGround
    {
        public const float Wait = 20f;

        // ground: the island has a surface under it; overHall: it is over the garage's raised floor or its ramps;
        // restsOn: that surface is just under it, the one it lay on; groundFor: seconds since ground first showed up
        // under it while it was held at this pose.
        public static bool LetGo(bool ground, bool overHall, bool restsOn, float groundFor) =>
            ground && (!overHall || restsOn || groundFor >= Wait);
    }
}
