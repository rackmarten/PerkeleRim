// Built only with PERKELERIM_TEST_KIT (dev builds); TestKitOff.cpp stands in otherwise.
#include "debug/TestKit.h"

#include "Ini.h"
#include "collision/CollisionSampler.h"
#include "coords.h"
#include "debug/HitTest.h"
#include "fuel/Fuel.h"
#include "garage/Garage.h"
#include "garage/GarageBoard.h"
#include "item/ItemView.h"
#include "link/LinkService.h"
#include "look_at.h"
#include "model/ModelView.h"
#include "part_set.h"
#include "parts/PartTable.h"
#include "parts/ToolTable.h"
#include "player/PlayerSync.h"
#include "shot/Shot.h"
#include "shout.h"
#include "teimo/Teimo.h"
#include "vehicle/Hitbox.h"
#include "vehicle/HitboxTest.h"
#include "vehicle/VehicleView.h"
#include "workshop/WorkshopMenu.h"

#include <skse_test_kit/Kit.h>

#include <array>
#include <cstdlib>
#include <functional>
#include <cmath>
#include <filesystem>
#include <memory>
#include <optional>
#include <unordered_map>
#include <unordered_set>

namespace PerkeleRim::TestKit
{
    namespace
    {
        using SkseTestKit::Call;
        using SkseTestKit::Error;
        using SkseTestKit::Json;
        using SkseTestKit::JsonArray;
        using SkseTestKit::JsonObject;
        using SkseTestKit::Step;

        constexpr float kModelQuiet = 8.0f;    // seconds without a ModelChunk: MSC has sent its models (gaps measured up to 4.7 s)
        constexpr float kModelWait = 60.0f;    // and ready anyway after this long standing
        constexpr float kHandAgain = 5.0f;     // seconds between handovers asked for while play mode hasn't done it
        constexpr std::uint32_t kWhirlwindSprint = Shout::kWhirlwindSprint;  // pr.shout's default

        bool g_active = false;
        bool g_exiting = false;  // the process is tearing down: the game can't be driven any more
        std::uint32_t g_loads = 0;  // kPostLoadGame messages so far, for pr.load
        bool          g_loaded = false;  // ...and whether the last one loaded

        // Runs once when the last copy of a step goes: a request that ends, times out or whose client goes (the kit
        // drops its step then). For what a task started that would outlive it: a test driver, a held key. Harmless
        // after a normal end, since each of them does nothing then.
        class OnDrop
        {
        public:
            explicit OnDrop(std::function<void()> a_what) : _what(std::move(a_what)) {}
            ~OnDrop()
            {
                if (_what && !g_exiting) {  // not while the kit's own statics go as Skyrim quits
                    _what();
                }
            }
            OnDrop(const OnDrop&) = delete;
            OnDrop& operator=(const OnDrop&) = delete;

        private:
            std::function<void()> _what;
        };

        std::shared_ptr<OnDrop> Dropping(std::function<void()> a_what)
        {
            return std::make_shared<OnDrop>(std::move(a_what));
        }

        // Whether the Satsuma's PartSet has the part's object on the car now, with a model (Skyrim draws it there),
        // and whether it is there at all.
        std::pair<bool, bool> OnCar(std::uint32_t a_object)
        {
            if (a_object == 0) {
                return { false, false };
            }
            auto set = std::make_unique<Protocol::PartSet>();  // 45 KB
            if (!LinkService::Get().ReadPartSet(*set) || set->vehicle != Protocol::kVehicleSatsuma) {
                return { false, false };
            }
            for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                if (set->parts[i].part == a_object) {
                    return { true, set->parts[i].model != 0 && (set->parts[i].flags & Protocol::kPartVisible) != 0 };
                }
            }
            return { false, false };
        }

