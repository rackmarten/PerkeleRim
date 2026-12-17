namespace PerkeleRim
{
    // One of MSC's FSM states that waits for a mouse button to be let go (the Satsuma's key held to crank, a door
    // swung open while the button is down): decides when the button was let go and the state missed it. The release
    // is a single frame's edge, and a state that misses it waits for good: the Satsuma's key cranked on and its
    // IGNITION prompt stayed up whatever the player looked at. Only a state entered with the button down counts (one
    // entered without it may be waiting for a whole click); after ReleasedFrames frames without the button while it is
    // still there, it gets the event its release would have sent. A release it sees leaves the state long before.
    // Unity-free.
    public sealed class MissedRelease
    {
        public const int ReleasedFrames = 3;

        bool inState, heldAtEntry;
        int released;

        // Once a frame. a_inState: the FSM is in the waiting state; a_held: the button is down. True once when the
        // release was missed: send the state its event.
        public bool Step(bool a_inState, bool a_held)
        {
            if (!a_inState)
            {
                inState = false;
                return false;
            }
            if (!inState)
            {
                inState = true;
                heldAtEntry = a_held;
                released = 0;
            }
            if (!heldAtEntry) return false;
            if (a_held)
            {
                released = 0;
                return false;
            }
            if (++released < ReleasedFrames) return false;
            heldAtEntry = false;  // sent once; the state goes or waits for a new press
            return true;
        }
    }
}
