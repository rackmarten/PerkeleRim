// The ToolState message (MSC -> Skyrim, v61): MSC's floor jack and engine hoist as MSC has them, where they stand,
// how high they lift and what hangs on the hoist's hook. Header-only, mirrored by msc/src/Link/ToolReport.cs; the
// protocol tests cover both. Skyrim keeps the latest state per tool (Table) for the probe (pr.tool) and the camera
// target (pr.tool:jack, pr.tool:hoist).

#pragma once

#include <cstdint>
#include <cstring>
#include <optional>
#include <string_view>
#include <vector>

#include "../perkelerim_protocol.h"

namespace PerkeleRim::Tools
{
    struct Tool
    {
        std::uint32_t tool = 0;        // kToolJack, kToolHoist
        std::uint32_t flags = 0;       // kTool*
        std::uint32_t generation = 0;  // anchor the position is for
        float         position[3]{};   // the tool's root, Skyrim world units, with kToolPlaced
        float         point[3]{};      // the jack's lift pad, the hoist's hook
        float         heading = 0.0f;  // radians, Skyrim's
        float         lift = 0.0f;     // the jack's lift (m), the hoist's arm angle (degrees)
        float         tightness = 0.0f;
        float         tightnessFull = 0.0f;

        bool Placed() const { return (flags & Protocol::kToolPlaced) != 0; }
        bool Raised() const { return (flags & Protocol::kToolRaised) != 0; }
        bool AtLoad() const { return (flags & Protocol::kToolAtLoad) != 0; }
        bool Hooked() const { return (flags & Protocol::kToolHooked) != 0; }
        bool HookBolted() const { return (flags & Protocol::kToolHookBolted) != 0; }
        bool Held() const { return (flags & Protocol::kToolHeld) != 0; }
    };

    inline std::vector<std::uint8_t> Encode(const Tool& a_tool)
    {
        Protocol::ToolState m{};
        m.tool = a_tool.tool;
        m.flags = a_tool.flags;
        m.generation = a_tool.generation;
        std::memcpy(m.position, a_tool.position, sizeof(m.position));
        std::memcpy(m.point, a_tool.point, sizeof(m.point));
        m.heading = a_tool.heading;
        m.lift = a_tool.lift;
        m.tightness = a_tool.tightness;
        m.tightnessFull = a_tool.tightnessFull;
        std::vector<std::uint8_t> payload(sizeof(m));
        std::memcpy(payload.data(), &m, sizeof(m));
        return payload;
    }

    // The tool in a payload, nothing when it's malformed (short, or a tool this side doesn't know).
    inline std::optional<Tool> Decode(const std::uint8_t* a_payload, std::uint32_t a_size)
    {
        Protocol::ToolState m{};
        if (!a_payload || a_size < sizeof(m)) {
            return std::nullopt;
        }
        std::memcpy(&m, a_payload, sizeof(m));
        if (m.tool != Protocol::kToolJack && m.tool != Protocol::kToolHoist) {
            return std::nullopt;
        }
        Tool t;
        t.tool = m.tool;
        t.flags = m.flags;
        t.generation = m.generation;
        std::memcpy(t.position, m.position, sizeof(t.position));
        std::memcpy(t.point, m.point, sizeof(t.point));
        t.heading = m.heading;
        t.lift = m.lift;
        t.tightness = m.tightness;
        t.tightnessFull = m.tightnessFull;
        return t;
    }

    // "jack" or "hoist" (any case, "floor jack", "engine hoist" and "motor hoist" too) to its kTool*, 0 when neither.
    inline std::uint32_t Named(std::string_view a_name)
    {
        auto has = [&](std::string_view a_word) {
            if (a_name.size() < a_word.size()) {
                return false;
            }
            for (std::size_t i = 0; i + a_word.size() <= a_name.size(); i++) {
                bool same = true;
                for (std::size_t j = 0; j < a_word.size() && same; j++) {
                    char c = a_name[i + j];
                    if (c >= 'A' && c <= 'Z') {
                        c = static_cast<char>(c - 'A' + 'a');
                    }
                    same = c == a_word[j];
                }
                if (same) {
                    return true;
                }
            }
            return false;
        };
        if (has("jack")) {
            return Protocol::kToolJack;
        }
        if (has("hoist")) {
            return Protocol::kToolHoist;
        }
        return 0;
    }

    inline const char* Name(std::uint32_t a_tool)
    {
        return a_tool == Protocol::kToolJack ? "jack" : a_tool == Protocol::kToolHoist ? "hoist" : "?";
    }

    // The latest state of each tool MSC reported.
    class Table
    {
    public:
        // Takes a tool's new state. True when one of its flags changed (or it's new): news for the log.
        bool Apply(const Tool& a_tool)
        {
            auto&      slot = a_tool.tool == Protocol::kToolJack ? _jack : _hoist;
            const bool changed = !slot || slot->flags != a_tool.flags;
            slot = a_tool;
            return changed;
        }

        const Tool* Find(std::uint32_t a_tool) const
        {
            const auto& slot = a_tool == Protocol::kToolJack ? _jack : _hoist;
            return a_tool != 0 && slot ? &*slot : nullptr;
        }

        void Clear()
        {
            _jack.reset();
            _hoist.reset();
        }

    private:
        std::optional<Tool> _jack, _hoist;
    };
}
