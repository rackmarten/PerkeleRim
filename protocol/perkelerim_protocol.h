// PerkeleRim link protocol: the layout of the shared memory both halves map.
//
// Source of truth for the layout. msc/src/Link/Protocol.cs mirrors it, and the C# tests parse the
// static_asserts below and check the mirror against them, so keep every size, offset and constant
// as a plain decimal or hex literal. Explained in docs/PROTOCOL.md.
//
// Rules:
// - Everything is packed (no implicit padding), little-endian, fixed size.
// - LinkHeader is frozen across versions, so a peer can always read the other side's version.
// - Any other change to a struct, offset or constant bumps kProtocolVersion. A new value of an
//   existing enum, action or flag field doesn't: a peer that doesn't know it ignores or refuses it.

#pragma once

#include <cstddef>
#include <cstdint>

namespace PerkeleRim::Protocol
{
    inline constexpr std::uint32_t kMagic = 0x4D495250;  // "PRIM" in memory
    inline constexpr std::uint32_t kProtocolVersion = 66;

    // Shared memory section, per Windows session. Whichever game starts first creates it.
    inline constexpr const wchar_t* kMappingName = L"Local\\PerkeleRim.Link";

    // A peer counts as gone when its heartbeat hasn't moved for this long.
    inline constexpr std::uint32_t kPeerTimeoutMs = 2000;

    // Collision chunks are squares of this many Skyrim units on a grid anchored at world (0, 0):
    // chunk (x, y) covers [x * size, (x + 1) * size) on X and the same on Y.
    inline constexpr std::uint32_t kCollisionChunkUnits = 2048;

    // Section layout (byte offsets from the start of the mapping).
    inline constexpr std::uint32_t kOffsetHeader = 0;
    inline constexpr std::uint32_t kOffsetInputSlot = 128;
    inline constexpr std::uint32_t kOffsetPlayerSlot = 256;
    inline constexpr std::uint32_t kOffsetVehicleSlot = 384;
    inline constexpr std::uint32_t kOffsetVehiclePartsSlot = 1024;  // after kVehicleCount VehicleSlots
    inline constexpr std::uint32_t kOffsetPartSetSlot = 42304;      // after kVehicleCount VehiclePartsSlots
    inline constexpr std::uint32_t kOffsetItemSlot = 87424;
    inline constexpr std::uint32_t kOffsetHandLayerSlot = 97728;
    inline constexpr std::uint32_t kOffsetActorSlot = 97792;
    inline constexpr std::uint32_t kOffsetParticleSlot = 99392;
    inline constexpr std::uint32_t kOffsetRingToMsc = 115840;       // RingHeader, data follows
    inline constexpr std::uint32_t kRingToMscCapacity = 4194304;    // 4 MiB: collision chunks
    inline constexpr std::uint32_t kOffsetRingToSkyrim = 4310208;   // 115840 + 64 + 4 MiB
    inline constexpr std::uint32_t kRingToSkyrimCapacity = 262144;  // 256 KiB: events
    inline constexpr std::uint32_t kMappingSize = 4572416;         // 4310208 + 64 + 256 KiB

    enum class Side : std::uint32_t
    {
        Skyrim = 0,
        Msc = 1,
    };

#pragma pack(push, 1)

    // ---- Header (frozen) ----

    // One per side, written only by that side.
    struct PeerInfo
    {
        std::uint32_t version;    // kProtocolVersion of that side, 0 while not attached
        std::uint32_t pid;        // process id, 0 after a clean detach
        std::uint64_t heartbeat;  // bumped every tick while attached
        std::uint64_t reserved[2];
    };

    struct LinkHeader
    {
        std::uint32_t magic;           // written last by the creator: 0 means "still initializing"
        std::uint32_t headerSize;      // sizeof(LinkHeader)
        std::uint32_t mappingSize;     // kMappingSize of the creator
        std::uint32_t creatorVersion;  // kProtocolVersion of the creator
        PeerInfo      peers[2];        // indexed by Side
        std::uint8_t  reserved[48];
    };

    // ---- Latest-value slots (seqlock) ----
    //
    // Continuous state: the reader only wants the newest value, so there is no queue.
    // Writer: seq += 1 (odd = writing), write value, seq += 1. Reader: read seq, copy value,
    // read seq again; retry if the two differ or seq is odd. seq == 0 means never written.

    inline constexpr std::uint32_t kInputOwnsPlayer = 0x1;  // InputState.flags: MSC should apply this input
    inline constexpr std::uint32_t kInputPaused = 0x2;      // InputState.flags: a Skyrim menu pauses the game, MSC freezes its time
    inline constexpr std::uint32_t kInputMscMenu = 0x4;     // InputState.flags (v47): Skyrim shows MSC's options menu (F1): MSC keeps it open, cursorX/Y are set

    // Skyrim -> MSC. Keys are Unity KeyCode values (mouse buttons are KeyCode.Mouse0..Mouse6).
    struct InputState
    {
        std::uint32_t frame;       // Skyrim frame counter
        std::uint32_t flags;       // kInput*
        double        mouseX;      // accumulated "Mouse X" axis since Skyrim started; MSC applies the delta
        double        mouseY;      // accumulated "Mouse Y" axis
        float         horizontal;  // "Horizontal" axis, -1..1
        float         vertical;    // "Vertical" axis, -1..1
        std::uint64_t keys[8];     // bit n set = KeyCode n held (n < 512)
        double        mouseWheel;  // accumulated "Mouse ScrollWheel" axis; MSC applies the delta
        std::uint32_t screenWidth;   // Skyrim's back buffer in pixels; MSC renders its hand layer this size
        std::uint32_t screenHeight;
        float         cursorX;  // v47, with kInputMscMenu: Skyrim's cursor, 0..1 from the screen's left edge
        float         cursorY;  // 0..1 from the top edge
    };

