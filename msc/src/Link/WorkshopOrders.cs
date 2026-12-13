using System;
using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // MSC's side of the Workshop menu (Workshop, Skyrim -> MSC; WorkshopDone back): which entries MSC
    // refuses and why, the needs Fill needs empties and the lines Skyrim shows. The entry list itself is
    // protocol/cpp/workshop_menu.h; Game/PlayerLink does the work. Unity-free, so the tests cover it.
    public static class WorkshopOrders
    {
        public const int Size = 16;

        // Fill needs: MSC's needs globals (docs/FSM_MAP.md), each set to its good end. Drunkenness isn't
        // a need: it stays.
        public static readonly string[] NeedGlobals =
        {
            "PlayerThirst", "PlayerHunger", "PlayerStress", "PlayerUrine", "PlayerFatigue", "PlayerDirtiness",
        };
        public const float NeedGood = 0f;

        public const string NotPlayingLine = "Only with My Summer Car's Kumpo.";
        public const string DrivingLine = "Not while you're in a vehicle.";
        public const string BuildingLine = "The Satsuma is still being built.";
        public const string HoldingLine = "Put down what Kumpo carries first.";
        // A Workshop for an island generation MSC no longer has (PlayerLink.OnWorkshop).
        public const string StaleLine = "Try again in a moment.";
        public const string NeedsLine = "Kumpo is fed, watered, rested, relieved, calm and clean.";
        public const string BuildLine = "Building the Satsuma: every part goes on.";
        public const string ReadyLine = "Getting the Satsuma ready to drive.";
        public const string TyresLine = "Every tyre is as good as new.";
        // A bay tool spawned: something stands where it would go, or it's in Kumpo's hand or in use.
        public const string NoRoomLine = "No room for it there: turn to open floor.";
        public const string ToolLeftLine = "Left where it is: it's carried or in use.";
        public const string NotMadeLine = "Couldn't make a new one. My Summer Car's own comes back when it loads its save.";
        // Any other entry that came to nothing without a line of its own (a spawner that made nothing, say).
        public const string FailedLine = "That didn't work: try again in a moment.";

        public static bool Decode(byte[] payload, int size, out uint generation, out uint action)
        {
            generation = 0;
            action = 0;
            if (payload == null || size < Size || size > payload.Length) return false;
            generation = BitConverter.ToUInt32(payload, 0);
            action = BitConverter.ToUInt32(payload, 4);
            return true;
        }

        public static byte[] Encode(uint generation, uint action)
        {
            var bytes = new byte[Size];
            Array.Copy(BitConverter.GetBytes(generation), 0, bytes, 0, 4);
            Array.Copy(BitConverter.GetBytes(action), 0, bytes, 4, 4);
            return bytes;
        }

        public static bool Known(uint action) =>
            (action >= Wire.WorkshopCallVan && action <= Wire.WorkshopRepairSatsuma) || action == Wire.WorkshopFixTyres || CarStuff.IsSpawn(action);

        public static bool Calls(uint action) => action >= Wire.WorkshopCallVan && action <= Wire.WorkshopCallSatsuma;

        public static bool Builds(uint action) => action == Wire.WorkshopBuildSatsuma || action == Wire.WorkshopReadySatsuma;

        public static bool Repairs(uint action) => action == Wire.WorkshopRepairSatsuma;

        // The line MSC refuses an entry with, or null when it does it. playing: MSC has Kumpo on the
        // island. driving: he sits in a vehicle. building: a Satsuma build is running (two would take
        // the hand and the parts from each other). holding: something is in MSC's hand (a build fits each
        // part through the hand, which would carry it along or take it for the part). A repair is refused while
        // he drives and while a build runs (it would repair parts the build is still fitting); PlayerLink
        // refuses it with no Satsuma or with the car moving (SatsumaRepairPlan).
        public static string Refusal(uint action, bool playing, bool driving, bool building, bool holding = false)
        {
            if (!Known(action)) return "";
            if (!playing) return NotPlayingLine;
            if ((Calls(action) || Builds(action) || Repairs(action) || CarStuff.IsSpawn(action) || action == Wire.WorkshopFixTyres) && driving) return DrivingLine;
            if ((Builds(action) || Repairs(action)) && building) return BuildingLine;
            if (Builds(action) && holding) return HoldingLine;
            return null;
        }

        // The line shown once it is done or started; null for the calls (the vehicle comes, or the fuel
        // rules say why not) and the repair (its line says what it repaired, SatsumaRepairPlan.HudLine).
        public static string DoneLine(uint action)
        {
            if (action == Wire.WorkshopFillNeeds) return NeedsLine;
            if (action == Wire.WorkshopBuildSatsuma) return BuildLine;
            if (action == Wire.WorkshopReadySatsuma) return ReadyLine;
            if (action == Wire.WorkshopFixTyres) return TyresLine;
            if (CarStuff.IsSpawn(action))
            {
                var item = CarStuff.For(action);
                return item.Tool != null ? $"The {item.Name} is in front of Kumpo." : $"Made in front of Kumpo: {item.Name}.";
            }
            return null;
        }

        public static string Name(uint action)
        {
            switch (action)
            {
                case Wire.WorkshopCallVan: return "call the van";
                case Wire.WorkshopCallMoped: return "call the moped";
                case Wire.WorkshopCallKekmet: return "call the Kekmet";
                case Wire.WorkshopCallGifu: return "call the Gifu";
                case Wire.WorkshopCallSatsuma: return "call the Satsuma";
                case Wire.WorkshopFillNeeds: return "fill needs";
                case Wire.WorkshopBuildSatsuma: return "build the Satsuma";
                case Wire.WorkshopReadySatsuma: return "get the Satsuma ready";
                case Wire.WorkshopRepairSatsuma: return "repair the Satsuma";
                case Wire.WorkshopFixTyres: return "fix the tyres";
                default: return CarStuff.IsSpawn(action) ? $"spawn {CarStuff.For(action).Name}" : $"unknown ({action})";
            }
        }

        public static WorkshopDone Done(uint generation, uint action, bool ok) => new WorkshopDone
        {
            generation = generation,
            action = action,
            result = ok ? Wire.WorkshopDoneOk : Wire.WorkshopDoneRefused,
        };
    }
}
