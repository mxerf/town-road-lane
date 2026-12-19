using System;
using System.Collections.Generic;
using Colossal.Core;
using Colossal.Logging;
using Game;
using Game.Prefabs;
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
    /// saves reference them by name. What may be redone is the mesh swap, and only in the main
    /// menu before any save has loaded: there are no sublanes in the world then, so the
    /// UpdatePrefab that follows cannot leave stale PrefabRefs behind (the native crash described
    /// in <see cref="EdgeLineCloneSystem"/>).
    ///
    /// The check runs from <see cref="MainThreadDispatcher"/> every frame, because the clone
    /// systems' own update phase does not tick in the main menu. It waits while the game boots
    /// (State.Loading before the menu) and stops for good once a game or the editor starts, or a
    /// load begins after the menu has been seen.
    /// </summary>
    internal sealed class LateMeshRetry
    {
        private static readonly ILog log = Mod.log;

        private readonly PrefabSystem _prefabSystem;
        private readonly EntityQuery _meshPrefabQuery;
        private readonly ICollection<string> _missing;
        private readonly Action _rerun;
        private readonly string _who;
        private int _lastMeshCount = -1;
        private bool _seenMenu;

        private LateMeshRetry(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, ICollection<string> missing, Action rerun, string who)
        {
            _prefabSystem = prefabSystem;
            _meshPrefabQuery = meshPrefabQuery;
            _missing = missing;
            _rerun = rerun;
            _who = who;
        }

        /// <summary>Starts watching for <paramref name="missing"/>. <paramref name="rerun"/>
        /// refreshes the clones and refills <paramref name="missing"/> with what is still
        /// absent.</summary>
        public static void Start(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, ICollection<string> missing, Action rerun, string who)
        {
            var retry = new LateMeshRetry(prefabSystem, meshPrefabQuery, missing, rerun, who);
            log.Info($"{who}: waiting in the main menu for {missing.Count} late mesh(es): {string.Join(", ", missing)}");
            MainThreadDispatcher.RegisterUpdater(retry.Tick);
        }

        // Returns true when done, which unregisters the updater.
        private bool Tick()
        {
            if (_missing.Count == 0) return true;
            var gm = GameManager.instance;
            if (gm == null) return false;

            bool inMenu = gm.gameMode == GameMode.MainMenu;
            if (inMenu) _seenMenu = true;
            bool loadStarted = (gm.gameMode & GameMode.GameOrEditor) != 0
                || (_seenMenu && gm.state == GameManager.State.Loading);
            if (loadStarted)
            {
                log.Warn($"{_who}: a load started before these meshes appeared, the clones keep their fallback mesh this session: {string.Join(", ", _missing)}");
                return true;
            }
            if (!inMenu || gm.state == GameManager.State.Loading) return false;

            int count = _meshPrefabQuery.CalculateEntityCount();
            if (count == _lastMeshCount) return false;
            _lastMeshCount = count;
            if (LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, _missing).Count == 0) return false;

            log.Info($"{_who}: late meshes appeared ({string.Join(", ", _missing)} were missing), refreshing the tool-style clones");
            try { _rerun(); }
            catch (Exception e)
            {
                log.Error(e, $"{_who}: late-mesh refresh failed");
                return true;
            }
            return _missing.Count == 0;
        }
    }
}
