#include "workshop/WorkshopMenu.h"

#include "garage/Garage.h"
#include "link/LinkService.h"
#include "player/PlayerSync.h"

namespace PerkeleRim::WorkshopMenu
{
    namespace
    {
        constexpr auto kNotOwned = "Only with My Summer Car's Kumpo.";
        constexpr auto kNotSent = "The workshop didn't reach My Summer Car. Try again.";

        View   current;  // the page the open box shows
        Answer last;
        Tried  tried;
        bool   showPending = false;  // a submenu's box waits for the next frame: Open leaves it be

        bool IsOurs(const RE::MessageBoxData* a_box)
        {
            if (!a_box) {
                return false;
            }
            const std::string_view body(a_box->bodyText.c_str());
            return std::ranges::any_of(kMenus, [&](Menu a_menu) { return body == Question(a_menu); });
        }

        void Answered(std::uint8_t a_button);

        void Show(View a_view)
        {
            showPending = false;
            current = a_view;
            const Page page = Layout(a_view);
            // Message box buttons as C strings: the entry lists and the fixed labels are literals, so
            // null-terminated; the rest padded with nullptr, where Create stops reading.
            std::array<const char*, kMaxButtons> labels{};
            for (std::size_t i = 0; i < page.count; ++i) {
                labels[i] = page.buttons[i].label.data();
            }
            static_assert(kMaxButtons == 8);
            const std::string question(Question(a_view.menu));
            RE::MessageBoxMenu::Create(question.c_str(), &Answered, 0, 4, 3, labels[0], labels[1], labels[2], labels[3], labels[4], labels[5],
                labels[6], labels[7]);
        }

        void Answered(std::uint8_t a_button)
        {
            const Step step = Press(current, a_button);
            if (step.open) {
                // A box answered is still closing: the next opens a frame later.
                showPending = true;
                SKSE::GetTaskInterface()->AddTask([view = step.view]() { Show(view); });
                return;
            }
            Do(step.action);
        }
    }

    bool Open(const View& a_view)
    {
        if (Showing() || showPending) {
            return false;
        }
        SKSE::log::info("workshop: opened");
        Show(a_view);
        return true;
    }

    bool Close()
    {
        if (!Showing()) {
            return false;
        }
        RE::MessageBoxMenu::SelectOption(static_cast<std::int32_t>(Layout(current).count - 1));  // Leave it
        if (auto* queue = RE::UIMessageQueue::GetSingleton()) {
            queue->AddMessage(RE::MessageBoxMenu::MENU_NAME, RE::UI_MESSAGE_TYPE::kHide, nullptr);
        }
        return true;
    }

    bool Showing()
    {
        return IsOurs(RE::MessageBoxMenu::GetCurrentMessageBoxData());
    }

    bool Choose(std::size_t a_button)
    {
        if (!Showing()) {
            return false;
        }
        RE::MessageBoxMenu::SelectOption(static_cast<std::int32_t>(a_button));
        return true;
    }

    bool Do(Action a_action)
    {
        if (a_action == Action::None) {
            return false;
        }
        if (!PlayerSync::Owned() || !LinkService::Get().IsUp()) {
            RE::SendHUDMessage::ShowHUDMessage(kNotOwned);
            SKSE::log::info("workshop: {} refused, MSC hasn't the player", static_cast<std::uint32_t>(a_action));
            tried.count++;
            tried.sent = false;
            return false;
        }
        bool sent = false;
        if (const auto what = BayRequest(a_action); what != 0) {
            sent = Garage::RequestBay(what, PlayerSync::Generation(), "the workshop");
        } else {
            Protocol::Workshop message{};
            message.generation = PlayerSync::Generation();
            message.action = static_cast<std::uint32_t>(a_action);
            sent = LinkService::Get().Send(Protocol::MessageType::Workshop, &message, sizeof(message));
        }
        SKSE::log::info("workshop: {} {}", static_cast<std::uint32_t>(a_action), sent ? "sent to MSC" : "not sent");
        if (!sent) {
            RE::SendHUDMessage::ShowHUDMessage(kNotSent);
        }
        tried.count++;
        tried.sent = sent;
        return sent;
    }

    void OnDone(const std::uint8_t* a_data, std::uint32_t a_size)
    {
        if (!a_data || a_size < sizeof(Protocol::WorkshopDone)) {
            SKSE::log::warn("workshop: bad WorkshopDone ({} bytes)", a_size);
            return;
        }
        std::memcpy(&last.done, a_data, sizeof(Protocol::WorkshopDone));
        last.count++;
        SKSE::log::info("workshop: MSC answered {} for gen {}: {}", last.done.action, last.done.generation,
            last.done.result == Protocol::kWorkshopDoneOk ? "done" : "refused");
    }

    const Answer& LastDone()
    {
        return last;
    }

    const Tried& LastTried()
    {
        return tried;
    }
}