    struct InputSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        InputState    value;
    };

    inline constexpr std::uint32_t kPlayerValid = 0x1;   // PlayerState.flags: MSC is simulating the player
    inline constexpr std::uint32_t kPlayerCamera = 0x2;  // PlayerState.flags: eye, roll and fov are set
    inline constexpr std::uint32_t kPlayerNeeds = 0x4;   // PlayerState.flags: needs are set
    inline constexpr std::uint32_t kPlayerGrounded = 0x8;  // PlayerState.flags: MSC's player stands on something
    inline constexpr std::uint32_t kPlayerBlocking = 0x10;  // PlayerState.flags: MSC's player guards (right click), Skyrim blocks
    inline constexpr std::uint32_t kPlayerChaseCamera = 0x20;  // PlayerState.flags: MSC's chase camera (its F9, in a vehicle) is on: eye, roll and fov are that camera's, view* its direction
    inline constexpr std::uint32_t kPlayerTools = 0x80;  // PlayerState.flags (v43): MSC's tools are out instead of the hand (its 2); Skyrim shows MSC's tools icon
    inline constexpr std::uint32_t kPlayerMscMenu = 0x100;  // PlayerState.flags (v47): MSC's options menu is open (PlayerInMenu)
    inline constexpr std::uint32_t kPlayerInGame = 0x40;  // PlayerState.flags (v41): MSC's player exists (its game is loaded), set whoever has the player; play mode hands over only then

    // PlayerState.needs order, MSC's globals: PlayerThirst, PlayerHunger, PlayerStress, PlayerUrine,
    // PlayerFatigue, PlayerDirtiness (0..100, stress can go past it) and PlayerDrunk (0..8).
    inline constexpr std::uint32_t kNeedThirst = 0;
    inline constexpr std::uint32_t kNeedHunger = 1;
    inline constexpr std::uint32_t kNeedStress = 2;
    inline constexpr std::uint32_t kNeedUrine = 3;
    inline constexpr std::uint32_t kNeedFatigue = 4;
    inline constexpr std::uint32_t kNeedDirtiness = 5;
    inline constexpr std::uint32_t kNeedDrunk = 6;
    inline constexpr std::uint32_t kNeedCount = 7;

    // MSC -> Skyrim. Skyrim world space: game units, Z up, heading 0 = north, clockwise.
    struct PlayerState
    {
        std::uint32_t frame;        // MSC FixedUpdate counter
        std::uint32_t flags;        // kPlayer*
        float         position[3];  // feet
        float         velocity[3];  // units per second
        float         heading;      // radians
        float         pitch;        // radians, positive looks down
        std::uint8_t  stance;       // 0 standing, 1 crouching, 2 prone
        std::uint8_t  throwCharge;  // a throw being charged (v46): 0 none, 1..255 share of a full charge
        std::uint8_t  reserved[2];
        std::uint32_t generation;   // WorldspaceChange.generation this pose belongs to
        // MSC's camera, with kPlayerCamera. Leaning, reaching, sitting and crouching move it, and
        // Skyrim puts its first-person camera there.
        float eye[3];  // camera position relative to position (the feet), Skyrim axes and units
        float roll;    // radians about the view direction, positive tilts the view right (right ear down)
        float fov;     // vertical field of view, degrees (MSC's Ctrl zoom narrows it)
        float needs[7];  // kNeedCount values in kNeed* order, with kPlayerNeeds
        // Where MSC's camera looks, like heading and pitch but from the camera itself (v30; before,
        // only with kPlayerChaseCamera): heading and pitch are the player's body and stop matching
        // the view once the vehicle it sits in is rolled. Skyrim's first-person camera turns to these.
        float viewHeading;  // radians
        float viewPitch;    // radians, positive looks down
    };

    struct PlayerSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        PlayerState   value;
        std::uint8_t  pad[16];
    };

    inline constexpr std::uint32_t kVehicleValid = 0x1;   // VehicleState.flags: the vehicle is on the current island
    inline constexpr std::uint32_t kVehicleDriven = 0x2;  // VehicleState.flags: the player sits in it
    inline constexpr std::uint32_t kVehicleSeat = 0x4;    // VehicleState.flags: seat holds MSC's camera (driven)
    inline constexpr std::uint32_t kVehicleEngine = 0x8;     // VehicleState.flags (v62): MSC's engine runs
    inline constexpr std::uint32_t kVehicleCranking = 0x10;  // VehicleState.flags (v62): its starter turns the engine
    inline constexpr std::uint32_t kVehicleElectrics = 0x20;  // VehicleState.flags (v62): MSC's electrics are OK (the Satsuma's)
    inline constexpr std::uint32_t kVehicleStarterWired = 0x40;  // VehicleState.flags (v62): all its Starter checks before cranking met

    inline constexpr std::uint32_t kVehicleHayosiko = 1;  // VehicleState.vehicle: the Hayosiko van
    inline constexpr std::uint32_t kVehicleJonnez = 2;    // VehicleState.vehicle: the Jonnez moped
    inline constexpr std::uint32_t kVehicleKekmet = 3;    // VehicleState.vehicle: the Kekmet tractor
    inline constexpr std::uint32_t kVehicleGifu = 4;      // VehicleState.vehicle: the Gifu truck
    inline constexpr std::uint32_t kVehicleSatsuma = 5;   // VehicleState.vehicle: the Satsuma, its body (its attached parts: PartSet)
    inline constexpr std::uint32_t kVehicleCount = 5;     // vehicle ids are 1..kVehicleCount

    // MSC -> Skyrim, one slot per vehicle: vehicle id v is VehicleSlot v - 1 from kOffsetVehicleSlot
    // (its VehicleParts likewise from kOffsetVehiclePartsSlot). Skyrim world space like PlayerState;
    // the rotation is a quaternion in Skyrim space, so the vehicle's local +Y is forward and +Z is up.
    struct VehicleState
    {
        std::uint32_t frame;         // MSC FixedUpdate counter
        std::uint32_t flags;         // kVehicle*
        std::uint32_t vehicle;       // kVehicle* id
        std::uint32_t generation;    // WorldspaceChange.generation this pose belongs to
        float         position[3];   // origin of the vehicle's body
        float         rotation[4];   // x, y, z, w
        float         velocity[3];   // units per second
        float         steer;         // front wheel angle, radians, positive turns right
        float         wheelSpin[4];  // radians about the axle, in [-pi, pi], positive rolls forward:
                                     // front left, front right, rear left, rear right
        // With kVehicleSeat (v30): where MSC's camera is in the vehicle this same frame, in the
        // vehicle's frame (Skyrim axes and units: rotation^-1 * (camera - position)). Skyrim hangs the
        // driven vehicle around its camera by it, so leaning, the moped's head joint and a tilted
        // vehicle keep the controls where MSC has them.
        float         seat[3];
        // v62: litres in its tank as MSC has it (the Satsuma's in its database); NaN without a tank found.
        float         fuel;
    };

    struct VehicleSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        VehicleState  value;
        std::uint8_t  pad[28];
    };

    inline constexpr std::uint32_t kVehiclePartCapacity = 256;  // VehicleParts.parts
    inline constexpr std::uint32_t kPartVisible = 0x1;         // VehiclePart.flags: drawn (MSC shows it)


    // A node's pose relative to the vehicle's body (VehicleState position and rotation): Skyrim axes
    // and units, vehicle +Y forward, +Z up.
    struct VehiclePart
    {
        float         rotation[4];     // x, y, z, w
        float         translation[3];  // the node's origin (the MSC object's pivot)
        std::uint32_t flags;           // kPart*
    };

    // MSC -> Skyrim, written right after VehicleState: where MSC has every object of the vehicle
    // right now. parts[i] is node i of the vehicle's model (ModelChunk model, ModelNode order: one
    // node per MSC object with a mesh); count is its node count, the rest is zero.
    struct VehicleParts
    {
        std::uint32_t frame;        // MSC frame counter
        std::uint32_t vehicle;      // kVehicle* id, 0 = none
        std::uint32_t generation;   // WorldspaceChange.generation
        std::uint32_t count;        // <= kVehiclePartCapacity
        std::uint32_t model;        // ModelChunk.model the nodes are of, 0 = none yet
        std::uint32_t lights;       // bit i: light i of the model (ModelLight order) is on
        float         lowLevel;     // brightness of the low beams that are on, 1 = full (MSC drives the moped's with its RPM), 0 = none
        float         highLevel;    // the same for the high beams
        VehiclePart   parts[256];   // kVehiclePartCapacity
    };

    struct VehiclePartsSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        VehicleParts  value;
        std::uint8_t  pad[24];
    };

    inline constexpr std::uint32_t kPartSetCapacity = 1024;  // PartSet.parts (v60: 256 before; the Satsuma's moving pieces)
    inline constexpr std::uint32_t kPartSetBuilding = 0x1;  // PartSet.flags: MSC is putting parts on or taking them off (spike satsuma half, full, bare), the set isn't settled

    // One part attached to a vehicle built from parts (the Satsuma): drawn from a model of its own,
    // posed relative to the vehicle's body like a VehiclePart. kPartVisible while MSC draws it.
    // v60: or one of a part's moving pieces (a bolt, a seat's back, a lid), which MSC moves on its own:
    // an entry of its own with parent set to its part, its meshes left out of the part's model.
    struct AttachedPart
    {
        std::uint32_t part;            // the part's (or piece's) id: stable while MSC has that object, never 0
        std::uint32_t model;           // ModelChunk.model of its look, 0 = not read yet (nothing drawn)
        std::uint32_t flags;           // kPart*
        float         rotation[4];     // x, y, z, w, relative to the body
        float         translation[3];  // the part's origin relative to the body
        std::uint32_t parent;          // v60: a moving piece's part (its part id), 0 = a part
    };

    // MSC -> Skyrim, written right after the vehicle's VehicleParts: the parts attached to it right
    // now, wherever they hang (a door on the body, a cylinder head on the engine block), each once,
    // and each one's moving pieces after it (v60); count of them, the rest is zero. A part missing from one frame to the next came off (it is a
    // loose item again, ItemState) and one that appears went on.
    struct PartSet
    {
        std::uint32_t frame;        // MSC frame counter
        std::uint32_t vehicle;      // kVehicle* id, 0 = none
        std::uint32_t generation;   // WorldspaceChange.generation
        std::uint32_t count;        // <= kPartSetCapacity
        std::uint32_t flags;        // kPartSet* (v56)
        std::uint32_t reserved[3];
        AttachedPart  parts[1024];  // kPartSetCapacity
    };

    struct PartSetSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        PartSet       value;
        std::uint8_t  pad[24];
    };

    inline constexpr std::uint32_t kItemCapacity = 256;  // ItemState.items (v57: 128 before; the Satsuma bay's parts)
    inline constexpr std::uint32_t kItemVisible = 0x1;   // ItemPose.flags: MSC draws it
    inline constexpr std::uint32_t kItemHeld = 0x2;      // ItemPose.flags: in the player's hands
    inline constexpr std::uint32_t kItemForm = 0x4;      // ItemPose.flags: model is a Skyrim form id, drawn with that form's own model (thrown junk, v46)

    // One MSC physics item (or one piece of it: a bottle in a case is its own item). Skyrim world
    // space like VehicleState: the model's root sits at position, turned by rotation (Skyrim space).
    struct ItemPose
    {
        std::uint32_t id;           // MSC's, stable while the item exists, never 0
        std::uint32_t model;        // ModelChunk.model of its look (with kItemForm a Skyrim form id), 0 = nothing to draw
        std::uint32_t flags;        // kItem*
        float         position[3];
        float         rotation[4];  // x, y, z, w
    };

    // MSC -> Skyrim. The items near MSC's player, closest first; count of them, the rest is zero.
    // An item missing from one frame to the next is gone (destroyed, or too far away).
    struct ItemState
    {
        std::uint32_t frame;       // MSC frame counter
        std::uint32_t generation;  // WorldspaceChange.generation
        std::uint32_t count;       // <= kItemCapacity
        std::uint32_t reserved;
        ItemPose      items[256];  // kItemCapacity
    };

    struct ItemSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        ItemState     value;
        std::uint8_t  pad[40];
    };

    inline constexpr std::uint32_t kHandLayerValid = 0x1;  // HandLayer.flags: MSC draws into the texture every frame
    inline constexpr std::uint32_t kHandLayerMenu = 0x2;   // HandLayer.flags (v47): the texture holds MSC's options menu, not its hands

    // MSC -> Skyrim. MSC's first-person layer (what its HandCamera draws: hands, drinks, tools in
    // hand) in a D3D11 texture both games share on the GPU: transparent where nothing is drawn,
    // colors already multiplied by alpha, meant to go over Skyrim's world as is. MSC redraws it in
    // place every frame.
    struct HandLayer
    {
        std::uint32_t frame;       // MSC frame counter of the last copy into the texture
        std::uint32_t flags;       // kHandLayer*
        std::uint64_t texture;     // DXGI shared handle (IDXGIResource::GetSharedHandle), 0 = none
        std::uint32_t width;       // pixels
        std::uint32_t height;
        std::uint32_t format;      // DXGI_FORMAT of the texture
        std::uint32_t costMicros;  // MSC's time to render and copy the layer, last frame
    };

    struct HandLayerSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        HandLayer     value;
        std::uint8_t  pad[24];
    };

    inline constexpr std::uint32_t kActorCapacity = 32;  // ActorList.actors

    // One Skyrim actor near the player, as an upright capsule MSC's player bumps into and punches.
    // Skyrim world space like PlayerState.
    struct ActorPose
    {
        std::uint32_t id;           // the actor reference's form id, never 0
        float         position[3];  // feet
        float         heading;      // radians
        float         velocity[3];  // units per second
        float         radius;       // capsule radius, units
        float         height;       // capsule height from the feet, units
        float         mass;         // kilograms, a guess from its bounds (Damage::Mass); decides what a vehicle does to it
        std::uint32_t reserved;
    };

    // Skyrim -> MSC, while MSC has the player. The living actors near the player that stand (not
    // dead, knocked down or ragdolled), closest first; count of them, the rest is zero. An actor
    // missing from one list to the next has gone away (too far, dead, knocked down).
    struct ActorList
    {
        std::uint32_t frame;       // Skyrim frame counter
        std::uint32_t generation;  // WorldspaceChange.generation the positions are for
        std::uint32_t count;       // <= kActorCapacity
        std::uint32_t reserved;
        ActorPose     actors[32];  // kActorCapacity
    };

    struct ActorSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        ActorList     value;
        std::uint8_t  pad[40];
    };

    inline constexpr std::uint32_t kParticleCapacity = 512;  // ParticleState.particles

    // One of MSC's smoke particles (vehicle exhaust, tire smoke, cigarette smoke), drawn by Skyrim
    // as a square facing its camera. Skyrim world space like ItemPose.
    struct ParticlePose
    {
        std::uint32_t model;        // ModelChunk.model of its look (one square of its texture), never 0
        float         position[3];  // center
        float         size;         // width, units
        float         rotation;     // radians, clockwise on screen
        std::uint8_t  color[4];     // r, g, b, a: the particle's color times its material's tint, 255 = as the texture
                                    // (dark smoke: alpha already times one minus its grey, docs/PROTOCOL.md "Smoke")
        std::uint8_t  sheet[4];     // columns, rows, frame, 0: the texture is a grid of frames (1, 1 = one picture), frame
                                    // counts left to right from the top row
    };

    // MSC -> Skyrim, while MSC has the player. Every live particle of the systems MSC mirrors,
    // closest systems first; count of them, the rest is zero. Rewritten whole every frame.
    struct ParticleState
    {
        std::uint32_t frame;           // MSC frame counter
        std::uint32_t generation;      // WorldspaceChange.generation the positions are for
        std::uint32_t count;           // <= kParticleCapacity
        std::uint32_t reserved;
        ParticlePose  particles[512];  // kParticleCapacity
    };

    struct ParticleSlot
    {
        std::uint32_t seq;
        std::uint32_t reserved;
        ParticleState value;
        std::uint8_t  pad[40];
    };

    // ---- Rings (single producer, single consumer) ----
    //
    // head and tail are monotonic byte counts; position = count % capacity. The producer owns head,
    // the consumer owns tail. A record is a MessageHeader plus payload and may wrap around the end.
    // The consumer drops whatever is left in its ring when the link comes up, so stale messages from
    // an earlier session never arrive.

    struct RingHeader
    {
        std::uint32_t capacity;
        std::uint32_t reserved0;
        std::uint64_t head;
        std::uint8_t  reserved1[16];
        std::uint64_t tail;  // own 32-byte half, away from head
        std::uint8_t  reserved2[24];
    };

    enum class MessageType : std::uint16_t
    {
        CollisionChunk = 1,    // Skyrim -> MSC
        WorldspaceChange = 2,  // Skyrim -> MSC
        LookAtText = 3,        // MSC -> Skyrim
        Subtitle = 4,          // MSC -> Skyrim
        // 5 was GiveBeer (until v16): mead and ale now become PerkeleRim.esp beer in Skyrim's inventory.
        ModelChunk = 6,        // MSC -> Skyrim
        PlayerDamage = 7,      // MSC -> Skyrim
        PlayerDeath = 8,       // Skyrim -> MSC
        MscSave = 9,           // Skyrim -> MSC
        MscLoad = 10,          // Skyrim -> MSC
        PunchEvent = 11,       // MSC -> Skyrim
        Consumed = 12,         // MSC -> Skyrim
        PocketChange = 13,     // MSC -> Skyrim
        PocketCounts = 14,     // Skyrim -> MSC
        ImpactEvent = 15,      // MSC -> Skyrim
        MiddleFinger = 16,     // MSC -> Skyrim (v21 to v23 it shouted Fus; since v42 the law minds it)
        PlayerShout = 17,      // Skyrim -> MSC
        PlayerHurt = 18,       // Skyrim -> MSC
        StockShelves = 19,     // Skyrim -> MSC
        HornEvent = 20,        // MSC -> Skyrim
        ScreenshotEvent = 21,  // Skyrim -> MSC
        ThrownPath = 22,       // MSC -> Skyrim
        LoadReset = 23,        // Skyrim -> MSC
        TimePassed = 24,       // Skyrim -> MSC
        GearText = 25,         // MSC -> Skyrim
        PlayerWashed = 26,     // Skyrim -> MSC
        DebugCommand = 27,     // Skyrim -> MSC
        IntroCue = 28,         // Skyrim -> MSC
        ConsumeEvent = 29,     // Skyrim -> MSC
        FuelStations = 30,     // Skyrim -> MSC
        FuelText = 31,         // MSC -> Skyrim
        JunkOut = 32,          // Skyrim -> MSC
        JunkBack = 33,         // MSC -> Skyrim
        Blackout = 34,         // MSC -> Skyrim
        HeldDrink = 35,        // MSC -> Skyrim
        TeimoLine = 36,        // Skyrim -> MSC
        TeimoStall = 37,       // Skyrim -> MSC
        TeimoPay = 38,         // Skyrim -> MSC
        TeimoShop = 39,        // MSC -> Skyrim
        GarageBay = 40,        // Skyrim -> MSC
        GarageDone = 41,       // MSC -> Skyrim
        PartState = 42,        // MSC -> Skyrim (v58)
        ToolState = 43,        // MSC -> Skyrim (v61)
        TeimoPose = 44,        // MSC -> Skyrim (v63)
        SkyrimMainMenu = 45,   // Skyrim -> MSC (v64)
        Workshop = 46,         // Skyrim -> MSC (v65)
        WorkshopDone = 47,     // MSC -> Skyrim (v65)
        SkyrimInGame = 48,     // Skyrim -> MSC (a new value of this enum: no version bump)
    };

    struct MessageHeader
    {
        std::uint16_t type;  // MessageType
        std::uint16_t reserved;
        std::uint32_t size;  // payload bytes after this header
    };

    // Payload: this header, then vertexCount * float[3] vertices (Skyrim units, relative to origin),
    // then indexCount uint32 triangle indices, then roadCount road triangles of float[6] (three x, y
    // corners, Skyrim units relative to origin, either winding). Triangles wind counterclockwise seen
    // from above in Skyrim space (cross(b - a, c - a) points up). Road triangles are the navmesh
    // triangles flagged preferred that reach into the chunk. A newer chunk with the same x/y and
    // generation replaces the older one.
    struct CollisionChunkHeader
    {
        std::int32_t  chunkX;
        std::int32_t  chunkY;
        std::uint32_t worldspace;  // form id
        std::uint32_t generation;  // WorldspaceChange.generation this chunk belongs to
        float         origin[3];
        std::uint32_t vertexCount;
        std::uint32_t indexCount;
        std::uint32_t roadCount;
    };

    inline constexpr std::uint32_t kAnchorVehicleSpot = 0x1;  // WorldspaceChange.flags: park the van at vehicleSpot

    struct WorldspaceChange
    {
        std::uint32_t worldspace;      // form id
        std::uint32_t cell;            // interior cell form id, 0 in an exterior
        std::uint32_t generation;      // bumped on every change; older chunks are dropped
        std::uint32_t flags;           // kAnchorVehicleSpot
        float         spawn[3];
        float         spawnHeading;
        float         vehicleSpot[3];  // ground under the van's middle, with kAnchorVehicleSpot
        float         vehicleHeading;  // the way the van faces there
    };

    // MSC's interaction prompt for what its crosshair is on: the text ("IGNITION", an item name) and
    // the hand icon it shows for things to use (doors, hatches). Sent when either changes and once
    // more each time MSC takes the player. Payload: this header, then length bytes of UTF-8 text (no
    // terminator). length 0 and no flags clears the prompt.
    inline constexpr std::uint32_t kLookAtTextMax = 255;
    inline constexpr std::uint32_t kLookAtUse = 0x1;  // LookAtText.flags: MSC shows its hand icon (global GUIuse)
    // v58: MSC's assemble icon, a part held in place on the car (global GUIassemble: a click puts it on), and its
    // disassemble icon, a part with its bolts out under the crosshair (GUIdisassemble: a click takes it off).
    inline constexpr std::uint32_t kLookAtAssemble = 0x2;
    inline constexpr std::uint32_t kLookAtDisassemble = 0x4;
    // v58: the text is MSC's part name line, not a prompt (global PickedPart, a part or tool under the crosshair, shown
    // while MSC's option OptionsPartNames is on; MSC's own GUI/Indicators/Partname clears it 5 s after it was set), sent
    // only while GUIinteraction is empty. It doesn't keep E with MSC.
    inline constexpr std::uint32_t kLookAtPartName = 0x8;

    struct LookAtText
    {
        std::uint32_t length;  // <= kLookAtTextMax
        std::uint32_t flags;   // kLookAt*
    };

    // Subtitle: MSC's subtitle line (global GUIsubtitle: the player's swearing and other speech),
    // sent when it changes and once more each time MSC takes the player. Same payload as LookAtText
    // with flags 0; no text clears it.

    // GearText: the gear MSC shows bottom right while the player drives (global GUIgear: "N", "R",
    // "2", "3 HIGH", "1 LOW"), sent when it changes and once more each time MSC takes the player.
    // Same payload as Subtitle; no text (on foot) clears it.

    // DebugCommand (v40): a line for MSC's spike console (msc/src/Spike/SpikeHost.cs, as in
    // <MSC>/PerkeleRim_cmd.txt: "drunk 2", "hold 1"), sent only by the hit test
    // (skse/src/debug/HitTest.cpp, [Debug] HitTest in PerkeleRim.ini). Same payload as Subtitle.

    // PlayerWashed: Kumpo waded into water up to his waist (protocol/cpp/wading.h). Empty payload; MSC
    // sets PlayerDirtiness to 0. Sent once per wade in, not every frame.

    // PlayerDamage: something hit MSC's player that MSC would have died of (a crash, drowning), or a
    // crash it survives (a jump, a flip, a rock; severity below 1, scaled by the impact). MSC never
    // lets its player die while Skyrim has handed it over; Skyrim's health takes the hit instead,
    // severity 1 being one such death.
    inline constexpr std::uint32_t kDamageCrash = 1;  // PlayerDamage.cause: a vehicle crash (MSC's DEATH event, or a survivable one)
    inline constexpr std::uint32_t kDamageOther = 2;  // PlayerDamage.cause: MSC started its death screen some other way

    struct PlayerDamage
    {
        std::uint32_t cause;  // kDamage*
        float         severity;
    };

    // PlayerDeath: the player died in Skyrim while MSC had it (MSC plays its death sound). Skyrim
    // takes the player back right before sending it. Payload: this struct, all zero.
    struct PlayerDeath
    {
        std::uint32_t reserved[2];
    };

    // MscSave: Skyrim is saving. MSC saves its game the way its own save does (global event
    // SAVEGAME) and copies its save files into the folder named here, together with the key; the
    // Skyrim save keeps the key in its cosave. MscLoad: a Skyrim save with a key was loaded. When the
    // folder holds that key, MSC puts its save files back from it and reloads its game; otherwise MSC
    // stays as it is. Payload for both: this header, then length bytes of UTF-8 folder path (no
    // terminator).
    inline constexpr std::uint32_t kMscSnapshotPathMax = 1024;

    struct MscSnapshot
    {
        std::uint64_t key;     // never 0
        std::uint32_t length;  // path bytes, <= kMscSnapshotPathMax
        std::uint32_t reserved;
    };

    // PunchEvent: MSC's player punched (its Hit key) and the fist landed on an actor's capsule
    // from the latest ActorList. Skyrim hits that actor as the player.
    struct PunchEvent
    {
        std::uint32_t actor;         // ActorPose.id
        float         direction[3];  // the punch's way, unit vector in Skyrim space
    };

    // ImpactEvent: something of MSC's player other than its fist reached an actor's capsule from
    // the latest ActorList: an item it threw (kImpactThrown, with its speed at the hit), its piss
    // stream (kImpactPiss, sent again every so often while the stream stays on that actor) or the
    // vehicle it drives (kImpactVehicle, with the vehicle's speed). Skyrim hits that actor as the
    // player. kImpactPush: MSC's push key (J) on foot reached it; Skyrim shoves it out of the way
    // along direction, no hit (no damage, no aggression).
    inline constexpr std::uint32_t kImpactThrown = 1;  // ImpactEvent.kind
    inline constexpr std::uint32_t kImpactPiss = 2;
    inline constexpr std::uint32_t kImpactVehicle = 3;
    inline constexpr std::uint32_t kImpactPush = 4;

    struct ImpactEvent
    {
        std::uint32_t actor;         // ActorPose.id
        std::uint32_t kind;          // kImpact*
        float         speed;         // meters per second (kImpactThrown, kImpactVehicle)
        float         direction[3];  // the way it moved, unit vector in Skyrim space
        float         mass;          // kilograms of a thrown item (v46; Damage::Thrown), 0 = unknown
        std::uint32_t reserved;
    };

    // ThrownPath (v36): where an item MSC's player threw moved since the last frame, sent every frame
    // of its flight while it moves at Damage::kThrownSpeedMin or faster. Skyrim's destructibles
    // (hanging oil pots, spider webs, barricades) are not actors and mostly not on the collision
    // island, so MSC can't see them: Skyrim damages those the path passes through, each once per
    // flight. The segment that ends where the item hit something keeps the speed it had before.
    struct ThrownPath
    {
        std::uint32_t flight;   // counts up per thrown item, so a destructible is hit once per throw
        float         speed;    // meters per second
        float         from[3];  // Skyrim world units
        float         to[3];
    };

    // HornEvent (v31): the player honked the vehicle it drives (H), sent on the press and again every
    // second it stays held. Skyrim has the actors in its way dive aside (Damage::InHornPath).
    struct HornEvent
    {
        float direction[3];  // where the vehicle heads, unit vector in Skyrim space (its nose when slow)
        float speed;         // meters per second
    };

    // ScreenshotEvent (v32): F11 in Skyrim while MSC has the player. Skyrim saves its own frame and
    // MSC saves its view as a PNG at the path named here, so the pair shares a name. Payload: this
    // header, then length bytes of UTF-8 file path (no terminator).
    inline constexpr std::uint32_t kScreenshotPathMax = 1024;

    struct ScreenshotEvent
    {
        std::uint32_t length;  // path bytes, <= kScreenshotPathMax
        std::uint32_t reserved;
    };

    // LoadReset (v37): Skyrim loaded a save (F9, autosave, the load menu, the reload after death). No
    // payload. MSC stops what its player was doing (piss, smoke, drink, held items, push stance,
    // finger, crouch, zoom) before control comes back; its needs come from the save as before (MscLoad).

    // SkyrimMainMenu (v64): Skyrim went back to its main menu with a game loaded (the pause menu's Quit
    // to Main Menu). No payload. MSC writes its own save the way its own save does and goes to its
    // own main menu, staying open; the next LoadReset (a load or a new game) continues its game
    // (msc/src/Game/SelfSave.cs).
    // Skyrim quitting to the desktop sends nothing: its link detaches (PeerInfo.pid 0) or its process
    // ends, and MSC saves and closes itself on that.
    // SkyrimInGame: a Skyrim game is loaded or started and MSC isn't in its game yet (PlayerState has no
    // kPlayerInGame). No payload. Sent every 2 s while that holds, from the load or new game on, Kumpo's Helgen
    // intro included. MSC waiting at its main menu after a SkyrimMainMenu save continues its game on it; MSC
    // anywhere else ignores it. The LoadReset of a new game can be lost while MSC's new link isn't up yet, which
    // is why this repeats.

    // TimePassed (v37): the player waited or slept in Skyrim (the Wait menu, a bed) while MSC has the
    // player. MSC advances its clock and its needs by that many hours (msc/src/Link/Rest.cs).
    inline constexpr std::uint32_t kTimeBed = 0x1;  // TimePassed.flags: slept in a bed, else waited
    // TimePassed.flags (v49): he woke up from a Blackout (sent with kTimeBed): MSC also sobers him up
    // by its metabolism over the hours and starts its hangover (msc/src/Link/Blackout.cs).
    inline constexpr std::uint32_t kTimeBlackout = 0x2;

    struct TimePassed
    {
        float         hours;  // game hours that passed, > 0
        std::uint32_t flags;  // kTime*
    };

    // Blackout (v49): MSC's player blacked out while handed over: drunk past MSC's pass-out line
    // (msc/src/Link/Blackout.cs) or knocked out. Skyrim fades out, wakes him at a random map marker
    // in Tamriel some hours later and sends TimePassed with kTimeBed | kTimeBlackout once he stands
    // there (protocol/cpp/blackout_wake.h).
    inline constexpr std::uint32_t kBlackoutDrunk = 1;     // Blackout.kind: passed out drunk
    inline constexpr std::uint32_t kBlackoutKnockout = 2;  // Blackout.kind: knocked out

    struct Blackout
    {
        std::uint32_t kind;  // kBlackout*
        std::uint32_t reserved;
    };

    // IntroCue (v41): Kumpo's Helgen intro on a new game (protocol/cpp/intro_cues.h), whoever has the
    // player. MSC plays the cue's sounds (msc/src/Link/IntroLine.cs); Skyrim captions them.
    inline constexpr std::uint32_t kIntroBlackout = 1;  // IntroCue.cue: Kumpo, passed out drunk, snores and wakes up hungover (the new game opens)
    inline constexpr std::uint32_t kIntroWake = 2;      // IntroCue.cue: he says Perkele after Ralof's "You're finally awake" in the cart
    inline constexpr std::uint32_t kIntroHangover = 3;  // IntroCue.cue: he wakes up hungover in the shack (a save's first handover)

    struct IntroCue
    {
        std::uint32_t cue;  // kIntro*
        std::uint32_t reserved;
    };

    // PlayerShout: the player shouted in Skyrim while MSC had it (Z, Skyrim's own shout with its
    // cooldown; Skyrim's shout voice is muted meanwhile). MSC yells instead: Unrelenting Force (kind
    // kShoutUnrelentingForce) as its Perkele a syllable per word, other shouts by MSC's word table
    // for the form id (msc/src/Link/ShoutLine.cs).
    inline constexpr std::uint32_t kShoutOther = 0;  // PlayerShout.kind
    inline constexpr std::uint32_t kShoutUnrelentingForce = 1;

    struct PlayerShout
    {
        std::uint32_t kind;   // kShout*
        std::uint32_t shout;  // the shout's form id (Skyrim.esm's and the DLCs' are the same in every load order)
        std::uint32_t words;  // 1..3, how many words were shouted
        std::uint32_t reserved;
    };

    // MiddleFinger (v42): MSC's player started giving the finger (V, PlayerFunctions entering Finger).
    // Skyrim puts a bounty on the player for each guard or Jarl that sees it (protocol/cpp/finger.h).
    struct MiddleFinger
    {
        float         direction[3];  // MSC's camera forward, unit vector in Skyrim space
        std::uint32_t reserved;
    };

    // PlayerHurt: something hurt the player in Skyrim while MSC had it (Skyrim's own grunts are
    // muted meanwhile). MSC grunts or swears instead (msc/src/Link/HurtLine.cs). Hits come as
    // Skyrim's hit events, falls and crashes as the damage Skyrim takes off for them, kHurtLow once
    // when health first drops low (protocol/cpp/hurt.h). A lethal one isn't sent: PlayerDeath is.
    inline constexpr std::uint32_t kHurtHit = 0;      // PlayerHurt.cause: someone hit the player
    inline constexpr std::uint32_t kHurtBlocked = 1;  // the same, but the player's guard took it
    inline constexpr std::uint32_t kHurtFall = 2;     // fall damage
    inline constexpr std::uint32_t kHurtCrash = 3;    // a crash MSC's player survived
    inline constexpr std::uint32_t kHurtLow = 4;      // health just dropped low

    struct PlayerHurt
    {
        std::uint32_t cause;   // kHurt*
        float         damage;  // share of max health it cost, 0..1 (0 when not known: hits)
        float         health;  // share of max health left, 0..1
        std::uint32_t reserved;
    };

    // StockShelves: the garage's shelves (PerkeleRim.esp) get MSC's store items, once per save (the
    // cosave remembers it). Sent right after the anchor of a handover near the garage; MSC spawns
    // the items the way its store does and puts one on each spot once the anchor's island has ground
    // there. Which item goes on which spot is MSC's (msc/src/Link/ShelfStock.cs, by spot index).
    inline constexpr std::uint32_t kStockSpotsMax = 16;

    struct StockSpot
    {
        float position[3];  // Skyrim world space, a little above the shelf board
        float heading;      // radians, clockwise from north: the way the item faces
    };

    struct StockShelves
    {
        std::uint32_t generation;  // the anchor (WorldspaceChange) these spots are for
        std::uint32_t count;       // <= kStockSpotsMax
        StockSpot     spots[16];   // kStockSpotsMax
    };

    // FuelStations: the dwemer oil pumps along Skyrim's main roads (PerkeleRim.esp), sent each time
    // the link comes up. Each pump's spot is on the ground in front of it, where Kumpo stands to use
    // it, facing the pump. MSC brings its own diesel pump trigger to the pump the player is near,
    // and tows a dry vehicle to one (msc/src/Link/Fuel.cs).
    inline constexpr std::uint32_t kFuelPumpsMax = 8;

    struct FuelPump
    {
        float position[3];  // Skyrim world space, on the ground in front of the pump
        float heading;      // radians, clockwise from north: from the spot toward the pump
    };

    struct FuelStations
    {
        std::uint32_t count;  // <= kFuelPumpsMax
        std::uint32_t reserved;
        FuelPump      pumps[8];  // kFuelPumpsMax
    };

    // FuelText: the fuel line MSC wants on the HUD (the litres poured and the gold they cost, a low
    // tank, a dry one), empty for none. Same payload as LookAtText, sent when it or its flags change.
    // Flags only add to the line, so either side without them still works (protocol/cpp/fuel_hint.h).
    inline constexpr std::uint32_t kFuelTextLow = 0x1;  // FuelText.flags: the low-tank line; Skyrim adds the nearest pump
    inline constexpr std::uint32_t kFuelTextDry = 0x2;  // FuelText.flags: the driven tank is dry; Skyrim tips about the tow once a save

    // Consumed: MSC's player finished an alcoholic drink, lit a cigarette or ate something. Skyrim
    // heals by kind (protocol/cpp/damage.h). Drinks without alcohol aren't sent.
    inline constexpr std::uint32_t kConsumedBeer = 1;       // Consumed.kind
    inline constexpr std::uint32_t kConsumedShot = 2;       // a glass of booze
    inline constexpr std::uint32_t kConsumedKilju = 3;
    inline constexpr std::uint32_t kConsumedBooze = 4;      // a bottle of booze (viina)
    inline constexpr std::uint32_t kConsumedSpirit = 5;     // denatured spirit
    inline constexpr std::uint32_t kConsumedCigarette = 6;  // lit, not finished
    inline constexpr std::uint32_t kConsumedFood = 7;

    struct Consumed
    {
        std::uint32_t kind;  // kConsumed*
        std::uint32_t reserved;
    };

    // ConsumeEvent: the player ate or drank something in Skyrim (its inventory, a hotkey). What it
    // does to MSC's needs, from protocol/cpp/food.h; MSC adds each to its global (PlayerHunger,
    // PlayerThirst, PlayerUrine, PlayerDrunkAdjusted), needs not below 0, drunk 0..8. With a drink
    // (v45) MSC also shows its own drinking of that kind once the menu is closed (once for any
    // number of drinks, the strongest), its needs put back after. form (v50) is the drink's own
    // item, whose model Kumpo holds while MSC shows it (HeldDrink); 0 keeps MSC's bottle (MSC's
    // own juice and beer, food).
    inline constexpr std::uint32_t kDrinkNone = 0;    // ConsumeEvent.drink: food, water, nothing shown
    inline constexpr std::uint32_t kDrinkBeer = 1;    // DRINKBEER, the beer bottle
    inline constexpr std::uint32_t kDrinkBooze = 2;   // DRINKVIINA, the booze bottle (wine, brandy)
    inline constexpr std::uint32_t kDrinkSpirit = 3;  // DRINKSPIRIT, the spirit bottle (Skooma), never blinding
    inline constexpr std::uint32_t kDrinkMilk = 4;    // DRINKMILK
    inline constexpr std::uint32_t kDrinkJuice = 5;   // DRINKJUICE

    struct ConsumeEvent
    {
        float         hunger;  // < 0: less hungry
        float         thirst;  // < 0: less thirsty
        float         urine;
        float         drunk;   // added to PlayerDrunkAdjusted
        std::uint32_t drink;   // kDrink*
        std::uint32_t form;    // v50: the drink's form id, 0 = none
    };

    // The pocket: Skyrim's inventory holds MSC's beer, juice, empty bottles, food and cigarettes as
    // PerkeleRim.esp items, one kind each (kPocket*), and MSC's money as Skyrim's gold. Skyrim's
    // counts are the truth.
    inline constexpr std::uint32_t kPocketBeer = 0;        // PocketChange.kind, PocketCounts.counts index
    inline constexpr std::uint32_t kPocketBottle = 1;      // an empty beer bottle
    inline constexpr std::uint32_t kPocketSausages = 2;
    inline constexpr std::uint32_t kPocketPizza = 3;
    inline constexpr std::uint32_t kPocketChips = 4;       // potato chips
    inline constexpr std::uint32_t kPocketMacaron = 5;     // a macaron box
    inline constexpr std::uint32_t kPocketCigarettes = 6;  // MSC's PlayerCigarettes, one item per cigarette
    inline constexpr std::uint32_t kPocketGold = 7;        // MSC's PlayerMoney, one gold per mark (Skyrim.esm Gold001)
    inline constexpr std::uint32_t kPocketJuice = 8;       // v45: MSC's juice(itemx), drunk in Skyrim
    inline constexpr std::uint32_t kPocketJunk = 9;        // junk to throw (v46, protocol/cpp/junk.h): a count of all of it; taking one out gets a JunkOut
    inline constexpr std::uint32_t kPocketKinds = 10;

    // PocketChange: MSC put delta of a kind into the pocket (> 0) or took it out (< 0). seq counts
    // up from 1 per session (MSC picks a new nonzero session each time its link comes up).
    struct PocketChange
    {
        std::uint32_t session;
        std::uint32_t seq;
        std::uint32_t kind;   // kPocket*
        std::int32_t  delta;
    };

    // PocketCounts: what Skyrim's inventory holds, sent when it changes, after each PocketChange and
    // when the link comes up. appliedSeq is the last PocketChange of session applied (0: none).
    struct PocketCounts
    {
        std::uint32_t session;
        std::uint32_t appliedSeq;
        std::uint32_t counts[10];  // by kPocket*
    };

    // JunkOut (v46): Skyrim took one piece of junk out of the inventory for MSC's hand, answering
    // the PocketChange of kPocketJunk with seq (form 0: there was none after all). MSC makes a body
    // shaped like the bounds (the form's model space, Skyrim units) that flies like an empty bottle,
    // and sends it in ItemState with kItemForm so Skyrim draws the form's model on it. mass is what
    // the hits count (Damage::Thrown), from the item's weight (junk.h).
    struct JunkOut
    {
        std::uint32_t seq;           // PocketChange.seq of the take
        std::uint32_t form;          // the item's form id, 0 = none
        float         mass;          // kilograms
        std::uint32_t reserved;
        float         boundsMin[3];  // Skyrim units, the model's own space
        float         boundsMax[3];
    };

    // JunkBack (v46): a piece of junk JunkOut sent left MSC: with kJunkLanded it came to rest at
    // position, turned by rotation (Skyrim space), and Skyrim places the real item there; without,
    // it goes back into the inventory (put away, or MSC let go of it some other way).
    inline constexpr std::uint32_t kJunkLanded = 0x1;  // JunkBack.flags

    struct JunkBack
    {
        std::uint32_t session;      // PocketChange.session of the take
        std::uint32_t seq;          // and its seq
        std::uint32_t flags;        // kJunk*
        float         position[3];  // Skyrim world units, with kJunkLanded
        float         rotation[4];  // x, y, z, w
    };

    // HeldDrink (v50): every MSC frame of a drink shown for Skyrim (ConsumeEvent.form) while its
    // bottle is in the hand: Skyrim draws form's own model there instead, held by its neck in MSC's
    // fist, and MSC leaves its bottle out of the hand layer. Points in Skyrim units in the camera's
    // own space (+X right, +Y forward, +Z up; protocol/cpp/held_drink.h): the middle of MSC's
    // bottle's base and of its top (the way it points), a direction across it for its turn about
    // its length, and the grip, where the fist closes on it. form 0: the bottle is down or thrown,
    // Skyrim drops its model. Skyrim also drops it when none came for a moment.
    struct HeldDrink
    {
        std::uint32_t form;       // the drink's form id, 0 = none
        std::uint32_t reserved;
        float         bottom[3];  // camera space, Skyrim units
        float         top[3];
        float         side[3];    // any length, across the bottle
        float         grip[3];    // on the bottle's axis, where the fist is
    };

    // TeimoLine (v51): Teimo at his stall in Riverwood (PerkeleRim.esp, skse/src/teimo/Teimo.cpp)
    // says one of MSC's own Teimo lines to Kumpo (protocol/cpp/teimo_talk.h): clip is the MasterAudio
    // variation's name in MSC's Teimo group (UTF-8, length bytes, no terminator), position where
    // his head is in Skyrim world space, for MSC to play it from there on its island. Sent only
    // while MSC has the player; Skyrim captions it itself.
    inline constexpr std::uint32_t kTeimoClipMax = 48;

    struct TeimoLine
    {
        float         position[3];          // Skyrim world units
        std::uint32_t length;               // bytes of clip used, <= kTeimoClipMax
        char          clip[kTeimoClipMax];  // UTF-8
    };

    // PartState (v58): one of the Satsuma's parts as MSC's own database has it (Database/Database*/<name> :: Data,
    // protocol/cpp/parts.h): fitted to the car or not, its bolts and how tight they are, and where it is. name is the
    // database entry's (Door_Left, Radiator, WheelFL). Sent while MSC has the player, when anything but the position
    // changes or, loose, it moved more than kPartMoved (a fitted part rides with the car), and every part again each
    // time MSC gets the player. Skyrim keeps the
    // latest per name (the bolt-state probe, pr.part) and forgets one on kPartGone (MSC never drops a database entry, so
    // nothing sends it today).
    inline constexpr std::uint32_t kPartNameMax = 40;
    inline constexpr std::uint32_t kPartInstalled = 0x1;  // Data.Installed: on the car
    inline constexpr std::uint32_t kPartBolted = 0x2;     // Data.Bolted: MSC counts it bolted (BoltCheck Tightness at BoltedYES)
    inline constexpr std::uint32_t kPartPlaced = 0x4;     // position is valid: the part is on the current anchor's island
    inline constexpr std::uint32_t kPartDamaged = 0x8;    // Data.Damaged
    inline constexpr std::uint32_t kPartGone = 0x10;      // the entry is gone: forget it
    inline constexpr float         kPartMoved = 17.5f;    // Skyrim units (25 cm) a loose part moves before it is sent again

    struct PartState
    {
        float         position[3];   // the part's object, Skyrim world units, with kPartPlaced
        std::uint32_t flags;         // kPart*
        std::uint32_t generation;    // WorldspaceChange.generation the position is for
        std::uint16_t bolts;         // its bolts (Screw FSMs below it)
        std::uint16_t boltsTight;    // of them screwed all the way in (stage 8)
        std::uint16_t stages;        // all its bolts' stages added up (0..8 each)
        std::uint16_t reserved;
        float         tightness;     // BoltCheck.Tightness, 0 without one
        float         tightnessFull; // BoltCheck.BoltedYES: bolted from there
        std::uint32_t object;        // the part's object as AttachedPart.part has it (its instance id), 0 = none
        std::uint32_t length;        // bytes of name used, <= kPartNameMax
        char          name[kPartNameMax];  // UTF-8
    };

    // ToolState (v61): MSC's floor jack or engine hoist as MSC has it (protocol/cpp/tools.h, msc/src/Game/ToolLink.cs):
    // where it stands, how high it lifts and, the hoist, what hangs on its hook. MSC moves both itself (the player
    // pumps them through MSC's own Use and Usage FSMs); this only reports them. Sent while MSC has the player, when a
    // flag, the anchor or the hook bolts' tightness changes, the lift moves more than kToolLiftMoved or comes to rest
    // anywhere but where it was last sent, the tool or its point moves more than kPartMoved or it turns more than
    // 0.05 rad, and both again each time MSC gets the player. Skyrim keeps the latest per tool (pr.tool, the pr.tool: target).
    inline constexpr std::uint32_t kToolJack = 1;          // ToolState.tool: ITEMS/floor jack(itemx)
    inline constexpr std::uint32_t kToolHoist = 2;         // ITEMS/motor hoist(itemx)
    inline constexpr std::uint32_t kToolPlaced = 0x1;      // position and point are valid: on the current anchor's island
    inline constexpr std::uint32_t kToolRaised = 0x2;      // the jack's lift is up (its CheckLift in Lift UP: it can't be moved)
    inline constexpr std::uint32_t kToolAtLoad = 0x4;      // the hoist's hook triggers both touch the block's hoist points (Hook.Trigger1, Trigger2)
    inline constexpr std::uint32_t kToolHooked = 0x8;      // the engine block hangs on the hoist's hook
    inline constexpr std::uint32_t kToolHookBolted = 0x10; // the hook's bolts are in (Hook.HoistBolted: BoltCheck at BoltedYES)
    inline constexpr std::uint32_t kToolHeld = 0x20;       // MSC's hand holds it (Hand :: PickUp in "Tool picked"): the player moves it
    inline constexpr float         kToolLiftMoved = 0.01f; // the lift (m, or degrees on the hoist) moves this much before it is sent again

    struct ToolState
    {
        std::uint32_t tool;          // kToolJack, kToolHoist
        std::uint32_t flags;         // kTool*
        std::uint32_t generation;    // WorldspaceChange.generation the position is for
        float         position[3];   // the tool's root (on the floor), Skyrim world units, with kToolPlaced
        float         point[3];      // where it works: the jack's lift pad, the hoist's hook; Skyrim world units
        float         heading;       // radians, Skyrim's (clockwise from north): the way the jack's handle or the hoist's arm points
        float         lift;          // the jack's lift above its lowest (m, 0 to 0.38); the hoist's arm angle (MSC's Usage Angle, degrees, 330 to 380)
        float         tightness;     // the hoist's hook bolts (its BoltCheck Tightness, 0 to 16); 0 on the jack
        float         tightnessFull; // BoltCheck.BoltedYES: hooked from there; 0 on the jack
    };

    // TeimoPose (v63): Teimo at his stall moves as MSC's Teimo does (msc/src/Game/TeimoMoves.cs): his model
    // (PerkeleRim.Teimo, ModelChunk) has a node per bone of MSC's skeleton, each with the part of his skinned
    // meshes it carries most, and this poses them: MSC plays his own clips (the till when Kumpo pays, anger at
    // an insult, a gesture now and then) on a copy of his skeleton. Each bone's translation (units) and rotation
    // (x, y, z, w) relative to his model's root, Skyrim axes, in his model's node order; model is the ModelChunk
    // model they belong to (Skyrim ignores a pose for another one). Sent while a clip plays or blends, and once
    // a second while Kumpo is near the stall. The nodes' rest pose (ModelNode) is his pose with no clip playing.
    inline constexpr std::uint32_t kTeimoBoneMax = 32;  // TeimoPose.bones

    struct TeimoBone
    {
        float translation[3];
        float rotation[4];
    };

    struct TeimoPose
    {
        std::uint32_t model;  // ModelChunk.model
        std::uint32_t count;  // <= kTeimoBoneMax
        TeimoBone     bones[kTeimoBoneMax];
    };

    // Shopping at Teimo's stall (v52, protocol/cpp/teimo_shop.h, msc/src/Link/StallShop.cs): the
    // stall's goods are MSC's own shop goods, set out on MSC's island where the stall stands. Kumpo
    // carries them to the counter with MSC's hand, pays Teimo (E on him) in MSC's money, which is
    // Skyrim's gold, and they become his MSC items; carried off unpaid, they're stolen.
    inline constexpr std::uint32_t kShopBeer = 0;           // StallGood.product, a bit (1 << product) in TeimoShop.products
    inline constexpr std::uint32_t kShopSausages = 1;
    inline constexpr std::uint32_t kShopPizza = 2;
    inline constexpr std::uint32_t kShopChips = 3;          // potato chips
    inline constexpr std::uint32_t kShopMacaron = 4;        // a macaron box
    inline constexpr std::uint32_t kShopJuice = 5;
    inline constexpr std::uint32_t kShopMilk = 6;
    inline constexpr std::uint32_t kShopCigarettes = 7;     // a pack
    inline constexpr std::uint32_t kShopMotorOil = 8;
    inline constexpr std::uint32_t kShopCoffee = 9;
    inline constexpr std::uint32_t kShopMosquitoSpray = 10;
    inline constexpr std::uint32_t kShopProducts = 11;
    inline constexpr std::uint32_t kStallGoodsMax = 16;

    struct StallGood
    {
        std::uint32_t product;      // kShop*
        float         position[3];  // Skyrim world space, a little above what it stands on
        float         heading;      // radians, clockwise from north: the way it faces
    };

    // TeimoStall: where the stall's goods go and where its counter is, for the anchor generation
    // (sent once per anchor while MSC has the player within 50 m of Teimo, and again after a load or
    // a link flap). MSC sets a good out on every spot at once, and again on a spot whose good is
    // gone (bought, stolen, or moved and left about) once Kumpo is away from the stall.
    struct TeimoStall
    {
        std::uint32_t generation;      // the anchor (WorldspaceChange) these are for
        std::uint32_t count;           // goods, <= kStallGoodsMax
        float         teimo[3];        // Teimo's spot behind the counter, Skyrim world space
        float         heading;         // radians: the way the stall faces (toward the customers)
        float         counter[3];      // the middle of the counter's top, Skyrim world space
        float         counterHalf[3];  // half its width (across), depth (toward the customers) and the height above it that counts, units
        StallGood     goods[16];       // kStallGoodsMax
    };

    // TeimoPay: Kumpo asks Teimo to ring up what lies on the counter (E on him while TeimoShop's
    // last bill had something). seq counts up per Skyrim session; MSC answers with kShopPaid or
    // kShopShort carrying it.
    struct TeimoPay
    {
        std::uint32_t seq;
        std::uint32_t reserved;
    };

    // TeimoShop: what happened at the stall. kShopBill: the goods on the counter changed (count, total,
    // products); kShopPaid: Kumpo paid total for count goods (seq of the TeimoPay), money is what he
    // has left; kShopShort: he can't pay total (money is what he has); kShopStolen: count goods worth
    // total left the stall unpaid (products: which).
    inline constexpr std::uint32_t kShopBill = 1;    // TeimoShop.kind
    inline constexpr std::uint32_t kShopPaid = 2;
    inline constexpr std::uint32_t kShopShort = 3;
    inline constexpr std::uint32_t kShopStolen = 4;

    struct TeimoShop
    {
        std::uint32_t kind;      // kShop{Bill,Paid,Short,Stolen}
        std::uint32_t count;     // goods
        float         total;     // MSC's marks (MSC's prices), gold one for one
        float         money;     // MSC's PlayerMoney after paying, or what he has when short
        std::uint32_t products;  // bit (1 << kShop*) per kind of good in it
        std::uint32_t seq;       // the TeimoPay answered, 0 for the others
    };

    // GarageBay (v57): the Satsuma bay next to the garage (PerkeleRim.esp; the layout and the slot of
    // every part: msc/src/Link/SatsumaBay.cs). Skyrim sends the bay marker's pose and what to do:
    // kBayMoveSatsuma once per save, when Kumpo first comes near the bay with MSC (the Satsuma onto
    // its wheels over the pit and its loose parts at MSC's home onto their slots); the garage board's
    // kBayPartsHome (every loose car part, wherever it is, back to the bay) and kBayVehiclesHome
    // (every vehicle to its spot by the garage); kBayCheck only counts (the test kit's probe);
    // kBayStand, at every handover near the bay of a save that had the move, says the Satsuma lives
    // over the pit (a restarted MSC that hasn't placed it yet sets the car back there). MSC
    // answers each with GarageDone once it is done (it waits for the island's ground at the bay, 20 s
    // at most); Skyrim's cosave remembers the move only then.
    inline constexpr std::uint32_t kBayMoveSatsuma = 0x1;
    inline constexpr std::uint32_t kBayPartsHome = 0x2;
    inline constexpr std::uint32_t kBayVehiclesHome = 0x4;
    inline constexpr std::uint32_t kBayCheck = 0x8;
    inline constexpr std::uint32_t kBayStand = 0x10;

    struct GarageBay
    {
        std::uint32_t generation;   // the anchor (WorldspaceChange) it is for
        std::uint32_t request;      // kBay*
        float         position[3];  // the bay marker: the bay's floor in its middle, Skyrim world space
        float         heading;      // the way the bay opens (its +X), radians clockwise from north
        std::uint32_t reserved[2];
    };

    struct GarageDone
    {
        std::uint32_t generation;  // as asked
        std::uint32_t request;     // as asked; 0 = it couldn't (no ground at the bay in time, a new anchor, or the move with Kumpo in the body)
        std::uint32_t body;        // 1: the Satsuma is over the bay's pit (moved, or found there)
        std::uint32_t slotted;     // Satsuma parts on their slots (put there, or kBayCheck: lying there)
        std::uint32_t floor;       // parts laid on the bay's floor or its pile (no slot of their own free, or not the Satsuma's)
        std::uint32_t vehicles;    // vehicles brought to their spots
        std::uint32_t missed;      // kBayCheck: the Satsuma's parts on the island off their slots
        std::uint32_t asked;       // the request as asked (kBay*), done or not
    };

    // Workshop (v65): an entry of the Workshop menu (`\` in Skyrim, or the garage board) that MSC does.
    // MSC answers WorkshopDone at once with what it made of it; a refusal or a result also comes as a
    // FuelText line. The bring-home entries go as GarageBay, not here. The entry list itself:
    // protocol/cpp/workshop_menu.h.
    inline constexpr std::uint32_t kWorkshopCallVan = 1;
    inline constexpr std::uint32_t kWorkshopCallMoped = 2;
    inline constexpr std::uint32_t kWorkshopCallKekmet = 3;
    inline constexpr std::uint32_t kWorkshopCallGifu = 4;
    inline constexpr std::uint32_t kWorkshopCallSatsuma = 5;
    inline constexpr std::uint32_t kWorkshopFillNeeds = 6;     // MSC's needs to their good end
    inline constexpr std::uint32_t kWorkshopBuildSatsuma = 7;  // every Satsuma part fitted (assembly only)
    inline constexpr std::uint32_t kWorkshopReadySatsuma = 8;  // built, filled and tuned so it starts
    inline constexpr std::uint32_t kWorkshopRepairSatsuma = 9; // dents, bent suspension and fitted parts as Fleetari's shop does
    inline constexpr std::uint32_t kWorkshopFixTyres = 10;     // every fitted tyre and loose rim as new, a flat re-inflated
    // Workshop.action kWorkshopSpawn + kSpawn*: that car item made in front of Kumpo ("Spawn car stuff";
    // msc/src/Link/CarStuff.cs has what each makes).
    inline constexpr std::uint32_t kWorkshopSpawn = 32;
    inline constexpr std::uint32_t kSpawnMotorOil = 0;
    inline constexpr std::uint32_t kSpawnCoolant = 1;
    inline constexpr std::uint32_t kSpawnBrakeFluid = 2;
    inline constexpr std::uint32_t kSpawnTwoStroke = 3;
    inline constexpr std::uint32_t kSpawnSparkplugs = 4;
    inline constexpr std::uint32_t kSpawnAlternatorBelt = 5;
    inline constexpr std::uint32_t kSpawnLightBulbs = 6;
    inline constexpr std::uint32_t kSpawnBattery = 7;
    inline constexpr std::uint32_t kSpawnOilFilter = 8;
    inline constexpr std::uint32_t kSpawnFuses = 9;
    inline constexpr std::uint32_t kSpawnNitrous = 10;
    inline constexpr std::uint32_t kSpawnExtinguisher = 11;
    inline constexpr std::uint32_t kSpawnSpannerSet = 12;
    inline constexpr std::uint32_t kSpawnFloorJack = 13;
    inline constexpr std::uint32_t kSpawnHoist = 14;
    inline constexpr std::uint32_t kWorkshopDoneOk = 1;        // WorkshopDone.result: done, or started (the Satsuma's build)
    inline constexpr std::uint32_t kWorkshopDoneRefused = 2;   // refused (driving, the Satsuma still building, ...)

    struct Workshop
    {
        std::uint32_t generation;  // the anchor (WorldspaceChange) it is for
        std::uint32_t action;      // kWorkshop*
        std::uint32_t reserved[2];
    };

    struct WorkshopDone
    {
        std::uint32_t generation;  // as asked
        std::uint32_t action;      // as asked
        std::uint32_t result;      // kWorkshopDone*
        std::uint32_t reserved;
    };

    // ---- Models (MSC -> Skyrim) ----
    //
    // MSC sends its own meshes and textures, read from the running game, and Skyrim builds them in
    // memory. A model is one blob (layout below) cut into ModelChunk messages, so a model of any size
    // fits through the ring. Chunks of one model arrive in order, offset 0 first; a chunk that doesn't
    // continue the model being received drops it.

    inline constexpr std::uint32_t kModelChunkMax = 49152;     // ModelChunk.size limit
    inline constexpr std::uint32_t kModelSizeMax = 67108864;   // ModelChunk.totalSize limit (64 MiB)
    inline constexpr std::uint32_t kModelNameMax = 48;         // name bytes, UTF-8, zero padded
    inline constexpr std::uint32_t kModelLightMax = 32;        // ModelHeader.lightCount, one VehicleParts.lights bit each
    inline constexpr std::uint32_t kLightLow = 1;              // ModelLight.role: low beam headlight
    inline constexpr std::uint32_t kLightHigh = 2;             // high beam headlight
    inline constexpr std::uint32_t kLightTail = 3;             // tail light
    inline constexpr std::uint32_t kLightBrake = 4;            // brake light
    inline constexpr std::uint32_t kLightReverse = 5;          // reversing light
    inline constexpr std::uint32_t kLightInterior = 6;         // cabin light
    inline constexpr std::uint32_t kLightWork = 7;             // work light (the Gifu's, over its tail)
    inline constexpr std::uint32_t kLightBeacon = 8;           // rotating beacon (the Gifu's, on its roof)
    inline constexpr std::uint32_t kModelNodeNameMax = 64;     // ModelNode.name bytes, UTF-8, zero padded
    inline constexpr std::uint32_t kModelTextureRgba8 = 1;     // ModelTexture.format: width * height RGBA8 pixels follow
    inline constexpr std::uint32_t kModelTextureShared = 2;    // ModelTexture.format: no pixels, the texture id an earlier model sent
    inline constexpr std::uint32_t kModelTextureSizeMax = 2048;  // width and height limit
    inline constexpr std::uint32_t kModelMeshVertexMax = 65535;  // 16-bit indices

    // Payload: this header, then size bytes of the blob, starting at offset.
    struct ModelChunk
    {
        std::uint32_t model;      // MSC's id for the model (ItemPose.model), never 0; a resend replaces it
        std::uint32_t totalSize;  // blob bytes
        std::uint32_t offset;
        std::uint32_t size;       // <= kModelChunkMax
    };

    // The blob: this header, textureCount textures (ModelTexture, then for kModelTextureRgba8 width *
    // height RGBA8 pixels, top row first; nothing for kModelTextureShared), then materialCount ModelMaterial, then nodeCount ModelNode, then meshCount
    // meshes (ModelMesh, then vertexCount ModelVertex, then indexCount uint16 triangle indices).
    // Positions and normals are relative to the mesh's node (the model's root without one), in Skyrim
    // axes and units. Front faces wind counterclockwise seen from the front (cross(b - a, c - a)
    // points out), like CollisionChunk. UV (0, 0) is the texture's top left corner.
    struct ModelHeader
    {
        char          name[48];  // kModelNameMax
        std::uint32_t textureCount;
        std::uint32_t meshCount;
        std::uint32_t materialCount;
        std::uint32_t nodeCount;
        std::uint32_t lightCount;  // ModelLights after the nodes, <= kModelLightMax
    };

    // A texture several models share (v56: the same paint on every part of the Satsuma) goes inline
    // once per link session with its id, and the models after it name it by id (kModelTextureShared)
    // instead of carrying its pixels again. Skyrim keeps every texture it got with an id.
    struct ModelTexture
    {
        std::uint32_t width;   // <= kModelTextureSizeMax
        std::uint32_t height;  // <= kModelTextureSizeMax
        std::uint32_t format;  // kModelTexture*
        std::uint32_t id;      // MSC's id for a shared texture, never a model's; 0 = this model's own (kModelTextureRgba8 only)
    };

    // How a mesh is drawn, from MSC's material. MSC bakes its color tint (and a metal's darker
    // diffuse) into the texture, so the texture is the final diffuse color and alpha.
    inline constexpr std::uint32_t kMaterialCutout = 0x1;   // ModelMaterial.flags: alpha below alphaCutoff isn't drawn
    inline constexpr std::uint32_t kMaterialBlend = 0x2;    // ModelMaterial.flags: alpha blended (glass, overlays)
    inline constexpr std::uint32_t kMaterialUnlit = 0x4;    // ModelMaterial.flags: shows its texture as is, no lighting
    inline constexpr std::uint32_t kMaterialOverlay = 0x8;  // ModelMaterial.flags: drawn over everything (no depth test)
    struct ModelMaterial
    {
        std::uint32_t flags;        // kMaterial*
        float         alphaCutoff;  // 0..1, with kMaterialCutout
        float         specular[3];  // highlight color, 0 = none
        float         glossiness;   // 0 (broad highlight) .. 1 (sharp)
        float         emissive[3];  // glow color added to the lighting
        std::uint32_t reserved;
    };

    // A named node meshes can hang under, so Skyrim can move parts of a model on their own (the van's
    // wheels, doors and lights). A node comes after its parent.
    struct ModelNode
    {
        char          name[64];        // kModelNodeNameMax
        std::int32_t  parent;          // node index, -1 = the model's root
        float         translation[3];  // relative to the parent, at rest
        float         rotation[4];     // x, y, z, w, relative to the parent, at rest
    };

    // A real light of the vehicle (a Unity Light below it in MSC), in the vehicle's frame, Skyrim axes
    // and units. Skyrim draws one light per role from the lights of that role that are on
    // (VehicleParts.lights) and picks reach and brightness itself.
    struct ModelLight
    {
        std::uint32_t role;          // kLight*
        float         color[3];      // 0..1
        float         position[3];
        float         direction[3];  // unit vector the light shines along
    };

    struct ModelMesh
    {
        char          name[48];     // kModelNameMax: the MSC object's path below the model's root
        std::int32_t  texture;      // diffuse texture index, -1 = none
        std::uint32_t vertexCount;  // <= kModelMeshVertexMax
        std::uint32_t indexCount;   // 3 per triangle
        std::int32_t  material;     // material index, -1 = default (opaque, lit, no highlight)
        std::int32_t  node;         // node index it hangs under, -1 = the model's root
        std::uint32_t reserved;
    };

    struct ModelVertex
    {
        float position[3];
        float normal[3];
        float uv[2];
    };

