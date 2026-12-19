# Town Road Lane - Reforged

**English** | [Русский](README.ru.md)

> **This mod is not my original work.** Town Road Lane was created by **mxerf**, and all credit for the mod and its design goes to them. I am only maintaining an updated fork: Reforged started from v2.5.0, brings the mod to Cities: Skylines II 1.7.0f and adds features on top.
>
> **Original mod by mxerf: https://github.com/mxerf/town-road-lane**
>
> Licensed GPL-3.0, like the original. Please report problems with Reforged here, not to mxerf.

A road-marking mod for **Cities: Skylines II**: a marking editor for intersections and roundabouts, plus automatic edge and parking lane markings for ordinary town roads.

![Roundabout with custom markings](src/TownRoadLane/Properties/Screenshots/Reforged_new_features.jpg)

## What's new in Reforged

- **Everything you know and love about the original TRL!**
- **Made for game version 1.7+.**
- **Roundabout support.** Anchor dots sit on the ring's lane lines, lines follow the ring, entries and exits bend the way the game's own lanes do, and area edges follow the ring.
- **Chevron and crosshatch fills**, drawn as real bars and clipped to the area you outline.
- **Pattern controls** on every patterned fill: thickness, spacing, angle, rotation and paint opacity.
- **Undo and redo** with `Ctrl+Z` and `Ctrl+Y`, 50 steps per junction.
- **Straight lines made easy.** A line straight across the lanes starts straight, and 0% curvature is a true straight line.
- **New panel**: purple theme, Lines and Areas side tabs, mouse-wheel value changes, and a reset button that asks first.
- **No other mods required.** The G87 asset packs the original used are no longer needed or used.

![Reforged next to vanilla](src/TownRoadLane/Properties/Screenshots/Reforged_roundabout_compare.jpg)

![The new panel](src/TownRoadLane/Properties/Screenshots/Reforged_new_ui.jpg)

![Area pattern controls](src/TownRoadLane/Properties/Screenshots/Reforged_area_controls.jpg)

## Switching from the original Town Road Lane

- **Disable or unsubscribe from the original first.** Both mods use the same internal name, so they cannot run together.
- **Your markings should carry over.** Reforged keeps the original's internal name and reads its save data, so cities saved with the original load with their lines and fills. Back up your save before switching.
- **The switch is one-way.** A city saved with Reforged may lose area fills if you go back to the original.
- **Lines drawn with a G87 style stay in place** and are drawn with the game's standard line of the same colour.

## Features

### Marking editor
Click any intersection or roundabout and draw your own markings:

- **Lines** between anchor dots: solid, dashed (short / normal / long), double solid, and a yellow set (solid / dashed / double / solid + dashed), with adjustable curvature and per-segment visibility.
- **Anchor dots where you need them**: on every lane boundary, on the carriageway edge (including past parking lanes), and in a second "setback" row 8 m before the junction.
- **Area fills** over any polygon you outline: junction box, white or yellow hatching, crosshatch, white or yellow chevrons, green bike lane, red bus lane, concrete, grass, sand, pavement, tiles, asphalt patch.
- **Hide vanilla markings** per intersection to start from a clean slate.
- **Pin favourite styles**: star any entry in a style dropdown to keep it at the top of every list.
- In-game panel in English and Russian. Hotkeys: `Ctrl+M` toggle tool, `Y` cycle line style, `A` area mode, `U` cycle area fill, `Ctrl+Z` undo, `Ctrl+Y` redo.

### Automatic markings
Ordinary city roads with 3 m lanes get proper edge lane markings, the same way highways do, so parking, sidewalks and stops react correctly. Parking lane markings are included. In North American-theme cities, one-way and divided roads (highways included) also get the US-style yellow line along the left, median-side edge. This is optional and on by default; European themes are unaffected.

## Known limitations

- **The mod is purely visual.** Markings never affect how vehicles drive. To change real lane behaviour use [Traffic](https://github.com/krzychu124/Traffic): set up lane connections there first, then draw your markings to match.
- **Everything snaps to anchor dots, by design.** The dots sit on real road geometry, which is why markings land exactly on the lanes in a few clicks. There is no freehand placement.
- **Road wear draws over fills.** Tyre wear and dirt on the road surface show on top of area fills.
- **Opacity applies to patterned fills only**, not to lines or to solid fills such as concrete and grass. It moves in 20% steps.
- **Nearly-tangent line contacts** (well under about 8°) are treated as a graze, so no anchor dot appears there.
- **Stretched junction connections** (highway ramps and merges where the junction boundary is not square to the road) can misplace the anchor dots. Normalising the junction with the Node Controller mod fixes it.
- **Area fill edges** curve along a line only when that line was drawn with this mod.
- **Move It:** after moving or reshaping a road, lines adapt to the new geometry, but area fills may not. Delete and redraw them.

## How it works

- **The mod replaces the game's lane-marking generator.** The vanilla `SecondaryLaneSystem`, which paints lane lines and parking markings along roads, is switched off, and a copy of it runs in its place with the mod's additions. Traffic is unaffected: vehicles drive on the game's primary lanes, which the mod does not touch.
- **Compatibility.** A mod that patches or replaces the same vanilla system conflicts with this one.
- **Patterned fills are geometry, not textures.** Each bar of a stripe, crosshatch or chevron fill is its own small painted surface, clipped to the outline, which is what makes thickness, spacing, angle and rotation adjustable.
- **Log.** `Logs/TownRoadLane.Mod.log`; attach it to bug reports. For a step-by-step log, add `"VerboseLogging": true` to `TownRoadLane.coc` and restart the game.
- **Development.** AI tools (Claude) were used to develop this fork. Each release is built from this repository and tested in game.

## Building

Requires the official CS2 modding toolchain (`CSII_TOOLPATH`, set up by the game's mod project wizard) and Node.js for the UI bundle.

```powershell
cd src/TownRoadLaneUI
npm install
cd ../..
dotnet build src/TownRoadLane/TownRoadLane.csproj -c Release
```

The build compiles the C# systems, bundles the React UI with webpack, and deploys everything to the local `Mods/TownRoadLane` folder. Close the game first: the build cannot replace files the game has open. Machine-specific paths go in `LocalPaths.props`; see `LocalPaths.props.example`.

## Project layout

- `src/TownRoadLane/`: the C# mod.
  - `Components/`: saved marking data (lines, segments, areas, per-node overrides).
  - `Geometry/`: curve building, roundabout rings, fill patterns, polygon splitting.
  - `Systems/Topology/`: how lines split at crossings and how area outlines are resolved.
  - `Systems/Emission/`: turns marking data into game lanes and area fills, including the replacement lane generator.
  - `Systems/Prefabs/`: marking and surface prefabs, including the mod's own paint and concrete textures.
  - `Systems/Tool/`, `Systems/UI/`: the in-game tool, its overlay, undo history and the panel bindings.
- `src/TownRoadLaneUI/`: the React (cohtml) UI: tool panel, toolbar button, localization.

## Credits

- **mxerf**: author of the original [Town Road Lane](https://github.com/mxerf/town-road-lane), on which this fork is built.
- **TrafficToolEssentials** (ZessonsDE): the UI build pipeline and several cohtml UI patterns are modelled on it, as in the original.
- **G87**: the original mod built its styles on G87's asset packs. Reforged no longer uses them.

## License

[GPL-3.0](LICENSE), the same as the original. Changes made in this fork are listed in the commit history.
