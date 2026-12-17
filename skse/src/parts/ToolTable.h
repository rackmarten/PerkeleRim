#pragma once

#include "tools.h"

// MSC's floor jack and engine hoist as MSC last reported them (ToolState, v61; rules in protocol/cpp/tools.h): where
// they stand, how high they lift, what hangs on the hoist's hook, for the probe (pr.tool) and the camera target
// (pr.tool:jack, pr.tool:hoist). Main thread only.
namespace PerkeleRim::ToolTable
{
    // MSC's ToolState message (PlayerSync reads MSC's messages only while MSC has the player).
    void OnMessage(const std::uint8_t* a_data, std::uint32_t a_size);

    // Forgets both: at each handover, when MSC sends them again from scratch.
    void Clear();

    const Tools::Table& Get();
}
