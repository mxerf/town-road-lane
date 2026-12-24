# Marking bench

Draws the automatic junction marking without the game, to work on its rules: change
`src/TownRoadLane/Systems/Auto/AutoMarkingRules*.cs`, run the bench, look at the page. A run takes
a few seconds. It compiles the mod's own rules, curves, islands and stripes, so what it shows is
what the mod draws for these lanes.

    ./run.sh                 # working tree against HEAD
    ./run.sh -b 02ed9fc      # against another revision that has AutoMarkingRules.cs
    ./run.sh widening        # only junctions with this in the name

It needs Docker and the game's assemblies in `_managed/Managed` (a copy of
`Cities2_Data/Managed`; another folder with `-m`). The result is `out/index.html`: every junction
at all four levels, before and after where the rules changed the drawing, with red circles where a
check found something. The console lists what got better or worse by the checks.

## Junctions

- `scenarios.txt`: made-up junctions, one per line; the format is described in the file.
- `nodes/*.json`: junctions exported from the game. Build the mod with
  `dotnet build -c Release -p:ExportNodes=true` and load a city; every kind of junction in it is
  saved to `ModsData/TownRoadLane/nodes` in the game's data folder. Copy the interesting ones here.

For made-up junctions `LaneConnector.cs` joins the lanes by the rules of the game's `LaneSystem`,
and the shape of the lanes comes from the game's own code. Not modelled: roundabouts, bicycles,
trams, forbidden turns, highway rules, slopes. How far a road ends from the middle of a crossing
is an estimate (`RoadNode.cs`), and roads always end square.

## Checks

- **solid line in traffic**: cars drive across a solid line.
- **fill in traffic**: cars drive over an island.
- **fill crosses itself**, **stripe not triangulated**: the mod cannot fill it completely.
- **edge without a line** (Detailed and Islands): driven ground ends and nothing marks it. Some of
  this is intended, such as the gaps where equal roads cross.
- **no room for lines**: more than 64 lines on a node.

They catch mistakes, not ugliness: look at the page too.
