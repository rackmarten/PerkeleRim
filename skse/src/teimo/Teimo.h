#pragma once

#include "teimo_shop.h"
#include "teimo_talk.h"

#include <optional>
#include <string>
#include <string_view>

// Teimo at his makeshift stall in Riverwood (PerkeleRim.esp, tools/esp-gen): a Skyrim actor
// standing behind the counter, drawn as MSC's own Teimo (TeimoModel, read from the running MSC and
// built in memory, nothing shipped) with his Skyrim body hidden while it is; without MSC's model he
// stays a plain Nord. He turns to Kumpo when he comes close and talks to him as he does in My
// Summer Car: MSC plays its own Teimo clips from where he stands (TeimoLine), and Skyrim captions
// them on the subtitle line. The rules (when he says what) are in protocol/cpp/teimo_talk.h. Main
// thread, except OnTalk (the dialogue hook may run on Skyrim's AI threads).
namespace PerkeleRim::Teimo
{
    void OnDataLoaded();  // finds him in PerkeleRim.esp; call on kDataLoaded
    void OnGameLoaded();  // a load: he forgets the visit; call on kPostLoadGame and kNewGame

    // Every frame, whoever has the player: his talk's clock, and his MSC model on him, turned
    // toward Kumpo or his stall (his Skyrim body instead while he's down, fighting or off his spot).
    // He stays out of fights and is put back on his spot when he's idle off it.
    void Draw(RE::PlayerCharacter* a_player, float a_delta);

    // Every frame MSC has the player, before that frame's Draw: what Teimo says to him. a_drunk is
    // MSC's drunk level; a_inVehicle: Kumpo sits in a vehicle or has climbed into one (no talk, and
    // the visit ends: driving past isn't a visit). a_generation is the island's anchor: the stall's
    // goods go to MSC once per anchor while Kumpo is within kStallReach (TeimoStall).
    void Update(RE::PlayerCharacter* a_player, float a_drunk, bool a_inVehicle, std::uint32_t a_generation);

    // MSC's TeimoShop: what lies on his counter, a payment, money short, goods carried off.
    void OnShop(RE::PlayerCharacter* a_player, const std::uint8_t* a_data, std::uint32_t a_size);

    // MSC's TeimoPose: where his bones stand as MSC's Teimo moves (put on his model at the next Draw).
    void OnPose(const std::uint8_t* a_data, std::uint32_t a_size);

    bool IsTeimo(const RE::TESObjectREFR* a_ref);

    // Combat's events while MSC has the player: a_target was punched, hit by something thrown or
    // run over (a_piss: the piss stream reached it); the finger pointed along a_dirX, a_dirY.
    void OnHit(RE::PlayerCharacter* a_player, RE::Actor* a_target, bool a_piss);
    void OnFinger(RE::PlayerCharacter* a_player, float a_dirX, float a_dirY);

    // The dialogue hook (People): a_actor starts a dialogue with the player. True for Teimo, who
    // never opens Skyrim's dialogue (his talk is MSC's lines, whoever has the player): while MSC has
    // Kumpo at the stall he greets him instead, next frame.
    bool OnTalk(const RE::Actor* a_actor);

    // His caption still showing ("Teimo: ..."), or empty.
    std::string CurrentCaption();

