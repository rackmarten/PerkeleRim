namespace PerkeleRim
{
    // How far from Kumpo's feet MSC's physics items are picked up for Skyrim to draw (Game/ItemLink). The Satsuma bay's
    // loose parts and tools lie in a hall 22 m long and 16 m wide: Kumpo standing at its door, or in the van by the
    // ramp, had the far shelves more than the usual 15 m away, so after a load only the near shelves had their parts and
    // the rest stood empty until he walked up to them. The bay's own pieces are picked up from as far as they are let go
    // (the island's reach), so every shelf in the hall is stocked wherever he stands in it. Unity-free, so the tests cover it.
    public static class ItemReach
    {
        public const float Near = 15f;  // meters from Kumpo's feet: any item
        public const float Bay = 50f;   // a bay part or tool: also what ItemLink lets any item go at (KeepRadius)

        public static float Radius(bool bayPiece) => bayPiece ? Bay : Near;

        // The order ItemLink sends items in: when ItemState's entries run out, the last ones don't get in. Everything
        // within the usual reach first, closest first (what is in Kumpo's hands, a beer case or a bottle by him), then
        // the bay's parts and tools farther away, then any other item farther away: a far shelf mustn't stay empty
        // for the sake of an item that only lingers until it is let go.
        public static int Compare(bool bayA, float squaredDistanceA, bool bayB, float squaredDistanceB)
        {
            int byTier = Tier(bayA, squaredDistanceA).CompareTo(Tier(bayB, squaredDistanceB));
            return byTier != 0 ? byTier : squaredDistanceA.CompareTo(squaredDistanceB);
        }

        static int Tier(bool bay, float squaredDistance) => Reaches(false, squaredDistance) ? 0 : bay ? 1 : 2;

        // Whether a new item squaredDistance (square meters) from Kumpo's feet is picked up.
        public static bool Reaches(bool bayPiece, float squaredDistance)
        {
            float r = Radius(bayPiece);
            return squaredDistance <= r * r;
        }
    }
}
