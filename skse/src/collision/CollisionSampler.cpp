#include "collision/CollisionSampler.h"

#include "collision.h"
#include "collision/StaticMeshes.h"
#include "coords.h"
#include "link/LinkService.h"
#include "shout.h"

namespace PerkeleRim::CollisionSampler
{
    namespace
    {
        using Clock = std::chrono::steady_clock;
        using Layer = RE::COL_LAYER;

        constexpr std::uint32_t kCells = 32;          // 64 units (about 0.9 m) between samples
        constexpr std::uint32_t kSamples = (kCells + 1) * (kCells + 1);
        constexpr int           kRadius = 2;          // chunks around the player's chunk: 5 x 5, about 70 m each way
        constexpr int           kForgetRadius = kRadius + 1;  // from both centers; MSC keeps chunks within 6 of the player, so a forgotten chunk is always resent
        constexpr float         kLookAhead = 2.0f;            // seconds of travel the second center sits ahead of the player
        constexpr float         kMaxAhead = 2.0f * Protocol::kCollisionChunkUnits;  // ... but at most 2 chunks
        constexpr float         kRayAbove = 10000.0f;  // rays run from this far above the player...
        constexpr float         kRayBelow = 10000.0f;  // ...to this far below
        constexpr int           kMaxPassThrough = 32;  // other surfaces a ray may pass through on its way to the terrain (roofs, floors, bridges)
        constexpr auto          kBudget = 2ms;         // sampling time per frame
        constexpr auto          kDashFor = 2s;         // a dash's chunks go first this long (MSC waits up to 1 s for them)
        constexpr float         kDashMargin = 2.0f;    // m past the longest dash
        constexpr auto          kRetryAfter = 2s;      // before sampling an unfinished chunk again
        constexpr int           kMaxTries = 5;
        constexpr auto          kDoorSwing = 1500ms;   // a door's collision is where it stops after this
        constexpr float         kDoorReach = 256.0f;   // chunks this close to a door that moved are read again
        constexpr auto          kMoverCheck = 250ms;   // how often gates, trapdoors and the like are looked at
        constexpr auto          kMoverSettle = 300ms;  // ... and how long one must have stood still after moving
        constexpr float         kMoverTolerance = 2.0f;  // units of StaticMeshes::Pose
        constexpr std::pair<float, float> kNudges[] = { { 8.0f, 0.0f }, { -8.0f, 0.0f }, { 0.0f, 8.0f }, { 0.0f, -8.0f } };  // units, retries for a missed land sample

        using Key = std::pair<std::int32_t, std::int32_t>;

        struct Known
        {
            std::uint32_t     sentScore = 0;  // terrain hits + static triangles in what MSC has
            bool              done = false;   // terrain complete and every static's 3D was in
            int               tries = 0;
            Clock::time_point retryAt{};
        };

        struct Stats
        {
            int terrain = 0, passed = 0, nudged = 0;
            int frames = 0;
            Clock::duration time{};
        };

        struct State
        {
            bool          active = false;
            std::uint32_t generation = 0;
            std::uint32_t worldspace = 0;
            std::map<Key, Known> known;
            std::vector<Key>     dash;  // a Whirlwind Sprint's chunks, in order (Dash)
            Clock::time_point    dashUntil{};

            bool                 sampling = false;
            bool                 interior = false;  // no terrain: the chunk is its statics only
            Collision::Heightfield field;
            std::uint32_t        next = 0;  // next sample index in field
            float                rayTop = 0.0f;
            float                rayBottom = 0.0f;
            Stats                stats;

            std::vector<std::uint8_t> pending;  // payload waiting for room in the ring
            Key                       pendingKey{};
            std::uint32_t             pendingScore = 0;

            std::vector<std::pair<RE::NiPoint3, Clock::time_point>> doors;  // doors that moved, and when they will have stopped

            struct Mover
            {
                RE::NiPoint3      pose;
                bool              moving = false;
                Clock::time_point movedAt{};
            };
            std::map<RE::FormID, Mover> movers;  // refs with moving bodies in chunks read (StaticMeshes::Pose)
            Clock::time_point           nextMoverCheck{};
        } state;

