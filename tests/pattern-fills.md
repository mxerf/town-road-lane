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
