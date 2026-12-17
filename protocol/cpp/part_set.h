// The parts attached to a vehicle built from parts (the Satsuma, PartSet): what Skyrim has to change
// of its drawing when a new PartSet comes in. Skyrim keeps one node per attached part, built from
// that part's own model; a part that went on is built, one that came off goes back, one whose
// look changed (another model) is built anew, and every other part stays as it is, so a part going
// on redraws only that part. A part with model 0 (not read yet) has nothing to draw. A part's moving
// pieces (v60: its bolts, a seat's back; AttachedPart.parent) are entries like parts, so a bolt turned
// only moves its node, and the bolt MSC's wrench is on swaps to its lit model and back like a look.
// Header-only and free of Skyrim types, so the protocol tests cover it.

#pragma once

#include <cctype>
#include <cmath>
#include <cstdint>
#include <string>
#include <string_view>
#include <unordered_map>
#include <unordered_set>
#include <vector>

#include "../perkelerim_protocol.h"

namespace PerkeleRim::PartSets
{
    // What Skyrim has built of a vehicle's parts: part id -> the model its node was built from.
    using Built = std::unordered_map<std::uint32_t, std::uint32_t>;

    struct Changes
    {
        std::vector<std::uint32_t> gone;   // built parts to take down: no longer in the set, or nothing to draw now
        std::vector<std::uint32_t> build;  // indexes into PartSet.parts of parts to build: new, or another model than built
    };

    // Whether a_set is the parts of a_vehicle on the island a_generation is for.
    inline bool For(const Protocol::PartSet& a_set, std::uint32_t a_vehicle, std::uint32_t a_generation)
    {
        return a_set.vehicle == a_vehicle && a_set.generation == a_generation;
    }

    // Whether an entry is one of a part's moving pieces (a bolt, a seat's back), not a part.
    inline bool IsPiece(const Protocol::AttachedPart& a_part)
    {
        return a_part.parent != 0;
    }

    // Whether two entries put a node in the same place and show it the same: a node posed
    // already needn't be posed (and updated) again. Hundreds of bolts sit still most frames.
    inline bool SamePose(const Protocol::AttachedPart& a_a, const Protocol::AttachedPart& a_b)
    {
        for (int i = 0; i < 4; i++) {
            if (a_a.rotation[i] != a_b.rotation[i]) {
                return false;
            }
        }
        for (int i = 0; i < 3; i++) {
            if (a_a.translation[i] != a_b.translation[i]) {
                return false;
            }
        }
        return (a_a.flags & Protocol::kPartVisible) == (a_b.flags & Protocol::kPartVisible);
    }

    // How far a pose moved from another: its origin (Skyrim units) and its turn (degrees), for
    // the test kit's probe of a part's pieces.
    struct Moved
    {
        float units = 0.0f;
        float degrees = 0.0f;
    };
    inline Moved Between(const Protocol::AttachedPart& a_from, const Protocol::AttachedPart& a_to)
    {
        Moved moved;
        float d2 = 0.0f;
        for (int i = 0; i < 3; i++) {
            const float d = a_to.translation[i] - a_from.translation[i];
            d2 += d * d;
        }
        moved.units = std::sqrt(d2);
        float dot = 0.0f;
        for (int i = 0; i < 4; i++) {
            dot += a_from.rotation[i] * a_to.rotation[i];
        }
        dot = std::fabs(dot);
        moved.degrees = dot >= 1.0f ? 0.0f : 2.0f * std::acos(dot) * 57.29578f;
        return moved;
    }

    // Whether a mesh is one of a bolt's, by MSC's name for it (bolt1, a wheel's nut): for counting the bolts Skyrim draws.
    // A mesh's name is its path below the model's root, "#n" after it for each submesh past the first: only the object's
    // own name counts, and a bolt counts once.
    inline bool IsBoltMesh(std::string_view a_name)
    {
        if (a_name.find('#') != std::string_view::npos) {
            return false;
        }
        if (const auto slash = a_name.rfind('/'); slash != std::string_view::npos) {
            a_name.remove_prefix(slash + 1);
        }
        std::string lower(a_name);
        for (auto& c : lower) {
            c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
        }
        return lower.find("bolt") != std::string::npos || lower.find("nut") != std::string::npos;
    }

    // How many bolt meshes Skyrim draws for one of the car's parts: in its own entry and its pieces' (a_set), and in any
    // item drawn within a_radius units of a_at, the part's origin (a part carried and then hung on the car, left an item,
    // drew its bolts a second time, stuck where they sat on the loose part). a_boltMeshes(model): how many of a model's
    // meshes are a bolt's (IsBoltMesh). One per bolt is right: more is a bolt drawn twice. MSC's highlight over the bolt
    // its wrench is on counts too while it is an item (the moment before that bolt's own lit look is in Skyrim).
    template <class BoltMeshes>
    std::uint32_t DrawnBolts(const Protocol::PartSet& a_set, std::uint32_t a_part, const Protocol::ItemState& a_items, const float (&a_at)[3],
        float a_radius, BoltMeshes&& a_boltMeshes)
    {
        std::uint32_t bolts = 0;
        if (a_part != 0) {
            const std::uint32_t count = a_set.count < Protocol::kPartSetCapacity ? a_set.count : Protocol::kPartSetCapacity;
            for (std::uint32_t i = 0; i < count; i++) {
                const auto& entry = a_set.parts[i];
                if ((entry.part == a_part || entry.parent == a_part) && entry.model != 0 && (entry.flags & Protocol::kPartVisible) != 0) {
                    bolts += a_boltMeshes(entry.model);
                }
            }
        }
        const std::uint32_t items = a_items.count < Protocol::kItemCapacity ? a_items.count : Protocol::kItemCapacity;
        for (std::uint32_t i = 0; i < items; i++) {
            const auto& item = a_items.items[i];
            if (item.model == 0 || (item.flags & Protocol::kItemVisible) == 0 || (item.flags & Protocol::kItemForm) != 0) {
                continue;
            }
            float d2 = 0.0f;
            for (int k = 0; k < 3; k++) {
                const float d = item.position[k] - a_at[k];
                d2 += d * d;
            }
            if (d2 <= a_radius * a_radius) {
                bolts += a_boltMeshes(item.model);
            }
        }
        return bolts;
    }

    // What changed from a_built to a_set. A part named twice counts once (its first entry).
    inline Changes Diff(const Built& a_built, const Protocol::PartSet& a_set)
    {
        Changes                           changes;
        std::unordered_set<std::uint32_t> drawn;
        const std::uint32_t count = a_set.count < Protocol::kPartSetCapacity ? a_set.count : Protocol::kPartSetCapacity;
        for (std::uint32_t i = 0; i < count; i++) {
            const auto& part = a_set.parts[i];
            if (part.part == 0 || part.model == 0 || !drawn.insert(part.part).second) {
                continue;
            }
            const auto it = a_built.find(part.part);
            if (it == a_built.end() || it->second != part.model) {
                changes.build.push_back(i);
            }
        }
        for (const auto& [part, model] : a_built) {
            if (!drawn.contains(part)) {
                changes.gone.push_back(part);
            }
        }
        return changes;
    }
}
