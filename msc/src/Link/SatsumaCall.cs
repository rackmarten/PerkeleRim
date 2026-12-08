namespace PerkeleRim
{
    // Calling the Satsuma (\ on foot, VehicleLink.Summon like the other vehicles): it is set down in front of Kumpo on
    // its wheels with its parts on, however it lay (on its side in the garage pit, as after a playtest's load). Refused
    // while a build or a load's refit runs (they hold its parts in MSC's hand), while the floor jack's raised pad is
    // under it, while the engine hoist works over it, and while something else holds its body still (a stand); Kumpo
    // is told why on the fuel line. Seated in it (refused here too) the key never gets this far: the call keys are
    // read on foot only. Unity-free, so the tests cover the rules.
    public static class SatsumaCall
    {
        public enum Refusal { None, Seated, Building, Jack, Hoist, Stand }

        // The first rule that refuses the call, in the order the player would fix them.
        public static Refusal Check(bool seated, bool building, bool onJack, bool underHoist, bool onStand)
        {
            if (seated) return Refusal.Seated;
            if (building) return Refusal.Building;
            if (onJack) return Refusal.Jack;
            if (underHoist) return Refusal.Hoist;
            if (onStand) return Refusal.Stand;
            return Refusal.None;
        }

        // What Kumpo is told (the fuel line's flash), null when it comes.
        public static string Line(Refusal r)
        {
            switch (r)
            {
                case Refusal.Seated: return "Get out of the Satsuma to call it";
                case Refusal.Building: return "The Satsuma is being worked on";
                case Refusal.Jack: return "Let the Satsuma down off the jack first";
                case Refusal.Hoist: return "Move the engine hoist away from the Satsuma first";
                case Refusal.Stand: return "The Satsuma is held in place";
                default: return null;
            }
        }

        // The jack's pad (or the hoist's hook) counts as at the car within this much past its footprint (meters).
        public const float Margin = 0.3f;
        // ...and from this far below the car's origin (the pad under its floor) to this far above (the hook in its engine bay).
        public const float Below = 1f, Above = 1.5f;
        // The jack's pad raised more than this (m, its lift's local height; MSC tags it raised above 0.01) lifts what is on it,
        // the garage's rule for a raised jack too (GarageMover).
        public const float JackRaised = Protocol.Wire.ToolLiftMoved;

        // Within this many meters of Kumpo the call is an unstick: it comes dry too, for nothing. Further off a dry Satsuma
        // goes by the fuel rules (towed to a pump for gold, or not at all), as the other vehicles do.
        public const float UnstickReach = 50f;

        public static bool Unstick(float distance) => distance <= UnstickReach;

        // Whether a point, in the car's own frame (x across, y up, z along), is under or over it: within its half width
        // and half length (ParkHalfSize) plus Margin, and between Below and Above its origin.
        public static bool AtCar(float localX, float localY, float localZ, float halfWidth, float halfLength) =>
            System.Math.Abs(localX) <= halfWidth + Margin && System.Math.Abs(localZ) <= halfLength + Margin &&
            localY >= -Below && localY <= Above;

        // The floor jack lifts the car: its pad raised and under it.
        public static bool OnJack(float lift, bool atCar) => lift > JackRaised && atCar;

        // The engine hoist works on the car: its hook over it with the block on the hook, the hook at the block or its
        // bolts in. A hoist parked beside the car, or with an empty hook over it, doesn't stop the call.
        public static bool UnderHoist(bool atCar, bool hooked, bool atLoad, bool hookBolted) => atCar && (hooked || atLoad || hookBolted);
    }
}