        // One of the Satsuma's parts as MSC last reported it (PartState): the bolt-state probe's answer, and whether
        // Skyrim has it on the car it draws (the Satsuma's PartSet).
        Json DescribePart(const Parts::Part& a_part)
        {
            const auto [attached, drawn] = OnCar(a_part.object);
            std::uint32_t pieces = 0;  // its moving pieces in the PartSet (its bolts on the car, a seat's back)
            std::uint32_t boltsDrawn = 0;  // bolt meshes Skyrim draws for it: its own and its pieces', and items' around it
            if (attached) {
                auto set = std::make_unique<Protocol::PartSet>();
                auto items = std::make_unique<Protocol::ItemState>();  // 9 KB
                if (LinkService::Get().ReadPartSet(*set)) {
                    for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                        pieces += set->parts[i].parent == a_part.object ? 1 : 0;
                    }
                    if (!a_part.Placed() || !LinkService::Get().ReadItems(*items)) {  // its position is only good placed
                        items->count = 0;
                    }
                    constexpr float kAround = static_cast<float>(0.75 * Coords::kUnitsPerMeter);  // a part's bolts sit within that of its origin
                    boltsDrawn = PartSets::DrawnBolts(*set, a_part.object, *items, a_part.position, kAround, [](std::uint32_t a_model) {
                        const auto*   model = ModelView::Get(a_model);
                        std::uint32_t n = 0;
                        if (model) {
                            for (const auto& mesh : model->meshes) {
                                n += PartSets::IsBoltMesh(mesh.name) ? 1 : 0;
                            }
                        }
                        return n;
                    });
                }
            }
            return JsonObject{ { "name", a_part.name }, { "attached", attached }, { "drawnOnCar", drawn }, { "pieces", pieces }, { "boltsDrawn", boltsDrawn }, { "installed", a_part.Installed() }, { "bolted", a_part.Bolted() },
                { "damaged", (a_part.flags & Protocol::kPartDamaged) != 0 }, { "placed", a_part.Placed() }, { "bolts", a_part.bolts },
                { "boltsTight", a_part.boltsTight }, { "stages", a_part.stages }, { "allTight", a_part.AllTight() },
                { "boltsOut", a_part.BoltsOut() }, { "tightness", a_part.tightness }, { "tightnessFull", a_part.tightnessFull },
                { "x", a_part.position[0] }, { "y", a_part.position[1] }, { "z", a_part.position[2] } };
        }

        // pr.pose's marks: each part's and piece's pose when last marked, by AttachedPart.part.
        std::unordered_map<std::uint32_t, Protocol::AttachedPart> poseMarks;

        // Whether Skyrim's node for an entry is where MSC has it (its pose relative to the body) and shown as MSC shows it.
        bool NodeMatches(const RE::NiNode& a_node, const Protocol::AttachedPart& a_part)
        {
            float m[3][3];
            Coords::ToMatrix({ a_part.rotation[0], a_part.rotation[1], a_part.rotation[2], a_part.rotation[3] }, m);
            for (int r = 0; r < 3; r++) {
                for (int c = 0; c < 3; c++) {
                    if (std::fabs(a_node.local.rotate.entry[r][c] - m[r][c]) > 0.002f) {
                        return false;
                    }
                }
            }
            const auto& t = a_node.local.translate;
            if (std::fabs(t.x - a_part.translation[0]) > 0.05f || std::fabs(t.y - a_part.translation[1]) > 0.05f ||
                std::fabs(t.z - a_part.translation[2]) > 0.05f) {
                return false;
            }
            return a_node.GetAppCulled() == ((a_part.flags & Protocol::kPartVisible) == 0);
        }

        // The pose Skyrim's node for an entry was last given (VehicleView's applied PartSet), or null when Skyrim has no
        // node for it: what the probe reports and measures, so a Skyrim that stopped posing pieces fails it.
        const Protocol::AttachedPart* Applied(const Protocol::AttachedPart& a_part)
        {
            return VehicleView::EntryNode(a_part.part) ? VehicleView::EntryPose(a_part.part) : nullptr;
        }

        // One entry of the PartSet (a part or one of its pieces) as Skyrim draws it, and how far Skyrim's node moved
        // since pr.pose marked it. matches: Skyrim's node is where MSC has it now (MSC's fresh pose, within the
        // tolerance, or the one Skyrim applied is MSC's from the same frame or the one before).
        JsonObject DescribePose(const Protocol::AttachedPart& a_part, bool& a_matches, PartSets::Moved& a_moved)
        {
            JsonObject  out{ { "id", static_cast<double>(a_part.part) }, { "model", static_cast<double>(a_part.model) } };
            const auto* model = a_part.model ? ModelView::Get(a_part.model) : nullptr;
            out.Set("object", model ? model->name : std::string{});
            const auto* node = VehicleView::EntryNode(a_part.part);
            const auto* applied = Applied(a_part);
            const auto& pose = applied ? *applied : a_part;
            out.Set("x", pose.translation[0]);
            out.Set("y", pose.translation[1]);
            out.Set("z", pose.translation[2]);
            out.Set("qx", pose.rotation[0]);
            out.Set("qy", pose.rotation[1]);
            out.Set("qz", pose.rotation[2]);
            out.Set("qw", pose.rotation[3]);
            const bool visible = (a_part.flags & Protocol::kPartVisible) != 0;
            const auto lag = applied ? PartSets::Between(*applied, a_part) : PartSets::Moved{};
            // Skyrim's node against MSC's pose now: a piece moving that frame may be a frame behind (a bolt turns a
            // stage in 0.28 s), so within a unit and 10 degrees; a node left behind for good fails.
            a_matches = node ? applied && NodeMatches(*node, *applied) && lag.units < 1.0f && lag.degrees < 10.0f : !visible || a_part.model == 0;
            out.Set("drawn", node != nullptr && !node->GetAppCulled());
            out.Set("matches", a_matches);
            out.Set("behindMsc", lag.units);
            a_moved = {};
            if (const auto it = poseMarks.find(a_part.part); it != poseMarks.end() && applied) {
                a_moved = PartSets::Between(it->second, *applied);
                out.Set("moved", a_moved.units);
                out.Set("turned", a_moved.degrees);
            }
            return out;
        }

        const Parts::Part& FindPart(std::string_view a_name)
        {
            const auto& table = PartTable::Get();
            if (table.Size() == 0) {
                throw Error("MSC hasn't reported any Satsuma part (it does while it has the player)");
            }
            const auto* part = table.Find(a_name);
            if (!part) {
                std::string names;
                for (const auto& [key, p] : table.All()) {
                    if (Parts::Key(p.name).starts_with(Parts::Key(a_name)) || names.size() < 200) {
                        names += (names.empty() ? "" : ", ") + p.name;
                    }
                }
                throw Error(std::format("no one Satsuma part named '{}' (MSC has {}: {})", a_name, table.Size(), names));
            }
            return *part;
        }

        // MSC's floor jack or engine hoist as MSC last reported it (ToolState).
        JsonObject DescribeTool(const Tools::Tool& a_tool)
        {
            return JsonObject{ { "tool", Tools::Name(a_tool.tool) }, { "placed", a_tool.Placed() }, { "raised", a_tool.Raised() },
                { "held", a_tool.Held() }, { "atLoad", a_tool.AtLoad() }, { "hooked", a_tool.Hooked() }, { "hookBolted", a_tool.HookBolted() }, { "lift", a_tool.lift },
                { "tightness", a_tool.tightness }, { "tightnessFull", a_tool.tightnessFull }, { "heading", a_tool.heading * 57.29578f },
                { "x", a_tool.position[0] }, { "y", a_tool.position[1] }, { "z", a_tool.position[2] },
                { "pointX", a_tool.point[0] }, { "pointY", a_tool.point[1] }, { "pointZ", a_tool.point[2] } };
        }

        const Tools::Tool& FindTool(std::string_view a_name)
        {
            const auto which = Tools::Named(a_name);
            if (which == 0) {
                throw Error(std::format("no tool named '{}': jack or hoist", a_name));
            }
            const auto* tool = ToolTable::Get().Find(which);
            if (!tool) {
                throw Error(std::format("MSC hasn't reported its {} (it does while it has the player)", Tools::Name(which)));
            }
            return *tool;
        }

        // [Test] MSC=1: the session is ready once MSC has the player standing on its island and has gone quiet sending
        // its models (about 190 MB at a link-up: tests start on a quiet link and a steady frame rate).
        struct Readiness
        {
            bool          msc = false;
            float         standing = 0.0f;  // seconds MSC has had him standing
            float         quiet = 0.0f;     // seconds since the last model chunk
            float         unowned = 0.0f;   // seconds MSC hasn't had him, for a handover of our own
            std::uint32_t chunks = 0;
            bool          logged = false;
        } g_ready;

        float FrameSeconds()
        {
            const float delta = RE::GetSecondsSinceLastFrame();
            return delta > 0.0f && delta < 1.0f ? delta : 1.0f / 60.0f;
        }

        void Arrived(const SkseTestKit::Settings& a_settings)
        {
            const auto msc = a_settings.values.find("MSC");
            g_ready = {};
            g_ready.msc = msc != a_settings.values.end() && msc->second == "1";
        }

        bool MscReady()
        {
            if (!g_ready.msc) {
                return true;
            }
            const float delta = FrameSeconds();
            if (!PlayerSync::Owned()) {
                // Play mode hands the player over by itself once the save has settled and MSC is in its game; ask
                // again as F10 does should it have given up (MSC came up after Skyrim, say).
                g_ready.standing = 0.0f;
                g_ready.unowned += delta;
                if (g_ready.unowned >= kHandAgain && LinkService::Get().IsUp()) {
                    g_ready.unowned = 0.0f;
                    SKSE::log::info("test kit: asking MSC to take the player ([Test] MSC=1)");
                    PlayerSync::DebugHandOver();
                }
                return false;
            }
            g_ready.unowned = 0.0f;
            if (!PlayerSync::Standing()) {
                return false;
            }
            g_ready.standing += delta;
            if (const auto chunks = ModelView::Chunks(); chunks != g_ready.chunks) {
                g_ready.chunks = chunks;
                g_ready.quiet = 0.0f;
            } else {
                g_ready.quiet += delta;
            }
            if (g_ready.quiet < kModelQuiet && g_ready.standing < kModelWait) {
                return false;
            }
            if (!g_ready.logged) {
                g_ready.logged = true;
                SKSE::log::info("test kit: MSC has the player, {} model chunks from it{}", g_ready.chunks,
                    g_ready.quiet >= kModelQuiet ? "" : ", still coming");
            }
            return true;
        }

        void RequireMsc()
        {
            if (!PlayerSync::Owned()) {
                throw Error("MSC doesn't have the player: pr.msc first");
            }
        }

        // Vehicle names as the kit's commands take them, by kVehicle* id - 1.
        constexpr std::array<std::string_view, Protocol::kVehicleCount> kVehicles{ "van", "moped", "kekmet", "gifu", "satsuma" };

        std::uint32_t VehicleId(std::string_view a_name)
        {
            if (a_name.empty()) {
                return Protocol::kVehicleHayosiko;
            }
            for (std::uint32_t i = 0; i < kVehicles.size(); i++) {
                if (kVehicles[i] == a_name) {
                    return i + 1;
                }
            }
            throw Error(std::format("no vehicle '{}' (van, moped, kekmet, gifu, satsuma)", a_name));
        }

        // A vehicle's heading as a reference's angle z (0 north, clockwise): its local +Y (forward) turned by its
        // rotation.
        double Heading(const float (&a_q)[4])
        {
            const double x = a_q[0], y = a_q[1], z = a_q[2], w = a_q[3];
            const double fx = 2.0 * (x * y - w * z);
            const double fy = 1.0 - 2.0 * (x * x + z * z);
            return std::atan2(fx, fy);
        }

        Json Point(const float (&a_point)[3])
        {
            return JsonObject{ { "x", a_point[0] }, { "y", a_point[1] }, { "z", a_point[2] } };
        }

        Json DescribeBay()
        {
            const auto& last = Garage::LastBay();
            const auto& d = last.done;
            JsonObject  json{ { "moved", Garage::SatsumaMoved() }, { "requests", static_cast<double>(Garage::BayRequests()) }, { "answers", static_cast<double>(last.count) } };
            if (const auto bay = Garage::Bay()) {
                json["bay"] = JsonObject{ { "x", bay->position.x }, { "y", bay->position.y }, { "z", bay->position.z }, { "heading", bay->heading } };
            }
            if (last.count > 0) {
                json["last"] = JsonObject{ { "request", static_cast<double>(d.request) }, { "asked", static_cast<double>(d.asked) }, { "generation", static_cast<double>(d.generation) }, { "body", d.body != 0 }, { "slotted", static_cast<double>(d.slotted) },
                    { "floor", static_cast<double>(d.floor) }, { "missed", static_cast<double>(d.missed) }, { "vehicles", static_cast<double>(d.vehicles) } };
            }
            return json;
        }

        // What the kit says about a vehicle MSC has on the island: where, how fast, drawn or not, which of its
        // model's lights are on.
        Json DescribeVehicle(std::uint32_t a_id, const Protocol::VehicleState& a_state, bool a_parts = true)
        {
            const float speed = std::sqrt(a_state.velocity[0] * a_state.velocity[0] + a_state.velocity[1] * a_state.velocity[1] +
                                          a_state.velocity[2] * a_state.velocity[2]);
            JsonObject out{ { "vehicle", std::string(kVehicles[a_id - 1]) }, { "position", Point(a_state.position) },
                { "heading", Heading(a_state.rotation) * 57.29578 },
                // Its up axis' height (1 on its wheels, 0 on its side, -1 on its roof): z of the rotation applied to up.
                { "upZ", 1.0 - 2.0 * (a_state.rotation[0] * a_state.rotation[0] + a_state.rotation[1] * a_state.rotation[1]) },
                { "speed", speed }, { "driven", (a_state.flags & Protocol::kVehicleDriven) != 0 },
                { "drawn", VehicleView::Node(a_id) != nullptr }, { "engine", (a_state.flags & Protocol::kVehicleEngine) != 0 },
                { "cranking", (a_state.flags & Protocol::kVehicleCranking) != 0 }, { "electrics", (a_state.flags & Protocol::kVehicleElectrics) != 0 },
                { "starterWired", (a_state.flags & Protocol::kVehicleStarterWired) != 0 } };
            if (!std::isnan(a_state.fuel)) {
                out.Set("fuel", a_state.fuel);  // litres in its tank as MSC has it
            }
            Protocol::VehicleState box{};
            Hitbox::Box            shape{};
            out.Set("solid", Hitbox::Where(a_id, box, shape));
            auto parts = a_parts ? std::make_unique<Protocol::VehicleParts>() : nullptr;  // 8 KB: not for every frame a camera follows it
            if (parts && LinkService::Get().ReadVehicleParts(a_id, *parts) && parts->vehicle == a_id) {
                JsonArray on;
                if (const auto* lights = ModelView::Lights(parts->model)) {
                    for (std::size_t i = 0; i < lights->size() && i < 32; i++) {
                        if (parts->lights & (1u << i)) {
                            on.emplace_back(static_cast<int>((*lights)[i].role));
                        }
                    }
                }
                out.Set("lightsMask", static_cast<double>(parts->lights));
                out.Set("lightRolesOn", std::move(on));
                out.Set("lowLevel", parts->lowLevel);
                out.Set("highLevel", parts->highLevel);
            }
            if (a_id == Protocol::kVehicleSatsuma) {
                auto set = std::make_unique<Protocol::PartSet>();  // 45 KB, like the parts above
                if (LinkService::Get().ReadPartSet(*set) && set->vehicle == a_id) {
                    std::uint32_t pending = 0, visible = 0, pieces = 0, piecesVisible = 0;
                    for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                        const auto& part = set->parts[i];
                        const bool  shown = (part.flags & Protocol::kPartVisible) != 0;
                        pending += part.model == 0 ? 1 : 0;
                        if (PartSets::IsPiece(part)) {
                            pieces++;
                            piecesVisible += shown ? 1 : 0;
                        } else {
                            visible += shown ? 1 : 0;
                        }
                    }
                    out.Set("attached", static_cast<double>(set->count - pieces));  // parts; their moving pieces apart
                    out.Set("pieces", static_cast<double>(pieces));
                    out.Set("unread", static_cast<double>(pending));
                    out.Set("waiting", static_cast<double>(VehicleView::PartsWaiting(a_id)));
                    // every part and piece MSC shows
                    out.Set("allDrawn", pending == 0 && VehicleView::PartsDrawn(a_id) == visible && VehicleView::PiecesDrawn(a_id) == piecesVisible);
                }
                out.Set("partsDrawn", static_cast<double>(VehicleView::PartsDrawn(a_id)));
                out.Set("piecesDrawn", static_cast<double>(VehicleView::PiecesDrawn(a_id)));
            }
            return out;
        }

        // The Satsuma built and steady: every part on it drawn from its model, MSC done putting parts on, nothing changed
        // for 2 s (pr.satsuma, and the Workshop's build entries). Poll it every frame from a_from on; the state when
        // it's steady, else nothing.
        struct SatsumaSteady
        {
            double        steadySince = -1.0;
            std::uint32_t attached = ~0u;
            std::uint32_t drawn = ~0u;

            std::optional<Protocol::VehicleState> Poll(double a_now)
            {
                Protocol::VehicleState state{};
                auto                   set = std::make_unique<Protocol::PartSet>();
                if (!LinkService::Get().ReadVehicle(Protocol::kVehicleSatsuma, state) || !(state.flags & Protocol::kVehicleValid) ||
                    !VehicleView::Node(Protocol::kVehicleSatsuma) || !LinkService::Get().ReadPartSet(*set) || set->vehicle != Protocol::kVehicleSatsuma) {
                    steadySince = -1.0;
                    return std::nullopt;
                }
                const auto now = VehicleView::PartsDrawn(Protocol::kVehicleSatsuma) + VehicleView::PiecesDrawn(Protocol::kVehicleSatsuma);
                bool       unread = false;
                for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                    unread = unread || set->parts[i].model == 0;
                }
                // Every part's model read and arrived (a door is 20 MB of chunks), and nothing changed for 2 s.
                // MSC still putting parts on (kPartSetBuilding): a run of parts that don't go on, or the
                // engine built on its loose block, changes nothing on the car for a while.
                if (unread || (set->flags & Protocol::kPartSetBuilding) != 0 || VehicleView::PartsWaiting(Protocol::kVehicleSatsuma) > 0 ||
                    set->count != attached || now != drawn) {
                    attached = set->count;
                    drawn = now;
                    steadySince = a_now;
                    return std::nullopt;
                }
                if (a_now - steadySince < 2.0) {
                    return std::nullopt;
                }
                return state;
            }
        };

        // A called vehicle standing in Skyrim's world: drawn, solid and still for 1 s (it drops in and settles first).
        struct VehicleStill
        {
            float still = 0.0f;

            std::optional<Protocol::VehicleState> Poll(std::uint32_t a_id)
            {
                Protocol::VehicleState state{};
                Hitbox::Box            box{};
                if (!Hitbox::Where(a_id, state, box) || !VehicleView::Node(a_id)) {
                    still = 0.0f;
                    return std::nullopt;
                }
                const float speed = std::hypot(state.velocity[0], state.velocity[1]);
                still = speed < 20.0f ? still + FrameSeconds() : 0.0f;
                if (still < 1.0f) {
                    return std::nullopt;
                }
                return state;
            }
        };

        // MSC's needs as its PlayerState has them (0..100, 0 the good end; drunk 0..8).
        Json DescribeNeeds()
        {
            Protocol::PlayerState state{};
            if (!LinkService::Get().ReadPlayer(state) || !(state.flags & Protocol::kPlayerNeeds)) {
                throw Error("MSC hasn't sent its needs yet");
            }
            const auto& n = state.needs;
            return JsonObject{ { "thirst", n[Protocol::kNeedThirst] }, { "hunger", n[Protocol::kNeedHunger] }, { "stress", n[Protocol::kNeedStress] },
                { "urine", n[Protocol::kNeedUrine] }, { "fatigue", n[Protocol::kNeedFatigue] }, { "dirtiness", n[Protocol::kNeedDirtiness] },
                { "drunk", n[Protocol::kNeedDrunk] } };
        }

        // The Workshop's action for calling vehicle a_id (kVehicle* and kWorkshopCall* go in the same order).
        WorkshopMenu::Action CallAction(std::uint32_t a_id)
        {
            static_assert(Protocol::kWorkshopCallVan == Protocol::kVehicleHayosiko && Protocol::kWorkshopCallMoped == Protocol::kVehicleJonnez &&
                          Protocol::kWorkshopCallKekmet == Protocol::kVehicleKekmet && Protocol::kWorkshopCallGifu == Protocol::kVehicleGifu &&
                          Protocol::kWorkshopCallSatsuma == Protocol::kVehicleSatsuma);
            return static_cast<WorkshopMenu::Action>(a_id);
        }

        // What came of a Workshop action already sent (by the menu or WorkshopMenu::Do), polled every frame: MSC's
        // answer, and then what it did. A vehicle call answers once the vehicle stands still in Skyrim's world (as
        // pr.vehicle, with workshop "ok" or "refused"), the needs once MSC's next PlayerState has them (as pr.needs),
        // the build, the ready and the repair once the Satsuma has settled (as pr.vehicle satsuma), the bring-home ones with
        // MSC's GarageDone (as pr.garage).
        struct WorkshopWait
        {
            using Action = WorkshopMenu::Action;

            Action        action = Action::None;
            std::uint32_t before = 0;  // the answers counted before it was sent
            double        answeredAt = -1.0;
            bool          ok = false;
            VehicleStill  vehicle;
            SatsumaSteady satsuma;

            static std::uint32_t Count(Action a_action)
            {
                return WorkshopMenu::BayRequest(a_action) != 0 ? Garage::LastBay().count : WorkshopMenu::LastDone().count;
            }

            explicit WorkshopWait(Action a_action) : action(a_action), before(Count(a_action)) {}

            std::optional<Json> Poll(Call& a_call)
            {
                if (const auto asked = WorkshopMenu::BayRequest(action); asked != 0) {
                    if (Garage::LastBay().count == before || Garage::LastBay().done.asked != asked) {
                        return std::nullopt;
                    }
                    return DescribeBay();
                }
                if (answeredAt < 0.0) {
                    const auto& last = WorkshopMenu::LastDone();
                    if (last.count == before || last.done.action != static_cast<std::uint32_t>(action)) {
                        return std::nullopt;
                    }
                    answeredAt = a_call.Seconds();
                    ok = last.done.result == Protocol::kWorkshopDoneOk;
                }
                const char* result = ok ? "ok" : "refused";
                const auto  value = static_cast<std::uint32_t>(action);
                if (value >= Protocol::kWorkshopCallVan && value <= Protocol::kWorkshopCallSatsuma) {
                    // A frame or two for MSC's VehicleState to say where the call put it.
                    const auto state = a_call.Seconds() - answeredAt < 0.3 ? std::nullopt : vehicle.Poll(value);
                    if (!state) {
                        if (!ok && a_call.Seconds() - answeredAt > 3.0) {
                            return JsonObject{ { "workshop", result } };  // refused, and nothing of it on the island
                        }
                        return std::nullopt;
                    }
                    Json out = DescribeVehicle(value, *state);
                    out["workshop"] = result;
                    return out;
                }
                if (!ok) {
                    return JsonObject{ { "workshop", result } };
                }
                if (action == Action::FillNeeds) {
                    if (a_call.Seconds() - answeredAt < 0.5) {
                        return std::nullopt;  // MSC's next PlayerState
                    }
                    Json out = DescribeNeeds();
                    out["workshop"] = result;
                    return out;
                }
                if (action != Action::BuildSatsuma && action != Action::ReadySatsuma && action != Action::RepairSatsuma) {
                    // Done at once (the spawns, the tyres): a moment for what it made to settle.
                    return a_call.Seconds() - answeredAt < 1.0 ? std::nullopt : std::optional<Json>(JsonObject{ { "workshop", result } });
                }
                // The build, the ready and the repair: steady once MSC has started on the car (a second after its answer).
                if (a_call.Seconds() - answeredAt < 1.0) {
                    return std::nullopt;
                }
                const auto state = satsuma.Poll(a_call.Seconds());
                if (!state) {
                    return std::nullopt;
                }
                Json out = DescribeVehicle(Protocol::kVehicleSatsuma, *state);
                out["workshop"] = result;
                return out;
            }
        };

        std::int32_t Gold()
        {
            auto* player = RE::PlayerCharacter::GetSingleton();
            return player ? player->GetGoldAmount() : -1;
        }

        // The player's bounty in Whiterun Hold (Riverwood's, where Teimo's stall is).
        std::int32_t WhiterunBounty()
        {
            auto* player = RE::PlayerCharacter::GetSingleton();
            auto* data = RE::TESDataHandler::GetSingleton();
            auto* hold = data ? data->LookupForm<RE::TESFaction>(0x000267EA, "Skyrim.esm"sv) : nullptr;
            return player && hold ? player->GetCrimeGoldValue(hold) : -1;
        }

        Json DescribeTeimo()
        {
            const auto s = Teimo::Describe();
            return JsonObject{ { "found", s.found }, { "loaded", s.loaded }, { "drawn", s.drawn }, { "model", static_cast<double>(s.model) },
                { "x", s.position.x }, { "y", s.position.y }, { "z", s.position.z }, { "heading", s.heading * 57.29578 },
                { "distance", s.distance }, { "offPlayer", s.offPlayer * 57.29578 }, { "visiting", s.visiting }, { "lines", static_cast<double>(s.lines) }, { "lastClip", s.lastClip },
                { "lastTopic", s.lastTopic }, { "lastAt", s.lastAt }, { "caption", s.caption }, { "billCount", static_cast<double>(s.billCount) },
                { "billTotal", s.billTotal }, { "paid", static_cast<double>(s.paid) }, { "paidTotal", s.paidTotal }, { "lastPaid", s.lastPaid }, { "stolen", static_cast<double>(s.stolen) },
                { "bounty", static_cast<double>(s.bounty) }, { "shorts", static_cast<double>(s.shorts) }, { "money", s.money },
                { "stallSent", static_cast<double>(s.stallSent) }, { "gold", static_cast<double>(Gold()) }, { "crimeGold", static_cast<double>(WhiterunBounty()) },
                { "hits", static_cast<double>(s.hits) }, { "fighting", s.fighting }, { "faceNpc", static_cast<double>(s.faceNpc) },
                { "fleeing", s.fleeing }, { "offSpot", s.offSpot }, { "angle", s.angle * 57.29578 }, { "snaps", static_cast<double>(s.snaps) },
                { "stops", static_cast<double>(s.stops) }, { "hostile", s.hostile }, { "angry", s.angry }, { "dressed", s.dressed },
                { "dressings", static_cast<double>(s.dressings) }, { "faceAgain", static_cast<double>(s.faceAgain) }, { "offHome", s.offHome * 57.29578 }, { "stallFwd", s.stallFwd }, { "kumpoFights", static_cast<double>(s.kumpoFights) },
                { "arrivals", static_cast<double>(s.arrivals) }, { "poses", static_cast<double>(s.poses) }, { "frames", static_cast<double>(s.frames) }, { "between", static_cast<double>(s.between) },
                { "moved", static_cast<double>(s.moved) }, { "lookYaw", s.lookYaw * 57.29578 }, { "lookPitch", s.lookPitch * 57.29578 },
                { "lookBones", static_cast<double>(s.lookBones) }, { "faceOff", s.faceOff < 0.0f ? -1.0 : s.faceOff * 57.29578 },
                { "facePitch", s.facePitch * 57.29578 }, { "kumpoPitch", s.kumpoPitch * 57.29578 },
                { "pitchOff", (s.facePitch - s.kumpoPitch) * 57.29578 },
                { "bodyOff", s.bodyOff }, { "hipsOff", s.hipsOff < 0.0f ? -1.0 : s.hipsOff * 57.29578 } };
        }

        // A line for MSC's spike commands (msc/src/Spike/SpikeHost.cs: drunk 2, lightson 1, time 6, ...) over the link.
        bool SendToMsc(const std::string& a_line)
        {
            const auto payload = LookAt::Encode(a_line);
            return LinkService::Get().Send(Protocol::MessageType::DebugCommand, payload.data(), static_cast<std::uint32_t>(payload.size()));
        }

        Json DescribeHit(const HitTest::AttackRow& a_row)
        {
            const auto& h = a_row.result;
            if (a_row.hit == 0) {  // the check across scenarios
                return JsonObject{ { "scenario", a_row.name }, { "pass", a_row.verdict.pass }, { "note", a_row.verdict.note } };
            }
            return JsonObject{ { "scenario", a_row.name }, { "hit", a_row.hit }, { "target", a_row.target }, { "landed", h.landed }, { "drunk", h.drunk },
                { "unarmed", h.unarmed }, { "speed", h.speed }, { "mass", h.mass }, { "sneak", h.sneak }, { "level", h.level }, { "armor", h.armor },
                { "expected", a_row.expected }, { "damage", h.damage }, { "before", h.before }, { "after", h.after }, { "drop", h.before - h.after },
                { "pass", a_row.verdict.pass }, { "note", a_row.verdict.note } };
        }

        // PerkeleRim's in-game tests (scenarios/README.md), each a scenario whose rows go to skytest run's CSV; the game
        // logic is in skse/src/debug/HitTest.cpp and skse/src/vehicle/HitboxTest.cpp.
        void AddTests()
        {
            SkseTestKit::AddScenario("pr.hits", "[scenarios] [target=<hex form id>]",
                "The hit test: punches and throws at a Whiterun guard (or target=, an actor base) placed just ahead with its AI off, for "
                "protocol/cpp/hit_test.h's scenarios (all, or a list: punch,bottle,junk,drunk,drunk-bottle,drunker-bottle); hands the player "
                "to MSC first if needed. A row per attack (damage cast against damage.h, health dropped, pass), the counts as the answer",
                [](Call& a_call) -> Step {
                    std::uint32_t target = 0;
                    if (const auto text = a_call.Text("target"); !text.empty()) {
                        try {
                            target = static_cast<std::uint32_t>(std::stoul(text, nullptr, 16));
                        } catch (...) {
                            throw Error("target is an actor base's form id in hex");
                        }
                    }
                    if (const auto refusal = HitTest::Begin(a_call.Text("scenarios", "all"), target); !refusal.empty()) {
                        throw Error(refusal);
                    }
                    a_call.DefaultTimeout(600.0);
                    return [drop = Dropping([] { HitTest::Stop("its request went away (a timeout, or the client stopped)"); })](
                               Call& a_call) -> std::optional<Json> {
                        while (const auto row = HitTest::NextRow()) {
                            a_call.Row(DescribeHit(*row));
                        }
                        if (HitTest::Running()) {
                            return std::nullopt;
                        }
                        const auto& r = HitTest::Last();
                        if (!r.done) {
                            throw Error(r.stopped.empty() ? "the hit test was stopped before its end" : r.stopped);
                        }
                        return JsonObject{ { "rows", r.rows }, { "passed", r.passed }, { "failed", r.rows - r.passed } };
                    };
                });

            SkseTestKit::AddScenario("pr.hitbox", "",
                "The hitbox test: calls the van in front of Kumpo (MSC has him, on foot), then for a minute two archers' 12 arrows at him (8 "
                "through the van, 4 from the side) and a melee bandit behind it; a row per log line, the counts as the answer",
                [](Call& a_call) -> Step {
                    if (const auto refusal = HitboxTest::Begin(); !refusal.empty()) {
                        throw Error(refusal);
                    }
                    a_call.DefaultTimeout(300.0);
                    return [drop = Dropping([] { HitboxTest::Stop("its request went away (a timeout, or the client stopped)"); })](
                               Call& a_call) -> std::optional<Json> {
                        while (const auto note = HitboxTest::NextNote()) {
                            a_call.Row(JsonObject{ { "seconds", note->seconds }, { "what", note->what } });
                        }
                        if (HitboxTest::Running()) {
                            if (!PlayerSync::Owned()) {
                                HitboxTest::Stop("Skyrim has the player back");  // its update runs only while MSC has him
                            }
                            return std::nullopt;
                        }
                        const auto& r = HitboxTest::Last();
                        if (!r.done) {
                            throw Error(r.stopped.empty() ? "the hitbox test was stopped before its end" : r.stopped);
                        }
                        return JsonObject{ { "through", r.through }, { "throughStopped", r.throughStopped }, { "throughOnKumpo", r.throughOnKumpo },
                            { "side", r.side }, { "sideOnKumpo", r.sideOnKumpo }, { "vanHits", r.vanHits }, { "meleeClosest", r.meleeClosest },
                            { "meleeInside", r.meleeInside }, { "samples", r.samples }, { "meleeDeepest", r.meleeDeepest },
                            { "obstaclesAtStart", r.obstaclesAtStart }, { "obstaclesAtEnd", r.obstaclesAtEnd } };
                    };
                });
        }

        // PerkeleRim's commands on the kit's command pipe (docs/DEV_SETUP.md, "Test sessions").
        void AddCommands()
        {
            SkseTestKit::AddTask("pr.msc", "[on]",
                "Hands the player to MSC (on=true, the default) or back to Skyrim, as F10 does; answers once it's done (for MSC: once it "
                "stands him on its island)",
                [](Call& a_call) -> Step {
                    const bool want = a_call.Flag("on", true);
                    if (want && !PlayerSync::Owned() && !LinkService::Get().IsUp()) {
                        throw Error("MSC isn't linked (not running, or still starting): nothing to hand the player to");
                    }
                    a_call.DefaultTimeout(120.0);  // a save's first handover walks Kumpo to the garage
                    auto asked = std::make_shared<double>(-1e9);  // a_call.Seconds() when it last asked
                    return [want, asked](Call& a_call) -> std::optional<Json> {
                        if (PlayerSync::Owned() == want && (!want || PlayerSync::Standing())) {
                            return JsonObject{ { "msc", want }, { "seated", PlayerSync::Seated() } };
                        }
                        if (PlayerSync::Owned() == want || a_call.Seconds() - *asked < 5.0) {
                            return std::nullopt;  // handed over, MSC's first pose still to come; or a moment after asking
                        }
                        *asked = a_call.Seconds();  // a handover takes a moment, and play mode may be about to do it itself
                        if (want) {
                            PlayerSync::DebugHandOver();
                        } else {
                            PlayerSync::DebugTakeBack();
                        }
                        return std::nullopt;
                    };
                });

            SkseTestKit::AddTask("pr.send", "<line...>",
                "Sends a line to MSC's debug commands over the link (msc/src/Spike/SpikeHost.cs: drunk 2, lightson 1, time 6, goto <name>, "
                "hold 0, ...); answers once it went (what MSC did is in its PerkeleRim_spike.log)",
                [](Call& a_call) -> Step {
                    auto line = a_call.Text("line");
                    if (line.empty()) {
                        throw Error("no line to send");
                    }
                    if (!LinkService::Get().IsUp()) {
                        throw Error("MSC isn't linked");
                    }
                    a_call.DefaultTimeout(5.0);
                    return [line](Call&) -> std::optional<Json> {
                        if (!SendToMsc(line)) {
                            return std::nullopt;  // the ring is full: next frame
                        }
                        SKSE::log::info("test kit: sent MSC '{}'", line);
                        return JsonObject{ { "sent", line } };
                    };
                });

            SkseTestKit::AddTask("pr.models", "[quiet=<s>]",
                "Waits for MSC's models: answers once model chunks have come and then none for quiet seconds (8: MSC logs its stretch of frames after 5), with how many came and "
                "the seconds from the request to the last (after pr.send models again, say)",
                [](Call& a_call) -> Step {
                    const double quiet = a_call.Number("quiet", 8.0);
                    if (quiet <= 0.0 || quiet > 60.0) {
                        throw Error("quiet is over 0, up to 60 seconds");
                    }
                    a_call.DefaultTimeout(300.0);
                    struct Seen
                    {
                        std::uint32_t start = ModelView::Chunks();
                        std::uint32_t last = start;
                        double        lastAt = 0.0;
                    };
                    return [quiet, seen = std::make_shared<Seen>()](Call& a_call) -> std::optional<Json> {
                        if (const auto chunks = ModelView::Chunks(); chunks != seen->last) {
                            seen->last = chunks;
                            seen->lastAt = a_call.Seconds();
                        }
                        if (seen->last == seen->start || a_call.Seconds() - seen->lastAt < quiet) {
                            return std::nullopt;
                        }
                        return JsonObject{ { "chunks", static_cast<double>(seen->last - seen->start) }, { "seconds", seen->lastAt } };
                    };
                });

            SkseTestKit::AddTask("pr.key", "<key> [seconds=<s>]",
                "Holds one of MSC's keys (a Unity KeyCode number: 93 is ] to call the van, 91 [ the moped, 104 H to punch) for seconds (0.3) "
                "on top of what the keyboard holds, while MSC has the player; answers once it's let go",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const double key = a_call.Number("key");
                    const double seconds = a_call.Number("seconds", 0.3);
                    if (key < 0 || key >= 512 || key != std::floor(key)) {
                        throw Error("key is a Unity KeyCode number, 0 to 511");
                    }
                    if (seconds <= 0.0 || seconds > 30.0) {
                        throw Error("seconds is over 0, up to 30");
                    }
                    const auto code = static_cast<std::uint16_t>(key);
                    PlayerSync::DebugHold(code, true);
                    a_call.DefaultTimeout(seconds + 10.0);
                    return [code, seconds, drop = Dropping([code] { PlayerSync::DebugHold(code, false); })](Call& a_call) -> std::optional<Json> {
                        if (a_call.Seconds() < seconds) {
                            return std::nullopt;
                        }
                        PlayerSync::DebugHold(code, false);
                        return JsonObject{ { "key", static_cast<int>(code) }, { "held", a_call.Seconds() } };
                    };
                });

            SkseTestKit::AddTask("pr.mscshot", "<name>",
                "My Summer Car's own view as a PNG, <name>_msc.png in the folder F11 saves to (Documents/My Games/PerkeleRim/Screenshots "
                "or the ini's ScreenshotDir), while MSC has the player; answers with its path once MSC has saved it",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const auto name = a_call.Text("name");
                    if (name.empty() || name.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-") != std::string::npos) {
                        throw Error("name is letters, digits, '.', '_' and '-'");
                    }
                    const auto path = Shot::AskMsc(name);
                    if (path.empty()) {
                        throw Error("MSC's view couldn't be asked for (not linked, or no screenshot folder)");
                    }
                    a_call.DefaultTimeout(15.0);
                    return [path, last = std::uintmax_t{ 0 }](Call&) mutable -> std::optional<Json> {
                        std::error_code error;
                        const auto size = std::filesystem::exists(path, error) ? std::filesystem::file_size(path, error) : 0;
                        if (error || size == 0 || size != last) {  // not there yet, or still being written
                            last = error ? 0 : size;
                            return std::nullopt;
                        }
                        const auto text = path.u8string();
                        return JsonObject{ { "path", std::string(reinterpret_cast<const char*>(text.data()), text.size()) } };
                    };
                });

            SkseTestKit::AddTask("pr.wheel", "<notches> [every=<s>]",
                "Turns MSC's scroll wheel by notches (positive away from you: MSC tightens the bolt its tools are on, negative "
                "loosens it), one notch every seconds (0.35: MSC turns a bolt one stage per 0.28 s), while MSC has the player; "
                "answers once the last went",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const double notches = a_call.Number("notches");
                    const double every = a_call.Number("every", 0.35);
                    if (notches == 0 || std::abs(notches) > 64 || notches != std::floor(notches)) {
                        throw Error("notches is a whole number, -64 to 64, not 0");
                    }
                    if (every < 0.02 || every > 5.0) {
                        throw Error("every is 0.02 to 5 seconds");
                    }
                    const int total = static_cast<int>(std::abs(notches)), step = notches > 0 ? 1 : -1;
                    a_call.DefaultTimeout(total * every + 10.0);
                    return [total, step, every, done = 0](Call& a_call) mutable -> std::optional<Json> {
                        while (done < total && a_call.Seconds() >= done * every) {
                            PlayerSync::DebugWheel(step);
                            done++;
                        }
                        if (done < total) {
                            return std::nullopt;
                        }
                        return JsonObject{ { "notches", total * step } };
                    };
                });

            SkseTestKit::AddTask("pr.shout", "[words] [shout=<hex form id>] [seconds=<s>]",
                "Tells MSC the player shouted, as Combat does when a shout is released (PlayerShout: Whirlwind Sprint, 0002F7BA, unless "
                "shout=; words 1 to 3, 3 by default), while MSC has the player; answers seconds (2) later with how far the player went, "
                "flat, in metres (moved)",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const double words = a_call.Number("words", 3.0);
                    const double seconds = a_call.Number("seconds", 2.0);
                    if (words < 1 || words > 3 || words != std::floor(words)) {
                        throw Error("words is 1, 2 or 3");
                    }
                    if (seconds < 0.0 || seconds > 30.0) {
                        throw Error("seconds is 0 to 30");
                    }
                    Protocol::PlayerShout message{};
                    message.shout = kWhirlwindSprint;
                    if (const auto text = a_call.Text("shout"); !text.empty()) {
                        try {
                            message.shout = static_cast<std::uint32_t>(std::stoul(text, nullptr, 16));
                        } catch (...) {
                            throw Error("shout is a shout's form id in hex");
                        }
                    }
                    message.kind = Shout::KindOf(message.shout);
                    message.words = static_cast<std::uint32_t>(words);
                    auto* player = RE::PlayerCharacter::GetSingleton();
                    if (!player) {
                        throw Error("no player");
                    }
                    a_call.DefaultTimeout(seconds + 10.0);
                    auto sentAt = std::make_shared<double>(-1.0);
                    return [message, seconds, sentAt, from = player->GetPosition()](Call& a_call) -> std::optional<Json> {
                        if (*sentAt < 0.0) {
                            if (!LinkService::Get().Send(Protocol::MessageType::PlayerShout, &message, sizeof(message))) {
                                return std::nullopt;  // the ring is full: next frame
                            }
                            *sentAt = a_call.Seconds();
                            SKSE::log::info("test kit: told MSC the player shouted {:08X}, {} words", message.shout, message.words);
                            if (message.shout == Shout::kWhirlwindSprint) {
                                CollisionSampler::Dash(RE::PlayerCharacter::GetSingleton());  // as Combat does
                            }
                        }
                        if (a_call.Seconds() - *sentAt < seconds) {
                            return std::nullopt;
                        }
                        const auto  to = RE::PlayerCharacter::GetSingleton()->GetPosition();
                        const float moved = static_cast<float>(std::hypot(to.x - from.x, to.y - from.y) * Coords::kMetersPerUnit);
                        return JsonObject{ { "shout", std::format("{:08X}", message.shout) }, { "words", static_cast<int>(message.words) },
                            { "moved", moved } };
                    };
                });

            SkseTestKit::AddTask("pr.call", "[vehicle]",
                "Calls a vehicle to Kumpo as the Workshop menu's Call a vehicle does, without the menu (van, moped, kekmet, gifu, "
                "satsuma; MSC has the player, on foot) and answers once it stands drawn and solid in Skyrim's world, as pr.vehicle, "
                "with MSC's answer (workshop: ok, or refused and where it stays)",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const auto action = CallAction(VehicleId(a_call.Text("vehicle")));
                    a_call.DefaultTimeout(60.0);
                    auto wait = std::make_shared<WorkshopWait>(action);
                    if (!WorkshopMenu::Do(action)) {
                        throw Error("the call didn't reach MSC");
                    }
                    return [wait](Call& a_call) -> std::optional<Json> { return wait->Poll(a_call); };
                });

            SkseTestKit::AddTask("pr.workshop", "<entry>",
                "Opens the Workshop menu as the backslash key does and clicks through to an entry as a player does (needs, build, "
                "ready, repair, vehicles, parts, tyres, spannerset; a vehicle to call: van, moped, kekmet, gifu, satsuma; an item of Spawn car "
                "stuff: plugs, coolant, jack, ...; vehicle: just its submenu); answers "
                "with what came of it: a call as pr.call, needs as pr.needs, build, ready and repair once the Satsuma has settled (as pr.vehicle "
                "satsuma), vehicles and parts with MSC's GarageDone (as pr.garage), each with workshop ok or refused",
                [](Call& a_call) -> Step {
                    const auto entry = a_call.Text("entry");
                    const auto path = WorkshopMenu::PathTo(entry);
                    if (path.empty()) {
                        throw Error(std::format("no Workshop entry '{}'", entry));
                    }
                    if (WorkshopMenu::Showing()) {
                        throw Error("the Workshop menu is already open");
                    }
                    if (entry != "vehicle") {
                        RequireMsc();  // every entry but the bare submenu goes to MSC
                    }
                    a_call.DefaultTimeout(900.0);  // ready builds the car
                    struct Seen
                    {
                        std::vector<std::size_t>    path;
                        std::size_t                 next = 0;  // the path's next button to click
                        WorkshopMenu::View          view{};    // the page the path ends on
                        WorkshopMenu::Action        action = WorkshopMenu::Action::None;
                        std::optional<WorkshopWait> wait;
                        std::uint32_t               tried = 0;  // WorkshopMenu::LastTried's count before the last click
                    };
                    auto seen = std::make_shared<Seen>();
                    seen->path = path;
                    // The entry the path ends on: its action, or none (a submenu, then the page it opens).
                    for (const auto button : path) {
                        const auto step = WorkshopMenu::Press(seen->view, button);
                        seen->view = step.view;
                        seen->action = step.action;
                    }
                    WorkshopMenu::Open();
                    SKSE::log::info("test kit: the Workshop menu, to '{}'", entry);
                    return [seen](Call& a_call) -> std::optional<Json> {
                        if (seen->next < seen->path.size()) {
                            if (!WorkshopMenu::Showing()) {
                                return std::nullopt;  // a page opens a frame after the last one's answer
                            }
                            if (seen->next + 1 == seen->path.size() && seen->action != WorkshopMenu::Action::None) {
                                seen->wait.emplace(seen->action);  // counts MSC's answers before the click sends it
                                seen->tried = WorkshopMenu::LastTried().count;
                            }
                            WorkshopMenu::Choose(seen->path[seen->next++]);
                            return std::nullopt;
                        }
                        if (!seen->wait) {
                            if (!WorkshopMenu::Showing()) {
                                return std::nullopt;
                            }
                            const auto question = std::string(WorkshopMenu::Question(seen->view.menu));
                            WorkshopMenu::Choose(WorkshopMenu::Layout(seen->view).count - 1);  // Leave it
                            return JsonObject{ { "opened", question } };
                        }
                        const auto& tried = WorkshopMenu::LastTried();
                        if (tried.count != seen->tried && !tried.sent) {
                            throw Error("the entry didn't reach MSC");  // refused in Skyrim or not sent: no WorkshopDone will come
                        }
                        return seen->wait->Poll(a_call);
                    };
                });

            SkseTestKit::AddCommand("pr.menu", "[path=<buttons>] [close=<bool>]",
                "The Workshop menu left open, for pictures of its pages: opens the page the path leads to (the buttons clicked from the "
                "first page, counted from 0, as \"5,1\"; without one, the first page), and close=true takes it down again",
                [](Call& a_call) -> Json {
                    if (a_call.Flag("close")) {
                        if (!WorkshopMenu::Close()) {
                            throw Error("the Workshop menu isn't open");
                        }
                        return JsonObject{ { "closed", true } };
                    }
                    if (WorkshopMenu::Showing()) {
                        throw Error("the Workshop menu is already open");
                    }
                    WorkshopMenu::View view{};
                    const auto         path = a_call.Has("path") ? std::string(a_call.Text("path")) : std::string();
                    for (const auto part : std::views::split(path, ',')) {
                        std::size_t button = 0;
                        const auto  text = std::string_view(part.begin(), part.end());
                        const auto  end = text.data() + text.size();
                        const auto  read = std::from_chars(text.data(), end, button);
                        const auto  step = WorkshopMenu::Press(view, button);
                        if (read.ec != std::errc{} || read.ptr != end || !step.open) {
                            throw Error(std::format("'{}' in path doesn't open a page", text));
                        }
                        view = step.view;
                    }
                    if (!WorkshopMenu::Open(view)) {
                        throw Error("a page of the Workshop menu is still opening, try again");
                    }
                    return JsonObject{ { "opened", std::string(WorkshopMenu::Question(view.menu)) } };
                });

            SkseTestKit::AddCommand("pr.needs", "", "MSC's needs as its PlayerState has them: thirst, hunger, stress, urine, fatigue, dirtiness (0..100, 0 the good end) and drunk (0..8)",
                [](Call&) -> Json { return DescribeNeeds(); });

            SkseTestKit::AddTask("pr.satsuma", "[what]",
                "The Satsuma (MSC has it on foot): here brings it in front of Kumpo as MSC has it built, half puts half its parts on through "
                "MSC's own assembly (body panels, front seats, dashboard, radiator), full builds and bolts a stock car, its engine and wheels in, from the parts at MSC's home or on the island (full noengine: its engine built on its block but left loose, for the hoist), bare takes every part with a Removal FSM off, ready builds it as full does and fills, charges and wires it to run; answers once "
                "it is drawn and its parts have settled (every part on it drawn from its model, nothing changed for 2 s), as pr.vehicle satsuma",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    auto what = a_call.Text("what");
                    if (what.empty()) {
                        what = "here";
                    }
                    if (what != "here" && what != "half" && what != "full" && what != "full noengine" && what != "bare" && what != "ready") {
                        throw Error("what is here, half, full, full noengine, bare or ready");
                    }
                    a_call.DefaultTimeout(what.starts_with("full") || what == "ready" ? 900.0 : 180.0);
                    struct Seen
                    {
                        bool          sent = false;
                        double        sentAt = 0.0;
                        SatsumaSteady steady;
                    };
                    return [line = "satsuma " + what, seen = std::make_shared<Seen>()](Call& a_call) -> std::optional<Json> {
                        if (!seen->sent) {
                            if (!SendToMsc(line)) {
                                return std::nullopt;  // the ring is full: next frame
                            }
                            seen->sent = true;
                            seen->sentAt = a_call.Seconds();
                            SKSE::log::info("test kit: sent MSC '{}'", line);
                        }
                        if (a_call.Seconds() - seen->sentAt < 1.0) {
                            return std::nullopt;
                        }
                        const auto state = seen->steady.Poll(a_call.Seconds());
                        return state ? std::optional<Json>(DescribeVehicle(Protocol::kVehicleSatsuma, *state)) : std::nullopt;
                    };
                });

            SkseTestKit::AddCommand("pr.garage", "", "The Satsuma bay next to the garage: whether this save had the Satsuma's move, the bay requests sent since the load, and MSC's last answer (what it did, the car over the pit, parts on their slots, on the floor, off their slots, vehicles brought home)",
                [](Call&) -> Json { return DescribeBay(); });

            SkseTestKit::AddCommand("pr.items", "",
                "MSC's physics items as Skyrim draws them: drawn (shown now), waiting (sent, their model hasn't arrived), and inHall: how many of the drawn "
                "are over the garage hall's floor (the bay frame, SatsumaBay.FloorHalfX by FloorHalfY, up to 3 m above it: the shelves and the floor)",
                [](Call&) -> Json {
                    const auto shown = ItemView::Drawn();
                    JsonObject json{ { "drawn", static_cast<double>(shown.drawn.size()) }, { "waiting", static_cast<double>(shown.waiting) } };
                    if (const auto bay = Garage::Bay()) {
                        constexpr float kHalfX = 768.0f, kHalfY = 572.0f;  // SatsumaBay.FloorHalfX, FloorHalfY
                        const float     s = std::sin(bay->heading), c = std::cos(bay->heading);
                        std::size_t     inHall = 0;
                        for (const auto& at : shown.drawn) {
                            // The bay frame (SatsumaBay.ToWorld backwards): +X along the heading, +Y a quarter turn to its left.
                            const float dx = at.x - bay->position.x, dy = at.y - bay->position.y, dz = at.z - bay->position.z;
                            const float bx = dx * s + dy * c, by = -dx * c + dy * s;
                            if (std::fabs(bx) <= kHalfX && std::fabs(by) <= kHalfY && dz > -20.0f && dz < 210.0f) {
                                inHall++;
                            }
                        }
                        json["inHall"] = static_cast<double>(inHall);
                    }
                    return json;
                });

            SkseTestKit::AddTask("pr.garage.ask", "<what>",
                "Asks MSC for what the bay does (MSC has the player): move (the one-time move, again), parts (the garage board's bring loose car parts "
                "home), vehicles (bring all vehicles home), check (count the parts on and off their slots), stand (the car back over the pit); "
                "answers with MSC's GarageDone, as pr.garage",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const auto what = a_call.Text("what");
                    std::uint32_t request = 0;
                    if (what == "move") {
                        request = Protocol::kBayMoveSatsuma;
                    } else if (what == "parts") {
                        request = Protocol::kBayPartsHome;
                    } else if (what == "vehicles") {
                        request = Protocol::kBayVehiclesHome;
                    } else if (what == "check") {
                        request = Protocol::kBayCheck;
                    } else if (what == "stand") {
                        request = Protocol::kBayStand;
                    } else {
                        throw Error("what is move, parts, vehicles, check or stand");
                    }
                    if (!Garage::Bay()) {
                        throw Error("PerkeleRim.esp has no Satsuma bay (rebuild it with scripts/build-esp.ps1)");
                    }
                    a_call.DefaultTimeout(40.0);
                    struct Seen
                    {
                        bool          sent = false;
                        std::uint32_t before = 0;
                    };
                    return [request, seen = std::make_shared<Seen>()](Call&) -> std::optional<Json> {
                        // An automatic stand request's answer may still be on its way: only this one's counts.
                        if (!seen->sent) {
                            seen->before = Garage::LastBay().count;
                            if (!Garage::RequestBay(request, PlayerSync::Generation(), "test kit")) {
                                return std::nullopt;  // the ring is full: next frame
                            }
                            seen->sent = true;
                        }
                        if (Garage::LastBay().count == seen->before || Garage::LastBay().done.asked != request) {
                            return std::nullopt;
                        }
                        return DescribeBay();
                    };
                });

            SkseTestKit::AddTask("pr.garage.board", "<what>",
                "Uses the garage board as Kumpo does: it opens the Workshop menu, and the entry is clicked: vehicles (bring all vehicles "
                "home) or parts (bring loose car parts home); answers with MSC's GarageDone, as pr.garage (pr.workshop without the board)",
                [](Call& a_call) -> Step {
                    RequireMsc();
                    const auto what = a_call.Text("what");
                    if (what != "vehicles" && what != "parts") {
                        throw Error("what is vehicles or parts");
                    }
                    if (WorkshopMenu::Showing()) {
                        throw Error("the Workshop menu is already open");
                    }
                    a_call.DefaultTimeout(40.0);
                    struct Seen
                    {
                        std::vector<std::size_t> path;
                        std::size_t              next = 0;
                        WorkshopWait             wait;
                    };
                    const auto action = what == "vehicles" ? WorkshopMenu::Action::VehiclesHome : WorkshopMenu::Action::PartsHome;
                    auto seen = std::make_shared<Seen>(Seen{ WorkshopMenu::PathTo(what), 0, WorkshopWait(action) });
                    GarageBoard::Open();
                    return [seen](Call& a_call) -> std::optional<Json> {
                        if (seen->next < seen->path.size()) {
                            if (WorkshopMenu::Choose(seen->path[seen->next])) {
                                seen->next++;
                            }
                            return std::nullopt;  // the box isn't up yet, or MSC still to answer
                        }
                        return seen->wait.Poll(a_call);
                    };
                });

            SkseTestKit::AddCommand("pr.fuel", "", "The fuel line on the HUD as Skyrim shows it (MSC's with the nearest pump on a low tank), the last line it showed that wasn't empty (shown: a flash like the Workshop menu's outlasts its few seconds there; cleared when Skyrim takes the player back or a save loads), MSC's flags for it (low, dry) and whether this save had the tow tip",
                [](Call&) -> Json {
                    const auto flags = Fuel::LastFlags();
                    return JsonObject{ { "line", Fuel::LastLine() }, { "shown", Fuel::LastShown() }, { "low", (flags & Protocol::kFuelTextLow) != 0 },
                        { "dry", (flags & Protocol::kFuelTextDry) != 0 }, { "tipped", Fuel::Tipped() } };
                });

            SkseTestKit::AddCommand("pr.vehicle", "[vehicle]", "A vehicle MSC has on the island (van, moped, kekmet, gifu, satsuma): where, how upright (upZ: 1 on its wheels, -1 on its roof), how fast, drawn, solid, its lights; the Satsuma's parts on it (attached) and their moving pieces (pieces), unread (no model yet), drawn (partsDrawn, piecesDrawn)",
                [](Call& a_call) -> Json {
                    const auto             id = VehicleId(a_call.Text("vehicle"));
                    Protocol::VehicleState state{};
                    if (!LinkService::Get().ReadVehicle(id, state) || !(state.flags & Protocol::kVehicleValid)) {
                        throw Error(std::format("MSC has no {} on the island now", kVehicles[id - 1]));
                    }
                    return DescribeVehicle(id, state);
                });

            SkseTestKit::AddTask("pr.load", "<save>",
                "Loads a save in the running game, as a quickload does (pr.load PerkeleRim-Kumpo, the starter save); answers once it's "
                "loaded. Play mode hands the player to MSC by itself a little later: pr.msc waits for that",
                [](Call& a_call) -> Step {
                    auto name = a_call.Text("save");
                    if (name.size() > 4 && _stricmp(name.c_str() + name.size() - 4, ".ess") == 0) {
                        name.resize(name.size() - 4);
                    }
                    if (name.empty()) {
                        throw Error("no save to load");
                    }
                    auto* saves = RE::BGSSaveLoadManager::GetSingleton();
                    if (!saves) {
                        throw Error("no save manager");
                    }
                    // A save that isn't there never sends kPostLoadGame: say so now rather than time out.
                    std::string folder = "Saves";
                    auto*       ini = RE::INISettingCollection::GetSingleton();
                    if (auto* setting = ini ? ini->GetSetting("sLocalSavePath:General") : nullptr; setting && setting->GetString() && *setting->GetString()) {
                        folder = setting->GetString();
                    }
                    if (const auto logs = SKSE::log::log_directory(); logs && !std::filesystem::exists(logs->parent_path() / folder / (name + ".ess"))) {
                        throw Error(std::format("no save {} in {}", name, (logs->parent_path() / folder).string()));
                    }
                    a_call.DefaultTimeout(90.0);
                    // A failed kPostLoadGame is provisional, as the kit's own start load treats it: with Creations
                    // installed, Skyrim may report a failure and ask before loading, then load once it's answered.
                    struct Pending
                    {
                        std::uint32_t loads;
                        bool          answered = false;
                        int           failures = 0;
                        double        failedAt = -1.0;  // a_call.Seconds() of a failure no answer explains yet
                    };
                    auto pending = std::make_shared<Pending>(Pending{ .loads = g_loads });  // before Load: SKSE may send kPostLoadGame inside it
                    SKSE::log::info("test kit: loading the save {} (pr.load)", name);
                    saves->Load(name.c_str(), false);  // returns nothing: kPostLoadGame says how it went
                    return [pending, name](Call& a_call) -> std::optional<Json> {
                        if (g_loads != pending->loads) {
                            pending->loads = g_loads;
                            if (g_loaded) {
                                return JsonObject{ { "loaded", name } };
                            }
                            if (++pending->failures > 1) {  // twice: it really failed
                                throw Error(std::format("the save {} didn't load", name));
                            }
                            if (!pending->answered) {
                                pending->failedAt = a_call.Seconds();  // a question has 5 s to explain it
                            }  // after the answer it was the question's: the load goes on (or times out)
                        }
                        // Skyrim's question about installed Creations (the kit answers that only for its start). Matched
                        // by the English game's text, as the kit's own answer is; answered once.
                        if (auto* box = RE::MessageBoxMenu::GetCurrentMessageBoxData(); box && !pending->answered) {
                            const std::string_view body = box->bodyText.c_str();
                            if (body.find("continue loading this save") != std::string_view::npos) {
                                for (std::int32_t i = 0; i < static_cast<std::int32_t>(box->buttonText.size()); i++) {
                                    if (_stricmp(box->buttonText[i].c_str(), "Yes") == 0) {
                                        SKSE::log::info("test kit: answering \"{}\" with \"Yes\" (pr.load)", body);
                                        RE::MessageBoxMenu::SelectOption(i);
                                        pending->answered = true;
                                        pending->failedAt = -1.0;  // a failure before it was this question
                                        break;
                                    }
                                }
                            }
                        }
                        if (pending->failedAt >= 0.0 && a_call.Seconds() - pending->failedAt > 5.0) {  // and no question came
                            throw Error(std::format("the save {} didn't load", name));
                        }
                        return std::nullopt;
                    };
                });

            SkseTestKit::AddTask("pr.mainmenu", "",
                "Quits to Skyrim's main menu, as the pause menu's Quit to Main Menu does (MSC saves its own game and waits at its "
                "own main menu; pr.load goes on from there); answers once the main menu is open",
                [](Call& a_call) -> Step {
                    auto* main = RE::Main::GetSingleton();
                    if (!main) {
                        throw Error("no Main");
                    }
                    a_call.DefaultTimeout(60.0);
                    SKSE::log::info("test kit: quitting to the main menu (pr.mainmenu)");
                    main->GetRuntimeData().resetGame = true;
                    return [](Call&) -> std::optional<Json> {
                        auto* ui = RE::UI::GetSingleton();
                        if (ui && ui->IsMenuOpen(RE::MainMenu::MENU_NAME)) {
                            return JsonObject{ { "mainMenu", true } };
                        }
                        return std::nullopt;
                    };
                });

            SkseTestKit::AddTask("pr.newgame", "",
                "Starts a new Skyrim game from the open main menu, as its New button does (after pr.mainmenu: MSC, waiting at its own "
                "main menu, continues its game once Skyrim is in the new one); answers when the call went out, the intro takes "
                "its own time",
                [](Call& a_call) -> Step {
                    auto* ui = RE::UI::GetSingleton();
                    auto  menu = ui ? ui->GetMenu(RE::MainMenu::MENU_NAME) : nullptr;
                    auto* callback = menu && menu->fxDelegate ? menu->fxDelegate->callbacks.GetAlt("StartNewGame") : nullptr;
                    if (!callback || !callback->callback || !menu->uiMovie) {
                        throw Error("the main menu isn't open (or has no StartNewGame callback)");
                    }
                    a_call.DefaultTimeout(10.0);
                    SKSE::log::info("test kit: starting a new game (pr.newgame)");
                    const RE::FxDelegateArgs args(RE::GFxValue(), callback->handler.get(), menu->uiMovie.get(), nullptr, 0);
                    callback->callback(args);
                    return [](Call&) -> std::optional<Json> { return JsonObject{ { "started", true } }; };
                });

            SkseTestKit::AddTask("pr.travel", "<place> [map=1]",
                "Fast travels to one of Tamriel's map markers by its name on the map (pr.travel Riverwood, a name of more words in "
                "quotes): Papyrus' Game.FastTravel (no autosave), or with map=1 through the map: the map opened, the marker selected on "
                "it and the game's own Yes to its fast travel question run (no question box shown), so the fade and the travel autosave "
                "come too (a real autosave in Skyrim's Saves folder; the marker has to be on the map: `console tmm 1`). Answers once "
                "the load screen has closed with the player at the marker in a loaded cell",
                [](Call& a_call) -> Step {
                    const auto name = a_call.Text("place");
                    auto*      world = RE::TESForm::LookupByID<RE::TESWorldSpace>(0x3C);  // Tamriel
                    auto*      cell = world ? world->persistentCell : nullptr;
                    if (name.empty() || !cell) {
                        throw Error(name.empty() ? "no place to travel to" : "no Tamriel");
                    }
                    RE::TESObjectREFR* marker = nullptr;
                    cell->ForEachReference([&](RE::TESObjectREFR* a_ref) {
                        const auto* extra = a_ref ? a_ref->extraList.GetByType<RE::ExtraMapMarker>() : nullptr;
                        const char* full = extra && extra->mapData ? extra->mapData->locationName.GetFullName() : nullptr;
                        if (full && _stricmp(full, name.c_str()) == 0) {
                            marker = a_ref;
                            return RE::BSContainer::ForEachResult::kStop;
                        }
                        return RE::BSContainer::ForEachResult::kContinue;
                    });
                    if (!marker) {
                        throw Error(std::format("no map marker named {} in Tamriel", name));
                    }
                    const bool map = a_call.Flag("map");
                    if (map) {
                        auto* queue = RE::UIMessageQueue::GetSingleton();
                        if (!queue) {
                            throw Error("no UI message queue");
                        }
                        queue->AddMessage(RE::MapMenu::MENU_NAME, RE::UI_MESSAGE_TYPE::kShow, nullptr);
                    } else {
                        auto* vm = RE::BSScript::Internal::VirtualMachine::GetSingleton();
                        RE::BSTSmartPointer<RE::BSScript::IStackCallbackFunctor> callback;
                        if (!vm || !vm->DispatchStaticCall("Game", "FastTravel", RE::MakeFunctionArguments(std::move(marker)), callback)) {
                            throw Error("Game.FastTravel didn't go to Papyrus");
                        }
                    }
                    SKSE::log::info("test kit: fast travel to {} ({:08X}){} (pr.travel)", name, marker->GetFormID(), map ? " through the map" : "");
                    a_call.DefaultTimeout(90.0);
                    const auto target = marker->GetPosition();
                    const auto ref = marker->GetHandle();
                    const auto handle = ref.native_handle();
                    auto inMap = std::make_shared<bool>(map);
                    auto asked = std::make_shared<bool>(false);
                    auto askedAt = std::make_shared<double>(0.0);
                    return [name, target, ref, handle, map = inMap, asked, askedAt](Call& a_call) -> std::optional<Json> {
                        // Closes the map before failing, so it doesn't stay open (and the game paused) for the next steps.
                        const auto fail = [](std::string a_why) {
                            if (auto* queue = RE::UIMessageQueue::GetSingleton()) {
                                queue->AddMessage(RE::MapMenu::MENU_NAME, RE::UI_MESSAGE_TYPE::kHide, nullptr);
                            }
                            throw Error(std::move(a_why));
                        };
                        auto* ui = RE::UI::GetSingleton();
                        if (*asked && ui && !ui->IsMenuOpen(RE::MapMenu::MENU_NAME)) {
                            *map = false;  // the map closed for the travel
                        }
                        if (*map) {
                            // The marker selected, as the cursor over it does, once the map takes input and has its markers.
                            auto  menu = ui ? ui->GetMenu<RE::MapMenu>() : nullptr;
                            auto* data = menu ? menu->GetRuntimeData2() : nullptr;
                            if (!data || !data->controlsReady) {
                                return std::nullopt;
                            }
                            std::int32_t index = -1;
                            std::string  shown;
                            for (std::uint32_t i = 0; i < data->mapMarkers.size(); i++) {
                                const auto& entry = data->mapMarkers[i];
                                const char* label = entry.fullName ? entry.fullName->GetFullName() : nullptr;
                                if (entry.ref == handle || (label && _stricmp(label, name.c_str()) == 0)) {
                                    index = static_cast<std::int32_t>(i);
                                }
                                if (i < 8) {
                                    shown += std::format("{}{} ({:X})", i ? ", " : "", label ? label : "?", entry.ref);
                                }
                            }
                            if (index < 0 && a_call.Seconds() < 10.0) {
                                return std::nullopt;  // the markers come a few frames after the map takes input
                            }
                            if (index < 0) {
                                fail(std::format("the map shows no marker for {} (handle {:X}; {} markers: {})", name, handle, data->mapMarkers.size(), shown));
                            }
                            data->selectedMarker = index;
                            if (*asked && a_call.Seconds() - *askedAt > 10.0) {
                                fail(std::format("the map's Yes didn't start the travel to {}: the map is still open after 10 s", name));
                            }
                            if (!*asked) {
                                *asked = true;
                                *askedAt = a_call.Seconds();
                                if (auto* own = menu->GetRuntimeData()) {
                                    own->mapMarker = ref;  // the marker the question's Yes travels to
                                }
                                static REL::Relocation<std::uintptr_t> vtable{ RE::FastTravelConfirmCallback::VTABLE[0] };
                                auto* yes = static_cast<RE::FastTravelConfirmCallback*>(RE::malloc(sizeof(RE::FastTravelConfirmCallback)));
                                std::memset(static_cast<void*>(yes), 0, sizeof(RE::FastTravelConfirmCallback));
                                *reinterpret_cast<std::uintptr_t*>(yes) = vtable.address();
                                yes->mapMenu = menu.get();
                                SKSE::log::info("test kit: the map's Yes to fast travel to {} (marker {} of {}) (pr.travel)", name, index, data->mapMarkers.size());
                                yes->Run(1);  // Yes (button 1 on AE); not freed: the game may still hold it
                            }
                            return std::nullopt;
                        }
                        auto*      player = RE::PlayerCharacter::GetSingleton();
                        auto*      at = player ? player->GetParentCell() : nullptr;
                        const bool busy = ui && (ui->IsMenuOpen(RE::LoadingMenu::MENU_NAME) || ui->IsMenuOpen(RE::MapMenu::MENU_NAME));
                        if (busy || !at || !at->IsAttached() || player->GetPosition().GetDistance(target) > 4096.0f) {
                            return std::nullopt;
                        }
                        const auto pos = player->GetPosition();
                        return JsonObject{ { "place", name }, { "x", pos.x }, { "y", pos.y }, { "z", pos.z } };
                    };
                });

            SkseTestKit::AddCommand("pr.lookat", "",
                "MSC's look-at prompt as Skyrim last got it: whether MSC shows its hand (doors, switches, knobs), its assemble icon (a held part "
                "in its place on the car), its disassemble icon (a part with its bolts out), the icon Skyrim draws and MSC's text",
                [](Call&) -> Json {
                    const auto flags = PlayerSync::PromptFlags();
                    const auto icon = LookAt::IconFor(flags);
                    return JsonObject{ { "msc", PlayerSync::Owned() }, { "hand", (flags & Protocol::kLookAtUse) != 0 },
                        { "assemble", (flags & Protocol::kLookAtAssemble) != 0 }, { "disassemble", (flags & Protocol::kLookAtDisassemble) != 0 },
                        { "icon", icon == LookAt::Icon::Assemble ? "assemble" : icon == LookAt::Icon::Disassemble ? "disassemble" : icon == LookAt::Icon::Hand ? "hand" : "none" },
                        { "text", PlayerSync::PromptText() } };
                });

            SkseTestKit::AddCommand("pr.teimo", "", "Teimo at his stall in Riverwood: found, loaded, drawn as MSC's Teimo, where, which way he faces, how far Kumpo is, the last line he said and his caption now",
                [](Call&) -> Json { return DescribeTeimo(); });

            SkseTestKit::AddCommand("pr.teimo.reset", "", "Teimo forgets Kumpo's visit and his line count, as after a load (a scenario's fresh start)",
                [](Call&) -> Json {
                    Teimo::OnGameLoaded();
                    return DescribeTeimo();
                });

            SkseTestKit::AddTask("pr.teimo.say", "<topic>",
                "Teimo says a line of a topic now (greet, drunk, chat, bye, finger, pissed, hit), as if its event came; answers with the line and its caption",
                [](Call& a_call) -> Step {
                    const auto topic = Teimo::TopicByName(a_call.Text("topic"));
                    if (!topic) {
                        throw Error("topic is greet, drunk, chat, bye, finger, pissed or hit");
                    }
                    auto* player = RE::PlayerCharacter::GetSingleton();
                    if (!player || !Teimo::DebugSay(player, *topic)) {
                        throw Error("Teimo isn't loaded near the player, or MSC isn't linked");
                    }
                    a_call.DefaultTimeout(5.0);
                    return [](Call&) -> std::optional<Json> { return DescribeTeimo(); };
                });

            SkseTestKit::AddCommand("pr.teimo.talk", "",
                "As E on Teimo while MSC has Kumpo: his greeting, or with goods on his counter, paying for them (TeimoPay); answers with Teimo's state",
                [](Call&) -> Json {
                    if (!Teimo::DebugTalk()) {
                        throw Error("Teimo isn't there, or MSC doesn't have the player");
                    }
                    return DescribeTeimo();
                });

            SkseTestKit::AddCommand("pr.teimo.front", "[distance=<units>] [side=<units>]",
                "Moves the player (Skyrim has it: pr.msc on=false first) in front of Teimo's stall, distance (900) units out along the way it faces "
                "(less than 0: behind him) and side (0) to his right (less than 0: his left), facing Teimo; answers with where",
                [](Call& a_call) -> Json {
                    if (PlayerSync::Owned()) {
                        throw Error("MSC has the player: take it back first (pr.msc on=false)");
                    }
                    auto* teimo = Teimo::Actor();
                    auto* player = RE::PlayerCharacter::GetSingleton();
                    if (!teimo || !player) {
                        throw Error("PerkeleRim.esp has no Teimo");
                    }
                    const auto  s = Teimo::Describe();
                    const float distance = static_cast<float>(a_call.Number("distance", 900.0));
                    const float side = static_cast<float>(a_call.Number("side", 0.0));
                    const auto  at = teimo->GetPosition();
                    const float sn = std::sin(s.home), c = std::cos(s.home);
                    const RE::NiPoint3 to{ at.x + distance * sn + side * c, at.y + distance * c - side * sn, at.z + 60.0f };
                    float facing = std::atan2(at.x - to.x, at.y - to.y);  // clockwise from north, toward Teimo
                    if (facing < 0.0f) {
                        facing += 6.2831853f;
                    }
                    player->SetPosition(to, true);
                    player->SetAngle(RE::NiPoint3(0.0f, 0.0f, facing));
                    return JsonObject{ { "x", to.x }, { "y", to.y }, { "z", to.z }, { "heading", facing * 57.29578 } };
                });

            SkseTestKit::AddCommand("pr.part", "[name]",
                "One of the Satsuma's parts as MSC's database has it, as Skyrim last got it (PartState): on the car, bolted, its bolts "
                "(tight, stages 0..8 each added up) and where it is; any spelling of MSC's name (door_left, Door Left, radiator, wheelfl). "
                "Without a name, how many parts MSC reported, how many are on the car and which of those have a bolt not all the way in (loose)",
                [](Call& a_call) -> Json {
                    const auto name = a_call.Text("name");
                    if (name.empty()) {
                        const auto& table = PartTable::Get();
                        const auto  loose = table.Loose();
                        std::string names;
                        for (const auto& n : loose) {
                            names += (names.empty() ? "" : ", ") + n;
                        }
                        return JsonObject{ { "parts", table.Size() }, { "installed", table.Installed() }, { "loose", loose.size() }, { "looseParts", names } };
                    }
                    return DescribePart(FindPart(name));
                });

            SkseTestKit::AddCommand("pr.tool", "<name> [mark=1]",
                "MSC's floor jack or engine hoist (name: jack or hoist) as Skyrim last got it (ToolState): where it stands and works (the jack's lift pad, the "
                "hoist's hook), its lift (the jack's, m; the hoist's arm angle, MSC's 330..380), raised (the jack can't be moved), held (MSC's hand has it), and the "
                "hoist's hook: at the block, the block on it, its bolts (tightness, hooked from tightnessFull); with mark=1 where it stands is remembered, "
                "so later calls say how far it was moved since (moved, units on the floor)",
                [](Call& a_call) -> Json {
                    static std::unordered_map<std::uint32_t, std::array<float, 2>> marks;
                    const auto& tool = FindTool(a_call.Text("name"));
                    if (a_call.Flag("mark")) {
                        marks[tool.tool] = { tool.position[0], tool.position[1] };
                    }
                    auto       out = DescribeTool(tool);
                    const auto mark = marks.find(tool.tool);
                    out.Set("moved", mark == marks.end() ? 0.0 : std::hypot(tool.position[0] - mark->second[0], tool.position[1] - mark->second[1]));
                    return out;
                });

            // pr.tool:<jack|hoist>: where the tool works (the jack's lift pad, the hoist's hook), facing the way its handle or
            // arm points, its state as the details of every probe.
            SkseTestKit::AddTarget("pr.tool", "<jack|hoist>", "MSC's floor jack (its lift pad) or engine hoist (its hook), facing its handle or arm, its state as details",
                [](std::string_view a_name) {
                    const auto& tool = FindTool(a_name);
                    if (!tool.Placed() || tool.generation != PlayerSync::Generation()) {
                        throw Error(std::format("the {} isn't on the island MSC has Kumpo on now", Tools::Name(tool.tool)));
                    }
                    return SkseTestKit::Place{ .x = tool.point[0], .y = tool.point[1], .z = tool.point[2], .heading = tool.heading,
                        .details = DescribeTool(tool) };
                });

            // pr.part:<name>: where one of the Satsuma's parts is, with MSC's bolt state as the details of every probe.
            SkseTestKit::AddTarget("pr.part", "<name>", "One of the Satsuma's parts (MSC's database name): where MSC has it, its bolt state as details",
                [](std::string_view a_name) {
                    const auto& part = FindPart(a_name);
                    if (!part.Placed() || part.generation != PlayerSync::Generation()) {
                        throw Error(std::format("{} isn't on the island MSC has Kumpo on now", part.name));
                    }
                    return SkseTestKit::Place{ .x = part.position[0], .y = part.position[1], .z = part.position[2], .heading = 0.0f,
                        .details = DescribePart(part) };
                });

            SkseTestKit::AddCommand("pr.pose", "<name> [mark=1]",
                "One of the Satsuma's parts on the car and its moving pieces (its bolts, a seat's back) as MSC sends them and Skyrim "
                "draws them: each one's pose relative to the body (Skyrim units), whether Skyrim's node is there (matches), and "
                "with mark=1 remembered, so later calls say how far each moved (units) and turned (degrees) since: movedMax, "
                "turnedMax over the pieces, partMoved and partTurned for the part itself (a hood opening)",
                [](Call& a_call) -> Json {
                    const auto& part = FindPart(a_call.Text("name"));
                    auto        set = std::make_unique<Protocol::PartSet>();
                    if (part.object == 0 || !LinkService::Get().ReadPartSet(*set) || set->vehicle != Protocol::kVehicleSatsuma) {
                        throw Error(std::format("{} isn't on the car MSC sends", part.name));
                    }
                    const bool  mark = a_call.Flag("mark");
                    JsonObject  out{ { "name", part.name } };
                    JsonArray   pieces;
                    bool        attached = false, allMatch = true;
                    float       movedMax = 0.0f, turnedMax = 0.0f;
                    std::size_t drawn = 0;
                    for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                        const auto& entry = set->parts[i];
                        if (entry.part != part.object && entry.parent != part.object) {
                            continue;
                        }
                        bool            matches = false;
                        PartSets::Moved moved;
                        auto            pose = DescribePose(entry, matches, moved);
                        allMatch = allMatch && matches;
                        if (entry.part == part.object) {
                            attached = true;
                            out.Set("part", std::move(pose));
                            out.Set("partMoved", moved.units);
                            out.Set("partTurned", moved.degrees);
                        } else {
                            const auto* node = VehicleView::EntryNode(entry.part);
                            drawn += node && !node->GetAppCulled() ? 1 : 0;
                            movedMax = (std::max)(movedMax, moved.units);
                            turnedMax = (std::max)(turnedMax, moved.degrees);
                            pieces.emplace_back(std::move(pose));
                        }
                        if (mark) {
                            if (const auto* applied = Applied(entry)) {
                                poseMarks[entry.part] = *applied;  // Skyrim's node, so later moves are Skyrim's
                            }
                        }
                    }
                    out.Set("attached", attached);
                    out.Set("piecesCount", static_cast<double>(pieces.size()));
                    out.Set("piecesDrawn", static_cast<double>(drawn));
                    out.Set("pieces", std::move(pieces));
                    out.Set("allMatch", allMatch);
                    out.Set("movedMax", movedMax);
                    out.Set("turnedMax", turnedMax);
                    out.Set("marked", mark);
                    return out;
                });

            SkseTestKit::AddCommand("pr.poses", "[mark=1]",
                "Every part on the Satsuma (not their moving pieces) as Skyrim draws it, against the poses mark=1 remembered: parts, "
                "allMatch (each node where MSC has it), marked (unmarked: parts on the car without a Skyrim node to mark), missing "
                "(marked parts no longer on the car) and missingNames, measured (marked parts on the car measured against their mark; "
                "unmeasured: those without a Skyrim node now), movedMax and turnedMax over the measured ones, worst (the one that moved most)",
                [](Call& a_call) -> Json {
                    static std::unordered_map<std::uint32_t, Protocol::AttachedPart> marks;
                    auto set = std::make_unique<Protocol::PartSet>();
                    if (!LinkService::Get().ReadPartSet(*set) || set->vehicle != Protocol::kVehicleSatsuma) {
                        throw Error("MSC sends no Satsuma parts now");
                    }
                    const bool mark = a_call.Flag("mark");
                    if (mark) {
                        marks.clear();
                    }
                    std::unordered_set<std::uint32_t> seen;
                    std::size_t parts = 0, unmarked = 0, measured = 0, unmeasured = 0;
                    bool        allMatch = true;
                    float       movedMax = 0.0f, turnedMax = 0.0f;
                    std::string worst;
                    for (std::uint32_t i = 0; i < set->count && i < Protocol::kPartSetCapacity; i++) {
                        const auto& entry = set->parts[i];
                        if (entry.parent != 0) {
                            continue;
                        }
                        parts++;
                        seen.insert(entry.part);
                        bool            matches = false;
                        PartSets::Moved unused;
                        DescribePose(entry, matches, unused);
                        allMatch = allMatch && matches;
                        const auto* applied = Applied(entry);
                        if (mark) {
                            if (applied) {
                                marks[entry.part] = *applied;
                            } else {
                                unmarked++;
                            }
                            continue;
                        }
                        const auto it = marks.find(entry.part);
                        if (it == marks.end()) {
                            continue;
                        }
                        if (!applied) {
                            unmeasured++;  // on the car, but Skyrim has no node for it to measure
                            continue;
                        }
                        measured++;
                        const auto moved = PartSets::Between(it->second, *applied);
                        if (moved.units > movedMax) {
                            movedMax = moved.units;
                            const auto* model = entry.model ? ModelView::Get(entry.model) : nullptr;
                            worst = model ? model->name : std::format("{:08X}", entry.part);
                        }
                        turnedMax = (std::max)(turnedMax, moved.degrees);
                    }
                    std::size_t missing = 0;
                    std::string missingNames;
                    for (const auto& [id, pose] : marks) {
                        if (seen.contains(id)) {
                            continue;
                        }
                        missing++;
                        const auto* model = pose.model ? ModelView::Get(pose.model) : nullptr;
                        missingNames += (missingNames.empty() ? "" : ", ") + (model ? model->name : std::format("{:08X}", id));
                    }
                    return JsonObject{ { "parts", static_cast<double>(parts) }, { "allMatch", allMatch },
                        { "marked", static_cast<double>(marks.size()) }, { "unmarked", static_cast<double>(unmarked) },
                        { "missing", static_cast<double>(missing) }, { "measured", static_cast<double>(measured) },
                        { "unmeasured", static_cast<double>(unmeasured) },
                        { "missingNames", missingNames }, { "movedMax", movedMax }, { "turnedMax", turnedMax }, { "worst", worst } };
                });

            SkseTestKit::AddCommand("pr.lit", "[mark=1]",
                "Skyrim's placed lights' own shape lists (active and shadow lights, all together): lights, lightShapes, duplicates (a shape a light "
                "lists twice: a model registered twice shows up in a light added after it), stale (shapes no longer in the scene); attaches, registered "
                "and covered (MSC's models registered since the load); with mark=1 remembered, so later calls say how much the lists grew since "
                "(lightShapesGrown)",
                [](Call& a_call) -> Json {
                    static std::size_t shapesMark = 0;
                    const auto         lights = ModelView::Lights();
                    if (a_call.Flag("mark")) {
                        shapesMark = lights.shapes;
                    }
                    return JsonObject{ { "lights", static_cast<double>(lights.lights) }, { "lightShapes", static_cast<double>(lights.shapes) },
                        { "lightShapesGrown", static_cast<double>(lights.shapes) - static_cast<double>(shapesMark) },
                        { "duplicates", static_cast<double>(lights.duplicates) }, { "stale", static_cast<double>(lights.stale) },
                        { "attaches", static_cast<double>(lights.attaches) }, { "registered", static_cast<double>(lights.registered) },
                        { "covered", static_cast<double>(lights.covered) } };
                });

            const auto drawnNode = [](Call& a_call) {
                const auto id = VehicleId(a_call.Text("vehicle"));
                auto*      node = VehicleView::Node(id);
                if (!node) {
                    throw Error(std::format("the {} isn't drawn in Skyrim now", kVehicles[id - 1]));
                }
                return node;
            };

            SkseTestKit::AddCommand("pr.lit.who", "[vehicle]",
                "Which of Skyrim's lights reach a drawn vehicle (van by default) and how many of its shapes each lists: lightsCount, listingLights "
                "(those listing any), and each one's name, radius, distance, shadow, dynamic, portalStrict, restricted, hidden, rooms, listed; the "
                "vehicle's shapes (hiddenShapes, noLightData, given: marked kRenderUse by the engine), its bound, whether it's hidden and the node "
                "it hangs in",
                [drawnNode](Call& a_call) -> Json {
                    auto*      node = drawnNode(a_call);
                    JsonArray   lights;
                    std::size_t listing = 0;
                    for (const auto& reach : ModelView::LightsReaching(node)) {
                        listing += reach.listed > 0 ? 1 : 0;
                        lights.push_back(JsonObject{ { "name", reach.name }, { "radius", reach.radius }, { "distance", reach.distance },
                            { "shadow", reach.shadow }, { "dynamic", reach.dynamic }, { "portalStrict", reach.portalStrict },
                            { "restricted", reach.restricted }, { "hidden", reach.hidden }, { "rooms", static_cast<double>(reach.rooms) },
                            { "listed", static_cast<double>(reach.listed) } });
                    }
                    const auto shapes = ModelView::Shapes(node);
                    const auto& bound = node->worldBound;
                    auto*       parent = node->parent;
                    return JsonObject{ { "lightsCount", static_cast<double>(lights.size()) }, { "listingLights", static_cast<double>(listing) },
                        { "lights", std::move(lights) },
                        { "shapes", static_cast<double>(shapes.shapes) }, { "hiddenShapes", static_cast<double>(shapes.hidden) },
                        { "noLightData", static_cast<double>(shapes.noLightData) }, { "given", static_cast<double>(shapes.given) },
                        { "bound", JsonArray{ bound.center.x, bound.center.y, bound.center.z, bound.radius } },
                        { "hidden", node->GetAppCulled() },
                        { "parent", parent ? std::format("{} ({})", parent->name.c_str(), parent->GetRTTI() ? parent->GetRTTI()->name : "?") : "none" } };
                });

            SkseTestKit::AddCommand("pr.lit.relight", "[vehicle] [shadow=1]",
                "Queues every static light reaching a drawn vehicle (shadow lights only with shadow=1) for the engine to gather its shapes "
                "again next frame, as ModelView::Follow does once it moves (ModelView::Relight); answers how many",
                [drawnNode](Call& a_call) -> Json {
                    return JsonObject{ { "queued", static_cast<double>(ModelView::Relight(drawnNode(a_call), a_call.Flag("shadow"))) } };
                });

            // pr.teimo: Teimo's feet, facing the way his model does, his drawn model as the root.
            SkseTestKit::AddTarget("pr.teimo", "", "Teimo at his stall: his feet, facing the way he looks, MSC's Teimo inside",
                [](std::string_view) {
                    const auto s = Teimo::Describe();
                    if (!s.loaded) {
                        throw Error("Teimo isn't loaded (Riverwood isn't near, or PerkeleRim.esp has no Teimo)");
                    }
                    return SkseTestKit::Place{ .x = s.position.x, .y = s.position.y, .z = s.position.z + 90.0f, .heading = s.heading,
                        .root = Teimo::Node(), .details = DescribeTeimo() };
                });

            // pr.bay: the Satsuma bay's marker on its floor in the middle, facing out of its open front.
            SkseTestKit::AddTarget("pr.bay", "", "The Satsuma bay next to the garage: its floor in the middle, facing out of its open front",
                [](std::string_view) {
                    const auto bay = Garage::Bay();
                    if (!bay) {
                        throw Error("PerkeleRim.esp has no Satsuma bay");
                    }
                    return SkseTestKit::Place{ .x = bay->position.x, .y = bay->position.y, .z = bay->position.z + 60.0f, .heading = bay->heading, .details = DescribeBay() };
                });

            // The cameras' and the probes' pr.vehicle:<name>: the vehicle's origin facing its way, its drawn model as the
            // root (its lamps' lights hang under it, so probe lights finds them).
            SkseTestKit::AddTarget("pr.vehicle", "[vehicle]", "A vehicle PerkeleRim draws from MSC (van, the default; moped, kekmet, gifu, satsuma): its origin, facing its way, its model and lamps inside",
                [](std::string_view a_name) {
                    const auto             id = VehicleId(a_name);
                    Protocol::VehicleState state{};
                    if (!LinkService::Get().ReadVehicle(id, state) || !(state.flags & Protocol::kVehicleValid)) {
                        throw Error(std::format("MSC has no {} on the island now", kVehicles[id - 1]));
                    }
                    auto* node = VehicleView::Node(id);
                    if (!node) {
                        throw Error(std::format("the {} isn't drawn in Skyrim now", kVehicles[id - 1]));
                    }
                    return SkseTestKit::Place{ .x = state.position[0], .y = state.position[1], .z = state.position[2], .heading = Heading(state.rotation),
                        .root = node, .details = DescribeVehicle(id, state, false) };  // pr.vehicle has its lights
                });
        }
    }

    void Load()
    {
        const SkseTestKit::Hooks hooks{ .arrived = &Arrived, .ready = &MscReady };
        g_active = SkseTestKit::Load({ .name = "PerkeleRim", .ini = Ini::kPath, .hooks = hooks });
        if (g_active) {
            std::atexit([] { g_exiting = true; });  // registered after the kit's statics, so it runs before they go
            AddCommands();
            AddTests();
        }
    }

    void OnMessage(SKSE::MessagingInterface::Message* a_message)
    {
        if (a_message->type == SKSE::MessagingInterface::kPostLoadGame) {
            g_loaded = a_message->data != nullptr;
            g_loads++;
        }
        SkseTestKit::OnMessage(a_message);
    }

    bool Active()
    {
        return g_active;
    }
}
