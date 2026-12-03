#include "vehicle/VehicleView.h"

#include "coords.h"
#include "lamp_hold.h"
#include "model/ModelView.h"
#include "part_set.h"
#include "vehicle/Hitbox.h"

namespace PerkeleRim::VehicleView
{
    namespace
    {
        // Each vehicle's model as MSC sends it (ModelChunk, msc/src/Game/VehicleModel.cs), read from
        // MSC's running vehicle and named like PlayerCurrentVehicle: one node per MSC object, posed
        // from VehicleParts. Nothing is drawn until it has arrived. By vehicle id - 1.
        constexpr std::array<std::string_view, Protocol::kVehicleCount> kModelNames{ "Hayosiko", "Jonnez", "Kekmet", "Gifu", "Satsuma" };

        struct Lamp
        {
            RE::NiPointer<RE::NiPointLight> light;
            std::uint32_t                   mode = 0;  // 0 = off, else the kLight* role that is lit
            const RE::BSPortalGraph*        graph = nullptr;  // the scene's portal graph (the cell's rooms) when it was added
        };

        struct View
        {
            RE::NiPointer<RE::NiNode> node;
            std::uint32_t             model = 0;  // ModelChunk.model node was built from
            std::vector<RE::NiNode*>  nodes;      // its ModelNodes, VehicleParts.parts order
            bool                      mismatchLogged = false;
            bool                      shown = false;
            std::uint32_t lit = 0;  // ModelView::LitEpoch() when registered with Skyrim's lights since last attached (ModelView::Lit)
            ModelView::Follower       follow;  // Skyrim's static lights gathering it again as it moves or its parts change
            Lamp                      lamps[(Protocol::kLightBeacon + 1) * 2];  // by kLight* role x 2 (the second for the right headlight), see UpdateLamps
        };
        std::array<View, Protocol::kVehicleCount> views;

        // The attached parts of a vehicle built from parts (PartSet, the Satsuma's): one node per part,
        // made from that part's own model and hung under the vehicle's node. Nodes are never destroyed
        // (ModelView): a part that comes off, or is built anew from another model, leaves its node in
        // a pool by model for the next part that looks the same.
        struct PartNode
        {
            RE::NiPointer<RE::NiNode> node;
            std::uint32_t             model = 0;
            Protocol::AttachedPart    posed{};        // the pose it was last given (PartSets::SamePose)
            bool                      fresh = true;   // built since: posed whatever it says
            std::uint32_t lit = 0;    // ModelView::LitEpoch() when registered with Skyrim's lights since attached (ModelView::Lit)
        };
        struct Parts
        {
            std::unordered_map<std::uint32_t, PartNode>                               nodes;  // by AttachedPart.part
            std::unordered_map<std::uint32_t, std::vector<RE::NiPointer<RE::NiNode>>> pool;   // by model
            PartSets::Built                                                           built;  // part -> model, what nodes has
            RE::NiNode*                                                               under = nullptr;  // the vehicle node they hang under
            std::uint32_t                                                             drawn = 0;        // parts (not pieces) built and visible
            std::uint32_t                                                             piecesDrawn = 0;  // moving pieces likewise (v60)
            std::uint32_t                                                             waiting = 0;  // parts and pieces whose model hasn't arrived, as last logged
            // Nodes of a former MSC session's models (ids are new each MSC start, so they never come back): kept, never
            // reused, since freeing them would run the game's destructors on hand-built geometry (ModelView).
            std::vector<RE::NiPointer<RE::NiNode>>                                    graveyard;
            std::unordered_set<std::uint32_t>                                         stale;  // those models
            std::size_t                                                               pooled = 0;  // nodes in pool
        };
        Parts satsumaParts;
        // The lamps stay out from a load screen until the player's new place is set (lamp_hold.h): a light keeps the
        // rooms of the cell it was added in, and the culling jobs crashed on an interior's freed rooms right after it.
        LampHold::Hold lampHold;
        std::vector<RE::NiPointer<RE::NiNode>> retired;  // vehicle nodes replaced (MSC restarted): kept so they are never freed

        // Part nodes built a frame at most: a fully built car arriving at once (a link-up) spreads
        // over a few frames, the rest counting as waiting.
        constexpr std::uint32_t kPartBuildsPerFrame = 8;

