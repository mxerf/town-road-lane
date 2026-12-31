using System;

namespace TownRoadLane.Systems.UI
{
    // Binding payloads. GenericUIWriter serializes field names verbatim, so they are camelCase
    // and must match the interfaces in useToolState.ts and usePinnedStyles.ts.

    /// <summary>Pinned style ids for the UI dropdowns.</summary>
    public class PinnedStylesVM
    {
        public int[] lineStyles = Array.Empty<int>();
        public int[] areaStyles = Array.Empty<int>();
    }

    /// <summary>Everything the panel renders except the camera-dependent popover anchors
    /// (those travel as <see cref="SegmentPointVM"/>).</summary>
    public class PanelStateVM
    {
        public bool isActive;
        public int toolState;
        public int areaVertexCount;
        public int currentAreaStyle;
        public int selectedNodeIndex = -1;
        public int currentStyle;
        public bool vanillaHidden;
        public int lastClickedLine = -1;
        public int lastClickedTick;
        public int hoveredLineInGame = -1;
        public int hoveredAreaInGame = -1;
        // Whether the Undo / Redo triggers would do anything right now.
        public bool canUndo;
        public bool canRedo;
        // Roundabouts cannot be marked automatically.
        public bool autoSupported;
        // Automatic marking of the node: AutoMarkingLevel or 0 for none, whether the user has
        // changed it since, and whether it follows the lanes here and in the mod settings.
        public int autoLevel;
        public bool autoEdited;
        public bool autoUpdates;
        public bool autoUpdatesAllowed;
        public LineVM[] lines = Array.Empty<LineVM>();
        public AreaVM[] areas = Array.Empty<AreaVM>();
    }

    public class LineVM
    {
        public int lineIndex;
        public int style;
        public int curv;
        public SegmentVM[] segments = Array.Empty<SegmentVM>();
    }

    public class SegmentVM
    {
        public int lineIndex;
        public int segmentIndex; // dense per-line counter, stable within one topology pass
        public float tStart;
        public float tEnd;
        public bool visible;
        public int style;
        public float lengthM;
    }

    public class AreaVM
    {
        public int areaIndex;
        public int styleId;
        public bool visible;
        public int vertexCount;
        // Pattern in effect (style default or the area's own values): kind is FillPatternKind
        // (0 = plain fill, no settings), lengths in centimetres, angle in degrees.
        public int patternKind;
        public int thicknessCm;
        public int spacingCm;
        public int angleDeg;
        public int maxAngleDeg;
        public int opacityPct;
        public int rotationDeg;
        public bool patternCustom;
        public int pieceCount;
        public int visiblePieces;
    }

    /// <summary>Screen anchor of one in-world popover (CSS px, origin top-left). Segment
    /// anchors carry (lineIndex, segmentIndex); area anchors carry areaIndex with the segment
    /// fields at -1. A popover without an anchor is hidden.</summary>
    public class SegmentPointVM
    {
        public int lineIndex;
        public int segmentIndex;
        public int areaIndex = -1;
        // The junction itself: the anchor of the automatic marking button. All indices are -1.
        public bool isNode;
        public float x;
        public float y;
        // Camera-distance popover scale in [0.65, 1], see PopoverScale; for the junction it grows
        // with distance instead, see NodeButtonScale.
        public float scale = 1f;
    }
}
