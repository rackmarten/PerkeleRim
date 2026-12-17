#include <doctest/doctest.h>

#include <algorithm>

#include "../../cpp/part_set.h"

using namespace PerkeleRim;

namespace
{
    Protocol::PartSet Set(std::initializer_list<std::pair<std::uint32_t, std::uint32_t>> a_parts)
    {
        Protocol::PartSet set{};
        set.vehicle = Protocol::kVehicleSatsuma;
        set.generation = 3;
        for (const auto& [part, model] : a_parts) {
            set.parts[set.count].part = part;
            set.parts[set.count].model = model;
            set.parts[set.count].flags = Protocol::kPartVisible;
            set.count++;
        }
        return set;
    }

    bool Has(const std::vector<std::uint32_t>& a_list, std::uint32_t a_value)
    {
        return std::find(a_list.begin(), a_list.end(), a_value) != a_list.end();
    }
}

TEST_CASE("a bare body has no parts to build")
{
    const auto changes = PartSets::Diff({}, Set({}));
    CHECK(changes.build.empty());
    CHECK(changes.gone.empty());
}

TEST_CASE("every part of a first set is built")
{
    const auto changes = PartSets::Diff({}, Set({ { 10, 100 }, { 11, 101 }, { 12, 100 } }));
    CHECK(changes.build == std::vector<std::uint32_t>{ 0, 1, 2 });  // two wheels share a model, each its own node
    CHECK(changes.gone.empty());
}

TEST_CASE("a part going on builds only that part")
{
    const PartSets::Built built{ { 10, 100 }, { 11, 101 } };
    const auto            changes = PartSets::Diff(built, Set({ { 10, 100 }, { 11, 101 }, { 12, 102 } }));
    CHECK(changes.build == std::vector<std::uint32_t>{ 2 });
    CHECK(changes.gone.empty());
}

TEST_CASE("a part coming off takes down only that part")
{
    const PartSets::Built built{ { 10, 100 }, { 11, 101 }, { 12, 102 } };
    const auto            changes = PartSets::Diff(built, Set({ { 10, 100 }, { 12, 102 } }));
    CHECK(changes.build.empty());
    CHECK(changes.gone == std::vector<std::uint32_t>{ 11 });
}

TEST_CASE("a part that looks different now is built again")
{
    const PartSets::Built built{ { 10, 100 }, { 11, 101 } };
    const auto            changes = PartSets::Diff(built, Set({ { 10, 100 }, { 11, 105 } }));
    CHECK(changes.build == std::vector<std::uint32_t>{ 1 });
    CHECK(changes.gone.empty());
}

TEST_CASE("a part not read yet has nothing to draw")
{
    CHECK(PartSets::Diff({}, Set({ { 10, 0 } })).build.empty());
    const PartSets::Built built{ { 10, 100 } };
    const auto            changes = PartSets::Diff(built, Set({ { 10, 0 } }));
    CHECK(changes.build.empty());
    CHECK(changes.gone == std::vector<std::uint32_t>{ 10 });
}

TEST_CASE("ids 0 and a part named twice count once")
{
    const auto changes = PartSets::Diff({}, Set({ { 0, 100 }, { 10, 100 }, { 10, 101 } }));
    CHECK(changes.build == std::vector<std::uint32_t>{ 1 });
}

TEST_CASE("a count past the capacity reads only the capacity")
{
    Protocol::PartSet set{};
    set.count = Protocol::kPartSetCapacity + 50;
    for (std::uint32_t i = 0; i < Protocol::kPartSetCapacity; i++) {
        set.parts[i] = { i + 1, 7, Protocol::kPartVisible, { 0, 0, 0, 1 }, { 0, 0, 0 } };
    }
    CHECK(PartSets::Diff({}, set).build.size() == Protocol::kPartSetCapacity);
}

TEST_CASE("all parts gone when the car is stripped")
{
    const PartSets::Built built{ { 10, 100 }, { 11, 101 } };
    const auto            changes = PartSets::Diff(built, Set({}));
    CHECK(changes.build.empty());
    CHECK(changes.gone.size() == 2);
    CHECK(Has(changes.gone, 10));
    CHECK(Has(changes.gone, 11));
}

TEST_CASE("a set is for one vehicle on one island")
{
    const auto set = Set({ { 10, 100 } });
    CHECK(PartSets::For(set, Protocol::kVehicleSatsuma, 3));
    CHECK_FALSE(PartSets::For(set, Protocol::kVehicleSatsuma, 4));
    CHECK_FALSE(PartSets::For(set, Protocol::kVehicleHayosiko, 3));
}

TEST_CASE("a bolt's highlight swaps its node like a look and back")
{
    const PartSets::Built built{ { 10, 100 }, { 20, 200 } };  // a door and one of its bolts
    auto                  lit = Set({ { 10, 100 }, { 20, 201 } });
    lit.parts[1].parent = 10;
    CHECK(PartSets::IsPiece(lit.parts[1]));
    CHECK_FALSE(PartSets::IsPiece(lit.parts[0]));
    CHECK(PartSets::Diff(built, lit).build == std::vector<std::uint32_t>{ 1 });
    const PartSets::Built litBuilt{ { 10, 100 }, { 20, 201 } };
    CHECK(PartSets::Diff(litBuilt, Set({ { 10, 100 }, { 20, 200 } })).build == std::vector<std::uint32_t>{ 1 });
}