        // Chunk offsets around the player's chunk, nearest first.
        const std::vector<Key>& Order()
        {
            static const std::vector<Key> order = [] {
                std::vector<Key> v;
                for (int dy = -kRadius; dy <= kRadius; dy++) {
                    for (int dx = -kRadius; dx <= kRadius; dx++) {
                        v.emplace_back(dx, dy);
                    }
                }
                std::ranges::stable_sort(v, {}, [](const Key& a_k) { return a_k.first * a_k.first + a_k.second * a_k.second; });
                return v;
            }();
            return order;
        }

        int Distance(const Key& a_a, const Key& a_b)
        {
            return (std::max)(std::abs(a_a.first - a_b.first), std::abs(a_a.second - a_b.second));
        }

        // The player's chunks first, then those around the point ahead of it; nearest first in each.
        // A dash's chunks (Dash) first, while it lasts.
        bool Pick(const Key& a_center, const Key& a_ahead, const RE::NiPoint3& a_player, bool a_interior)
        {
            const auto now = Clock::now();
            const auto start = [&](const Key& a_key) {
                const auto it = state.known.find(a_key);
                if (it != state.known.end() && (it->second.done || it->second.tries >= kMaxTries || now < it->second.retryAt)) {
                    return false;
                }
                state.field.Reset(a_key.first, a_key.second, kCells);
                state.interior = a_interior;
                state.next = a_interior ? state.field.Samples() : 0;  // interiors have no terrain to sample
                state.rayTop = a_player.z + kRayAbove;
                state.rayBottom = a_player.z - kRayBelow;
                state.stats = {};
                state.sampling = true;
                return true;
            };
            if (now < state.dashUntil) {
                for (const Key& key : state.dash) {
                    if (Distance(key, a_center) <= kRadius && start(key)) {
                        return true;
                    }
                }
            }
            for (const Key& center : { a_center, a_ahead }) {
                for (const auto& [dx, dy] : Order()) {
                    if (start({ center.first + dx, center.second + dy })) {
                        return true;
                    }
                }
            }
            return false;
        }

        // The landscape: the terrain layer, or in some cells the ground layer, belonging to no
        // reference. Refs on those layers (cliffs, mountain pieces) come with the statics as their
        // own triangles: seen from above, an overhang over a mountain path was a wall down to it.
        bool IsLand(const RE::hkpCollidable& a_collidable)
        {
            switch (a_collidable.GetCollisionLayer()) {
            case Layer::kTerrain:
            case Layer::kGround:
                return !RE::TESHavokUtilities::FindCollidableRef(a_collidable);
            default:
                return false;
            }
        }

        // Land height under (x, y), passing through everything else: statics come as their own
        // triangles, clutter, actors and water stay out.
        bool Cast(const RE::hkpWorld* a_world, float a_x, float a_y, float& a_z)
        {
            const float              scale = RE::bhkWorld::GetWorldScale();
            RE::hkpWorldRayCastInput input;
            input.filterInfo.SetCollisionLayer(Layer::kLOS);
            float top = state.rayTop;
            for (int i = 0; i <= kMaxPassThrough; i++) {
                input.from = RE::hkVector4(a_x * scale, a_y * scale, top * scale, 0.0f);
                input.to = RE::hkVector4(a_x * scale, a_y * scale, state.rayBottom * scale, 0.0f);
                RE::hkpWorldRayCastOutput output;
                a_world->CastRay(input, output);
                if (!output.HasHit()) {
                    return false;
                }
                const float z = top + (state.rayBottom - top) * output.hitFraction;
                if (IsLand(*output.rootCollidable)) {
                    a_z = z;
                    state.stats.terrain++;
                    return true;
                }
                state.stats.passed++;
                top = z - 1.0f;
                if (top <= state.rayBottom) {
                    return false;
                }
            }
            return false;
        }

        struct Roads
        {
            std::vector<float> triangles;  // 6 floats each: three world x, y corners
            int                navmeshes = 0;  // navmeshes of the loaded cells
        };

