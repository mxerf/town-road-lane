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
    /// systems' own update phase does not tick in the main menu. It acts only in a ready main
    /// menu (MainMenu + WorldReady): the menu itself loads with gameMode already MainMenu and
    /// state Loading. It stops for good once a game or the editor starts, or a load begins after
    /// a ready menu has been seen. Entering a city before the meshes arrive (or "Continue" from
    /// the launcher, which skips the menu) leaves the fallback mesh for that session.
    /// </summary>
    internal sealed class LateMeshRetry
    {
        private static readonly ILog log = Mod.log;

        private readonly PrefabSystem _prefabSystem;
        private readonly EntityQuery _meshPrefabQuery;
        private readonly ICollection<string> _missing;
        private readonly Action<HashSet<string>> _rerun;
        private readonly string _who;
        private int _lastMeshCount = -1;
        private bool _seenReadyMenu;

        private LateMeshRetry(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, ICollection<string> missing, Action<HashSet<string>> rerun, string who)
        {
            _prefabSystem = prefabSystem;
            _meshPrefabQuery = meshPrefabQuery;
            _missing = missing;
            _rerun = rerun;
            _who = who;
        }

        /// <summary>Starts watching for <paramref name="missing"/>. <paramref name="rerun"/>
        /// refreshes only the clones whose mesh is among the names it is given; those names are
        /// then dropped from <paramref name="missing"/>.</summary>
        public static void Start(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, ICollection<string> missing, Action<HashSet<string>> rerun, string who)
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

            bool loadStarted = (gm.gameMode & GameMode.GameOrEditor) != 0
                || (_seenReadyMenu && gm.state == GameManager.State.Loading);
            if (loadStarted)
            {
                log.Warn($"{_who}: a load started (mode={gm.gameMode}, state={gm.state}, menuSeen={_seenReadyMenu}) before these meshes appeared; the clones keep their fallback mesh this session: {string.Join(", ", _missing)}");
                return true;
            }
            if (gm.gameMode != GameMode.MainMenu || gm.state != GameManager.State.WorldReady) return false;
            _seenReadyMenu = true;

            try
            {
                int count = _meshPrefabQuery.CalculateEntityCount();
                if (count == _lastMeshCount) return false;
                _lastMeshCount = count;
                var appeared = new HashSet<string>(LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, _missing).Keys);
                if (appeared.Count == 0) return false;

                log.Info($"{_who}: late meshes appeared, refreshing the tool-style clones that use them: {string.Join(", ", appeared)}");
                _rerun(appeared);
                foreach (var name in appeared) _missing.Remove(name);
            }
            catch (Exception e)
            {
                log.Error(e, $"{_who}: late-mesh refresh failed");
                return true;
            }
            return _missing.Count == 0;
        }
    }
}