        // A part's node off the vehicle, back in the pool for its model.
        void PutBack(Parts& a_parts, PartNode& a_part)
        {
            a_part.node->SetAppCulled(true);
            if (a_part.node->parent) {
                a_part.node->parent->DetachChild(a_part.node.get());
            }
            if (a_parts.stale.contains(a_part.model)) {
                a_parts.graveyard.push_back(a_part.node);
            } else {
                a_parts.pool[a_part.model].push_back(a_part.node);
                a_parts.pooled++;
            }
        }

        // Skyrim's lights for the vehicle's lamps (MSC's Unity Lights arrive with the model, which of
        // them are on with VehicleParts.lights). Few on purpose: Skyrim lets only 4 lights cast
        // shadows at once, torches and campfires nearby included. So one shadow spotlight for the
        // headlights (the beam changes with low and high) and one for the Gifu's work lights, plain
        // point lights for the rear (tail, larger and brighter while braking), reversing, the cabin
        // and the Gifu's beacons (one amber light for both, flashing as they turn). Color, reach and
        // brightness are tuned here, not taken from MSC (its own are for Unity's units and exposure).

        struct Look
        {
            float rgb[3];
            float radius;       // units, 70 per meter
            float fade;         // brightness
            float spotDegrees;  // beam width of a shadow spotlight, 0 = point light
            const char* name;   // the light node's, so a test can tell the lamps apart (the test kit's light off name=)
        };

        constexpr float kHeadlightSplit = 40.0f;  // units between a role's lights from which each gets its own lamp

        constexpr Look kLow{ { 1.0f, 0.88f, 0.68f }, 2500.0f, 11.0f, 60.0f, "PerkeleRimLowBeam" };
        constexpr Look kHigh{ { 1.0f, 0.88f, 0.68f }, 4000.0f, 24.0f, 35.0f, "PerkeleRimHighBeam" };
        constexpr Look kTail{ { 1.0f, 0.08f, 0.05f }, 90.0f, 3.0f, 0.0f, "PerkeleRimTailLight" };
        constexpr Look kBrake{ { 1.0f, 0.08f, 0.05f }, 150.0f, 9.0f, 0.0f, "PerkeleRimBrakeLight" };
        constexpr Look kReverse{ { 1.0f, 1.0f, 1.0f }, 100.0f, 2.0f, 0.0f, "PerkeleRimReverseLight" };
        constexpr Look kInterior{ { 1.0f, 0.96f, 0.88f }, 120.0f, 1.2f, 0.0f, "PerkeleRimCabinLight" };
        constexpr Look kWork{ { 1.0f, 0.95f, 0.85f }, 1500.0f, 8.0f, 90.0f, "PerkeleRimWorkLight" };
        constexpr Look kBeacon{ { 1.0f, 0.5f, 0.05f }, 600.0f, 5.0f, 0.0f, "PerkeleRimBeacon" };

        constexpr float kBeaconHz = 1.5f;  // flashes per second of the beacons' light

        // How bright the beacons' light is right now: a turning beacon sweeps past, dim between sweeps.
        float BeaconLevel()
        {
            static const auto start = std::chrono::steady_clock::now();
            const float       t = std::chrono::duration<float>(std::chrono::steady_clock::now() - start).count();
            const float       s = std::sin(3.14159265f * kBeaconHz * t);
            return 0.15f + 0.85f * s * s * s * s;
        }

        // The lights of a role that are on, where they shine from and along on average.
        struct Group
        {
            int          count = 0;
            RE::NiPoint3 position{};
            RE::NiPoint3 direction{};
        };

        // a_side: -1 all of the role, 0 those left of a_mid (x), 1 those right of it.
        Group Collect(const std::vector<Model::Light>& a_lights, std::uint32_t a_on, std::uint32_t a_role, int a_side, float a_mid)
        {
            Group group;
            for (std::size_t i = 0; i < a_lights.size() && i < 32; i++) {
                const auto& l = a_lights[i];
                if (l.role != a_role || (a_on & (1u << i)) == 0 || (a_side == 0 && l.position[0] >= a_mid) || (a_side == 1 && l.position[0] < a_mid)) {
                    continue;
                }
                group.count++;
                group.position += RE::NiPoint3(l.position[0], l.position[1], l.position[2]);
                group.direction += RE::NiPoint3(l.direction[0], l.direction[1], l.direction[2]);
            }
            if (group.count > 0) {
                group.position /= static_cast<float>(group.count);
                group.direction.Unitize();
            }
            return group;
        }

