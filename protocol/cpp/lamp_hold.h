// When the vehicles' lamp lights may be in Skyrim's scene. A light added to the scene takes the rooms and portals of
// the cell it shines in (interiors have them), and Skyrim's culling jobs keep using them for as long as the light is
// in the scene. Left on across a cell change, the lamps kept the old cell's rooms into the first frames of the new
// one, before the vehicle view saw the player had moved: a crash on a culling job after an interior's rooms were
// freed. So the lamps go out as a load screen opens, while the old cell is still there, and stay out until the load
// screen has closed with the player in a cell (a lamp added then takes that cell's rooms), or until the vehicles are
// drawn for a new anchor. Header-only and free of Skyrim types, so the protocol tests cover it.

#pragma once

#include <cstdint>

namespace PerkeleRim::LampHold
{
    class Hold
    {
    public:
        // A load screen opened while the vehicles are drawn for anchor a_generation. Returns true when the lamps have
        // to go out now (they weren't held already).
        bool Start(std::uint32_t a_generation)
        {
            const bool fresh = !held_;
            held_ = true;
            generation_ = a_generation;
            return fresh;
        }

        // Once a frame before the lamps are set. a_loading: a load screen is open; a_inCell: the player has a cell.
        // Returns whether they stay out.
        bool Held(std::uint32_t a_generation, bool a_loading, bool a_inCell)
        {
            if (held_ && (a_generation != generation_ || (!a_loading && a_inCell))) {
                held_ = false;
            }
            return held_;
        }

        // MSC gave the player back (the vehicles hidden, their lamps out): nothing to wait for.
        void Reset() { held_ = false; }

        bool Active() const { return held_; }

    private:
        bool          held_ = false;
        std::uint32_t generation_ = 0;
    };
}
