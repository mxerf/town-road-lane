using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TownRoadLane.Components
{
    /// <summary>How much the automatic marking draws. Saved as an int: keep the values.</summary>
    public enum AutoMarkingLevel
    {
        // Lines no traffic crosses, and dashed lines between lanes that turn together.
        Simple = 1,
        // Also one dashed line along the inside of every turn that crosses other traffic.
        Guided = 2,
        // Every lane border. Where traffic crosses it, the inside of a turn and the lines
        // between lanes turning together are dashed, and so is the edge of a main road where
        // others have to give way to it; any other line has a gap.
        Detailed = 3,
        // Detailed, with striped fills where the lines enclose a place nobody drives over.
        Islands = 4,
    }

    /// <summary>
    /// Automatic marking of a node: what was asked for and which lanes it was drawn for. What it
    /// drew are ordinary lines and areas, listed in <see cref="AutoMarkingLine"/> and
    /// <see cref="AutoMarkingArea"/>; everything else on the node belongs to the user.
    ///
    /// These are components of their own rather than fields of the lines, so that saves stay
    /// readable for mod versions without automatic marking.
    /// </summary>
    public struct AutoMarking : IComponentData, ISerializable
    {
        public AutoMarkingLevel level;
        // Reserved for the choice of line styles; 0 is the only one so far.
        public int look;
        // Redraw when the lanes of the node change.
        public bool keepUpdated;
        // The user changed something the marking drew. It is then left alone until asked for again.
        public bool edited;
        // Fingerprint of the dots and lanes the marking was drawn for.
        public int lanesHash;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((int)level);
            writer.Write(look);
            writer.Write(keepUpdated);
            writer.Write(edited);
            writer.Write(lanesHash);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out int savedLevel);
            level = (AutoMarkingLevel)savedLevel;
            reader.Read(out look);
            reader.Read(out keepUpdated);
            reader.Read(out edited);
            reader.Read(out lanesHash);
        }
    }

    /// <summary>A line drawn by the automatic marking, by its two dots (see
    /// <see cref="MarkingLine"/>). The line itself may be gone.</summary>
    [InternalBufferCapacity(0)]
    public struct AutoMarkingLine : IBufferElementData, ISerializable
    {
        public Entity sourceEdge;
        public int sourceGapIndex;
        public Entity targetEdge;
        public int targetGapIndex;

        private const int kVersion = 1;

        public AutoMarkingLine(MarkingLine line)
        {
            sourceEdge = line.sourceEdge;
            sourceGapIndex = line.sourceGapIndex;
            targetEdge = line.targetEdge;
            targetGapIndex = line.targetGapIndex;
        }

        public bool Matches(MarkingLine line)
            => line.sourceEdge == sourceEdge && line.sourceGapIndex == sourceGapIndex
            && line.targetEdge == targetEdge && line.targetGapIndex == targetGapIndex;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(sourceEdge);
            writer.Write(sourceGapIndex);
            writer.Write(targetEdge);
            writer.Write(targetGapIndex);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out sourceEdge);
            reader.Read(out sourceGapIndex);
            reader.Read(out targetEdge);
            reader.Read(out targetGapIndex);
        }
    }

    /// <summary>A fill drawn by the automatic marking, by a fingerprint of the positions its
    /// corners were placed at. Later edits do not change those.</summary>
    [InternalBufferCapacity(0)]
    public struct AutoMarkingArea : IBufferElementData, ISerializable
    {
        public int cornersHash;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(cornersHash);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out cornersHash);
        }
    }
}
