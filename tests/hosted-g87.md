# G87 line meshes on the first launch

Use Cities: Skylines II 1.7 with ExtraAssetsImporter 1.8 and the G87 road
marking and curb packs. Restart the game after each settings change. Keep
`Logs/TownRoadLane.Mod.log` open from startup.

## Late import in the main menu

1. Enable city edge lines, the US yellow left line and parallel parking.
   Select **White dashed (G87)** for the edge, **Blue solid (G87)** for
   parking and **Yellow terminal line (G87)** for the end ticks.
2. Restart to the main menu. Wait there until the requested meshes arrive.
   If they arrive late, expect one `LateMeshRetry: waiting` info message
   listing unique names. Each name should occur in one `late meshes appeared`
   batch. There should be no initial missing-mesh warnings. If all meshes
   were present on the first pass, there is no retry to log.
3. With all the selected meshes late and all four city host lanes present,
   check the cumulative counts below. The importer can combine batches.
   Counts are for both themes together. Tool clones can share the same mesh
   and add to the clone count without adding host entries.

   | Mesh | Expected automatic lines | Old host entries removed after the fallback was indexed |
   | --- | --- | ---: |
   | White dashed | EU and NA curb | 16 |
   | Yellow solid | NA median | 8 plus the inherited highway entries |
   | Blue solid | EU and NA parallel parking | 10 |
   | Yellow terminal | EU and NA end ticks | 2 |

4. Load an NA city with a divided or one-way road, a highway and parallel
   parking. Expect a dashed white curb and one solid yellow median line.
   Check the highway median too. Parking should have a blue longitudinal
   line and one yellow tick at each end. Check for double lines at merges.
5. Hover the bulldozer, upgrade a segment, rebuild the parking block,
   then save and reload. Check for missing or duplicate markings, unknown
   prefab IDs, secondary lane errors and crashes. Return to the menu and
   load an EU city. There should be no new refresh and no US median line.

## Fallback and disabled features

- With a missing pack or a quick launcher **Continue**, expect one final
  warning listing only unresolved names if any are still pending at load.
  The affected clones retain their fallback meshes. Returning to the main
  menu must never restart the retry.
- Restart with **Blue solid (G87)** for both parking settings. A late blue
  mesh should refresh all four parking clones once. Both end ticks and
  longitudinal lines should be blue.
- Restart with end ticks set to **None** and the US yellow option off.
  Check that parking lines remain and the end ticks and US median disappear.
  Disable automatic edges and parking, restart and verify that tool-drawn
  G87 lines still work on their own.
