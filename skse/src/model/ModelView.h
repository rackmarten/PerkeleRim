#pragma once

#include <chrono>
#include <cstdint>
#include <string>
#include <vector>

#include "model.h"

// Builds MSC's own models in memory from ModelChunk messages (meshes and textures read from the
// running MSC, nothing converted or written to disk) and keeps them by MSC's model id. ItemView
// asks for a fresh node of a model per item, VehicleView for each vehicle. Main thread only.
namespace PerkeleRim::ModelView
{
    void OnChunk(const std::uint8_t* a_payload, std::uint32_t a_size);

    // ModelChunk messages taken so far. The hit test waits for them to stop: MSC reads each model
    // in one frame, a vehicle's freezing it for a second or two, and a key pressed meanwhile is lost.
    std::uint32_t Chunks();

    // A new node drawing model a_model (its root at the node's origin), not attached anywhere yet;
    // null until that model has arrived. The model's own nodes (ModelNode) are child nodes by their
    // names, at their rest pose, holding their meshes; a_nodes (optional) gets them in ModelNode
    // order. Nodes are never destroyed: the game's destructors expect
    // geometry it built itself, so the caller keeps and reuses them.
    RE::NiPointer<RE::NiNode> Instance(std::uint32_t a_model, std::vector<RE::NiNode*>* a_nodes = nullptr);

    // Has Skyrim's placed lights (lanterns, torches, magic light) light a_node's geometry: hand-built
    // nodes hung straight into the scene graph get only the sun and ambient light, since the game
    // registers geometry with its lights (ShadowSceneNode::AttachObject) when a reference's 3D is
    // attached, not when a node is. Call once a_node hangs under the scene, shown and updated (its
    // world bound is where it is), the first time since the load. Next frame the game gives the shown
    // shapes under a_node to the lights in reach then (hidden ones to none), and lights added later
    // (placed later, a cell's lights as it loads) take it too; a light doesn't take it again when it
    // moves into its reach later or a part is shown after: Follow keeps the lights in step with that.
    // So a node is registered once per load, a cell change included, and a node attached later below
    // a registered one needs its own call. Returns false while a_node isn't under the node the
    // player's 3D hangs in: the caller asks again. Holds a_node, and keeps holding it after a load,
    // so a registered node is never freed. Main thread only, as are the scene's lists.
    // a_attached (optional): whether this call registered it (not already registered since the load).
    bool Lit(RE::NiAVObject* a_node, bool* a_attached = nullptr);
    // a_node (below a node whose Lit just registered it, shown or not) came along with that registration:
    // counted as registered too, so its own Lit (say, back from its pool) doesn't add its shapes again.
    void Covered(RE::NiAVObject* a_node);
    // Counts game loads and new games (starts at 1): a load may rebuild the game's light lists, so a
    // view remembers the epoch it registered a node in and calls Lit again once this moves on. OnGameLoaded is called on kPostLoadGame and kNewGame.
    std::uint32_t LitEpoch();
    void          OnGameLoaded();

    // The active lights' (and shadow lights') own shape lists, all together, for the test kit: how many
    // lights and shapes, shapes a light lists twice, and shapes no longer in the scene (detached).
    struct LightStats
    {
        std::size_t lights = 0;
        std::size_t shapes = 0;
        std::size_t duplicates = 0;
        std::size_t stale = 0;
        std::size_t attaches = 0;    // AttachObject calls since the load
        std::size_t registered = 0;  // nodes registered or covered since the load
        std::size_t covered = 0;     // of the registered, counted with a parent's call (attaches == registered - covered)
    };
    LightStats Lights();

    // An active light (or shadow light) whose reach touches a_node's world bound, the engine's own test: its
    // radius past the distance from it to the bound's edge. For the test kit (pr.lit.who).
    struct LightReach
    {
        std::string name;              // its NiLight's
        float       radius = 0.0f;
        float       distance = 0.0f;   // to a_node's bound's center
        bool        shadow = false;
        bool        dynamic = false;
        bool        portalStrict = false;
        bool        restricted = false;  // lights only one node (objectNode)
        bool        hidden = false;      // its NiLight is (put out)
        std::size_t rooms = 0;
        std::size_t listed = 0;          // a_node's shapes in its list
    };
    std::vector<LightReach> LightsReaching(RE::NiAVObject* a_node);

    // a_node's shapes: how many, hidden (themselves or a node between), without the shader's light data (no
    // light can take those), and marked by the engine as given to the lights (its object queue did).
    struct ShapeStats
    {
        std::size_t shapes = 0;
        std::size_t hidden = 0;
        std::size_t noLightData = 0;
        std::size_t given = 0;
    };
    ShapeStats Shapes(RE::NiAVObject* a_node);

    // Has the engine gather again, next frame, the shapes of every static light (shadow lights only, with
    // a_shadowOnly) whose reach touches a_node's world bound, as it does for a light just added. Returns how many.
    std::size_t Relight(RE::NiAVObject* a_node, bool a_shadowOnly = false);

    // Keeps Skyrim's placed lights lighting a model that moves or changes: Lit's registration gives a node only to the
    // lights in reach then, and a static light (a lantern) takes shapes only when it is added or gathers again, so a
    // car towed or driven under a lantern, or a part shown after the registration (a part hidden then, as after a
    // load), stays unlit by it. Follow, called every frame the node is shown, placed and updated (after Lit), has the
    // engine gather again the static lights reaching where the node is and where it was at the last gather, once it
    // has moved kFollowMove since, its bound grew or shrank, or changed was set (shapes shown or hidden, parts on or
    // off), at most every kFollowEvery; and once the first time since a load. Main thread only.
    struct Follower
    {
        RE::NiBound                           bound{};        // where the node was at the last gather
        std::chrono::steady_clock::time_point last{};
        std::uint32_t                         epoch = 0;      // LitEpoch() of the last gather
        bool                                  placed = false; // gathered since the load
        bool                                  changed = false; // set by the caller: its shown shapes changed
    };
    void Follow(RE::NiAVObject* a_node, Follower& a_follower);


    // The id of a received model by its name (ModelHeader.name), 0 when none has arrived. MSC sends
    // its few one-off models (the death overlay) under fixed names.
    std::uint32_t Find(std::string_view a_name);

    // The lights of a received model (vehicles: MSC's own Unity Lights), null for an unknown model.
    const std::vector<Model::Light>* Lights(std::uint32_t a_model);

    // A received model as parsed (Hitbox sizes a vehicle by its meshes), null for an unknown one.
    const Model::Model* Get(std::uint32_t a_model);

    void Tick(float a_delta);  // every frame the player is handed over; logs the frame cost around a build

    // A GPU texture and its view wrapped in a NiSourceTexture the game's shaders and Scaleform can
    // use. Put together by hand (vtable, renderer texture) since the game only makes them while
    // loading a file; never freed (the game's destructor expects its own).
    RE::NiSourceTexture* Wrap(REX::W32::ID3D11Texture2D* a_texture, REX::W32::ID3D11ShaderResourceView* a_view, std::uint32_t a_width,
        std::uint32_t a_height, std::uint32_t a_mips, const std::string& a_name);
}
