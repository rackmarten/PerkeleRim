#pragma once

// The garage board in the Satsuma bay (PerkeleRim.esp, an activator on a work table): Kumpo uses it
// (E, with nothing of MSC's under his hand) and it opens the Workshop menu (workshop/WorkshopMenu.h),
// the same one the backslash key opens anywhere: bringing every vehicle or every loose car part home is there. Its
// section signs over the shelves say what each shelf is for. Main thread only.
namespace PerkeleRim::GarageBoard
{
    void OnDataLoaded();  // finds the board and the signs and listens for their activation; call on kDataLoaded
    void Open();          // the Workshop menu, as using the board does
}