        // The navmesh triangles flagged preferred (Bethesda's roads, for NPC pathing) of the loaded
        // cells that reach into the chunk: MSC only ramps steps on them.
        Roads CollectRoads(const Key& a_key)
        {
            Roads roads;
            auto* tes = RE::TES::GetSingleton();
            if (!tes) {
                return roads;
            }
            tes->ForEachCell([&](RE::TESObjectCELL* a_cell) {
                auto* array = a_cell ? a_cell->GetRuntimeData().navMeshes : nullptr;
                if (!array) {
                    return;
                }
                for (const auto& navmesh : array->navMeshes) {
                    if (!navmesh) {
                        continue;
                    }
                    roads.navmeshes++;
                    const auto& vertices = navmesh->vertices;
                    for (const auto& triangle : navmesh->triangles) {
                        if (!triangle.triangleFlags.all(RE::BSNavmeshTriangle::TriangleFlag::kPreferred) ||
                            triangle.triangleFlags.any(RE::BSNavmeshTriangle::TriangleFlag::kDeleted)) {
                            continue;
                        }
                        float x[3], y[3];
                        bool  valid = true;
                        for (int c = 0; c < 3; c++) {
                            if (triangle.vertices[c] >= vertices.size()) {
                                valid = false;
                                break;
                            }
                            x[c] = vertices[triangle.vertices[c]].location.x;
                            y[c] = vertices[triangle.vertices[c]].location.y;
                        }
                        if (valid && Collision::RoadTouchesChunk(a_key.first, a_key.second, x, y)) {
                            roads.triangles.insert(roads.triangles.end(), { x[0], y[0], x[1], y[1], x[2], y[2] });
                        }
                    }
                }
            });
            return roads;
        }

        bool TrySend()
        {
            if (!LinkService::Get().Send(Protocol::MessageType::CollisionChunk, state.pending.data(), static_cast<std::uint32_t>(state.pending.size()))) {
                return false;
            }
            state.known[state.pendingKey].sentScore = state.pendingScore;
            state.pending.clear();
            return true;
        }

        void Finish()
        {
            state.sampling = false;
            const auto& f = state.field;
            const Key   key{ f.chunkX, f.chunkY };
            auto&       known = state.known[key];
            known.tries++;
            known.retryAt = Clock::now() + kRetryAfter;

            const auto start = Clock::now();
            const auto statics = StaticMeshes::Collect(key.first, key.second);
            const auto collect = Clock::now() - start;
            const auto roads = CollectRoads(key);
            const auto navmesh = Clock::now() - start - collect;
            const auto hits = f.Hits();
            const auto filled = state.interior ? 0u : Collision::FillMisses(state.field);  // after counting: a filled hole isn't land found
            const auto triangles = static_cast<std::uint32_t>(statics.triangles.size() / 9);
            const auto roadCount = static_cast<std::uint32_t>(roads.triangles.size() / 6);
            const auto score = hits + triangles + roadCount;
            // A few land samples always miss (terrain holes at cave mouths), so 99% counts as complete.
            known.done = (state.interior || hits * 100 >= f.Samples() * 99) && statics.pending == 0;

            for (const auto id : statics.movers) {
                RE::NiPoint3 pose;
                if (!state.movers.contains(id) && StaticMeshes::Pose(RE::TESForm::LookupByID<RE::TESObjectREFR>(id), pose)) {
                    state.movers[id].pose = pose;
                }
            }
            const bool improved = score > known.sentScore;
            std::uint32_t dropped = 0;
            if (improved) {
                state.pending = Collision::BuildChunkPayload(f, state.worldspace, state.generation, statics.triangles, &dropped, roads.triangles);
                state.pendingKey = key;
                state.pendingScore = score;
            }
            std::string others;
            for (const auto& [layer, count] : statics.otherLayers) {
                others += std::format(" {}x{}", count, layer);
            }
            SKSE::log::info(
                "collision: chunk ({},{}) gen {} try {}: terrain {}/{} ({} on a nudged ray, {} filled in, passed through {}), statics {} triangles from {} refs ({} not loaded yet, {} transformed, {} hulls rebuilt, {} shapes skipped{}{}), roads {} triangles from {} navmeshes, {:.1f} ms over {} frames + {:.1f} ms statics + {:.1f} ms navmesh{}{}",
                key.first, key.second, state.generation, known.tries, hits, state.interior ? 0 : f.Samples(), state.stats.nudged, filled, state.stats.passed,
                triangles, statics.refs, statics.pending, statics.transformed, statics.rebuilt, statics.skipped, dropped ? std::format(", {} over the vertex limit", dropped) : "", others.empty() ? "" : ", bodies left out by layer:" + others,
                roadCount, roads.navmeshes, std::chrono::duration<double, std::milli>(state.stats.time).count(), state.stats.frames,
                std::chrono::duration<double, std::milli>(collect).count(), std::chrono::duration<double, std::milli>(navmesh).count(),
                improved ? ", sent" : ", nothing new", known.done ? "" : ", again later");
            if (improved) {
                TrySend();
            }
        }

