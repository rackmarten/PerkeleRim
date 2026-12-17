using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // Calling the Satsuma (the Workshop menu's call, VehicleLink.Summon like the other vehicles): it is set down in front of Kumpo on
    // its wheels with its parts on, however it lay (on its side in the garage pit, as after a playtest's load). Refused
    // while a build or a load's refit runs (they hold its parts in MSC's hand), while the floor jack's raised pad is
    // under it, while the engine hoist works over it, and while something else holds its body still (a stand); Kumpo
    // is told why on the fuel line. Seated in it (refused here too) the call never gets this far: WorkshopOrders
    // refuses every call while Kumpo drives. Where it goes (VehicleLink.SummonClear): the first of Spots around Kumpo with flat ground under
    // its whole footprint and nothing in its way, its lowest point a few centimetres over the ground so the drop doesn't
    // shake a half-built car's parts off; with none, NoRoom. Unity-free, so the tests cover the rules and the order.
    public static class SatsumaCall
    {
        public enum Refusal { None, Seated, Building, Jack, Hoist, Stand, NoRoom }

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
                case Refusal.NoRoom: return "No room for the Satsuma here: move to open ground";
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

        // Where it may be set down around Kumpo (x right, z ahead, meters; it faces the way he does): rings at these
        // distances, each ahead first, then the front diagonals, the sides, the back diagonals and behind. The nearest ring
        // keeps its whole footprint (VehicleLink.ParkHalfSize, 1 by 2.3 m) at least KeepOff from him.
        public static readonly float[] Rings = { 5f, 8f, 11f };
        public const float KeepOff = 2f;

        public static List<Vec3> Spots()
        {
            var list = new List<Vec3>();
            var turns = new[] { 0, 1, 7, 2, 6, 3, 5, 4 };  // eighths of a turn, clockwise from ahead
            foreach (var r in Rings)
                foreach (var t in turns)
                {
                    double a = t * Math.PI / 4.0;
                    list.Add(new Vec3((float)Math.Round(Math.Sin(a) * r, 3), 0f, (float)Math.Round(Math.Cos(a) * r, 3)));
                }
            return list;
        }

        // How near (meters) the footprint of a car centred at (x, z), facing ahead, comes to the point (0, 0).
        public static float Gap(float x, float z, float halfWidth, float halfLength)
        {
            float dx = Math.Max(0f, Math.Abs(x) - halfWidth), dz = Math.Max(0f, Math.Abs(z) - halfLength);
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        // The lowest drawn point goes this far (meters) above the highest ground under it.
        public const float Drop = 0.05f;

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
