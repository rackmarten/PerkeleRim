#include <doctest/doctest.h>

#include <set>
#include <string>

#include "../../cpp/workshop_menu.h"

using namespace PerkeleRim;
using namespace PerkeleRim::WorkshopMenu;

namespace
{
    std::vector<std::string> Labels(View a_view)
    {
        const Page               page = Layout(a_view);
        std::vector<std::string> labels;
        for (std::size_t i = 0; i < page.count; ++i) {
            labels.emplace_back(page.buttons[i].label);
        }
        return labels;
    }
}

TEST_CASE("the main menu lists every entry over three pages, each with Leave it")
{
    CHECK(Labels(View{}) == std::vector<std::string>{ "Call a vehicle", "Fill needs", "Build the Satsuma", "Get the Satsuma ready",
                                                      "Repair the Satsuma", "More...", "Leave it" });
    CHECK(Labels(View{ Menu::Main, 1 }) == std::vector<std::string>{ "Bring loose car parts home", "Spawn car stuff", "Fix the tyres",
                                                                     "Bring all vehicles home", "More...", "Back", "Leave it" });
    CHECK(Labels(View{ Menu::Main, 2 }) == std::vector<std::string>{ "Bring the spanner set", "Back", "Leave it" });
    CHECK(Press(View{ Menu::Main, 1 }, 0).action == Action::PartsHome);
    CHECK(Press(View{ Menu::Main, 1 }, 2).action == Action::FixTyres);
    CHECK(Press(View{ Menu::Main, 1 }, 3).action == Action::VehiclesHome);
    CHECK(Press(View{ Menu::Main, 2 }, 0).action == Spawn(Protocol::kSpawnSpannerSet));
    CHECK(Press(View{ Menu::Main, 2 }, 1).view == View{ Menu::Main, 1 });
    const Step stuff = Press(View{ Menu::Main, 1 }, 1);
    CHECK(stuff.open);
    CHECK(stuff.view == View{ Menu::Stuff, 0 });
}

TEST_CASE("Spawn car stuff pages through every car item")
{
    CHECK(Labels(View{ Menu::Stuff, 0 }) ==
          std::vector<std::string>{ "Motor oil", "Coolant", "Brake fluid", "Two-stroke fuel", "Spark plugs", "More...", "Back", "Leave it" });
    CHECK(Press(View{ Menu::Stuff, 0 }, 4).action == Spawn(Protocol::kSpawnSparkplugs));
    CHECK(static_cast<std::uint32_t>(Spawn(Protocol::kSpawnCoolant)) == Protocol::kWorkshopSpawn + Protocol::kSpawnCoolant);
    REQUIRE(Entries(Menu::Stuff).size() == Protocol::kSpawnHoist + 1);
    for (std::uint32_t i = 0; i < Entries(Menu::Stuff).size(); ++i) {
        CHECK(Entries(Menu::Stuff)[i].action == Spawn(i));
    }
}

TEST_CASE("the vehicle menu calls each of MSC's vehicles, with Back and Leave it")
{
    CHECK(Labels(View{ Menu::Vehicles, 0 }) == std::vector<std::string>{ "Van", "Moped", "Kekmet", "Gifu", "Satsuma", "Back", "Leave it" });
    CHECK(Press(View{ Menu::Vehicles, 0 }, 0).action == Action::CallVan);
    CHECK(Press(View{ Menu::Vehicles, 0 }, 4).action == Action::CallSatsuma);
    const Step back = Press(View{ Menu::Vehicles, 0 }, 5);
    CHECK(back.open);
    CHECK(back.view == View{});
    const Step leave = Press(View{ Menu::Vehicles, 0 }, 6);
    CHECK_FALSE(leave.open);
    CHECK(leave.action == Action::None);
}

TEST_CASE("pressing an entry opens its submenu or does its action; a button past the page does nothing")
{
    const Step vehicle = Press(View{}, 0);
    CHECK(vehicle.open);
    CHECK(vehicle.view == View{ Menu::Vehicles, 0 });
    CHECK(Press(View{}, 1).action == Action::FillNeeds);
    CHECK(Press(View{}, 2).action == Action::BuildSatsuma);
    CHECK(Press(View{}, 3).action == Action::ReadySatsuma);
    CHECK(Press(View{}, 4).action == Action::RepairSatsuma);
    CHECK(Press(View{}, 5).view == View{ Menu::Main, 1 });
    const Step past = Press(View{}, 42);
    CHECK_FALSE(past.open);
    CHECK(past.action == Action::None);
}

