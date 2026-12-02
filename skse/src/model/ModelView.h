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
    // world bound is where it is): when it is first drawn after being attached anew (a part's node
    // from the pool, a vehicle under another cell's node). The game takes the shapes under a_node at
    // that moment, and lights placed later find them too, so a node is registered once per load and per
    // cell the player is in: back from its pool in the same cell it isn't again (that would add its
    // shapes once more to the lights that have them); after the player's cell changed it is, its
    // shapes first taken out of every light's list so lights that live through the change don't list
    // them twice; a node attached later below a registered one needs its own call. Returns false
    // while a_node isn't under the node the player's 3D hangs in: the caller asks again. Holds a_node,
    // and keeps holding it after a load, so a registered node is never freed. Main thread only, from
    // the update hook, as are the lights' lists.
    // a_attached (optional): whether this call registered it (not already registered since the load).
    bool Lit(RE::NiAVObject* a_node, bool* a_attached = nullptr);
    // For a node that moves on its own (a vehicle's body, Teimo, an item, the held drink in the world),
    // every frame it is shown and placed: at most every 0.5 s, when the lights whose radius reaches its
    // bound changed (driven or towed under a lantern, out of one), its shapes are taken out of every
    // light's list and it is registered again, so the lights in reach now take it and none lists it
    // twice. Existing lights don't take a registered node that moves into their reach by themselves.
    // Its parts and pieces below it come along. Main thread only.
    void Follow(RE::NiAVObject* a_node);

    // Experiment (test kit pr.relight): every active and shadow light reaching a_radius around a_at
    // removed and added again with its own settings, so it gathers the geometry in its reach anew
    // (a light takes geometry only when it is added). Returns how many.
    std::size_t Relight(const RE::NiPoint3& a_at, float a_radius);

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
        std::size_t rehomed = 0;     // attaches for a node registered before, after the player's cell changed
                                     // (attaches == registered - covered + rehomed)
        std::size_t stripped = 0;    // shapes taken out of lights' lists before those
        std::size_t kept = 0;        // shapes left in because a list's fence points at them
        std::size_t followed = 0;    // re-registrations of a mover whose lights changed (counted in attaches)
        std::size_t freedBytes = 0;  // list items Strip freed (PerkeleRim.ini FreeLightListItems=1 only)
        std::size_t leakedBytes = 0; // list items Strip unlinked and left allocated (capped at 8 MiB: then no more following)
    };
    LightStats Lights();

    // How many entries the scene's litGeometry has (stays 0: the game doesn't fill it for these).
    std::size_t LitCount();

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