        // A chunk is read once, so a door (a cell door, a door without a load door) keeps the
        // collision it had then. Once one has swung, the chunks around it are read and sent again.
        void RefreshDoors()
        {
            const auto now = Clock::now();
            std::erase_if(state.doors, [&](const auto& a_door) {
                if (now < a_door.second) {
                    return false;
                }
                const auto& p = a_door.first;
                for (const float dx : { -kDoorReach, kDoorReach }) {
                    for (const float dy : { -kDoorReach, kDoorReach }) {
                        const auto it = state.known.find({ Collision::ChunkIndex(p.x + dx), Collision::ChunkIndex(p.y + dy) });
                        if (it != state.known.end()) {
                            it->second = {};  // read again, and sent whatever it holds
                        }
                    }
                }
                SKSE::log::info("collision: a door at ({:.0f},{:.0f},{:.0f}) moved, reading its chunks again", p.x, p.y, p.z);
                return true;
            });
        }

        // A lever opening a portcullis, a trapdoor dropping: no open or close event, so the refs with
        // moving bodies are watched, and once one has moved and stood still for kMoverSettle its
        // chunks are read again, the way a door's are.
        void WatchMovers()
        {
            const auto now = Clock::now();
            if (now < state.nextMoverCheck) {
                return;
            }
            state.nextMoverCheck = now + kMoverCheck;
            for (auto it = state.movers.begin(); it != state.movers.end();) {
                auto*        ref = RE::TESForm::LookupByID<RE::TESObjectREFR>(it->first);
                RE::NiPoint3 pose;
                if (!ref || !StaticMeshes::Pose(ref, pose)) {
                    it = state.movers.erase(it);  // unloaded: its chunk is read again anyway when it comes back
                    continue;
                }
                auto& mover = it->second;
                if (pose.GetDistance(mover.pose) > kMoverTolerance) {
                    mover.pose = pose;
                    mover.moving = true;
                    mover.movedAt = now;
                } else if (mover.moving && now - mover.movedAt >= kMoverSettle) {
                    mover.moving = false;
                    state.doors.emplace_back(ref->GetPosition(), now);
                    SKSE::log::info("collision: {:08X} moved and stopped, reading its chunks again", it->first);
                }
                ++it;
            }
        }

        class DoorSink : public RE::BSTEventSink<RE::TESOpenCloseEvent>
        {
        public:
            RE::BSEventNotifyControl ProcessEvent(const RE::TESOpenCloseEvent* a_event, RE::BSTEventSource<RE::TESOpenCloseEvent>*) override
            {
                auto* ref = a_event ? a_event->ref.get() : nullptr;
                if (state.active && ref && ref->GetBaseObject() && ref->GetBaseObject()->Is(RE::FormType::Door)) {
                    state.doors.emplace_back(ref->GetPosition(), Clock::now() + kDoorSwing);
                }
                return RE::BSEventNotifyControl::kContinue;
            }
        };
    }

