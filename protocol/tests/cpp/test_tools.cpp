// The ToolState message (v61): MSC's floor jack and engine hoist as Skyrim gets them.

#include <ostream>
#include <doctest/doctest.h>

#include "../../cpp/tools.h"

using namespace PerkeleRim;

namespace
{
    Tools::Tool Hoist()
    {
        Tools::Tool t;
        t.tool = Protocol::kToolHoist;
        t.flags = Protocol::kToolPlaced | Protocol::kToolHooked;
        t.generation = 3;
        t.position[0] = 14727.5f;
        t.position[1] = -14242.75f;
        t.position[2] = -4774.25f;
        t.point[2] = -4700.0f;
        t.heading = 0.55f;
        t.lift = 352.5f;
        t.tightness = 12.0f;
        t.tightnessFull = 10.0f;
        return t;
    }
}

TEST_CASE("a tool's state survives the wire")
{
    const auto payload = Tools::Encode(Hoist());
    CHECK(payload.size() == sizeof(Protocol::ToolState));
    const auto t = Tools::Decode(payload.data(), static_cast<std::uint32_t>(payload.size()));
    REQUIRE(t.has_value());
    CHECK(t->tool == Protocol::kToolHoist);
    CHECK(t->Placed());
    CHECK(t->Hooked());
    CHECK_FALSE(t->HookBolted());
    CHECK_FALSE(t->Raised());
    CHECK_FALSE(t->Held());
    CHECK(t->generation == 3);

    auto held = Hoist();
    held.flags |= Protocol::kToolHeld;
    const auto heldPayload = Tools::Encode(held);
    const auto h = Tools::Decode(heldPayload.data(), static_cast<std::uint32_t>(heldPayload.size()));
    REQUIRE(h.has_value());
    CHECK(h->Held());
    CHECK(h->Hooked());
    CHECK(t->position[1] == doctest::Approx(-14242.75f));
    CHECK(t->point[2] == doctest::Approx(-4700.0f));
    CHECK(t->heading == doctest::Approx(0.55f));
    CHECK(t->lift == doctest::Approx(352.5f));
    CHECK(t->tightness == doctest::Approx(12.0f));
    CHECK(t->tightnessFull == doctest::Approx(10.0f));
}

TEST_CASE("malformed tool states are refused")
{
    auto payload = Tools::Encode(Hoist());
    CHECK_FALSE(Tools::Decode(payload.data(), static_cast<std::uint32_t>(payload.size()) - 1).has_value());
    CHECK_FALSE(Tools::Decode(nullptr, 52).has_value());
    auto unknown = Hoist();
    unknown.tool = 3;
    payload = Tools::Encode(unknown);
    CHECK_FALSE(Tools::Decode(payload.data(), static_cast<std::uint32_t>(payload.size())).has_value());
}

TEST_CASE("tools are found by any of their names")
{
    CHECK(Tools::Named("jack") == Protocol::kToolJack);
    CHECK(Tools::Named("Floor Jack") == Protocol::kToolJack);
    CHECK(Tools::Named("hoist") == Protocol::kToolHoist);
    CHECK(Tools::Named("engine HOIST") == Protocol::kToolHoist);
    CHECK(Tools::Named("motor hoist(itemx)") == Protocol::kToolHoist);
    CHECK(Tools::Named("spanner") == 0);
    CHECK(Tools::Named("") == 0);
    CHECK(std::string_view(Tools::Name(Protocol::kToolJack)) == "jack");
}

TEST_CASE("the table keeps each tool's latest state and tells a flag change")
{
    Tools::Table table;
    CHECK(table.Find(Protocol::kToolJack) == nullptr);
    CHECK(table.Find(0) == nullptr);
    auto jack = Hoist();
    jack.tool = Protocol::kToolJack;
    jack.flags = Protocol::kToolPlaced;
    jack.lift = 0.0f;
    CHECK(table.Apply(jack));
    jack.lift = 0.15f;
    CHECK_FALSE(table.Apply(jack));  // only the lift moved
    REQUIRE(table.Find(Protocol::kToolJack) != nullptr);
    CHECK(table.Find(Protocol::kToolJack)->lift == doctest::Approx(0.15f));
    jack.flags |= Protocol::kToolRaised;
    CHECK(table.Apply(jack));
    CHECK(table.Find(Protocol::kToolHoist) == nullptr);
    CHECK(table.Apply(Hoist()));
    CHECK(table.Find(Protocol::kToolHoist)->Hooked());
    table.Clear();
    CHECK(table.Find(Protocol::kToolJack) == nullptr);
}
