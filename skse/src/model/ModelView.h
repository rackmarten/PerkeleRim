#pragma once

#include <cstdint>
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
    // world bound is where it is), the first time since the load. The game takes the shapes under a_node at
    // that moment, but only lights added after it (placed later, a cell's lights as it loads) take
    // it: the lights that exist already don't, nor do they take a registered node that moves into
    // their reach later (a car towed under a lantern stays unlit until the lantern is added again).
    // So a node is registered once per load, a cell change included, and a node attached later below
    // a registered one needs its own call. Returns false while a_node isn't under the node the
    // player's 3D hangs in: the caller asks again. Holds a_node, and keeps holding it after a load,
    // so a registered node is never freed. Main thread only, as are the scene's lists.
    // a_attached (optional): whether this call registered it (not already registered since the load).
    bool Lit(RE::NiAVObject* a_node, bool* a_attached = nullptr);
    // Experiment: a registered node that moved more than 300 units from where it was registered (a
    // vehicle towed, an item carried) gets its world data and bound refreshed and is registered again
    // there. Logs the bound before and after (whether it was stale). Every frame it is shown. Main
    // thread only.
    void Moved(RE::NiAVObject* a_node);

    // a_node (shown, below a node whose Lit just registered it) came along with that registration:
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
        std::size_t covered = 0;     // of the registered, counted with a parent's call
        std::size_t moved = 0;       // registered again after moving away (attaches == registered - covered + moved)
    };
    LightStats Lights();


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
