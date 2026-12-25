using UnityEngine;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>Colours of the lane viewer, handed out in order: the first incoming lane of a
    /// junction takes the first colour, the next lane the next one.</summary>
    internal static class LaneViewerPalette
    {
        // The first 16 are hand-picked, one per hue family and ordered so neighbours contrast: a
        // junction of two 8-lane roads has 16 incoming lanes. The rest are for very large custom
        // roads: hues step by the golden angle with lightness and saturation cycling, so
        // neighbours in the list differ strongly while colours far apart can be similar.
        private static readonly uint[] kRgb =
        {
            0xE6194B, 0x42D4F4, 0xFFE119, 0xA63EDC, 0x3CB44B, 0xFABED4, 0xF58231, 0x4363D8, 0xBFEF45, 0xF032E6,
            0x46B5A8, 0xFFFAC8, 0xC2853A, 0xDCBEFF, 0xAAFFC3, 0xFFB27A, 0xF75D45, 0x89F0B5, 0xBD14FF, 0xF7F862,
            0x53BCEA, 0xFF7AB0, 0x37F61E, 0x846EED, 0xFF983D, 0x80FADC, 0xC7FF5C, 0x4586F7, 0xF08991, 0x14FF48,
            0xAF62F8, 0xEACC53, 0x7AF3FF, 0xF61EA2, 0x97ED6E, 0x3D43FF, 0xFAA080, 0x2EE593, 0xE65CFF, 0xDFF745,
            0x89C4F0, 0xFF1456, 0x62F864, 0x8053EA, 0xFFC97A, 0x1EF6DD, 0xED6ED6, 0xA4FF3D, 0x809DFA, 0xE5382E,
            0x5CFF94, 0xB745F7, 0xF0E989, 0x14CBFF, 0xF862AB, 0x70EA53, 0x877AFF, 0xF6721E, 0x6EEDC4, 0xFA3DFF,
            0xD9FA80, 0x2E7FE5, 0xFF5C75, 0x45F75E, 0xB689F0, 0xFFBE14, 0x62F6F8, 0xEA53BB, 0xB0FF7A, 0x1E35F6,
            0xED856E, 0x3DFF99, 0xDD80FA, 0xDBE52E, 0x5CC6FF, 0xF74585, 0x90F089, 0x4914FF, 0xF8B062, 0x53EACD,
            0xFF7AF2, 0xA1F61E, 0x6E96ED, 0xFF3D42, 0x80FAA0, 0x952EE5, 0xFFE75C, 0xF089C3, 0x55FF14, 0x6562F8,
            0xEA8153, 0x7AFFCA, 0xDF1EF6, 0xD5ED6E, 0x3DA2FF, 0x2EE539, 0x955CFF, 0xF7B845, 0x89F0EA, 0xFF14C9,
        };

        // The listed colours are vivid, to be told apart in a list. On the road they are drawn
        // at half that saturation: each channel is pulled halfway towards the colour's own grey.
        private const float kSaturation = 0.5f;

        public static int Count => kRgb.Length;

        /// <summary>Colour <paramref name="index"/> (wrapping past the end) at the given alpha.</summary>
        public static Color Get(int index, float alpha)
        {
            uint rgb = kRgb[((index % kRgb.Length) + kRgb.Length) % kRgb.Length];
            float r = ((rgb >> 16) & 0xFF) / 255f, g = ((rgb >> 8) & 0xFF) / 255f, b = (rgb & 0xFF) / 255f;
            float grey = 0.299f * r + 0.587f * g + 0.114f * b;
            return new Color(
                grey + (r - grey) * kSaturation,
                grey + (g - grey) * kSaturation,
                grey + (b - grey) * kSaturation,
                alpha);
        }
    }
}
