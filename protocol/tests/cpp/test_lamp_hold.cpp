#include <doctest/doctest.h>

#include "../../cpp/lamp_hold.h"

using namespace PerkeleRim;

TEST_CASE("nothing held, the lamps may be on")
{
    LampHold::Hold hold;
    CHECK_FALSE(hold.Active());
    CHECK_FALSE(hold.Held(3, false, 0x100));
    CHECK_FALSE(hold.Held(3, true, 0x100));
}

TEST_CASE("a load screen puts them out until the new anchor")
{
    LampHold::Hold hold;
    CHECK(hold.Start(3, 0x100));             // out now
    CHECK(hold.Held(3, true, 0x100));        // loading, still the old cell
    CHECK(hold.Held(3, true, 0));            // between cells
    CHECK(hold.Held(3, false, 0x200));       // a new cell, its anchor not sent yet
    CHECK(hold.Held(3, false, 0x200));
    CHECK_FALSE(hold.Held(4, false, 0x200)); // drawn for the new anchor
    CHECK_FALSE(hold.Active());
}

TEST_CASE("a load screen that didn't move the player lets them on once it closes")
{
    LampHold::Hold hold;
    CHECK(hold.Start(5, 0x100));
    CHECK(hold.Held(5, true, 0x100));         // still loading
    CHECK_FALSE(hold.Held(5, false, 0x100));  // closed, the same cell
}

TEST_CASE("no cell after the load screen keeps them out")
{
    LampHold::Hold hold;
    hold.Start(5, 0);
    CHECK(hold.Held(5, false, 0));
}

TEST_CASE("a second load screen before the anchor doesn't put them out twice")
{
    LampHold::Hold hold;
    CHECK(hold.Start(5, 0x100));
    CHECK(hold.Held(5, false, 0x200));
    CHECK_FALSE(hold.Start(5, 0x200));  // already out
    CHECK(hold.Held(5, true, 0x200));
    CHECK_FALSE(hold.Held(5, false, 0x200));  // came back to where the second one opened: nothing moved since
}

TEST_CASE("MSC giving the player back ends the hold")
{
    LampHold::Hold hold;
    hold.Start(5, 0x100);
    hold.Reset();
    CHECK_FALSE(hold.Active());
    CHECK_FALSE(hold.Held(5, true, 0x200));
}