        // Turns a light node so its local +X (the way Gamebryo lights shine) points along
        // a_direction, in the vehicle's frame.
        void Aim(RE::NiMatrix3& a_out, RE::NiPoint3 a_direction)
        {
            if (a_direction.Unitize() == 0.0f) {
                a_direction = RE::NiPoint3(0.0f, 1.0f, 0.0f);
            }
            const RE::NiPoint3 up = std::fabs(a_direction.z) > 0.99f ? RE::NiPoint3(0.0f, 1.0f, 0.0f) : RE::NiPoint3(0.0f, 0.0f, 1.0f);
            RE::NiPoint3       y = up.Cross(a_direction);
            y.Unitize();
            const RE::NiPoint3 z = a_direction.Cross(y);
            const RE::NiPoint3 columns[3] = { a_direction, y, z };
            for (int c = 0; c < 3; c++) {
                a_out.entry[0][c] = columns[c].x;
                a_out.entry[1][c] = columns[c].y;
                a_out.entry[2][c] = columns[c].z;
            }
        }

        void TurnOff(Lamp& a_lamp)
        {
            if (a_lamp.mode != 0) {
                if (auto* scene = RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0]) {
                    scene->RemoveLight(a_lamp.light.get());
                }
                a_lamp.mode = 0;
                SKSE::log::info("vehicle view: lamp off");
            }
        }

