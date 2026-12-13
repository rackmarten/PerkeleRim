// The Workshop menu: `\` anywhere in Skyrim, or reading the garage board, opens it. Free of charge.
// It is a chain of Skyrim message boxes laid out from the entry lists below, so a new entry is one
// line in kMain (or a submenu). A page holds at most kMaxButtons buttons: entries, then "More..." when
// more are left, "Back" past the first page or in a submenu, and always "Leave it" last. Each entry
// does one Action: most go to MSC as a Workshop message (Protocol::kWorkshop*), the bring-home ones
// (vehicles, parts, tools) as GarageBay. Header-only and free of Skyrim types, so the protocol tests cover it; the message boxes
// themselves are skse/src/workshop/WorkshopMenu.cpp.

#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <span>
#include <string_view>
#include <vector>

#include "../perkelerim_protocol.h"

namespace PerkeleRim::WorkshopMenu
{
    enum class Action : std::uint32_t
    {
        None = 0,
        CallVan = Protocol::kWorkshopCallVan,
        CallMoped = Protocol::kWorkshopCallMoped,
        CallKekmet = Protocol::kWorkshopCallKekmet,
        CallGifu = Protocol::kWorkshopCallGifu,
        CallSatsuma = Protocol::kWorkshopCallSatsuma,
        FillNeeds = Protocol::kWorkshopFillNeeds,
        BuildSatsuma = Protocol::kWorkshopBuildSatsuma,
        ReadySatsuma = Protocol::kWorkshopReadySatsuma,
        RepairSatsuma = Protocol::kWorkshopRepairSatsuma,
        FixTyres = Protocol::kWorkshopFixTyres,
        VehiclesHome = 100,  // GarageBay kBayVehiclesHome
        PartsHome = 101,     // GarageBay kBayPartsHome
        ToolsHome = 102,     // GarageBay kBayToolsHome
    };

    // The action that makes car item a_item (Protocol::kSpawn*) in front of Kumpo.
    constexpr Action Spawn(std::uint32_t a_item)
    {
        return static_cast<Action>(Protocol::kWorkshopSpawn + a_item);
    }

    enum class Menu : std::uint8_t
    {
        Main,
        Vehicles,
        Stuff,
    };

    struct Entry
    {
        std::string_view key;    // stable name for the test kit (pr.workshop <key>)
        std::string_view label;  // the button
        Action           action = Action::None;
        Menu             submenu = Menu::Main;  // with Action::None: opens this menu
    };

    // The first page holds six beside "More..." and "Leave it": the most used ones come first.
    inline constexpr std::array kMain{
        Entry{ "vehicle", "Call a vehicle", Action::None, Menu::Vehicles },
        Entry{ "needs", "Fill needs", Action::FillNeeds },
        Entry{ "build", "Build the Satsuma", Action::BuildSatsuma },
        Entry{ "ready", "Get the Satsuma ready", Action::ReadySatsuma },
        Entry{ "repair", "Repair the Satsuma", Action::RepairSatsuma },
        Entry{ "parts", "Bring loose car parts home", Action::PartsHome },
        Entry{ "vehicles", "Bring all vehicles home", Action::VehiclesHome },
        Entry{ "tools", "Get the spanner set back", Action::ToolsHome },
        Entry{ "tyres", "Fix the tyres", Action::FixTyres },
        Entry{ "spawn", "Spawn car stuff", Action::None, Menu::Stuff },
    };

    inline constexpr std::array kVehicles{
        Entry{ "van", "Van", Action::CallVan },
        Entry{ "moped", "Moped", Action::CallMoped },
        Entry{ "kekmet", "Kekmet", Action::CallKekmet },
        Entry{ "gifu", "Gifu", Action::CallGifu },
        Entry{ "satsuma", "Satsuma", Action::CallSatsuma },
    };

