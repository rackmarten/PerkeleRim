#include "teimo/Teimo.h"
#include "coords.h"
#include "teimo_pose.h"

#include "link/LinkService.h"
#include "model/ModelView.h"
#include "player/PlayerSync.h"

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cmath>
#include <cstring>
#include <initializer_list>
#include <random>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace PerkeleRim::Teimo
{
    namespace
    {
        constexpr auto          kPlugin = "PerkeleRim.esp"sv;
        constexpr RE::FormID    kTeimoRef = 0xB02;            // tools/esp-gen: Teimo standing at his stall
        constexpr RE::FormID    kStallRef = 0xB03;            // tools/esp-gen: the market stall he stands at (RTMarketStall01)
        constexpr auto          kModelName = "PerkeleRim.Teimo"sv;  // msc/src/Game/TeimoModel.cs
        constexpr float         kHeadHeight = 120.0f;         // units above his feet his voice comes from
        constexpr float         kEyeHeight = 120.0f;          // units above Kumpo's feet his eyes are, where Teimo looks
        constexpr std::size_t   kNone = static_cast<std::size_t>(-1);  // no such bone among his nodes
        constexpr float         kHideEvery = 1.0f;            // seconds between walks over his Skyrim body (its head may load late)
        // Whose face his Skyrim body wears: a vanilla Nord man of Skyrim.esm with FaceGen of his own
        // (meshes and tint in Skyrim's archives). Teimo's record (a farmer's copy) has none, and a Skyrim
        // NPC without FaceGen draws with a black head; shown while he runs, fights or MSC has no model.
        constexpr RE::FormID    kFaceNpc = 0x00013B9F;  // Ulfberth War-Bear, Whiterun's smith: bearded, far from Riverwood

        std::vector<RE::NiPointer<RE::NiNode>> retired;  // his nodes replaced (MSC restarted): kept so they are never freed

        struct State
        {
            RE::FormID                id = 0;  // his reference, 0 without the ESP
            RE::NiPointer<RE::NiNode> node;
            std::uint32_t             model = 0;
            bool                      shown = false;
            std::uint32_t lit = 0;  // ModelView::LitEpoch() when registered with Skyrim's lights since attached (ModelView::Lit)
            RE::NiAVObject*           hiddenRoot = nullptr;  // the 3D his body was hidden in
            std::vector<RE::NiPointer<RE::NiAVObject>> culled;  // the shapes of it we culled (others the game culled stay so)
            float                     hideIn = 0.0f;
            float                     heading = 0.0f;
            bool                      headingSet = false;
            float                     home = 0.0f;  // his stall's heading: his reference's angle z
            RE::NiPoint3              homeAt;       // and his spot behind the counter
            Talk                      talk;
            double                    clock = 0.0;  // seconds of game time since the load, his talk's clock
            const Line*               line = nullptr;  // the line he says, while its caption runs
            std::string               lastClip;
            std::string               lastTopic;
            double                    lastAt = -1.0;
            std::uint32_t             lines = 0;
            std::mt19937              random{ std::random_device{}() };
            // The shop (teimo_shop.h): MSC's bill, what happened, the stall sent for which anchor.
            std::uint32_t             billCount = 0;
            float                     billTotal = 0.0f;
            std::uint32_t             paid = 0;
            float                     paidTotal = 0.0f;
            float                     lastPaid = 0.0f;
            std::uint32_t             stolen = 0;
            std::uint32_t             bounty = 0;
            std::uint32_t             shorts = 0;
            std::uint32_t             hits = 0;  // punches and things thrown that reached him since the game loaded
            float                     money = -1.0f;
            std::uint32_t             stallSent = 0;
            std::uint32_t             paySeq = 0;
            float                     drunk = 0.0f;
            // His moves (TeimoPose): his model's bone nodes, where they stood when built, MSC's latest pose,
            // and the pose drawn each frame between the last two (teimo_pose.h).
            std::vector<RE::NiNode*>  nodes;
            std::vector<RE::NiPoint3> rest;
            std::vector<RE::NiMatrix3> restTurn;
            Protocol::TeimoPose       pose{};
            bool                      posed = false;  // a pose arrived since the last Draw
            PoseBlend                 blend;
            std::uint32_t             arrivals = 0;   // models of him read in since the game loaded (a new bake drawn)
            std::uint32_t             poses = 0;      // poses put on his nodes since the game loaded
            std::uint32_t             frames = 0;     // frames drawn posed since the game loaded
            std::uint32_t             between = 0;    // of them, frames drawn between two poses
            float                     moved = 0.0f;   // units the farthest bone stands from where it was built, as drawn
            // His look at Kumpo: the nodes his neck and head turn (each bone and the ones below it), and the look now.
            std::vector<std::size_t>  neck;
            std::vector<std::size_t>  head;
            // Where he stands as drawn (the probe's bodyOff, hipsOff): his pelvis and hips, kNone without them.
            std::size_t               pelvis = kNone;
            std::size_t               hipLeft = kNone;
            std::size_t               hipRight = kNone;
            Look                      look;
            float                     kumpoPitch = 0.0f;  // radians up from his eyes to Kumpo's, unlimited
            bool                      mismatchLogged = false;
            bool                      badPoseLogged = false;  // a pose dropped as bad (logged once per model)
            // His spot (teimo_talk.h Spot): put back on it, idle off it; a fight he was pulled into, left.
            Spot                      spot;
            std::uint32_t             snaps = 0;  // times put back on his spot since the game loaded
            std::uint32_t             stops = 0;  // fights he was taken out of since the game loaded
            bool                      inFight = false;  // in combat or angry with Kumpo at the last Draw (a fight counted once)
            std::uint32_t             kumpoFights = 0;  // of those, fights with Kumpo (angry with him, or him the target)
            std::uint32_t             dressings = 0;    // times his outfit was put back on since the game loaded
            float                     dressCheck = 0.0f;  // seconds to the next look at whether he's dressed
            std::uint32_t             bare = 0;         // looks in a row that found nothing on his body
            std::uint32_t             faceAgain = 0;    // 1 when the last load took his borrowed face off (put back on)
            bool                      faceReset = false;  // his 3D is to be built again, with the face put back on
        } state;

        constexpr RE::FormID kWhiterunCrime = 0x000267EA;  // Skyrim.esm CrimeFactionWhiterun: Riverwood is in Whiterun Hold

        constexpr float kDressEvery = 2.0f;  // seconds between looks at whether he's dressed (two bare looks dress him)

        std::atomic<RE::FormID> teimoId{ 0 };  // for OnTalk on other threads
        std::atomic<bool>       talkedTo{ false };
        std::atomic<bool>       mscOwns{ false };  // PlayerSync::Owned(), mirrored each frame for OnTalk on the AI threads
        constexpr float         kOffSpot = 210.0f;  // units off his spot (3 m) from which he's shown as Skyrim's actor: pushed, or running off
        constexpr float         kFacesFor = 1.3f;   // radians either side of where he looks that he sees the finger in

        bool Fleeing(RE::Actor* a_actor);  // below

        // His Skyrim actor doing what his MSC model can't show: down, ragdolled, fighting or running off.
        const char* Moving(RE::Actor* a_teimo)
        {
            if (a_teimo->IsInRagdollState()) {
                return "ragdolled";
            }
            if (const auto* life = a_teimo->AsActorState(); life && life->IsBleedingOut()) {
                return "down";
            }
            if (a_teimo->IsInCombat()) {
                return "in a fight";
            }
            if (Fleeing(a_teimo)) {
                return "running off";  // the horn or a vehicle coming at him (People::Flee)
            }
            return nullptr;
        }

        // Those, or off his spot: his Skyrim body shows instead of his MSC model, until he's back.
        const char* Busy(RE::Actor* a_teimo)
        {
            if (const char* moving = Moving(a_teimo)) {
                return moving;
            }
            if (a_teimo->GetPosition().GetDistance(state.homeAt) > kOffSpot) {
                return "off his spot";
            }
            return nullptr;
        }

        RE::Actor* Find()
        {
            return state.id ? RE::TESForm::LookupByID<RE::Actor>(state.id) : nullptr;
        }

        float FlatDistance(const RE::NiPoint3& a, const RE::NiPoint3& b)
        {
            return std::hypot(a.x - b.x, a.y - b.y);
        }

        RE::NiNode* Scene()
        {
            auto* player = RE::PlayerCharacter::GetSingleton();
            auto* root = player ? player->Get3D() : nullptr;
            if (root && root->parent) {
                return root->parent;
            }
            return RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0];
        }

        // Culls every shape of his Skyrim body (and its head, gear) that shows, so only MSC's Teimo
        // does; remembered in state.culled.
        void HideBody(RE::NiAVObject* a_object)
        {
            if (!a_object) {
                return;
            }
            if (a_object->AsGeometry()) {
                if (!a_object->GetAppCulled()) {
                    a_object->SetAppCulled(true);
                    state.culled.emplace_back(a_object);
                }
                return;
            }
            if (auto* node = a_object->AsNode()) {
                for (auto& child : node->GetChildren()) {
                    HideBody(child.get());
                }
            }
        }

        // Shows again what HideBody culled, nothing else.
        void ShowBody()
        {
            for (auto& shape : state.culled) {
                shape->SetAppCulled(false);
            }
            state.culled.clear();
        }

        bool Fleeing(RE::Actor* a_actor)
        {
            auto* process = a_actor->GetActorRuntimeData().currentProcess;
            auto* package = process ? process->GetRunningPackage() : nullptr;
            return package && package->packData.packType == RE::PACKAGE_TYPE::kFlee;
        }

        // A node's own name: the last part of its path below his root (ModelSender.PathBelow, its start cut off when
        // long: RigidSkin.NodeName).
        std::string_view OwnName(std::string_view a_path)
        {
            const auto slash = a_path.rfind('/');
            return slash == std::string_view::npos ? a_path : a_path.substr(slash + 1);
        }

        // The node whose own name has a_part in it, the shortest such (his head, not the head's end), with every node
        // below it, its own name a part of theirs: what turns when that bone does (his nodes all hang flat under his
        // root). a_found gets its own name.
        std::vector<std::size_t> BoneAndBelow(std::string_view a_part, std::string& a_found)
        {
            a_found.clear();
            std::size_t found = 0;
            for (std::size_t i = 0; i < state.nodes.size(); i++) {
                std::string own(OwnName(state.nodes[i]->name.c_str()));
                std::transform(own.begin(), own.end(), own.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
                // As MSC's side picks what it straightens: never an end, nub or top node.
                const bool end = own.find("end") != std::string::npos || own.find("nub") != std::string::npos ||
                                 own.find("top") != std::string::npos;
                if (!end && own.find(a_part) != std::string::npos && (a_found.empty() || own.size() < a_found.size())) {
                    a_found = OwnName(state.nodes[i]->name.c_str());
                    found = i;
                }
            }
            std::vector<std::size_t> out;
            if (a_found.empty()) {
                return out;
            }
            out.push_back(found);  // the bone itself first
            const std::string inside = "/" + a_found + "/", top = a_found + "/";
            for (std::size_t i = 0; i < state.nodes.size(); i++) {
                const std::string_view path = state.nodes[i]->name.c_str();
                if (i != found && (path.find(inside) != std::string_view::npos || path.starts_with(top))) {
                    out.push_back(i);
                }
            }
            return out;
        }

        // The node whose own name has every one of a_parts in it, the shortest such, never an end or nub; kNone if none.
        std::size_t BoneNamed(std::initializer_list<std::string_view> a_parts)
        {
            std::size_t found = kNone, length = 0;
            for (std::size_t i = 0; i < state.nodes.size(); i++) {
                std::string own(OwnName(state.nodes[i]->name.c_str()));
                std::transform(own.begin(), own.end(), own.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
                bool all = own.find("end") == std::string::npos && own.find("nub") == std::string::npos;
                for (const auto part : a_parts) {
                    all = all && own.find(part) != std::string::npos;
                }
                if (all && (found == kNone || own.size() < length)) {
                    found = i;
                    length = own.size();
                }
            }
            return found;
        }

        bool LoadModel()
        {
            const auto model = ModelView::Find(kModelName);
            if (model == 0 || model == state.model) {
                return state.node != nullptr;
            }
            std::vector<RE::NiNode*> nodes;
            auto node = ModelView::Instance(model, &nodes);
            if (!node) {
                return state.node != nullptr;
            }
            if (state.node && state.node->parent) {
                state.node->parent->DetachChild(state.node.get());
            }
            if (state.node) {
                retired.push_back(state.node);  // kept, never freed: hand-built geometry
            }
            state.node = node;
            state.nodes = std::move(nodes);
            state.arrivals++;
            state.rest.clear();
            state.restTurn.clear();
            for (auto* bone : state.nodes) {
                state.rest.push_back(bone->local.translate);
                state.restTurn.push_back(bone->local.rotate);
            }
            state.blend.Reset();
            state.look = {};
            std::string neck, head;
            state.neck = BoneAndBelow("neck", neck);
            state.head = BoneAndBelow("head", head);
            state.pelvis = BoneNamed({ "pelvis" });
            state.hipLeft = BoneNamed({ "thig", "left" });
            state.hipRight = BoneNamed({ "thig", "right" });
            if (state.neck.empty() && state.head.empty()) {
                SKSE::log::warn("teimo: no neck or head among his {} bones: he won't look at Kumpo", state.nodes.size());
            } else {
                SKSE::log::info("teimo: looks at Kumpo with {} ({} nodes) and {} ({} nodes)", neck.empty() ? "no neck" : neck, state.neck.size(),
                    head.empty() ? "no head" : head, state.head.size());
            }
            state.mismatchLogged = false;
            state.badPoseLogged = false;
            state.lit = 0;
            state.model = model;
            state.shown = false;
            SKSE::log::info("teimo: MSC's Teimo arrived (model {:08X})", model);
            return true;
        }

        // His bone nodes (each relative to his root) as drawn this frame: between MSC's last two poses when it is for
        // this model (teimo_pose.h), else where they were built.
        void PoseBones()
        {
            if (state.posed) {
                state.posed = false;
                const auto& pose = state.pose;
                if (pose.model == state.model && pose.count == state.nodes.size()) {
                    state.blend.Arrive(pose, state.clock);
                    state.poses++;
                } else if (!state.mismatchLogged && pose.model == state.model) {
                    state.mismatchLogged = true;
                    SKSE::log::warn("teimo: MSC poses {} bones of model {:08X}, it has {}", pose.count, state.model, state.nodes.size());
                }
            }
            const bool posed = state.blend.Any() && state.blend.Count() == state.nodes.size();
            float      moved = 0.0f;
            for (std::size_t i = 0; i < state.nodes.size(); i++) {
                auto* node = state.nodes[i];
                if (!posed) {
                    node->local.rotate = state.restTurn[i];
                    node->local.translate = state.rest[i];
                    continue;
                }
                const auto in = state.blend.At(static_cast<std::uint32_t>(i), state.clock);
                float      m[3][3];
                Coords::ToMatrix({ in.rotation[0], in.rotation[1], in.rotation[2], in.rotation[3] }, m);
                for (int r = 0; r < 3; r++) {
                    for (int c = 0; c < 3; c++) {
                        node->local.rotate.entry[r][c] = m[r][c];
                    }
                }
                node->local.translate = RE::NiPoint3(in.translation[0], in.translation[1], in.translation[2]);
                moved = (std::max)(moved, node->local.translate.GetDistance(state.rest[i]));
            }
            state.moved = moved;
            if (posed) {
                state.frames++;
                if (state.blend.Progress(state.clock) < 1.0f) {
                    state.between++;
                }
                if (state.frames == 600) {
                    SKSE::log::info("teimo: posed every frame: {} of {} frames between two of MSC's {} poses", state.between, state.frames, state.poses);
                }
            }
        }

        // Turns a_nodes by a_turn (his model's frame) about a_origin: a bone and the ones below it.
        void Turn(const std::vector<std::size_t>& a_nodes, const float (&a_turn)[3][3], const RE::NiPoint3& a_origin)
        {
            RE::NiMatrix3 turn;
            for (int r = 0; r < 3; r++) {
                for (int c = 0; c < 3; c++) {
                    turn.entry[r][c] = a_turn[r][c];
                }
            }
            for (const auto i : a_nodes) {
                auto& local = state.nodes[i]->local;
                local.translate = a_origin + turn * (local.translate - a_origin);
                local.rotate = turn * local.rotate;
            }
        }

        // His neck and head turned toward Kumpo's eyes (a_kumpo his feet) from the pose drawn, within what a neck turns
        // (teimo_pose.h), at his head's pace: the neck takes a share, the head the rest. His model faces state.heading.
        void LookAtKumpo(const RE::NiPoint3& a_at, const RE::NiPoint3& a_kumpo, float a_delta)
        {
            const auto& pivot = !state.head.empty() ? state.head : state.neck;
            if (pivot.empty()) {
                return;
            }
            const auto&  local = state.nodes[pivot.front()]->local.translate;  // the bone itself comes first: nearest his root
            const float  c = std::cos(state.heading), s = std::sin(state.heading);
            const RE::NiPoint3 eyes(a_at.x + c * local.x + s * local.y, a_at.y - s * local.x + c * local.y, a_at.z + local.z);
            const auto   to = RE::NiPoint3(a_kumpo.x, a_kumpo.y, a_kumpo.z + kEyeHeight) - eyes;
            state.kumpoPitch = std::atan2(to.z, std::hypot(to.x, to.y));
            const Look   target = FlatDistance(a_at, a_kumpo) <= kTurnRange ? LookToward(to.x, to.y, to.z, state.heading) : Look{};
            state.look = TurnLook(state.look, target, a_delta);
            const bool both = !state.neck.empty() && !state.head.empty();
            float      neckTurn[3][3];
            LookMatrix(state.look, both ? kNeckShare : 1.0f, neckTurn);
            if (!state.neck.empty()) {
                Turn(state.neck, neckTurn, state.nodes[state.neck.front()]->local.translate);
            }
            if (!state.head.empty()) {
                // The rest of the look, about the head where the neck took it: all of it, less the neck's share.
                float rest[3][3];
                HeadTurn(state.look, both ? kNeckShare : 0.0f, rest);
                Turn(state.head, rest, state.nodes[state.head.front()]->local.translate);
            }
        }

        // How far up (radians) his face is turned as drawn from his head as baked (FrontPitch: the look's pitch as it
        // lands on his head, whether the bake itself is level is MSC's TeimoMoves.Straighten). 0 without a head or neck.
        float FacePitch()
        {
            const auto& pivot = !state.head.empty() ? state.head : state.neck;
            if (pivot.empty() || pivot.front() >= state.restTurn.size()) {
                return 0.0f;
            }
            const auto& rest = state.restTurn[pivot.front()];
            const auto& now = state.nodes[pivot.front()]->local.rotate;
            float       r[3][3], n[3][3];
            for (int i = 0; i < 3; i++) {
                for (int j = 0; j < 3; j++) {
                    r[i][j] = rest.entry[i][j];
                    n[i][j] = now.entry[i][j];
                }
            }
            return FrontPitch(r, n);
        }

        // How far (radians, seen from above) his face points from Kumpo's eyes as drawn: his face's way is from his head
        // node to the middle of the plain meshes on it (his glasses and cap, in front of his face whatever the bones'
        // axes), so a head left turned aside shows here even while the look is straight ahead. -1 without them.
        float FaceOff(const RE::NiPoint3& a_kumpo)
        {
            const auto& pivot = !state.head.empty() ? state.head : state.neck;
            if (pivot.empty() || !state.node || !state.shown) {
                return -1.0f;
            }
            auto*        head = state.nodes[pivot.front()];
            RE::NiPoint3 sum;
            int          count = 0;
            for (const auto i : pivot) {  // the head and the nodes below it
                for (auto& child : state.nodes[i]->GetChildren()) {
                    auto* shape = child ? child->AsGeometry() : nullptr;
                    if (!shape || std::string_view(shape->name.c_str()).find('|') != std::string_view::npos) {
                        continue;  // a skinned piece ("mesh|bone"), not a plain mesh
                    }
                    sum += shape->worldBound.center;
                    count++;
                }
            }
            if (count == 0) {
                return -1.0f;
            }
            const auto face = sum / static_cast<float>(count) - head->world.translate;
            const auto to = RE::NiPoint3(a_kumpo.x, a_kumpo.y, a_kumpo.z + kEyeHeight) - head->world.translate;
            return std::abs(std::remainder(std::atan2(face.x, face.y) - std::atan2(to.x, to.y), 6.2831853f));
        }

        // Flat units between his pelvis as drawn and his model's root (MSC's side bakes him around where he stands, so
        // about 0 whatever MSC's Teimo is doing in his shop); -1 when not drawn or without a pelvis.
        float BodyOff()
        {
            if (state.pelvis == kNone || !state.node || !state.shown) {
                return -1.0f;
            }
            const auto d = state.nodes[state.pelvis]->world.translate - state.node->world.translate;
            return std::sqrt(d.x * d.x + d.y * d.y);
        }

        // Radians (seen from above) between the way his hips face as drawn (his right hip from his left, turned a
        // quarter) and the way his model faces; -1 when not drawn or without both hips.
        float HipsOff()
        {
            if (state.hipLeft == kNone || state.hipRight == kNone || !state.node || !state.shown) {
                return -1.0f;
            }
            const auto r = state.nodes[state.hipRight]->world.translate - state.nodes[state.hipLeft]->world.translate;
            if (r.x * r.x + r.y * r.y < 1e-6f) {
                return -1.0f;
            }
            return std::abs(std::remainder(std::atan2(-r.y, r.x) - state.heading, 6.2831853f));
        }

        void HideModel()
        {
            if (state.node && state.shown) {
                state.node->SetAppCulled(true);
                state.shown = false;
            }
        }

        void SetHeading(RE::NiMatrix3& a_m, float a_heading)
        {
            // Turns the model's +Y (its front) to the heading, clockwise from north (+Y).
            const float c = std::cos(a_heading), s = std::sin(a_heading);
            a_m.entry[0][0] = c;
            a_m.entry[0][1] = s;
            a_m.entry[0][2] = 0.0f;
            a_m.entry[1][0] = -s;
            a_m.entry[1][1] = c;
            a_m.entry[1][2] = 0.0f;
            a_m.entry[2][0] = 0.0f;
            a_m.entry[2][1] = 0.0f;
            a_m.entry[2][2] = 1.0f;
        }

        void Send(const Line& a_line, const RE::NiPoint3& a_head)
        {
            Protocol::TeimoLine message{};
            message.position[0] = a_head.x;
            message.position[1] = a_head.y;
            message.position[2] = a_head.z;
            message.length = static_cast<std::uint32_t>((std::min)(a_line.clip.size(), static_cast<std::size_t>(Protocol::kTeimoClipMax)));
            std::memcpy(message.clip, a_line.clip.data(), message.length);
            if (!LinkService::Get().Send(Protocol::MessageType::TeimoLine, &message, sizeof(message))) {
                SKSE::log::warn("teimo: {} didn't go to MSC (ring full or link down)", a_line.clip);
            }
        }

        void Say(RE::PlayerCharacter* a_player, RE::Actor* a_teimo, Topic a_topic, const char* a_why)
        {
            std::uniform_real_distribution<double> unit(0.0, 1.0);
            const auto*                            line = state.talk.Say(a_topic, state.clock, unit(state.random));
            if (!line) {
                return;
            }
            auto head = a_teimo->GetPosition();
            head.z += kHeadHeight;
            Send(*line, head);
            state.line = line;
            state.lastClip = std::string(line->clip);
            state.lastTopic = std::string(TopicName(a_topic));
            state.lastAt = state.clock;
            state.lines++;
            SKSE::log::info("teimo: says {} ({}, {}): \"{}\", Kumpo {:.1f} m away", line->clip, TopicName(a_topic), a_why,
                line->captions[0].text, FlatDistance(a_player->GetPosition(), a_teimo->GetPosition()) / 70.0f);
        }
    }

    namespace
    {
        // His base record takes its face from kFaceNpc (as an NPC templated on another for its traits
        // does): FaceGen, head parts and tint, before his 3D first loads. His own race, voice and AI stay.
        // True when it put the face on, false when he wore it already or has none to wear.
        bool WearFace(RE::Actor* a_teimo)
        {
            auto* npc = a_teimo->GetActorBase();
            auto* face = RE::TESForm::LookupByID<RE::TESNPC>(kFaceNpc);
            if (!npc || !face || face == npc) {
                SKSE::log::warn("teimo: no face to wear (his base {}, Skyrim.esm's {:08X} {}): his Skyrim head may be black",
                    npc ? "found" : "missing", kFaceNpc, face ? "found" : "missing");
                return false;
            }
            if (face->race != npc->race) {
                SKSE::log::warn("teimo: {:08X} is of another race than his base: his own face kept", kFaceNpc);
                return false;
            }
            if (npc->faceNPC == face) {
                return false;
            }
            npc->faceNPC = face;
            SKSE::log::info("teimo: his Skyrim body wears {:08X}'s face ({})", kFaceNpc, face->GetName());
            return true;
        }
    }

    void OnDataLoaded()
    {
        auto* data = RE::TESDataHandler::GetSingleton();
        auto* teimo = data && data->LookupLoadedModByName(kPlugin) ? data->LookupForm<RE::Actor>(kTeimoRef, kPlugin) : nullptr;
        state.id = teimo ? teimo->GetFormID() : 0;
        teimoId = state.id;
        if (!teimo) {
            SKSE::log::info("teimo: {} has no Teimo (not loaded, or older than his stall): no Teimo in Riverwood", kPlugin);
            return;
        }
        state.home = teimo->GetAngleZ();
        state.homeAt = teimo->GetPosition();
        WearFace(teimo);
        SKSE::log::info("teimo: at his stall in Riverwood ({:08X}) at ({:.0f},{:.0f},{:.0f}) facing {:.2f}", state.id, teimo->GetPositionX(),
            teimo->GetPositionY(), teimo->GetPositionZ(), state.home);
    }

    void OnGameLoaded()
    {
        state.talk.Reset();
        state.clock = 0.0;
        state.blend.Reset();  // its times are on the clock just reset
        state.look = {};
        state.line = nullptr;
        state.lines = 0;
        state.lastAt = -1.0;
        state.hiddenRoot = nullptr;
        state.culled.clear();
        state.headingSet = false;
        talkedTo = false;
        state.billCount = 0;
        state.billTotal = 0.0f;
        state.paid = 0;
        state.paidTotal = 0.0f;
        state.lastPaid = 0.0f;
        state.stolen = 0;
        state.hits = 0;
        state.arrivals = 0;
        state.poses = 0;
        state.frames = 0;
        state.between = 0;
        state.moved = 0.0f;
        state.bounty = 0;
        state.shorts = 0;
        state.money = -1.0f;
        state.spot = {};
        state.spot.Load();  // a save keeps him wherever he stood: off his spot, he's put back at once
        state.snaps = 0;
        state.stops = 0;
        state.inFight = false;
        state.kumpoFights = 0;
        state.dressings = 0;
        state.dressCheck = kDressEvery;  // his outfit may not be on yet as his 3D comes in
        state.bare = 0;
        // A load reverts his base record to the plugin's, the face with it, when a save before it had changed
        // that record (his outfit, an actor reset): put the face back on, and build his 3D again if it was
        // built with his own (a black head).
        state.faceReset = false;
        state.faceAgain = 0;
        auto* teimo = state.id ? RE::TESForm::LookupByID<RE::Actor>(state.id) : nullptr;
        if (teimo && WearFace(teimo)) {
            state.faceAgain++;
            state.faceReset = teimo->Is3DLoaded();  // not loaded yet: it's built with the face on
            SKSE::log::info("teimo: the load took his borrowed face off, put back on{}", state.faceReset ? ", his 3D to be built again" : "");
        }
        state.stallSent = 0;  // a load hands over again: send the stall for that anchor (MSC starts the stall over)
    }

    namespace
    {
        // A fight by his stall isn't his: his package ignores combat, and one he's pulled into anyway
        // (Kumpo punched him: in combat, or angry with the player) he's taken back out of, alarm and all.
        // Idle off his spot (pushed, back from running off at the horn, or where a save had him), he's put
        // back on it, facing his counter (teimo_talk.h Spot). Undressed (an actor reset), his outfit goes
        // back on. Idle here is only what Moving() says: a push while he's talking to Kumpo is put right too.
        // False when his 3D was just built again (the face put back on after a load): nothing more this frame.
        bool Mind(RE::Actor* a_teimo, RE::PlayerCharacter* a_player, float a_delta)
        {
            if (state.faceReset) {
                state.faceReset = false;
                SKSE::log::info("teimo: his 3D built again, with the face put back on");
                HideModel();
                if (state.hiddenRoot) {
                    ShowBody();
                    state.hiddenRoot = nullptr;
                }
                a_teimo->DoReset3D(false);
                return false;
            }
            if (a_teimo->IsDead()) {
                return true;
            }
            const bool fighting = a_teimo->IsInCombat();
            const bool angry = a_teimo->IsAngryWithPlayer();
            if (fighting || angry) {
                if (!state.inFight) {
                    auto       target = a_teimo->GetActorRuntimeData().currentCombatTarget.get();
                    const bool kumpo = angry || target.get() == a_player;
                    state.stops++;
                    state.kumpoFights += kumpo ? 1 : 0;
                    SKSE::log::info("teimo: pulled into a fight (in combat {}, with {}, angry with the player {}), he stays out of it and minds his stall",
                        fighting, target ? target->GetDisplayFullName() : "nobody", angry);
                }
                if (auto* lists = RE::ProcessLists::GetSingleton()) {
                    lists->StopCombatAndAlarmOnActor(a_teimo, false);
                }
                a_teimo->StopCombat();
                a_teimo->GetActorRuntimeData().boolFlags.reset(RE::Actor::BOOL_FLAGS::kAngryWithPlayer);
            }
            state.inFight = fighting || angry;
            state.dressCheck -= a_delta;
            if (state.dressCheck <= 0.0f) {
                state.dressCheck = kDressEvery;
                auto* npc = a_teimo->GetActorBase();
                auto* outfit = npc ? npc->defaultOutfit : nullptr;
                const bool bare = outfit && !a_teimo->GetWornArmor(RE::BGSBipedObjectForm::BipedObjectSlot::kBody);
                state.bare = bare ? state.bare + 1 : 0;
                if (state.bare >= 2) {
                    state.bare = 0;
                    state.dressings++;
                    SKSE::log::info("teimo: nothing on his body (an actor reset?), his outfit {:08X} put back on", outfit->GetFormID());
                    a_teimo->AddWornOutfit(outfit, true);
                }
            }
            const auto at = a_teimo->GetPosition();
            if (state.spot.Tick(a_delta, Moving(a_teimo) == nullptr, FlatDistance(at, state.homeAt), FlatDistance(a_player->GetPosition(), state.homeAt))) {
                state.snaps++;
                SKSE::log::info("teimo: {:.0f} units off his spot, put back on it", FlatDistance(at, state.homeAt));
                a_teimo->SetPosition(state.homeAt, true);
                a_teimo->SetAngle(RE::NiPoint3(0.0f, 0.0f, state.home));
            }
            return true;
        }
    }

    void Draw(RE::PlayerCharacter* a_player, float a_delta)
    {
        state.clock += a_delta;  // whoever has the player: his lines and captions run on while Skyrim has it
        mscOwns = PlayerSync::Owned();
        if (!mscOwns) {
            talkedTo = false;        // E with Skyrim's own player: no Kumpo to greet
            state.talk.EndVisit();   // whatever visit there was ended with the handover, without a goodbye
        }
        auto* teimo = Find();
        auto* root = teimo && !teimo->IsDisabled() && teimo->Is3DLoaded() ? teimo->Get3D(false) : nullptr;
        if (root && !Mind(teimo, a_player, a_delta)) {
            return;  // his 3D is being built again: root is gone
        }
        if (!root || !LoadModel()) {
            HideModel();
            return;
        }
        if (const char* busy = Busy(teimo)) {
            if (state.shown) {
                SKSE::log::info("teimo: {}, shown as Skyrim's actor until he's back at his stall", busy);
            }
            HideModel();
            if (state.hiddenRoot) {
                ShowBody();
                state.hiddenRoot = nullptr;
            }
            return;
        }
        auto* scene = Scene();
        if (scene && state.node->parent != scene) {
            if (state.node->parent) {
                state.node->parent->DetachChild(state.node.get());
            }
            scene->AttachChild(state.node.get(), true);
            state.lit = 0;
        }
        // His body hidden once his model is up, and again now and then (a head or gear loading late).
        state.hideIn -= a_delta;
        if (root != state.hiddenRoot) {
            state.culled.clear();  // a new 3D: the old one's shapes are gone with it
        }
        if (root != state.hiddenRoot || state.hideIn <= 0.0f) {
            HideBody(root);
            state.hiddenRoot = root;
            state.hideIn = kHideEvery;
        }

        const auto at = teimo->GetPosition();
        const auto kumpo = a_player->GetPosition();
        if (!state.headingSet) {
            state.heading = state.home;
            state.headingSet = true;
        }
        const float target = FlatDistance(at, kumpo) <= kTurnRange ? FaceFrom(state.home, HeadingTo(kumpo.x - at.x, kumpo.y - at.y)) : state.home;
        state.heading = TurnToward(state.heading, target, a_delta);

        auto& node = *state.node;
        SetHeading(node.local.rotate, state.heading);
        node.local.translate = at;
        node.local.scale = 1.0f;
        PoseBones();
        LookAtKumpo(at, kumpo, a_delta);
        node.SetAppCulled(false);
        RE::NiUpdateData update{};
        node.Update(update);
        if (state.lit != ModelView::LitEpoch()) {  // shown and placed: Skyrim's lights take him
            if (ModelView::Lit(state.node.get())) {
                state.lit = ModelView::LitEpoch();
            }
        }
        if (!state.shown) {
            state.shown = true;
            SKSE::log::info("teimo: drawn as MSC's Teimo at ({:.0f},{:.0f},{:.0f}), his Skyrim body hidden", at.x, at.y, at.z);
        }
    }

    void Update(RE::PlayerCharacter* a_player, float a_drunk, bool a_inVehicle, std::uint32_t a_generation)
    {
        state.drunk = a_drunk;
        const bool up = LinkService::Get().IsUp();  // a link that comes back re-anchors, and the new generation sends the stall again
        auto* teimo = Find();
        if (teimo && teimo->Is3DLoaded() && !teimo->IsDisabled() && up && a_generation != 0 && a_generation != state.stallSent &&
            FlatDistance(teimo->GetPosition(), a_player->GetPosition()) <= kStallReach) {
            const auto stall = MakeStall(a_generation, Point{ state.homeAt.x, state.homeAt.y, state.homeAt.z }, state.home);
            if (LinkService::Get().Send(Protocol::MessageType::TeimoStall, &stall, sizeof(stall))) {
                state.stallSent = a_generation;
                state.billCount = 0;
                state.billTotal = 0.0f;
                SKSE::log::info("teimo: the stall's {} goods to MSC for gen {}, Kumpo {:.0f} m from him", stall.count, a_generation,
                    FlatDistance(teimo->GetPosition(), a_player->GetPosition()) / 70.0f);
            }
        }
        if (!teimo || !teimo->Is3DLoaded() || teimo->IsDisabled() || teimo->IsDead() || !LinkService::Get().IsUp() || a_inVehicle) {
            talkedTo = false;
            state.talk.EndVisit();  // Kumpo went far away, drives past (or the link went): a later walk-up is a new visit
            return;
        }
        const float distance = FlatDistance(teimo->GetPosition(), a_player->GetPosition());
        if (talkedTo.exchange(false) && distance <= kAround) {
            if (state.billCount > 0) {
                // Goods on the counter: talking to him is paying, as a click on MSC's register is.
                Protocol::TeimoPay pay{ ++state.paySeq, 0 };
                if (LinkService::Get().Send(Protocol::MessageType::TeimoPay, &pay, sizeof(pay))) {
                    SKSE::log::info("teimo: Kumpo pays for {} goods, {} gold (pay {})", state.billCount, Marks(state.billTotal), pay.seq);
                } else {
                    SKSE::log::warn("teimo: the payment didn't go to MSC (ring full or link down)");
                }
                return;
            }
            if (const auto topic = state.talk.OnTalk(state.clock, distance)) {
                Say(a_player, teimo, *topic, "Kumpo talks to him");
                return;
            }
        }
        if (const auto topic = state.talk.Tick(state.clock, distance, a_drunk)) {
            Say(a_player, teimo, *topic, *topic == Topic::kChat ? "Kumpo hangs about" : *topic == Topic::kBye ? "Kumpo walks off" : *topic == Topic::kDrunk ? "Kumpo is drunk" : "Kumpo walks up");
        }
    }

    bool IsTeimo(const RE::TESObjectREFR* a_ref)
    {
        return a_ref && state.id && a_ref->GetFormID() == state.id;
    }

    void OnHit(RE::PlayerCharacter* a_player, RE::Actor* a_target, bool a_piss)
    {
        if (!IsTeimo(a_target) || a_target->IsDead()) {
            return;
        }
        if (!a_piss) {
            state.hits++;
        }
        const auto topic = a_piss ? Topic::kPissed : Topic::kHit;
        if (const auto say = state.talk.OnInsult(topic, state.clock, FlatDistance(a_target->GetPosition(), a_player->GetPosition()))) {
            Say(a_player, a_target, *say, a_piss ? "pissed on" : "hit");
        }
    }

    void OnFinger(RE::PlayerCharacter* a_player, float a_dirX, float a_dirY)
    {
        auto* teimo = Find();
        if (!teimo || !teimo->Is3DLoaded() || teimo->IsDead()) {
            return;
        }
        const auto at = teimo->GetPosition();
        const auto kumpo = a_player->GetPosition();
        if (!SeesFinger(at.x - kumpo.x, at.y - kumpo.y, a_dirX, a_dirY)) {
            return;
        }
        const float looking = state.shown ? state.heading : teimo->GetAngleZ();
        if (std::abs(std::remainder(HeadingTo(kumpo.x - at.x, kumpo.y - at.y) - looking, 6.2831853f)) > kFacesFor) {
            SKSE::log::info("teimo: the finger is pointed at him, but he looks the other way");
            return;
        }
        bool unused = false;
        if (!teimo->HasLineOfSight(a_player, unused)) {
            SKSE::log::info("teimo: the finger is pointed at him, but he can't see Kumpo");
            return;
        }
        if (const auto say = state.talk.OnInsult(Topic::kFinger, state.clock, FlatDistance(at, kumpo))) {
            Say(a_player, teimo, *say, "the finger");
        }
    }

    void OnPose(const std::uint8_t* a_data, std::uint32_t a_size)
    {
        if (a_size < sizeof(Protocol::TeimoPose)) {
            SKSE::log::warn("teimo: bad TeimoPose ({} bytes)", a_size);
            return;
        }
        Protocol::TeimoPose pose{};
        std::memcpy(&pose, a_data, sizeof(pose));
        if (pose.count > Protocol::kTeimoBoneMax) {
            if (!std::exchange(state.badPoseLogged, true)) {
                SKSE::log::warn("teimo: TeimoPose with {} bones, past {}", pose.count, Protocol::kTeimoBoneMax);
            }
            return;
        }
        // Only sane numbers reach his nodes: finite, within his reach of his root, unit rotations.
        constexpr float kBoneReach = 300.0f;  // units (4 m): no bone of his is farther from his feet
        for (std::uint32_t i = 0; i < pose.count; i++) {
            auto& bone = pose.bones[i];
            float length = 0.0f;
            for (int k = 0; k < 4; k++) {
                if (!std::isfinite(bone.rotation[k]) || (k < 3 && !std::isfinite(bone.translation[k]))) {
                    if (!std::exchange(state.badPoseLogged, true)) {
                        SKSE::log::warn("teimo: TeimoPose bone {} isn't finite, dropped", i);
                    }
                    return;
                }
                length += bone.rotation[k] * bone.rotation[k];
            }
            if (length < 1e-6f) {
                if (!std::exchange(state.badPoseLogged, true)) {
                    SKSE::log::warn("teimo: TeimoPose bone {} has no rotation, dropped", i);
                }
                return;
            }
            length = std::sqrt(length);
            for (int k = 0; k < 4; k++) {
                bone.rotation[k] /= length;
            }
            for (int k = 0; k < 3; k++) {
                bone.translation[k] = std::clamp(bone.translation[k], -kBoneReach, kBoneReach);
            }
        }
        state.pose = pose;
        state.posed = true;
    }

    void OnShop(RE::PlayerCharacter* a_player, const std::uint8_t* a_data, std::uint32_t a_size)
    {
        if (a_size < sizeof(Protocol::TeimoShop)) {
            SKSE::log::warn("teimo: bad TeimoShop ({} bytes)", a_size);
            return;
        }
        Protocol::TeimoShop shop{};
        std::memcpy(&shop, a_data, sizeof(shop));
        auto*       teimo = Find();
        const float distance = teimo ? FlatDistance(teimo->GetPosition(), a_player->GetPosition()) : 1e9f;
        switch (shop.kind) {
        case Protocol::kShopBill:
            {
                const bool more = shop.count > state.billCount;
                state.billCount = shop.count;
                state.billTotal = shop.total;
                SKSE::log::info("teimo: {} goods on the counter, {} gold", shop.count, Marks(shop.total));
                if (more) {
                    RE::SendHUDMessage::ShowHUDMessage(BillNote(shop.count, shop.total).c_str());
                }
                return;
            }
        case Protocol::kShopPaid:
            {
                state.paid += shop.count;
                state.paidTotal += shop.total;
                state.lastPaid = shop.total;
                state.money = shop.money;
                state.billCount = 0;
                state.billTotal = 0.0f;
                const bool beer = (shop.products & (1u << Protocol::kShopBeer)) != 0;
                const auto topic = beer && state.drunk >= kDrunkAt ? Topic::kDrunkBuy : Topic::kPaid;
                SKSE::log::info("teimo: Kumpo paid {} gold for {} goods (pay {}), {} gold left", Marks(shop.total), shop.count, shop.seq, Marks(shop.money));
                if (teimo && state.talk.OnShop(topic, state.clock)) {
                    Say(a_player, teimo, topic, topic == Topic::kDrunkBuy ? "Kumpo buys beer drunk" : "Kumpo paid");
                }
                return;
            }
        case Protocol::kShopShort:
            {
                state.shorts++;
                state.money = shop.money;
                SKSE::log::info("teimo: {} gold due for {} goods, Kumpo has {}: not enough", Marks(shop.total), shop.count, Marks(shop.money));
                if (teimo && state.talk.OnShop(Topic::kShort, state.clock)) {
                    Say(a_player, teimo, Topic::kShort, "Kumpo can't pay");
                }
                return;
            }
        case Protocol::kShopStolen:
            {
                state.stolen += shop.count;
                const auto bounty = TheftBounty(shop.total);
                auto*      data = RE::TESDataHandler::GetSingleton();
                auto*      hold = data ? data->LookupForm<RE::TESFaction>(kWhiterunCrime, "Skyrim.esm"sv) : nullptr;
                if (hold && teimo && !teimo->IsDead()) {
                    a_player->ModCrimeGoldValue(hold, false, static_cast<std::int32_t>(bounty));
                    state.bounty += bounty;
                    RE::SendHUDMessage::ShowHUDMessage(fmt::format("Teimo saw you walk off without paying: {} gold bounty", bounty).c_str());
                    SKSE::log::info("teimo: {} goods worth {} gold carried off unpaid: {} gold bounty in Whiterun Hold, now {}", shop.count, Marks(shop.total),
                        bounty, a_player->GetCrimeGoldValue(hold));
                } else {
                    SKSE::log::info("teimo: {} goods carried off unpaid, nobody to mind it (no Whiterun crime faction, or Teimo isn't there)", shop.count);
                }
                if (teimo) {
                    if (const auto say = state.talk.OnInsult(Topic::kStolen, state.clock, distance)) {
                        Say(a_player, teimo, *say, "goods carried off");
                    }
                }
                return;
            }
        default:
            SKSE::log::warn("teimo: unknown TeimoShop kind {}", shop.kind);
        }
    }

    bool DebugTalk()
    {
        auto* teimo = Find();
        if (!teimo || !mscOwns) {
            return false;
        }
        return OnTalk(teimo);
    }

    bool OnTalk(const RE::Actor* a_actor)
    {
        const auto id = teimoId.load();
        if (!a_actor || id == 0 || a_actor->GetFormID() != id) {
            return false;
        }
        if (mscOwns) {
            talkedTo = true;  // only Kumpo gets the greeting, not Skyrim's own player pressing E
        }
        return true;
    }

    std::string CurrentCaption()
    {
        if (!state.line) {
            return {};
        }
        const float into = static_cast<float>(state.clock - state.talk.StartedAt());
        if (into >= state.line->seconds) {
            state.line = nullptr;  // over; a story's gap between its captions is not
            return {};
        }
        const auto text = CaptionAt(*state.line, into);
        return text.empty() ? std::string{} : "Teimo: " + std::string(text);
    }

    Status Describe()
    {
        Status s;
        auto*  teimo = Find();
        s.found = state.id != 0;
        s.loaded = teimo && teimo->Is3DLoaded();
        s.drawn = state.shown;
        s.model = state.model;
        if (teimo) {
            s.found = true;
            s.position = teimo->GetPosition();
            s.fighting = teimo->IsInCombat();
            s.fleeing = Fleeing(teimo);
            auto* pc = RE::PlayerCharacter::GetSingleton();
            s.hostile = pc && teimo->IsHostileToActor(pc);
            s.angry = teimo->IsAngryWithPlayer();
            s.dressed = teimo->GetWornArmor(RE::BGSBipedObjectForm::BipedObjectSlot::kBody) != nullptr;
            s.offSpot = FlatDistance(s.position, state.homeAt);
            s.angle = teimo->GetAngleZ();
            if (auto* npc = teimo->GetActorBase()) {
                s.faceNpc = npc->GetRootFaceNPC() ? npc->GetRootFaceNPC()->GetFormID() : 0;
            }
            if (auto* player = RE::PlayerCharacter::GetSingleton()) {
                s.distance = FlatDistance(s.position, player->GetPosition());
                const auto to = player->GetPosition();
                s.offPlayer = std::abs(std::remainder(HeadingTo(to.x - s.position.x, to.y - s.position.y) - state.heading, 6.2831853f));
                s.faceOff = FaceOff(to);
            }
        }
        s.heading = state.heading;
        s.home = state.home;
        s.visiting = state.talk.Visiting();
        s.lastClip = state.lastClip;
        s.lastTopic = state.lastTopic;
        s.lastAt = state.lastAt;
        s.lines = state.lines;
        s.caption = CurrentCaption();
        s.billCount = state.billCount;
        s.billTotal = state.billTotal;
        s.paid = state.paid;
        s.paidTotal = state.paidTotal;
        s.lastPaid = state.lastPaid;
        s.stolen = state.stolen;
        s.bounty = state.bounty;
        s.shorts = state.shorts;
        s.money = state.money;
        s.stallSent = state.stallSent;
        s.hits = state.hits;
        s.snaps = state.snaps;
        s.stops = state.stops;
        s.dressings = state.dressings;
        s.faceAgain = state.faceAgain;
        s.offHome = std::abs(std::remainder(state.heading - state.home, 6.2831853f));
        if (auto* data = RE::TESDataHandler::GetSingleton(); data && data->LookupLoadedModByName(kPlugin)) {
            if (auto* stall = data->LookupForm<RE::TESObjectREFR>(kStallRef, kPlugin)) {
                const auto at = stall->GetPosition();
                s.stallFwd = (at.x - state.homeAt.x) * std::sin(state.home) + (at.y - state.homeAt.y) * std::cos(state.home);
            }
        }
        s.kumpoFights = state.kumpoFights;
        s.arrivals = state.arrivals;
        s.poses = state.poses;
        s.frames = state.frames;
        s.between = state.between;
        s.moved = state.moved;
        s.lookYaw = state.look.yaw;
        s.lookPitch = state.look.pitch;
        s.facePitch = state.shown ? FacePitch() : 0.0f;
        s.kumpoPitch = state.kumpoPitch;
        s.lookBones = static_cast<std::uint32_t>(state.neck.size() + state.head.size());
        s.bodyOff = BodyOff();
        s.hipsOff = HipsOff();
        return s;
    }

    RE::NiNode* Node()
    {
        return state.shown ? state.node.get() : nullptr;
    }

    RE::Actor* Actor()
    {
        return Find();
    }

    bool DebugSay(RE::PlayerCharacter* a_player, Topic a_topic)
    {
        auto* teimo = Find();
        if (!teimo || !teimo->Is3DLoaded() || !LinkService::Get().IsUp()) {
            return false;
        }
        Say(a_player, teimo, a_topic, "test kit");
        return true;
    }

    std::string_view TopicName(Topic a_topic)
    {
        switch (a_topic) {
        case Topic::kGreet:
            return "greet";
        case Topic::kDrunk:
            return "drunk";
        case Topic::kChat:
            return "chat";
        case Topic::kBye:
            return "bye";
        case Topic::kFinger:
            return "finger";
        case Topic::kPissed:
            return "pissed";
        case Topic::kHit:
            return "hit";
        case Topic::kPaid:
            return "paid";
        case Topic::kDrunkBuy:
            return "drunkbuy";
        case Topic::kShort:
            return "short";
        case Topic::kStolen:
            return "stolen";
        }
        return "?";
    }

    std::optional<Topic> TopicByName(std::string_view a_name)
    {
        for (std::size_t i = 0; i < kTopicCount; i++) {
            if (TopicName(static_cast<Topic>(i)) == a_name) {
                return static_cast<Topic>(i);
            }
        }
        return std::nullopt;
    }
}