        // a_mode 0 switches the lamp off. A change of look re-adds the light (a shadow light's cone is
        // set when it is added); otherwise only its place moves.
        void Set(RE::NiNode& a_vehicle, Lamp& a_lamp, std::uint32_t a_mode, const Look& a_look, const Group& a_where, bool a_aimed, float a_level)
        {
            if (a_mode == 0) {
                TurnOff(a_lamp);
                return;
            }
            if (!a_lamp.light) {
                a_lamp.light.reset(RE::NiPointLight::Create());
                if (!a_lamp.light) {
                    return;
                }
                a_lamp.light->name = a_look.name;
                a_vehicle.AttachChild(a_lamp.light.get(), true);
            }
            auto& light = *a_lamp.light;
            light.local.translate = a_where.position;
            if (a_aimed) {
                Aim(light.local.rotate, a_where.direction);
            }
            light.GetLightRuntimeData().fade = a_look.fade * a_level;
            auto* scene = RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0];
            if (!scene) {
                return;
            }
            const RE::BSPortalGraph* graph = scene->GetRuntimeData().portalGraph;
            if (a_lamp.mode == a_mode) {
                // Another cell's rooms under it (a cell change no load screen announced): out this frame, added again
                // with the new ones the next (a removal and an addition of one light in one frame drop it).
                if (a_lamp.graph != graph) {
                    SKSE::log::info("vehicle view: the scene's rooms changed under a lit lamp ({} -> {})", static_cast<const void*>(a_lamp.graph), static_cast<const void*>(graph));
                    TurnOff(a_lamp);
                }
                return;
            }
            TurnOff(a_lamp);
            auto& data = light.GetLightRuntimeData();
            data.ambient = RE::NiColor(0.0f, 0.0f, 0.0f);
            data.diffuse = RE::NiColor(a_look.rgb[0], a_look.rgb[1], a_look.rgb[2]);
            data.radius = RE::NiPoint3(a_look.radius, a_look.radius, a_look.radius * 0.1f);
            data.fade = a_look.fade * a_level;
            light.SetLightAttenuation(a_look.radius);
            const bool                               spot = a_look.spotDegrees > 0.0f;
            RE::ShadowSceneNode::LIGHT_CREATE_PARAMS params{};
            params.dynamic = true;
            params.shadowLight = spot;
            params.affectLand = true;
            params.affectWater = true;
            params.neverFades = true;
            params.fov = spot ? a_look.spotDegrees * 3.14159265f / 180.0f : 1.0f;
            params.falloff = 1.0f;
            params.nearDistance = spot ? 30.0f : 5.0f;
            params.depthBias = 1.0f;
            scene->AddLight(&light, params);
            a_lamp.mode = a_mode;
            a_lamp.graph = graph;
            SKSE::log::info("vehicle view: lamp role {} ({} shadow lights, {} lights in the scene) on at ({:.0f},{:.0f},{:.0f}) aimed ({:.2f},{:.2f},{:.2f}), reach {:.0f}, fade {:.1f}{}", a_mode, scene->GetRuntimeData().activeShadowLights.size(), scene->GetRuntimeData().activeLights.size(),
                a_where.position.x, a_where.position.y, a_where.position.z, a_where.direction.x, a_where.direction.y, a_where.direction.z,
                a_look.radius, a_look.fade, spot ? ", shadow spot" : "");
        }

        // One light object per role, so a beam change never removes and re-adds the same light in one
        // frame (Skyrim runs queued removals after queued additions, which dropped the new light).
        void UpdateLamps(View& a_view, const Protocol::VehicleParts& a_parts, float a_steer)
        {
            const auto* lights = ModelView::Lights(a_view.model);
            if (!lights || lights->empty()) {
                return;
            }
            struct Role
            {
                std::uint32_t role;
                const Look&   look;
                bool          aimed;
            };
            const Role roles[] = { { Protocol::kLightLow, kLow, true }, { Protocol::kLightHigh, kHigh, true },
                { Protocol::kLightTail, kTail, false }, { Protocol::kLightBrake, kBrake, false },
                { Protocol::kLightReverse, kReverse, false }, { Protocol::kLightInterior, kInterior, false },
                { Protocol::kLightWork, kWork, true }, { Protocol::kLightBeacon, kBeacon, false } };
            for (const auto& r : roles) {
                // Headlights set wide apart (the van's) are two lights, one per side; close together
                // (the Kekmet's) or single (the moped's) they stay one.
                float lo = 1e9f, hi = -1e9f;
                for (const auto& l : *lights) {
                    if (l.role == r.role) {
                        lo = (std::min)(lo, l.position[0]);
                        hi = (std::max)(hi, l.position[0]);
                    }
                }
                const bool  head = r.role == Protocol::kLightLow || r.role == Protocol::kLightHigh;
                const bool  split = head && hi - lo > kHeadlightSplit;
                for (int side = split ? 0 : -1; side < (split ? 2 : 0); side++) {
                    auto  group = Collect(*lights, a_parts.lights, r.role, side, (lo + hi) * 0.5f);
                    float level = r.role == Protocol::kLightBeacon ? BeaconLevel() : 1.0f;
                    if (head) {
                        level = r.role == Protocol::kLightLow ? a_parts.lowLevel : a_parts.highLevel;
                        // The moped's lamp turns with its handlebar.
                        const float s = std::sin(a_steer), c = std::cos(a_steer);
                        group.direction = RE::NiPoint3(group.direction.x * c + group.direction.y * s, -group.direction.x * s + group.direction.y * c, group.direction.z);
                    }
                    Set(*a_view.node, a_view.lamps[r.role * 2 + (side == 1 ? 1 : 0)], group.count > 0 ? r.role : 0, r.look, group, r.aimed, level);
                }
            }
        }

        void LampsOff(View& a_view)
        {
            for (auto& lamp : a_view.lamps) {
                TurnOff(lamp);
            }
        }

        void SetRotation(RE::NiMatrix3& a_out, const float (&a_quat)[4])
        {
            float m[3][3];
            Coords::ToMatrix({ a_quat[0], a_quat[1], a_quat[2], a_quat[3] }, m);
            for (int r = 0; r < 3; r++) {
                for (int c = 0; c < 3; c++) {
                    a_out.entry[r][c] = m[r][c];
                }
            }
        }

        // Each node where MSC has its object, relative to the body, and hidden while MSC doesn't
        // draw it (lights switched off, the key out of the ignition, the broken windshield while
        // it is whole).
        void PoseNodes(View& a_view, std::string_view a_name, const Protocol::VehicleParts& a_parts)
        {
            if (a_parts.model != a_view.model || a_parts.count != a_view.nodes.size()) {
                if (!a_view.mismatchLogged && a_parts.model == a_view.model) {
                    a_view.mismatchLogged = true;
                    SKSE::log::warn("vehicle view: MSC poses {} nodes of {} model {:08X}, it has {}", a_parts.count, a_name, a_view.model, a_view.nodes.size());
                }
                return;
            }
            for (std::size_t i = 0; i < a_view.nodes.size(); i++) {
                auto*       node = a_view.nodes[i];
                const auto& in = a_parts.parts[i];
                SetRotation(node->local.rotate, in.rotation);
                node->local.translate = RE::NiPoint3(in.translation[0], in.translation[1], in.translation[2]);
                const bool hidden = (in.flags & Protocol::kPartVisible) == 0;
                a_view.follow.changed |= node->GetAppCulled() != hidden;  // shown or hidden now (a lamp, the key)
                node->SetAppCulled(hidden);
            }
        }

        // The node the player's own 3D hangs in (the loaded cells' actor node, at world origin), so
        // the vehicle is lit and culled like the world around it.
        RE::NiNode* Scene()
        {
            auto* player = RE::PlayerCharacter::GetSingleton();
            auto* root = player ? player->Get3D() : nullptr;
            if (root && root->parent) {
                return root->parent;
            }
            return RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0];
        }

        bool InCell()
        {
            auto* player = RE::PlayerCharacter::GetSingleton();
            auto* cell = player ? player->GetParentCell() : nullptr;
            return cell && cell->IsAttached();
        }

        // How many of the vehicles' lamp lights Skyrim's scene still lists (a removal waits in its queue until the scene
        // takes it): logged as a load screen opens and as the hold ends.
        std::uint32_t LampsInScene()
        {
            auto* scene = RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0];
            std::uint32_t count = 0;
            for (const auto& view : views) {
                for (const auto& lamp : view.lamps) {
                    count += scene && lamp.light && scene->GetLight(lamp.light.get()) ? 1 : 0;
                }
            }
            return count;
        }

        // Whether the lamps stay out this frame (lampHold), for vehicles drawn for a_generation.
        bool LampsHeld(std::uint32_t a_generation)
        {
            if (!lampHold.Active()) {
                return false;
            }
            auto*      ui = RE::UI::GetSingleton();
            const bool loading = ui && ui->IsMenuOpen(RE::LoadingMenu::MENU_NAME);
            if (lampHold.Held(a_generation, loading, InCell())) {
                return true;
            }
            SKSE::log::info("vehicle view: lamps may come on again (anchor gen {}, {} still in the scene)", a_generation, LampsInScene());
            return false;
        }

        // Built once the vehicle's model has arrived, and again when MSC sent a different one (MSC
        // restarted: new ids). Nodes are never destroyed (ModelView): an old one is detached and kept (retired).
        bool Load(View& a_view, std::string_view a_name)
        {
            const auto model = ModelView::Find(a_name);
            if (model == 0 || model == a_view.model) {
                return a_view.node != nullptr;
            }
            std::vector<RE::NiNode*> nodes;
            auto                     node = ModelView::Instance(model, &nodes);
            if (!node) {
                return a_view.node != nullptr;
            }
            if (a_view.node && a_view.node->parent) {
                a_view.node->parent->DetachChild(a_view.node.get());
            }
            LampsOff(a_view);
            for (auto& lamp : a_view.lamps) {
                lamp = Lamp{};
            }
            if (a_view.node) {
                retired.push_back(a_view.node);  // kept, never freed: hand-built geometry
            }
            a_view.node = node;
            a_view.model = model;
            a_view.nodes = std::move(nodes);
            a_view.mismatchLogged = false;
            a_view.shown = false;
            a_view.lit = 0;  // a new body (MSC restarted): registered with Skyrim's lights once shown
            SKSE::log::info("vehicle view: {} model {:08X} from MSC, {} nodes", a_name, model, a_view.nodes.size());
            return true;
        }

        void Attach(View& a_view, std::string_view a_name)
        {
            auto* scene = Scene();
            if (scene && a_view.node->parent != scene) {
                if (a_view.node->parent) {
                    a_view.node->parent->DetachChild(a_view.node.get());
                }
                scene->AttachChild(a_view.node.get(), true);
                SKSE::log::info("vehicle view: {} attached under {}", a_name, scene->name.c_str());
            }
        }

        void Hide(View& a_view, std::string_view a_name)
        {
            if (a_view.node && a_view.shown) {
                LampsOff(a_view);
                a_view.node->SetAppCulled(true);
                a_view.shown = false;
                SKSE::log::info("vehicle view: {} hidden", a_name);
            }
        }
    }

    void Update(std::uint32_t a_vehicle, const Protocol::VehicleState* a_state, const Protocol::VehicleParts* a_parts, std::uint32_t a_generation)
    {
        if (a_vehicle < 1 || a_vehicle > Protocol::kVehicleCount) {
            return;
        }
        auto&      view = views[a_vehicle - 1];
        const auto name = kModelNames[a_vehicle - 1];
        const bool valid = a_state && a_state->vehicle == a_vehicle && (a_state->flags & Protocol::kVehicleValid) != 0 &&
                           a_state->generation == a_generation;
        if (!valid) {
            Hitbox::Hide(a_vehicle);
            Hide(view, name);
            return;
        }
        if (!Load(view, name)) {
            Hitbox::Hide(a_vehicle);
            return;
        }
        Attach(view, name);

        auto& node = *view.node;
        SetRotation(node.local.rotate, a_state->rotation);
        node.local.translate = RE::NiPoint3(a_state->position[0], a_state->position[1], a_state->position[2]);
        const bool held = LampsHeld(a_generation);
        if (held) {
            LampsOff(view);
        }
        if (a_parts && a_parts->vehicle == a_vehicle && a_parts->generation == a_generation) {
            PoseNodes(view, name, *a_parts);
            if (view.node && a_parts->model == view.model && !held) {
                UpdateLamps(view, *a_parts, a_vehicle == Protocol::kVehicleJonnez ? a_state->steer : 0.0f);
            }
        }
        node.SetAppCulled(false);
        RE::NiUpdateData update{};
        node.Update(update);
        if (view.lit != ModelView::LitEpoch()) {  // shown and placed: Skyrim's lights take it (and its part nodes under it)
            bool attached = false;
            if (ModelView::Lit(view.node.get(), &attached)) {
                view.lit = ModelView::LitEpoch();
                // Its part nodes already under it came along, hidden ones too (counted as registered either way: a part
                // registered again later would be listed twice by the lights added after).
                if (attached && a_vehicle == Protocol::kVehicleSatsuma) {
                    for (auto& [id, part] : satsumaParts.nodes) {
                        if (part.node->parent == view.node.get()) {
                            ModelView::Covered(part.node.get());
                            part.lit = view.lit;
                        }
                    }
                }
            }
        }
        // Towed, driven or pushed under a lantern, or parts shown since (hidden ones aren't taken at the registration):
        // the static lights in reach gather it again. Not while a load screen is open or the lamps are held for one: the
        // scene's lights and rooms are changing then. What changed meanwhile is gathered once it has closed (a new epoch
        // after a load; a move, or the follower's changed flag, which waits).
        auto*      ui = RE::UI::GetSingleton();
        const bool loading = ui && ui->IsMenuOpen(RE::LoadingMenu::MENU_NAME);
        if (view.lit == ModelView::LitEpoch() && !held && !loading) {
            ModelView::Follow(view.node.get(), view.follow);
        }
        Hitbox::Show(a_vehicle, name, view.model, *a_state);

        if (!view.shown) {
            view.shown = true;
            SKSE::log::info("vehicle view: showing the {} at ({:.0f},{:.0f},{:.0f})", name,
                a_state->position[0], a_state->position[1], a_state->position[2]);
        }
    }

    void UpdateParts(const Protocol::PartSet& a_set, std::uint32_t a_generation)
    {
        constexpr std::uint32_t vehicle = Protocol::kVehicleSatsuma;
        auto&                   parts = satsumaParts;
        auto&                   view = views[vehicle - 1];
        if (!PartSets::For(a_set, vehicle, a_generation) || !view.node) {
            return;
        }
        // The body was built anew (MSC restarted): the parts move over to its node. The pool keeps
        // nodes of the old ids: freeing them would run the game's destructors on geometry built by
        // hand (ModelView), the same reason no item or vehicle node is ever freed.
        if (parts.under != view.node.get()) {
            if (parts.under) {  // not the first body: the models so far were the old MSC's
                for (auto& [model, free] : parts.pool) {
                    parts.stale.insert(model);
                    parts.graveyard.insert(parts.graveyard.end(), free.begin(), free.end());
                }
                for (const auto& [id, part] : parts.nodes) {
                    parts.stale.insert(part.model);
                }
                parts.pool.clear();
                parts.pooled = 0;
                SKSE::log::info("vehicle view: Satsuma parts: a new body, {} nodes of the old models set aside", parts.graveyard.size());
            }
            for (auto& [id, part] : parts.nodes) {
                if (part.node->parent) {
                    part.node->parent->DetachChild(part.node.get());
                }
                view.node->AttachChild(part.node.get(), true);
                part.lit = 0;
                part.fresh = true;  // the new body was updated without it: posed (and updated) below
            }
            parts.under = view.node.get();
        }
        const auto changes = PartSets::Diff(parts.built, a_set);
        for (const auto id : changes.gone) {
            if (auto it = parts.nodes.find(id); it != parts.nodes.end()) {
                view.follow.changed = true;
                PutBack(parts, it->second);
                parts.nodes.erase(it);
            }
            parts.built.erase(id);
        }
        // A piece's other look (a bolt lit under the wrench or no longer) first and outside the budget: a node from the
        // pool, or one bolt, so the highlight shows the frame it arrives; then the rest, a few a frame.
        // (At most 2 built anew so: after MSC restarted every bolt has another model, and those stay budgeted.)
        std::vector<std::uint32_t> order;
        std::vector<bool>          quick(changes.build.size(), false);
        order.reserve(changes.build.size());
        std::uint32_t fresh = 0;
        for (std::size_t k = 0; k < changes.build.size(); k++) {
            const auto& in = a_set.parts[changes.build[k]];
            if (!PartSets::IsPiece(in) || !parts.nodes.contains(in.part)) {
                continue;
            }
            const auto free = parts.pool.find(in.model);
            if ((free != parts.pool.end() && !free->second.empty()) || fresh++ < 2) {
                quick[k] = true;
                order.push_back(changes.build[k]);
            }
        }
        const auto swapsFirst = order.size();
        for (std::size_t k = 0; k < changes.build.size(); k++) {
            if (!quick[k]) {
                order.push_back(changes.build[k]);
            }
        }
        std::uint32_t built = 0, waiting = 0, swaps = 0;  // swaps: a piece's other look, not logged
        for (std::size_t k = 0; k < order.size(); k++) {
            const auto  index = order[k];
            const auto& in = a_set.parts[index];
            const bool  swap = k < swapsFirst;
            if (!swap && built - swaps == kPartBuildsPerFrame) {
                waiting++;  // next frame
                continue;
            }
            RE::NiPointer<RE::NiNode> node;
            if (auto& free = parts.pool[in.model]; !free.empty()) {
                node = free.back();
                free.pop_back();
                parts.pooled--;
            } else {
                node = ModelView::Instance(in.model);
            }
            if (!node) {
                waiting++;  // its model hasn't arrived yet: asked again next frame
                continue;
            }
            if (auto it = parts.nodes.find(in.part); it != parts.nodes.end()) {  // another look: the old node goes back
                PutBack(parts, it->second);
            }
            swaps += swap ? 1 : 0;
            view.node->AttachChild(node.get(), true);
            view.follow.changed = true;
            parts.nodes[in.part] = PartNode{ node, in.model };
            parts.built[in.part] = in.model;
            built++;
        }
        std::uint32_t       drawn = 0, piecesDrawn = 0, pieces = 0;
        const std::uint32_t count = (std::min)(a_set.count, Protocol::kPartSetCapacity);
        for (std::uint32_t i = 0; i < count; i++) {
            const auto& in = a_set.parts[i];
            const bool  piece = PartSets::IsPiece(in);
            pieces += piece ? 1 : 0;
            const auto it = parts.nodes.find(in.part);
            if (it == parts.nodes.end()) {
                continue;
            }
            const bool visible = (in.flags & Protocol::kPartVisible) != 0;
            (piece ? piecesDrawn : drawn) += visible ? 1 : 0;
            // Most of a car's hundreds of entries (its bolts) sit still: a node already where MSC has
            // it keeps its pose, and the body's own update this frame has already placed it.
            auto& part = it->second;
            if (!part.fresh && PartSets::SamePose(part.posed, in)) {
                continue;
            }
            part.fresh = false;
            part.posed = in;
            auto& node = *part.node;
            SetRotation(node.local.rotate, in.rotation);
            node.local.translate = RE::NiPoint3(in.translation[0], in.translation[1], in.translation[2]);
            view.follow.changed |= node.GetAppCulled() == visible;  // shown or hidden now
            node.SetAppCulled(!visible);
            RE::NiUpdateData update{};
            node.Update(update);  // the body was updated before the parts were posed
            // Shown and placed, and only once the body is registered this epoch (its registration takes the parts already
            // under it; a part registered before it would be taken twice).
            if (visible && part.lit != ModelView::LitEpoch() && view.lit == ModelView::LitEpoch()) {
                if (ModelView::Lit(part.node.get())) {
                    part.lit = ModelView::LitEpoch();
                }
            }
        }
        if (!changes.gone.empty() || built > swaps || waiting != parts.waiting) {
            SKSE::log::info("vehicle view: Satsuma parts: {} attached and {} moving pieces, {} and {} drawn, {} built, {} taken down, {} waiting for their model, {} nodes pooled, {} set aside",
                a_set.count - pieces, pieces, drawn, piecesDrawn, built, changes.gone.size(), waiting, parts.pooled, parts.graveyard.size());
        }
        parts.drawn = drawn;
        parts.piecesDrawn = piecesDrawn;
        parts.waiting = waiting;
    }

    std::uint32_t PartsDrawn(std::uint32_t a_vehicle)
    {
        return a_vehicle == Protocol::kVehicleSatsuma && views[a_vehicle - 1].shown ? satsumaParts.drawn : 0;
    }

    std::uint32_t PiecesDrawn(std::uint32_t a_vehicle)
    {
        return a_vehicle == Protocol::kVehicleSatsuma && views[a_vehicle - 1].shown ? satsumaParts.piecesDrawn : 0;
    }

    const Protocol::AttachedPart* EntryPose(std::uint32_t a_part)
    {
        const auto it = satsumaParts.nodes.find(a_part);
        return it != satsumaParts.nodes.end() && !it->second.fresh ? &it->second.posed : nullptr;
    }

    RE::NiNode* EntryNode(std::uint32_t a_part)
    {
        const auto it = satsumaParts.nodes.find(a_part);
        return it != satsumaParts.nodes.end() && views[Protocol::kVehicleSatsuma - 1].shown ? it->second.node.get() : nullptr;
    }

    std::uint32_t PartsWaiting(std::uint32_t a_vehicle)
    {
        return a_vehicle == Protocol::kVehicleSatsuma ? satsumaParts.waiting : 0;
    }

    void Hide()
    {
        for (std::uint32_t i = 0; i < Protocol::kVehicleCount; i++) {
            Hitbox::Hide(i + 1);
            Hide(views[i], kModelNames[i]);
        }
        lampHold.Reset();
    }

    void HoldLamps(std::uint32_t a_generation)
    {
        if (!lampHold.Start(a_generation)) {
            return;
        }
        std::uint32_t lit = 0;
        for (auto& view : views) {
            for (const auto& lamp : view.lamps) {
                lit += lamp.mode != 0 ? 1 : 0;
            }
            LampsOff(view);
        }
        auto* scene = RE::BSShaderManager::State::GetSingleton().shadowSceneNode[0];
        SKSE::log::info("vehicle view: a load screen: {} lamps out until the new place (anchor gen {}, rooms {}, {} still in the scene)", lit,
            a_generation, static_cast<const void*>(scene ? scene->GetRuntimeData().portalGraph : nullptr), LampsInScene());
    }

    RE::NiNode* Node(std::uint32_t a_vehicle)
    {
        if (a_vehicle < 1 || a_vehicle > Protocol::kVehicleCount) {
            return nullptr;
        }
        const auto& view = views[a_vehicle - 1];
        return view.shown ? view.node.get() : nullptr;
    }
}