    inline constexpr std::array kStuff{
        Entry{ "oil", "Motor oil", Spawn(Protocol::kSpawnMotorOil) },
        Entry{ "coolant", "Coolant", Spawn(Protocol::kSpawnCoolant) },
        Entry{ "brakefluid", "Brake fluid", Spawn(Protocol::kSpawnBrakeFluid) },
        Entry{ "twostroke", "Two-stroke fuel", Spawn(Protocol::kSpawnTwoStroke) },
        Entry{ "plugs", "Spark plugs", Spawn(Protocol::kSpawnSparkplugs) },
        Entry{ "belt", "Alternator belt", Spawn(Protocol::kSpawnAlternatorBelt) },
        Entry{ "bulbs", "Light bulbs", Spawn(Protocol::kSpawnLightBulbs) },
        Entry{ "battery", "Battery", Spawn(Protocol::kSpawnBattery) },
        Entry{ "oilfilter", "Oil filter", Spawn(Protocol::kSpawnOilFilter) },
        Entry{ "fuses", "Fuses", Spawn(Protocol::kSpawnFuses) },
        Entry{ "nitrous", "Nitrous bottle", Spawn(Protocol::kSpawnNitrous) },
        Entry{ "extinguisher", "Fire extinguisher", Spawn(Protocol::kSpawnExtinguisher) },
        Entry{ "spanners", "Spanner set", Spawn(Protocol::kSpawnSpannerSet) },
        Entry{ "jack", "Floor jack", Spawn(Protocol::kSpawnFloorJack) },
        Entry{ "hoist", "Engine hoist", Spawn(Protocol::kSpawnHoist) },
    };

    inline constexpr std::size_t kMaxButtons = 8;
    inline constexpr std::string_view kMore = "More...";
    inline constexpr std::string_view kBack = "Back";
    inline constexpr std::string_view kLeave = "Leave it";

    // Every menu, for those who check all of them (is a box on screen ours?).
    inline constexpr std::array kMenus{ Menu::Main, Menu::Vehicles, Menu::Stuff };

    inline std::span<const Entry> Entries(Menu a_menu)
    {
        switch (a_menu) {
        case Menu::Vehicles:
            return kVehicles;
        case Menu::Stuff:
            return kStuff;
        default:
            return kMain;
        }
    }

    inline std::string_view Question(Menu a_menu)
    {
        switch (a_menu) {
        case Menu::Vehicles:
            return "Which vehicle should come to you?";
        case Menu::Stuff:
            return "What should the workshop make?";
        default:
            return "PerkeleRim workshop. What do you need?";
        }
    }

    // The GarageBay request an entry goes as (the bring-home ones: MSC needs the bay's pose for them), 0
    // for the others.
    inline std::uint32_t BayRequest(Action a_action)
    {
        switch (a_action) {
        case Action::VehiclesHome:
            return Protocol::kBayVehiclesHome;
        case Action::PartsHome:
            return Protocol::kBayPartsHome;
        case Action::ToolsHome:
            return Protocol::kBayToolsHome;
        default:
            return 0;
        }
    }

    // MSC does it (a Workshop message), so it needs MSC to have the player and the link up.
    inline bool ForMsc(Action a_action)
    {
        return a_action != Action::None && BayRequest(a_action) == 0;
    }

    struct View
    {
        Menu        menu = Menu::Main;
        std::size_t page = 0;
        bool        operator==(const View&) const = default;
    };

    enum class Kind : std::uint8_t
    {
        Entry,
        More,
        Back,
        Leave,
    };

    struct Button
    {
        Kind             kind = Kind::Leave;
        const Entry*     entry = nullptr;  // Kind::Entry
        std::string_view label;
    };

    struct Page
    {
        std::array<Button, kMaxButtons> buttons{};
        std::size_t                     count = 0;

        void Add(Button a_button) { buttons[count++] = a_button; }
    };

    namespace detail
    {
        // Entries on the first page: all of them when they fit beside "Leave it" (and "Back" in a
        // submenu), else as many as leave room for "More...". Later pages hold kMaxButtons - 3
        // (beside "More...", "Back" and "Leave it").
        inline std::size_t FirstSlots(bool a_submenu, std::size_t a_total)
        {
            const std::size_t fixed = a_submenu ? 2 : 1;  // Leave it (+ Back in a submenu)
            return a_total + fixed <= kMaxButtons ? a_total : kMaxButtons - fixed - 1;
        }

