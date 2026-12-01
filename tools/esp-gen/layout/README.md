# Garage site layout

`garage.json` places every reference `PerkeleRim.esp` puts at the garage site west of Whiterun: the
buildings, the floor, the shelves, the lights and the markers the SKSE plugin uses. `tools/esp-gen` reads it
(`scripts/build-esp.ps1` passes `--layout`). It holds references only, no assets: each one names a base
object from `Skyrim.esm` or `PerkeleRim.esp` by its form id.

The file was first written by esp-gen from its own computed layout (`scripts/build-esp.ps1 -WriteLayout`,
which runs `--write-layout` and then builds from what it wrote). From then on the file is the source.
Edit it by hand and check the result with `scripts/layout-preview.ps1` (pictures from fixed cameras), or arrange the
pieces in the Creation Kit and export them back (`scripts/layout.ps1`; docs/DEV_SETUP.md, "Changing the garage layout").

```json
{
  "version": 1,
  "disable": [
    {"master": "Skyrim.esm", "ref": "0x0E4346", "label": "RockL03, the boulder in front of the Satsuma bay"}
  ],
  "pieces": [
    {"name": "PerkeleRimGarageVanMarker", "base": "Skyrim.esm:0x000034", "label": "XMarkerHeading", "id": "0x801", "persistent": true, "pos": [15170, -14516, -4721], "rot": [0, 0, 301.7]},
    {"name": "PerkeleRimGarageCaveLamp0201", "base": "Skyrim.esm:0x0A1B2C", "label": "CaveLamp02", "pos": [14800.5, -14010, -4376], "rot": [0, 0, 301.7], "scale": 1.2}
  ]
}
```

- `disable`: the master's own references to turn off (the reference gets the Initially Disabled flag
  in `PerkeleRim.esp`). `ref` is the reference's form id in that master.
- `name`: a stable, unique name. It becomes the reference's Editor ID, so an exporter can match a
  reference in the Creation Kit back to its piece.
- `base`: the base object, `master:formid`. `label`: its Editor ID, for reading only.
- `id`: only on the references the SKSE plugin looks up by form id. They keep that id, so saves made
  with older versions still find them:
  - `0x800`: the spawn marker after the Helgen skip;
  - `0x801`: the van's spot on its pit;
  - `0x80B`: the wake-up marker by the bed;
  - `0xD00`: the Satsuma bay marker;
  - `0xD01`: the garage board.
  Every other piece takes the next free id in `0x800`..`0x8FF`, then `0xC00`..`0xCFF`, then `0xD00`..`0xDF8`.
- `persistent`: a persistent reference (the markers). It goes in the worldspace's persistent cell, the
  rest in the exterior cell under them.
- `list`: `PerkeleRimShelfSpots`, for the spots MSC stocks with store items. The list keeps their
  order in this file.
- `pos`: Skyrim world units. `rot`: degrees about X, Y and Z, as the Creation Kit's reference window
  shows them (Z is the heading, clockwise from north).
- `scale`: optional, 1 when left out.
- `radius`: optional, a light's radius.
- `fade`: optional, added to a light's fade (its brightness; negative dims it), as the Creation Kit's
  light reference data has it.

esp-gen checks that every reference the plugin looks up is there, and that a `CommonShelf01` stands where
`msc/src/Link/SatsumaBay.cs` expects each shelf of the Satsuma's slot map (measured from the bay marker
`0xD00`). If you move a shelf or the bay marker, change the slot map with it.
