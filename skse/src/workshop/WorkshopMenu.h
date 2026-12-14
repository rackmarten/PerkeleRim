#pragma once

#include "workshop_menu.h"

// The Workshop menu in Skyrim: `\` anywhere, or the garage board in the Satsuma bay, opens it. A chain
// of message boxes laid out from protocol/cpp/workshop_menu.h (its entries, pages and submenus); an
// entry MSC does goes as a Workshop message (MSC has the player, the link up; else a HUD line says
// so), the bring-home ones as GarageBay (Garage::RequestBay). MSC's lines come back as FuelText, its
// answer as WorkshopDone. Free of charge. Main thread only.
namespace PerkeleRim::WorkshopMenu
{
    bool Open(const View& a_view = {});  // the main menu's first page (the test kit: any page); false: open or opening
    bool Showing();                  // one of the menu's boxes is the open message box
    bool Choose(std::size_t a_button);  // answers the open box (the test kit); false: none of the menu's open
    bool Close();                    // the test kit: Leave it, and the drawn box taken down with it (Choose leaves it up)
    bool Do(Action a_action);        // does an entry's action as choosing it does; false: refused or not sent

    void OnDone(const std::uint8_t* a_data, std::uint32_t a_size);  // MSC's WorkshopDone

    struct Tried
    {
        std::uint32_t count = 0;      // Do calls with an action since the plugin started
        bool          sent = false;   // whether the last one reached MSC
    };
    const Tried& LastTried();  // the test kit: a click whose action never left Skyrim

    struct Answer
    {
        std::uint32_t          count = 0;  // WorkshopDone messages since the plugin started
        Protocol::WorkshopDone done{};
    };
    const Answer& LastDone();
}
