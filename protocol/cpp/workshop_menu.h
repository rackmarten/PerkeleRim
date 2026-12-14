// The Workshop menu: `\` anywhere in Skyrim, or reading the garage board, opens it. Free of charge.
// It is a chain of Skyrim message boxes laid out from the entry lists below, so a new entry is one
// line in kMain (or a submenu). Skyrim lays the buttons out in one row that runs off the screen when it
// is too long, so a page holds what fits kRowWidth, and never more than kMaxButtons: entries, then
// "More..." when more are left, "Back" past the first page or in a submenu, and always "Leave it" last. Each entry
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

    // In the order of the pages: the most used ones come first.
    inline constexpr std::array kMain{
        Entry{ "vehicle", "Call a vehicle", Action::None, Menu::Vehicles },
        Entry{ "needs", "Fill needs", Action::FillNeeds },
        Entry{ "build", "Build the Satsuma", Action::BuildSatsuma },
        Entry{ "ready", "Get the Satsuma ready", Action::ReadySatsuma },
        Entry{ "repair", "Repair the Satsuma", Action::RepairSatsuma },
        Entry{ "parts", "Bring loose car parts home", Action::PartsHome },
        Entry{ "spawn", "Spawn car stuff", Action::None, Menu::Stuff },
        Entry{ "tyres", "Fix the tyres", Action::FixTyres },
        Entry{ "vehicles", "Bring all vehicles home", Action::VehiclesHome },
        Entry{ "tools", "Get the spanner set back", Action::ToolsHome },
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

    // A row of buttons on screen, in pixels at 1440 lines high (Skyrim's UI scales with the height), as
    // measured from its message box: about 14 a letter and 109 between two buttons. 16:10, the narrowest
    // shape to fit, is 2304 wide there; kRowWidth leaves a margin on both sides of that.
    inline constexpr std::size_t kLetterWidth = 14;
    inline constexpr std::size_t kButtonGap = 109;
    inline constexpr std::size_t kRowWidth = 2080;

    // How wide a row of a_buttons buttons with a_letters letters in their labels is.
    constexpr std::size_t RowWidth(std::size_t a_letters, std::size_t a_buttons)
    {
        return a_buttons == 0 ? 0 : a_letters * kLetterWidth + (a_buttons - 1) * kButtonGap;
    }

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
        // Whether a page fits with entries [a_start, a_end) and "Leave it", "Back" and "More..." as given.
        inline bool Fits(std::span<const Entry> a_entries, std::size_t a_start, std::size_t a_end, bool a_back, bool a_more)
        {
            std::size_t letters = kLeave.size() + (a_back ? kBack.size() : 0) + (a_more ? kMore.size() : 0);
            for (std::size_t i = a_start; i < a_end; ++i) {
                letters += a_entries[i].label.size();
            }
            const std::size_t buttons = a_end - a_start + 1 + (a_back ? 1 : 0) + (a_more ? 1 : 0);
            return buttons <= kMaxButtons && RowWidth(letters, buttons) <= kRowWidth;
        }

        // One past the last entry of the page that starts with a_start: all that are left when they fit, else
        // as many as fit beside "More...", one at least.
        inline std::size_t End(std::span<const Entry> a_entries, std::size_t a_start, bool a_back)
        {
            const std::size_t total = a_entries.size();
            if (Fits(a_entries, a_start, total, a_back, false)) {
                return total;
            }
            std::size_t end = a_start + 1;
            while (end + 1 < total && Fits(a_entries, a_start, end + 1, a_back, true)) {
                ++end;
            }
            return end < total ? end : total;
        }
    }

    // Page a_page of a menu of a_entries (a_submenu: it has "Back" on its first page too). A page past
    // the last shows only "Back" and "Leave it".
    inline Page Layout(std::span<const Entry> a_entries, bool a_submenu, std::size_t a_page)
    {
        std::size_t start = 0;
        for (std::size_t p = 0; p < a_page; ++p) {
            start = detail::End(a_entries, start, p > 0 || a_submenu);
        }
        const bool        back = a_page > 0 || a_submenu;
        const std::size_t end = detail::End(a_entries, start, back);

        Page page;
        for (std::size_t i = start; i < end; ++i) {
            page.Add({ Kind::Entry, &a_entries[i], a_entries[i].label });
        }
        if (end < a_entries.size()) {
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