#pragma pack(pop)

    static_assert(sizeof(PeerInfo) == 32);
    static_assert(offsetof(PeerInfo, heartbeat) == 8);
    static_assert(sizeof(LinkHeader) == 128);
    static_assert(offsetof(LinkHeader, creatorVersion) == 12);
    static_assert(offsetof(LinkHeader, peers) == 16);
    static_assert(offsetof(InputState, mouseX) == 8);
    static_assert(offsetof(InputState, mouseY) == 16);
    static_assert(offsetof(InputState, horizontal) == 24);
    static_assert(offsetof(InputState, vertical) == 28);
    static_assert(offsetof(InputState, keys) == 32);
    static_assert(offsetof(InputState, mouseWheel) == 96);
    static_assert(offsetof(InputState, screenWidth) == 104);
    static_assert(offsetof(InputState, cursorX) == 112);
    static_assert(offsetof(InputState, cursorY) == 116);
    static_assert(sizeof(InputState) == 120);
    static_assert(sizeof(InputSlot) == 128);
    static_assert(offsetof(InputSlot, value) == 8);
    static_assert(sizeof(PlayerState) == 104);
    static_assert(offsetof(PlayerState, position) == 8);
    static_assert(offsetof(PlayerState, velocity) == 20);
    static_assert(offsetof(PlayerState, heading) == 32);
    static_assert(offsetof(PlayerState, pitch) == 36);
    static_assert(offsetof(PlayerState, stance) == 40);
    static_assert(offsetof(PlayerState, throwCharge) == 41);
    static_assert(offsetof(PlayerState, generation) == 44);
    static_assert(offsetof(PlayerState, eye) == 48);
    static_assert(offsetof(PlayerState, roll) == 60);
    static_assert(offsetof(PlayerState, fov) == 64);
    static_assert(offsetof(PlayerState, needs) == 68);
    static_assert(offsetof(PlayerState, viewHeading) == 96);
    static_assert(offsetof(PlayerState, viewPitch) == 100);
    static_assert(sizeof(PlayerSlot) == 128);
    static_assert(offsetof(PlayerSlot, value) == 8);
    static_assert(sizeof(VehicleState) == 92);
    static_assert(offsetof(VehicleState, generation) == 12);
    static_assert(offsetof(VehicleState, position) == 16);
    static_assert(offsetof(VehicleState, rotation) == 28);
    static_assert(offsetof(VehicleState, velocity) == 44);
    static_assert(offsetof(VehicleState, steer) == 56);
    static_assert(offsetof(VehicleState, wheelSpin) == 60);
    static_assert(offsetof(VehicleState, seat) == 76);
    static_assert(sizeof(VehicleSlot) == 128);
    static_assert(offsetof(VehicleSlot, value) == 8);
    static_assert(sizeof(VehiclePart) == 32);
    static_assert(offsetof(VehiclePart, translation) == 16);
    static_assert(offsetof(VehiclePart, flags) == 28);
    static_assert(sizeof(VehicleParts) == 8224);
    static_assert(offsetof(VehicleParts, count) == 12);
    static_assert(offsetof(VehicleParts, model) == 16);
    static_assert(offsetof(VehicleParts, lights) == 20);
    static_assert(offsetof(VehicleParts, parts) == 32);
    static_assert(sizeof(VehiclePartsSlot) == 8256);
    static_assert(offsetof(VehiclePartsSlot, value) == 8);
    static_assert(sizeof(AttachedPart) == 44);
    static_assert(offsetof(AttachedPart, model) == 4);
    static_assert(offsetof(AttachedPart, flags) == 8);
    static_assert(offsetof(AttachedPart, rotation) == 12);
    static_assert(offsetof(AttachedPart, translation) == 28);
    static_assert(offsetof(AttachedPart, parent) == 40);
    static_assert(sizeof(PartSet) == 45088);
    static_assert(offsetof(PartSet, count) == 12);
    static_assert(offsetof(PartSet, flags) == 16);
    static_assert(offsetof(PartSet, parts) == 32);
    static_assert(sizeof(PartSetSlot) == 45120);
    static_assert(offsetof(PartSetSlot, value) == 8);
    static_assert(sizeof(ItemPose) == 40);
    static_assert(offsetof(ItemPose, flags) == 8);
    static_assert(offsetof(ItemPose, position) == 12);
    static_assert(offsetof(ItemPose, rotation) == 24);
    static_assert(sizeof(ItemState) == 10256);
    static_assert(offsetof(ItemState, count) == 8);
    static_assert(offsetof(ItemState, items) == 16);
    static_assert(sizeof(ItemSlot) == 10304);
    static_assert(offsetof(ItemSlot, value) == 8);
    static_assert(sizeof(HandLayer) == 32);
    static_assert(offsetof(HandLayer, texture) == 8);
    static_assert(offsetof(HandLayer, width) == 16);
    static_assert(offsetof(HandLayer, format) == 24);
    static_assert(offsetof(HandLayer, costMicros) == 28);
    static_assert(sizeof(HandLayerSlot) == 64);
    static_assert(offsetof(HandLayerSlot, value) == 8);
    static_assert(sizeof(ActorPose) == 48);
    static_assert(offsetof(ActorPose, position) == 4);
    static_assert(offsetof(ActorPose, heading) == 16);
    static_assert(offsetof(ActorPose, velocity) == 20);
    static_assert(offsetof(ActorPose, radius) == 32);
    static_assert(offsetof(ActorPose, height) == 36);
    static_assert(offsetof(ActorPose, mass) == 40);
    static_assert(sizeof(ActorList) == 1552);
    static_assert(offsetof(ActorList, count) == 8);
    static_assert(offsetof(ActorList, actors) == 16);
    static_assert(sizeof(ActorSlot) == 1600);
    static_assert(offsetof(ActorSlot, value) == 8);
    static_assert(sizeof(ParticlePose) == 32);
    static_assert(offsetof(ParticlePose, position) == 4);
    static_assert(offsetof(ParticlePose, size) == 16);
    static_assert(offsetof(ParticlePose, rotation) == 20);
    static_assert(offsetof(ParticlePose, color) == 24);
    static_assert(offsetof(ParticlePose, sheet) == 28);
    static_assert(sizeof(ParticleState) == 16400);
    static_assert(offsetof(ParticleState, count) == 8);
    static_assert(offsetof(ParticleState, particles) == 16);
    static_assert(sizeof(ParticleSlot) == 16448);
    static_assert(offsetof(ParticleSlot, value) == 8);
    static_assert(sizeof(RingHeader) == 64);
    static_assert(offsetof(RingHeader, head) == 8);
    static_assert(offsetof(RingHeader, tail) == 32);
    static_assert(sizeof(MessageHeader) == 8);
    static_assert(offsetof(MessageHeader, size) == 4);
    static_assert(sizeof(CollisionChunkHeader) == 40);
    static_assert(offsetof(CollisionChunkHeader, origin) == 16);
    static_assert(offsetof(CollisionChunkHeader, vertexCount) == 28);
    static_assert(offsetof(CollisionChunkHeader, indexCount) == 32);
    static_assert(offsetof(CollisionChunkHeader, roadCount) == 36);
    static_assert(sizeof(WorldspaceChange) == 48);
    static_assert(offsetof(WorldspaceChange, flags) == 12);
    static_assert(offsetof(WorldspaceChange, spawn) == 16);
    static_assert(offsetof(WorldspaceChange, spawnHeading) == 28);
    static_assert(offsetof(WorldspaceChange, vehicleSpot) == 32);
    static_assert(offsetof(WorldspaceChange, vehicleHeading) == 44);
    static_assert(sizeof(LookAtText) == 8);
    static_assert(sizeof(FuelPump) == 16);
    static_assert(offsetof(FuelPump, heading) == 12);
    static_assert(sizeof(FuelStations) == 136);
    static_assert(offsetof(FuelStations, pumps) == 8);
    static_assert(sizeof(PlayerDamage) == 8);
    static_assert(offsetof(PlayerDamage, severity) == 4);
    static_assert(sizeof(PlayerDeath) == 8);
    static_assert(sizeof(MscSnapshot) == 16);
    static_assert(offsetof(MscSnapshot, length) == 8);
    static_assert(sizeof(PunchEvent) == 16);
    static_assert(offsetof(PunchEvent, direction) == 4);
    static_assert(sizeof(ThrownPath) == 32);
    static_assert(offsetof(ThrownPath, speed) == 4);
    static_assert(offsetof(ThrownPath, from) == 8);
    static_assert(offsetof(ThrownPath, to) == 20);
    static_assert(sizeof(HornEvent) == 16);
    static_assert(offsetof(HornEvent, speed) == 12);
    static_assert(sizeof(TimePassed) == 8);
    static_assert(offsetof(TimePassed, flags) == 4);
    static_assert(sizeof(ScreenshotEvent) == 8);
    static_assert(offsetof(ScreenshotEvent, reserved) == 4);
    static_assert(sizeof(ImpactEvent) == 32);
    static_assert(offsetof(ImpactEvent, mass) == 24);
    static_assert(offsetof(ImpactEvent, speed) == 8);
    static_assert(offsetof(ImpactEvent, direction) == 12);
    static_assert(sizeof(Blackout) == 8);
    static_assert(offsetof(Blackout, reserved) == 4);
    static_assert(sizeof(IntroCue) == 8);
    static_assert(offsetof(IntroCue, reserved) == 4);
    static_assert(sizeof(PlayerShout) == 16);
    static_assert(offsetof(PlayerShout, words) == 8);
    static_assert(sizeof(MiddleFinger) == 16);
    static_assert(offsetof(MiddleFinger, reserved) == 12);
    static_assert(sizeof(PlayerHurt) == 16);
    static_assert(offsetof(PlayerHurt, health) == 8);
    static_assert(sizeof(StockSpot) == 16);
    static_assert(offsetof(StockSpot, heading) == 12);
    static_assert(sizeof(StockShelves) == 264);
    static_assert(offsetof(StockShelves, count) == 4);
    static_assert(offsetof(StockShelves, spots) == 8);
    static_assert(sizeof(Consumed) == 8);
    static_assert(sizeof(PocketChange) == 16);
    static_assert(offsetof(PocketChange, delta) == 12);
    static_assert(sizeof(PocketCounts) == 48);
    static_assert(sizeof(JunkOut) == 40);
    static_assert(offsetof(JunkOut, mass) == 8);
    static_assert(offsetof(JunkOut, boundsMin) == 16);
    static_assert(offsetof(JunkOut, boundsMax) == 28);
    static_assert(sizeof(JunkBack) == 40);
    static_assert(offsetof(JunkBack, flags) == 8);
    static_assert(offsetof(JunkBack, position) == 12);
    static_assert(offsetof(JunkBack, rotation) == 24);
    static_assert(sizeof(ConsumeEvent) == 24);
    static_assert(offsetof(ConsumeEvent, drink) == 16);
    static_assert(offsetof(ConsumeEvent, form) == 20);
    static_assert(sizeof(HeldDrink) == 56);
    static_assert(sizeof(TeimoLine) == 64);
    static_assert(sizeof(PartState) == 84);
    static_assert(offsetof(PartState, flags) == 12);
    static_assert(offsetof(PartState, generation) == 16);
    static_assert(offsetof(PartState, bolts) == 20);
    static_assert(offsetof(PartState, boltsTight) == 22);
    static_assert(offsetof(PartState, stages) == 24);
    static_assert(offsetof(PartState, tightness) == 28);
    static_assert(offsetof(PartState, tightnessFull) == 32);
    static_assert(offsetof(PartState, object) == 36);
    static_assert(offsetof(PartState, length) == 40);
    static_assert(offsetof(PartState, name) == 44);
    static_assert(sizeof(ToolState) == 52);
    static_assert(sizeof(TeimoBone) == 28);
    static_assert(sizeof(TeimoPose) == 904);
    static_assert(offsetof(ToolState, flags) == 4);
    static_assert(offsetof(ToolState, generation) == 8);
    static_assert(offsetof(ToolState, position) == 12);
    static_assert(offsetof(ToolState, point) == 24);
    static_assert(offsetof(ToolState, heading) == 36);
    static_assert(offsetof(ToolState, lift) == 40);
    static_assert(offsetof(ToolState, tightness) == 44);
    static_assert(offsetof(ToolState, tightnessFull) == 48);
    static_assert(sizeof(GarageBay) == 32);
    static_assert(offsetof(GarageBay, position) == 8);
    static_assert(offsetof(GarageBay, heading) == 20);
    static_assert(sizeof(GarageDone) == 32);
    static_assert(offsetof(GarageDone, missed) == 24);
    static_assert(sizeof(Workshop) == 16);
    static_assert(offsetof(Workshop, action) == 4);
    static_assert(sizeof(WorkshopDone) == 16);
    static_assert(offsetof(WorkshopDone, result) == 8);
    static_assert(offsetof(TeimoLine, length) == 12);
    static_assert(offsetof(TeimoLine, clip) == 16);
    static_assert(sizeof(StallGood) == 20);
    static_assert(offsetof(StallGood, heading) == 16);
    static_assert(sizeof(TeimoStall) == 368);
    static_assert(offsetof(TeimoStall, heading) == 20);
    static_assert(offsetof(TeimoStall, counter) == 24);
    static_assert(offsetof(TeimoStall, counterHalf) == 36);
    static_assert(offsetof(TeimoStall, goods) == 48);
    static_assert(sizeof(TeimoPay) == 8);
    static_assert(sizeof(TeimoShop) == 24);
    static_assert(offsetof(TeimoShop, money) == 12);
    static_assert(offsetof(TeimoShop, products) == 16);
    static_assert(offsetof(TeimoShop, seq) == 20);
    static_assert(offsetof(HeldDrink, grip) == 44);
    static_assert(offsetof(HeldDrink, bottom) == 8);
    static_assert(offsetof(HeldDrink, top) == 20);
    static_assert(offsetof(HeldDrink, side) == 32);
    static_assert(offsetof(PocketCounts, counts) == 8);
    static_assert(sizeof(ModelChunk) == 16);
    static_assert(offsetof(ModelChunk, offset) == 8);
    static_assert(sizeof(ModelHeader) == 68);
    static_assert(offsetof(ModelHeader, lightCount) == 64);
    static_assert(sizeof(ModelLight) == 40);
    static_assert(offsetof(ModelLight, position) == 16);
    static_assert(offsetof(ModelHeader, textureCount) == 48);
    static_assert(offsetof(ModelHeader, meshCount) == 52);
    static_assert(offsetof(ModelHeader, materialCount) == 56);
    static_assert(sizeof(ModelTexture) == 16);
    static_assert(offsetof(ModelTexture, format) == 8);
    static_assert(sizeof(ModelMaterial) == 40);
    static_assert(offsetof(ModelMaterial, alphaCutoff) == 4);
    static_assert(offsetof(ModelMaterial, specular) == 8);
    static_assert(offsetof(ModelMaterial, glossiness) == 20);
    static_assert(offsetof(ModelMaterial, emissive) == 24);
    static_assert(offsetof(ModelHeader, nodeCount) == 60);
    static_assert(sizeof(ModelNode) == 96);
    static_assert(offsetof(ModelNode, parent) == 64);
    static_assert(offsetof(ModelNode, translation) == 68);
    static_assert(offsetof(ModelNode, rotation) == 80);
    static_assert(sizeof(ModelMesh) == 72);
    static_assert(offsetof(ModelMesh, texture) == 48);
    static_assert(offsetof(ModelMesh, vertexCount) == 52);
    static_assert(offsetof(ModelMesh, indexCount) == 56);
    static_assert(offsetof(ModelMesh, material) == 60);
    static_assert(offsetof(ModelMesh, node) == 64);
    static_assert(sizeof(ModelVertex) == 32);
    static_assert(offsetof(ModelVertex, normal) == 12);
    static_assert(offsetof(ModelVertex, uv) == 24);
    static_assert(kModelChunkMax + sizeof(ModelChunk) + sizeof(MessageHeader) < kRingToSkyrimCapacity / 4);

    // Section layout follows from the struct sizes.
    static_assert(kOffsetInputSlot == kOffsetHeader + sizeof(LinkHeader));
    static_assert(kOffsetPlayerSlot == kOffsetInputSlot + sizeof(InputSlot));
    static_assert(kOffsetVehicleSlot == kOffsetPlayerSlot + sizeof(PlayerSlot));
    static_assert(kOffsetVehiclePartsSlot == kOffsetVehicleSlot + kVehicleCount * sizeof(VehicleSlot));
    static_assert(kOffsetPartSetSlot == kOffsetVehiclePartsSlot + kVehicleCount * sizeof(VehiclePartsSlot));
    static_assert(kOffsetItemSlot == kOffsetPartSetSlot + sizeof(PartSetSlot));
    static_assert(kOffsetHandLayerSlot == kOffsetItemSlot + sizeof(ItemSlot));
    static_assert(kOffsetActorSlot == kOffsetHandLayerSlot + sizeof(HandLayerSlot));
    static_assert(kOffsetParticleSlot == kOffsetActorSlot + sizeof(ActorSlot));
    static_assert(kOffsetRingToMsc == kOffsetParticleSlot + sizeof(ParticleSlot));
    static_assert(sizeof(ParticleState::particles) / sizeof(ParticlePose) == kParticleCapacity);
    static_assert(sizeof(ItemState::items) / sizeof(ItemPose) == kItemCapacity);
    static_assert(sizeof(ActorList::actors) / sizeof(ActorPose) == kActorCapacity);
    static_assert(sizeof(StockShelves::spots) / sizeof(StockSpot) == kStockSpotsMax);
    static_assert(kOffsetRingToSkyrim == kOffsetRingToMsc + sizeof(RingHeader) + kRingToMscCapacity);
    static_assert(kMappingSize == kOffsetRingToSkyrim + sizeof(RingHeader) + kRingToSkyrimCapacity);
    static_assert(sizeof(VehicleParts::parts) / sizeof(VehiclePart) == kVehiclePartCapacity);
    static_assert(sizeof(PartSet::parts) / sizeof(AttachedPart) == kPartSetCapacity);
    static_assert((kRingToMscCapacity & (kRingToMscCapacity - 1)) == 0);
    static_assert((kRingToSkyrimCapacity & (kRingToSkyrimCapacity - 1)) == 0);
}