    void OnDataLoaded()
    {
        static DoorSink doorSink;
        if (auto* events = RE::ScriptEventSourceHolder::GetSingleton()) {
            events->AddEventSink<RE::TESOpenCloseEvent>(&doorSink);
        }
    }

    void Probe(RE::PlayerCharacter* a_player)
    {
        auto* cell = a_player ? a_player->GetParentCell() : nullptr;
        auto* bhk = cell ? cell->GetbhkWorld() : nullptr;
        auto* world = bhk ? bhk->GetWorld1() : nullptr;
        if (!world) {
            return;
        }
        const auto         pos = a_player->GetPosition();
        const float        heading = a_player->GetAngleZ();
        const float        scale = RE::bhkWorld::GetWorldScale();
        const RE::NiPoint3 forward(std::sin(heading), std::cos(heading), 0.0f);
        std::set<RE::FormID> explained;
        RE::BSReadLockGuard  lock(bhk->worldLock);

        // Every surface along from..to, passing through each, with the ref it belongs to; each ref
        // explained once (StaticMeshes::Explain): what the island made of it.
        const auto cast = [&](const char* a_what, const RE::NiPoint3& a_from, const RE::NiPoint3& a_to) {
            SKSE::log::info("probe: {} from ({:.0f},{:.0f},{:.0f}), chunk ({},{}), player z {:.0f}:", a_what, a_from.x, a_from.y, a_from.z,
                Collision::ChunkIndex(a_from.x), Collision::ChunkIndex(a_from.y), pos.z);
            RE::hkpWorldRayCastInput input;
            input.filterInfo.SetCollisionLayer(Layer::kLOS);
            const float  length = a_from.GetDistance(a_to);
            const auto   direction = (a_to - a_from) / length;
            float        travelled = 0.0f;
            for (int i = 0; i <= kMaxPassThrough && travelled < length; i++) {
                const auto start = a_from + direction * travelled;
                input.from = RE::hkVector4(start.x * scale, start.y * scale, start.z * scale, 0.0f);
                input.to = RE::hkVector4(a_to.x * scale, a_to.y * scale, a_to.z * scale, 0.0f);
                RE::hkpWorldRayCastOutput output;
                world->CastRay(input, output);
                if (!output.HasHit()) {
                    break;
                }
                travelled += (length - travelled) * output.hitFraction;
                const auto  at = a_from + direction * travelled;
                const auto& collidable = *output.rootCollidable;
                auto*       ref = RE::TESHavokUtilities::FindCollidableRef(collidable);
                auto*       base = ref ? ref->GetBaseObject() : nullptr;
                auto*       model = base ? base->As<RE::TESModel>() : nullptr;
                SKSE::log::info("probe:   {:.0f} units along (z {:+.0f}), normal z {:.2f}, layer {}{}, {}", travelled, at.z - pos.z, output.normal.quad.m128_f32[2],
                    static_cast<int>(collidable.GetCollisionLayer()), IsLand(collidable) ? " (land)" : "",
                    ref ? std::format("ref {:08X} base {:08X} {}", ref->GetFormID(), base ? base->GetFormID() : 0, model ? model->GetModel() : "") : "no ref");
                if (ref && explained.insert(ref->GetFormID()).second) {
                    SKSE::log::info("probe:     ref {:08X}: {}", ref->GetFormID(), StaticMeshes::Explain(ref));
                }
                travelled += 1.0f;
            }
        };
        const RE::NiPoint3 up(0.0f, 0.0f, 2000.0f);
        cast("down under the player", pos + up, pos - up);
        cast("down 2 m ahead", pos + forward * 140.0f + up, pos + forward * 140.0f - up);
        const RE::NiPoint3 chest = pos + RE::NiPoint3(0.0f, 0.0f, 90.0f);
        cast("straight ahead at chest height", chest, chest + forward * 500.0f);
    }

    void Reset(std::uint32_t a_generation, std::uint32_t a_worldspace)
    {
        state.active = true;
        state.generation = a_generation;
        state.worldspace = a_worldspace;
        state.known.clear();
        state.sampling = false;
        state.pending.clear();
        state.doors.clear();
        state.movers.clear();
        state.dash.clear();
    }