TEST_CASE("the actions MSC does are the wire's kWorkshop values; the bring-home ones stay in Skyrim")
{
    CHECK(static_cast<std::uint32_t>(Action::CallVan) == Protocol::kWorkshopCallVan);
    CHECK(static_cast<std::uint32_t>(Action::ReadySatsuma) == Protocol::kWorkshopReadySatsuma);
    CHECK(static_cast<std::uint32_t>(Action::RepairSatsuma) == Protocol::kWorkshopRepairSatsuma);
    CHECK(ForMsc(Action::RepairSatsuma));
    CHECK(ForMsc(Action::FillNeeds));
    CHECK(ForMsc(Action::CallSatsuma));
    CHECK_FALSE(ForMsc(Action::VehiclesHome));
    CHECK_FALSE(ForMsc(Action::PartsHome));
    CHECK(ForMsc(Spawn(Protocol::kSpawnSpannerSet)));
    CHECK(ForMsc(Action::FixTyres));
    CHECK(ForMsc(Spawn(Protocol::kSpawnBattery)));
    CHECK(BayRequest(Action::VehiclesHome) == Protocol::kBayVehiclesHome);
    CHECK(BayRequest(Action::PartsHome) == Protocol::kBayPartsHome);
    CHECK(BayRequest(Spawn(Protocol::kSpawnSpannerSet)) == 0);
    CHECK(BayRequest(Action::FixTyres) == 0);
    CHECK_FALSE(ForMsc(Action::None));
}

TEST_CASE("every page fits the message box and the screen, and every entry key is unique")
{
    std::set<std::string_view> keys;
    for (const Menu menu : kMenus) {
        for (const Entry& entry : Entries(menu)) {
            CHECK(keys.insert(entry.key).second);
            CHECK_FALSE(entry.label.empty());
        }
        for (std::size_t p = 0; p < 6; ++p) {
            const Page  page = Layout(View{ menu, p });
            std::size_t letters = 0;
            for (std::size_t b = 0; b < page.count; ++b) {
                letters += page.buttons[b].label.size();
            }
            CHECK(page.count <= kMaxButtons);
            CHECK(RowWidth(letters, page.count) <= kRowWidth);
            CHECK(page.buttons[page.count - 1].kind == Kind::Leave);
        }
    }
    CHECK(kRowWidth < 1440 * 16 / 10);
}

TEST_CASE("a label too long for the row still gets a page of its own")
{
    const std::string        wide(200, 'x');
    const std::vector<Entry> entries{ Entry{ "a", wide, Action::FillNeeds }, Entry{ "b", wide, Action::FillNeeds } };
    for (std::size_t p = 0; p < 2; ++p) {
        const Page page = Layout(entries, false, p);
        CHECK(page.buttons[0].entry == &entries[p]);
        CHECK((page.buttons[1].kind == Kind::More) == (p == 0));
    }
}

TEST_CASE("the test kit's path to an entry presses through submenus")
{
    CHECK(PathTo("needs") == std::vector<std::size_t>{ 1 });
    CHECK(PathTo("repair") == std::vector<std::size_t>{ 4 });
    CHECK(PathTo("parts") == std::vector<std::size_t>{ 5, 0 });  // More..., then it
    CHECK(PathTo("van") == std::vector<std::size_t>{ 0, 0 });
    CHECK(PathTo("satsuma") == std::vector<std::size_t>{ 0, 4 });
    CHECK(PathTo("vehicle").size() == 1);  // the submenu itself
    CHECK(PathTo("spannerset") == std::vector<std::size_t>{ 5, 4, 0 });  // More... twice, then it
    CHECK(PathTo("coolant") == std::vector<std::size_t>{ 5, 1, 1 });  // More..., Spawn car stuff, it
    CHECK(PathTo("hoist") == std::vector<std::size_t>{ 5, 1, 5, 5, 4 });  // More..., Spawn car stuff, More... twice, it
    CHECK(PathTo("nothing").empty());
}

TEST_CASE("paging: a long menu splits with More... and Back, and every entry shows once")
{
    std::vector<Entry> many;
    std::vector<std::string> names;
    for (int i = 0; i < 20; ++i) {
        names.push_back("e" + std::to_string(i));
    }
    for (const auto& name : names) {
        many.push_back(Entry{ name, name, Action::FillNeeds });
    }
    for (const bool submenu : { false, true }) {
        for (std::size_t n = 0; n <= many.size(); ++n) {
            const std::span<const Entry> entries(many.data(), n);
            std::vector<std::string>     shown;
            for (std::size_t p = 0; p < 10; ++p) {
                const Page page = Layout(entries, submenu, p);
                CHECK(page.count <= kMaxButtons);
                CHECK(page.buttons[page.count - 1].kind == Kind::Leave);
                CHECK((page.count >= 2 && page.buttons[page.count - 2].kind == Kind::Back) == (submenu || p > 0));
                bool more = false;
                for (std::size_t b = 0; b < page.count; ++b) {
                    if (page.buttons[b].kind == Kind::Entry) {
                        shown.emplace_back(page.buttons[b].label);
                    }
                    more = more || page.buttons[b].kind == Kind::More;
                }
                if (!more) {
                    break;
                }
            }
            CHECK(shown == std::vector<std::string>(names.begin(), names.begin() + static_cast<std::ptrdiff_t>(n)));
        }
    }
}