        inline std::size_t Start(bool a_submenu, std::size_t a_total, std::size_t a_page)
        {
            if (a_page == 0) {
                return 0;
            }
            const std::size_t later = kMaxButtons - 3;  // beside More, Back, Leave it
            return FirstSlots(a_submenu, a_total) + (a_page - 1) * later;
        }
    }

    // Page a_page of a menu of a_entries (a_submenu: it has "Back" on its first page too). A page past
    // the last shows only "Back" and "Leave it".
    inline Page Layout(std::span<const Entry> a_entries, bool a_submenu, std::size_t a_page)
    {
        const std::size_t total = a_entries.size();
        const std::size_t start = detail::Start(a_submenu, total, a_page);
        const bool        back = a_page > 0 || a_submenu;
        const std::size_t fixed = 1 + (back ? 1 : 0);

        Page        page;
        std::size_t end = start + (kMaxButtons - fixed);
        if (end < total) {
            end -= 1;  // room for "More..."
        }
        end = end < total ? end : total;
        for (std::size_t i = start; i < end; ++i) {
            page.Add({ Kind::Entry, &a_entries[i], a_entries[i].label });
        }
        if (end < total) {
            page.Add({ Kind::More, nullptr, kMore });
        }
        if (back) {
            page.Add({ Kind::Back, nullptr, kBack });
        }
        page.Add({ Kind::Leave, nullptr, kLeave });
        return page;
    }

    inline Page Layout(View a_view)
    {
        return Layout(Entries(a_view.menu), a_view.menu != Menu::Main, a_view.page);
    }

    // What a button press leads to: another page (open), an action to do (close), or nothing (close).
    struct Step
    {
        bool   open = false;  // show `view` next
        View   view;
        Action action = Action::None;
    };

    inline Step Press(View a_view, std::size_t a_button)
    {
        const Page page = Layout(a_view);
        if (a_button >= page.count) {
            return {};
        }
        const Button& button = page.buttons[a_button];
        switch (button.kind) {
        case Kind::Entry:
            if (button.entry->action == Action::None) {
                return { true, View{ button.entry->submenu, 0 } };
            }
            return { false, a_view, button.entry->action };
        case Kind::More:
            return { true, View{ a_view.menu, a_view.page + 1 } };
        case Kind::Back:
            return { true, a_view.page > 0 ? View{ a_view.menu, a_view.page - 1 } : View{} };
        case Kind::Leave:
        default:
            return {};
        }
    }

    namespace detail
    {
        inline bool Find(View a_view, std::string_view a_key, std::vector<std::size_t>& a_path, int a_depth)
        {
            if (a_depth > 8) {
                return false;
            }
            const Page page = Layout(a_view);
            for (std::size_t i = 0; i < page.count; ++i) {
                const Button& button = page.buttons[i];
                if (button.kind == Kind::Entry && button.entry->key == a_key) {
                    a_path.push_back(i);
                    return true;
                }
            }
            for (std::size_t i = 0; i < page.count; ++i) {
                const Button& button = page.buttons[i];
                const Step    step = Press(a_view, i);
                const bool    deeper = (button.kind == Kind::Entry && step.open) || button.kind == Kind::More;
                if (!deeper) {
                    continue;
                }
                a_path.push_back(i);
                if (Find(step.view, a_key, a_path, a_depth + 1)) {
                    return true;
                }
                a_path.pop_back();
            }
            return false;
        }
    }

    // The buttons to press, from the main menu's first page, to reach the entry `a_key` (and do it).
    // Empty when there is no such entry. The test kit's pr.workshop clicks through these.
    inline std::vector<std::size_t> PathTo(std::string_view a_key)
    {
        std::vector<std::size_t> path;
        if (!detail::Find(View{}, a_key, path, 0)) {
            path.clear();
        }
        return path;
    }
}