    void Stop()
    {
        state.active = false;
        state.sampling = false;
        state.pending.clear();
        state.known.clear();
        state.doors.clear();
        state.movers.clear();
        state.dash.clear();
    }

    void Dash(RE::PlayerCharacter* a_player)
    {
        if (!state.active || !a_player) {
            return;
        }
        // Right after a handover only the chunk under the player is there, and a dash into one
        // not built yet fell through it. MSC waits for them, so they go next. Skyrim's heading
        // is MSC's while MSC has the player: 0 north (+Y), clockwise.
        const auto  pos = a_player->GetPosition();
        const float heading = a_player->GetAngleZ();
        const float length = static_cast<float>((Shout::kLongestDash + kDashMargin) * Coords::kUnitsPerMeter);
        state.dash.clear();
        for (const auto& [x, y] : Collision::ChunksAlong(pos.x, pos.y, std::sin(heading), std::cos(heading), length)) {
            state.dash.emplace_back(x, y);
        }
        state.dashUntil = Clock::now() + kDashFor;
        SKSE::log::info("collision: a dash from chunk ({},{}), {} chunks along it go first", state.dash.front().first, state.dash.front().second, state.dash.size());
    }

    void Update(RE::PlayerCharacter* a_player, const RE::NiPoint3& a_velocity)
    {
        if (!state.active) {
            return;
        }
        auto*      cell = a_player->GetParentCell();
        const auto pos = a_player->GetPosition();
        const Key  center{ Collision::ChunkIndex(pos.x), Collision::ChunkIndex(pos.y) };
        RE::NiPoint3 ahead(a_velocity.x * kLookAhead, a_velocity.y * kLookAhead, 0.0f);
        if (const float length = ahead.Length(); length > kMaxAhead) {
            ahead *= kMaxAhead / length;
        }
        const Key aheadKey{ Collision::ChunkIndex(pos.x + ahead.x), Collision::ChunkIndex(pos.y + ahead.y) };
        const auto inRange = [&](const Key& a_key, int a_radius) {
            return Distance(a_key, center) <= a_radius || Distance(a_key, aheadKey) <= a_radius;
        };
        std::erase_if(state.known, [&](const auto& a_entry) { return !inRange(a_entry.first, kForgetRadius); });

        RefreshDoors();
        WatchMovers();
        if (!state.pending.empty() && !TrySend()) {
            return;  // ring full, MSC is behind
        }
        if (state.sampling && !inRange({ state.field.chunkX, state.field.chunkY }, kRadius)) {
            state.sampling = false;  // moved away from it
        }
        if (!state.sampling && (!cell || !Pick(center, aheadKey, pos, cell->IsInteriorCell()))) {
            return;
        }

        auto* bhk = cell->GetbhkWorld();
        auto* world = bhk ? bhk->GetWorld1() : nullptr;
        if (!world) {
            return;
        }

        const auto start = Clock::now();
        {
            RE::BSReadLockGuard lock(bhk->worldLock);
            auto&               f = state.field;
            const auto          side = f.Side();
            while (state.next < f.Samples()) {
                const std::uint32_t k = state.next++;
                float               z = 0.0f;
                const float         x = f.X(k % side), y = f.Y(k / side);
                bool                hit = Cast(world, x, y, z);
                // A ray that misses the land is tried again a little to each side (they missed
                // along seams), so it leaves no hole a wheel or a foot drops into.
                for (const auto& [dx, dy] : kNudges) {
                    if (hit) {
                        break;
                    }
                    hit = Cast(world, x + dx, y + dy, z);
                    state.stats.nudged += hit;
                }
                if (hit) {
                    f.heights[k] = z;
                    f.hit[k] = 1;
                }
                if ((state.next & 15) == 0 && Clock::now() - start >= kBudget) {
                    break;
                }
            }
            state.stats.time += Clock::now() - start;
            state.stats.frames++;
            if (state.next >= f.Samples()) {
                Finish();  // reads the statics' shapes, so still under the lock
            }
        }
    }
}
