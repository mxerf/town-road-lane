using Unity.Mathematics;

namespace TownRoadLane.Geometry
{
    /// <summary>
    /// Layout of <see cref="Components.MarkingStyle.DashedShort"/>: short pieces of a solid line.
    /// The game fits a whole number of dashes of its dashed meshes into each piece of a line, so
    /// on a few metres they come out stretched, and it has no mesh with dashes this short.
    /// </summary>
    public static class ShortDashes
    {
        private const float kDashM = 1f;
        private const float kGapM = 0.8f;

        /// <summary>Number of dashes on a segment of this length, at least one.</summary>
        public static int Count(float lengthM, int max)
            => math.clamp((int)math.round((lengthM - kGapM) / (kDashM + kGapM)), 1, max);

        /// <summary>Part of the segment, 0..1, that dash <paramref name="index"/> covers. The
        /// pattern starts and ends with a gap, which sets it apart from a solid neighbour, and is
        /// scaled to the segment, so dash and gap keep their proportion.</summary>
        public static float2 Range(int index, int count)
        {
            float total = count * kDashM + (count + 1) * kGapM;
            float start = kGapM + index * (kDashM + kGapM);
            return new float2(start, start + kDashM) / total;
        }
    }
}
