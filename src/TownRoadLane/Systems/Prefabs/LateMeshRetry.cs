using System.Collections.Generic;
using Game;
using Game.SceneFlow;
using Unity.Entities;

namespace TownRoadLane.Systems.Prefabs
{
    /// <summary>
    /// Lets a line clone system pick up meshes that arrive after its first run.
    ///
    /// Since game 1.7, ExtraAssetsImporter 1.8 imports the G87 asset packs several seconds after
    /// the first prefab update, so the clones are built while the G87 line meshes do not exist yet
    /// and keep the vanilla source mesh. The clones still have to be created on that first run:
    /// saves reference them by name. What may be redone is the mesh swap, and only while no save
    /// has been loaded in this process: in the main menu there are no sublanes in the world, so
    /// the UpdatePrefab that follows cannot leave stale PrefabRefs behind (the native crash
    /// described in <see cref="EdgeLineCloneSystem"/>). Once a game or the editor starts loading,
    /// the retry closes for good.
    /// </summary>
    internal sealed class LateMeshRetry
    {
        private int _lastMeshCount = -1;

        /// <summary>True once a save or the editor has started loading; no retry after that.</summary>
        public bool Closed { get; private set; }

        /// <summary>True when the caller should run its clone pass again: still in the main menu
        /// before any load, and at least one of <paramref name="missing"/> has appeared since the
        /// last check. Cheap when the mesh prefab count has not changed.</summary>
        public bool ShouldRetry(Game.Prefabs.PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, ICollection<string> missing)
        {
            if (Closed) return false;
            var gm = GameManager.instance;
            if (gm == null) return false;
            if ((gm.gameMode & GameMode.GameOrEditor) != 0 || gm.state == GameManager.State.Loading)
            {
                Closed = true;
                return false;
            }
            if (missing.Count == 0) return false;

            int count = meshPrefabQuery.CalculateEntityCount();
            if (count == _lastMeshCount) return false;
            _lastMeshCount = count;
            return LaneCloning.ResolveMeshes(prefabSystem, meshPrefabQuery, missing).Count > 0;
        }
    }
}
