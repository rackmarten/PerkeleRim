#include "garage/GarageBoard.h"

#include "garage/Garage.h"
#include "link/LinkService.h"
#include "player/PlayerSync.h"

namespace PerkeleRim::GarageBoard
{
    namespace
    {
        constexpr auto       kPlugin = "PerkeleRim.esp"sv;
        constexpr RE::FormID kBoard = 0xD01;  // the board's reference (tools/esp-gen)
        // The section signs over the shelves: activators at 0xDFE less the section (Engine 0xDFE .. Interior 0xDFA;
        // tools/esp-gen), named after their section. Reading one (E) says what its shelves are for.
        constexpr RE::FormID kFirstSign = 0xDFA, kLastSign = 0xDFE;

        constexpr auto kQuestion = "The garage board. What should come home?";
        constexpr auto kVehicles = "Bring all vehicles home";
        constexpr auto kParts = "Bring loose car parts home";
        constexpr auto kNeither = "Leave it";

        RE::TESObjectREFR* board = nullptr;
        std::vector<RE::FormID> signs;  // the signs' bases, as loaded

        bool IsSign(RE::TESObjectREFR* a_ref)
        {
            const auto* base = a_ref ? a_ref->GetBaseObject() : nullptr;
            return base && std::find(signs.begin(), signs.end(), base->GetFormID()) != signs.end();
        }

        void Answered(std::uint8_t a_button)
        {
            if (a_button > 1) {
                return;
            }
            if (!PlayerSync::Owned() || !LinkService::Get().IsUp()) {
                RE::SendHUDMessage::ShowHUDMessage("Only with My Summer Car's Kumpo: it brings the things home.");
                return;
            }
            const auto what = a_button == 0 ? Protocol::kBayVehiclesHome : Protocol::kBayPartsHome;
            if (!Garage::RequestBay(what, PlayerSync::Generation(), "the garage board")) {
                RE::SendHUDMessage::ShowHUDMessage("The garage board didn't reach My Summer Car. Try again.");
            }
        }

        class ActivateSink : public RE::BSTEventSink<RE::TESActivateEvent>
        {
        public:
            RE::BSEventNotifyControl ProcessEvent(const RE::TESActivateEvent* a_event, RE::BSTEventSource<RE::TESActivateEvent>*) override
            {
                if (a_event && board && a_event->objectActivated.get() == board && a_event->actionRef &&
                    a_event->actionRef->IsPlayerRef()) {
                    SKSE::log::info("garage board: used");
                    Open();
                } else if (a_event && a_event->actionRef && a_event->actionRef->IsPlayerRef() && IsSign(a_event->objectActivated.get())) {
                    const auto line = fmt::format("{}: this section's parts go on these shelves. The garage board puts loose ones back.",
                        a_event->objectActivated->GetName());
                    SKSE::log::info("garage board: sign read: {}", line);
                    RE::SendHUDMessage::ShowHUDMessage(line.c_str());
                }
                return RE::BSEventNotifyControl::kContinue;
            }
        };
    }

    void OnDataLoaded()
    {
        auto* data = RE::TESDataHandler::GetSingleton();
        board = data ? data->LookupForm<RE::TESObjectREFR>(kBoard, kPlugin) : nullptr;
        signs.clear();
        for (auto id = kFirstSign; data && id <= kLastSign; ++id) {
            if (const auto* sign = data->LookupForm<RE::TESObjectACTI>(id, kPlugin)) {
                signs.push_back(sign->GetFormID());
            }
        }
        SKSE::log::info("garage board: {} section signs", signs.size());
        SKSE::log::info("garage board: {}", board ? "found" : "missing (an ESP from before the Satsuma bay)");
        if (!board) {
            return;
        }
        static ActivateSink sink;
        if (auto* events = RE::ScriptEventSourceHolder::GetSingleton()) {
            events->AddEventSink<RE::TESActivateEvent>(&sink);
        }
    }

    void Open()
    {
        RE::MessageBoxMenu::Create(kQuestion, &Answered, 0, 4, 3, kVehicles, kParts, kNeither);
    }

    bool Choose(std::int32_t a_button)
    {
        auto* box = RE::MessageBoxMenu::GetCurrentMessageBoxData();
        if (!box || std::string_view(box->bodyText.c_str()) != kQuestion) {
            return false;
        }
        RE::MessageBoxMenu::SelectOption(a_button);
        return true;
    }
}
