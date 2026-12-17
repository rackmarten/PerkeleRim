#include <doctest/doctest.h>

#include "../../cpp/lamp_hold.h"

using namespace PerkeleRim;

TEST_CASE("nothing held, the lamps may be on")
{
    LampHold::Hold hold;
    CHECK_FALSE(hold.Active());
    CHECK_FALSE(hold.Held(3, false, true));
    CHECK_FALSE(hold.Held(3, true, true));
}

TEST_CASE("a load screen puts them out until it has closed with the player in a cell")
{
    LampHold::Hold hold;
    CHECK(hold.Start(3));                  // out now
    CHECK(hold.Held(3, true, true));       // loading, still the old cell
    CHECK(hold.Held(3, true, false));      // between cells
    CHECK(hold.Held(3, false, false));     // closed, no cell yet
    CHECK_FALSE(hold.Held(3, false, true));  // in the new cell
    CHECK_FALSE(hold.Active());
}

TEST_CASE("the vehicles drawn for a new anchor end it, even under the load screen")
{
    LampHold::Hold hold;
    CHECK(hold.Start(3));
    CHECK_FALSE(hold.Held(4, true, true));
}

TEST_CASE("a second load screen while held doesn't put them out twice")
{
    LampHold::Hold hold;
    CHECK(hold.Start(5));
    CHECK(hold.Held(5, true, false));
    CHECK_FALSE(hold.Start(5));  // already out
    CHECK(hold.Held(5, true, true));
    CHECK_FALSE(hold.Held(5, false, true));
}

TEST_CASE("MSC giving the player back ends the hold")
{
    LampHold::Hold hold;
    hold.Start(5);
    hold.Reset();
    CHECK_FALSE(hold.Active());
    CHECK_FALSE(hold.Held(5, true, false));
}