    // For the test kit (pr.teimo).
    struct Status
    {
        bool          found = false;   // PerkeleRim.esp has him
        bool          loaded = false;  // his 3D is in the world
        bool          drawn = false;   // as MSC's Teimo
        std::uint32_t model = 0;       // MSC's model id for him, 0 = none arrived
        RE::NiPoint3  position;
        float         heading = 0.0f;  // the way the model faces, radians
        float         home = 0.0f;     // the way his stall faces (his reference's angle), radians
        float         distance = -1.0f;  // flat units to the player
        float         offPlayer = 0.0f;  // radians between the way he faces and the way to the player
        bool          visiting = false;  // Kumpo is at the stall (Talk::Visiting)
        std::string   lastClip;          // the last line he said, and when (seconds of his clock)
        std::string   lastTopic;
        double        lastAt = -1.0;
        std::uint32_t lines = 0;  // lines said since the game loaded
        std::string   caption;
        std::uint32_t billCount = 0;   // goods on his counter (MSC's last kShopBill)
        float         billTotal = 0.0f;
        std::uint32_t paid = 0;        // goods paid for since the game loaded
        float         paidTotal = 0.0f;
        float         lastPaid = 0.0f;  // the last payment's total
        std::uint32_t stolen = 0;      // goods carried off unpaid since the game loaded
        std::uint32_t bounty = 0;      // gold of bounty they cost
        std::uint32_t shorts = 0;      // payments he couldn't make
        float         money = -1.0f;   // MSC's money after the last payment, or when short
        std::uint32_t stallSent = 0;   // the anchor generation the stall's goods last went to MSC for, 0 = none
        std::uint32_t hits = 0;        // punches and throws that reached him since the game loaded
        bool          fighting = false;  // in combat (he's taken straight back out of one)
        bool          fleeing = false;   // running off (a flee package: the horn, a vehicle coming at him)
        float         offSpot = 0.0f;    // flat units from his spot behind the counter
        float         angle = 0.0f;      // his Skyrim actor's angle z, radians
        std::uint32_t snaps = 0;         // times put back on his spot since the game loaded
        std::uint32_t stops = 0;         // fights he was taken out of since the game loaded
        std::uint32_t kumpoFights = 0;   // of those, fights with Kumpo (angry with him, or him the target)
        bool          hostile = false;   // hostile to the player (Skyrim's IsHostileToActor)
        bool          angry = false;     // angry with the player (Skyrim's flag, set by an assault)
        bool          dressed = false;   // something worn in his body slot (his outfit)
        std::uint32_t dressings = 0;     // times his outfit was put back on since the game loaded
        float         offHome = 0.0f;    // radians between the way his model faces and his counter's heading
        float         stallFwd = 0.0f;   // how far ahead of his spot the market stall's middle is, along his counter's heading
        std::uint32_t faceAgain = 0;     // 1 when the last load took his borrowed face off (it went back on)
        RE::FormID    faceNpc = 0;     // whose face his Skyrim body wears (his root face NPC)
        std::uint32_t arrivals = 0;    // models of him read in since the game loaded (a new bake drawn)
        std::uint32_t poses = 0;       // MSC's poses put on his bones since the game loaded
        std::uint32_t frames = 0;      // frames drawn posed since the game loaded
        std::uint32_t between = 0;     // of them, frames drawn between two of MSC's poses (blended)
        float         moved = 0.0f;    // units his farthest bone stands from its built place, as drawn
        float         lookYaw = 0.0f;    // his head turned from his front toward Kumpo, radians clockwise
        float         lookPitch = 0.0f;  // and up
        std::uint32_t lookBones = 0;     // the nodes his neck and head turn (0: no head found, he doesn't look)
        float         faceOff = -1.0f;   // radians (seen from above) between where his face points as drawn (his
                                         // head to the glasses and cap on it) and Kumpo's eyes; -1: not drawn, or no
                                         // head (neck) node with a plain mesh on it
        float         bodyOff = -1.0f;   // flat units between his pelvis as drawn and his model's root; -1: not drawn, no pelvis
        float         hipsOff = -1.0f;   // radians between the way his hips face as drawn and his model's heading; -1: not
                                         // drawn, no hips
        float         facePitch = 0.0f;  // radians up his face points as drawn (from his head as baked, level)
        float         kumpoPitch = 0.0f; // and up from his head to Kumpo's eyes, unlimited
    };
    Status       Describe();
    RE::NiNode*  Node();  // what he's drawn with, while he is
    RE::Actor*   Actor();
    // Says a line of a_topic now, as if its event came (the scenario's caption shot). False while
    // he can't (not loaded, MSC not linked).
    bool         DebugSay(RE::PlayerCharacter* a_player, Topic a_topic);
    // As E on him (the dialogue hook): his greeting, or paying for what lies on the counter.
    bool         DebugTalk();
    std::string_view TopicName(Topic a_topic);
    std::optional<Topic> TopicByName(std::string_view a_name);
}
