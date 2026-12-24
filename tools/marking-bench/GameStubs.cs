global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading.Tasks;

// The few names the linked mod sources mention from parts of the mod that need the game.
namespace TownRoadLane
{
    internal static class Mod
    {
        public static readonly SilentLog log = new SilentLog();

        internal sealed class SilentLog
        {
            public void Debug(object message) { }
            public void Info(object message) { }
            public void Warn(object message) { }
        }
    }
}

namespace TownRoadLane.Systems.Prefabs { }
namespace TownRoadLane.Systems.Topology { }

namespace TownRoadLane.Systems.Emission
{
    internal static class MarkingAreaEmissionSystem
    {
        public const int kStyleJunctionBoxPattern = 25;
    }
}