TEST_CASE("a pose is the same until it moves, turns or shows otherwise")
{
    Protocol::AttachedPart a{};
    a.rotation[3] = 1.0f;
    a.translation[0] = 5.0f;
    a.flags = Protocol::kPartVisible;
    auto b = a;
    CHECK(PartSets::SamePose(a, b));
    b.translation[2] = 0.25f;
    CHECK_FALSE(PartSets::SamePose(a, b));
    b = a;
    b.rotation[0] = 0.1f;
    CHECK_FALSE(PartSets::SamePose(a, b));
    b = a;
    b.flags = 0;
    CHECK_FALSE(PartSets::SamePose(a, b));
    b = a;
    b.model = 7;  // a look isn't a pose
    CHECK(PartSets::SamePose(a, b));
}

TEST_CASE("how far a piece moved: its origin and its turn")
{
    Protocol::AttachedPart out{};
    out.rotation[3] = 1.0f;
    auto in = out;
    in.translation[0] = 3.0f;
    in.translation[1] = 4.0f;
    // a quarter turn about z: (0, 0, sin 45, cos 45)
    in.rotation[2] = 0.70710678f;
    in.rotation[3] = 0.70710678f;
    const auto moved = PartSets::Between(out, in);
    CHECK(moved.units == doctest::Approx(5.0f));
    CHECK(moved.degrees == doctest::Approx(90.0f).epsilon(0.001));
    CHECK(PartSets::Between(in, in).degrees < 0.1f);
    auto flipped = in;  // q and -q are the same turn
    for (auto& r : flipped.rotation) {
        r = -r;
    }
    CHECK(PartSets::Between(in, flipped).degrees < 0.1f);
}

TEST_CASE("a bolt's mesh, by MSC's name for it")
{
    CHECK(PartSets::IsBoltMesh("bolt1"));
    CHECK(PartSets::IsBoltMesh("BoltPM"));
    CHECK(PartSets::IsBoltMesh("wheel_nut"));
    CHECK_FALSE(PartSets::IsBoltMesh("headlight right(Clone)"));
    CHECK_FALSE(PartSets::IsBoltMesh("seattop"));
    CHECK(PartSets::IsBoltMesh("BoltPM/bolt1"));
    CHECK_FALSE(PartSets::IsBoltMesh("Bolts/handle"));  // only the object's own name
    CHECK_FALSE(PartSets::IsBoltMesh("bolt1#1"));       // its second submesh: the same bolt
}

TEST_CASE("the bolts Skyrim draws for a part: its pieces, and any item around it")
{
    // A headlight (part 10, model 100, no bolt of its own) with its two bolts as pieces (model 200, one bolt mesh each)
    // and the seat next to it (part 20) with a bolt of its own.
    auto set = Set({ { 10, 100 }, { 11, 200 }, { 12, 200 }, { 20, 300 }, { 21, 200 } });
    set.parts[1].parent = 10;
    set.parts[2].parent = 10;
    set.parts[4].parent = 20;
    const auto boltMeshes = [](std::uint32_t a_model) -> std::uint32_t { return a_model == 200 ? 1 : a_model == 400 ? 2 : 0; };
    const float at[3]{ 1000.0f, 2000.0f, 300.0f };
    Protocol::ItemState items{};
    CHECK(PartSets::DrawnBolts(set, 10, items, at, 50.0f, boltMeshes) == 2);

    // The headlight carried and hung on the car, left an item: its Bolts (model 400, both bolts) drawn again beside it.
    items.count = 2;
    items.items[0] = { .id = 1, .model = 400, .flags = Protocol::kItemVisible, .position = { 1010.0f, 2000.0f, 300.0f } };
    items.items[1] = { .id = 2, .model = 400, .flags = Protocol::kItemVisible, .position = { 1200.0f, 2000.0f, 300.0f } };  // far away
    CHECK(PartSets::DrawnBolts(set, 10, items, at, 50.0f, boltMeshes) == 4);

    // Not drawn: hidden, a Skyrim form, or a piece MSC hides.
    items.items[0].flags = 0;
    CHECK(PartSets::DrawnBolts(set, 10, items, at, 50.0f, boltMeshes) == 2);
    items.items[0].flags = Protocol::kItemVisible | Protocol::kItemForm;
    CHECK(PartSets::DrawnBolts(set, 10, items, at, 50.0f, boltMeshes) == 2);
    set.parts[2].flags = 0;
    CHECK(PartSets::DrawnBolts(set, 10, items, at, 50.0f, boltMeshes) == 1);
    CHECK(PartSets::DrawnBolts(set, 0, items, at, 50.0f, boltMeshes) == 0);
}
