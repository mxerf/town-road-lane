# Pattern fill regression checks

## Thin bars far from the map origin

Check both overloads of `PolygonUtils.SignedAreaXZ` with the same vertices
in a `List<float3>` and a `NativeArray<float3>`. Use Y = 0 throughout.

| XZ vertices in order | Expected signed area in m² |
| --- | ---: |
| (0, 0), (0.3, 0), (0.3, 2), (0, 2) | ≈ 0.6 |
| (5000, 5000), (5000.3, 5000), (5000.3, 5002), (5000, 5002) | 0.599609375 |
| Same distant rectangle in reverse order | −0.599609375 |
| Empty ring or three collinear points | 0 |

The second rectangle is slightly narrower because the input coordinates
are floats. Its area must pass the 0.005 m² bar filter in either direction.

## Pattern edits in the panel

1. Draw an adjustable white stripe fill (26). Change only the angle to 60°.
   Switch to sparse stripes (27). Expect 60 cm thickness, 120 cm spacing
   and the same 60° angle.
2. On a fresh fill, increase spacing twice within one second, then change
   thickness. One undo restores thickness. A second undo restores spacing.
3. Change all five fields. Reset the pattern and press Ctrl+Z once.
   All five edits should return together. Ctrl+Y should reset all five.
4. Undo the reset again. Switch to G87 stripes (2). The controls should disappear.
   Replay each pattern command against this area in the UI debugger.
   Undo once. Expect the original style with all five overrides intact.

## Angle limits

1. Set stripes (26) to 90°. Switch to chevrons (23). The field and the
   rendered V should both use 80°. Switch back to 26 and expect 90°.
2. On yellow chevrons (24), type 90 and press Enter. Expect 80°.
   Press + or scroll up on the armed angle field. It should stay at 80°.
3. On an adjustable junction box (25), verify that 90° is still accepted.
