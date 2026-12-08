#include "parts/ToolTable.h"

namespace PerkeleRim::ToolTable
{
    namespace
    {
        Tools::Table table;
    }

    void OnMessage(const std::uint8_t* a_data, std::uint32_t a_size)
    {
        const auto tool = Tools::Decode(a_data, a_size);
        if (!tool) {
            SKSE::log::warn("tools: bad ToolState ({} bytes)", a_size);
            return;
        }
        if (table.Apply(*tool)) {
            SKSE::log::info("tools: the {} {}{}{}{}{}{}, lift {:.3f}", Tools::Name(tool->tool), tool->Placed() ? "on the island" : "elsewhere",
                tool->Raised() ? ", raised" : "", tool->Held() ? ", in MSC's hand" : "", tool->AtLoad() ? ", its hook at the block" : "",
                tool->Hooked() ? ", the block on its hook" : "", tool->HookBolted() ? ", hook bolted" : "", tool->lift);
        }
    }

    void Clear()
    {
        table.Clear();
    }

    const Tools::Table& Get()
    {
        return table;
    }
}
