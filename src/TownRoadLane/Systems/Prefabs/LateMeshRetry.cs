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
    /// Collects line clones whose meshes arrive late from ExtraAssetsImporter. Saves
    /// need the clone names on the first prefab pass, so each starts with a fallback.
    /// Only the initial main menu has no live sublanes referencing these prefabs.
    ///
    /// The check runs from <see cref="MainThreadDispatcher"/> independently of the
    /// clone systems. The menu first appears as MainMenu + Loading. Only MainMenu +
    /// WorldReady allows a refresh. It stops when a game or the editor starts, or a load begins after
    /// a ready menu has been seen. Entering a city before the meshes arrive (or "Continue" from
    /// the launcher, which skips the menu) leaves the fallback mesh for that session.
    /// </summary>
    internal sealed class LateMeshRetry
    {
        private static readonly ILog log = Mod.log;

        // Both clone systems can request the same mesh in the same world. One dispatcher
        // callback resolves it once and reports any remaining names once at load time.
        private static LateMeshRetry s_Pending;
        private readonly World _world;
        private readonly PrefabSystem _prefabSystem;
        private readonly EntityQuery _meshPrefabQuery;
        private readonly Dictionary<string, List<NetLanePrefab>> _waiting = new();
        private int _lastMeshCount = -1;
        private bool _announced;
        private bool _seenReadyMenu;

        private LateMeshRetry(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery)
        {
            _world = prefabSystem.World;
            _prefabSystem = prefabSystem;
            _meshPrefabQuery = meshPrefabQuery;
        }

        public static void WaitFor(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery, string meshName, NetLanePrefab clone)
        {
            bool start = s_Pending == null || s_Pending._prefabSystem != prefabSystem;
            if (start) s_Pending = new LateMeshRetry(prefabSystem, meshPrefabQuery);
            var waiting = s_Pending._waiting;
            if (!waiting.TryGetValue(meshName, out var clones))
                waiting[meshName] = clones = new List<NetLanePrefab>();
            clones.Add(clone);
            if (start) MainThreadDispatcher.RegisterUpdater(s_Pending.Tick);
        }

        // Returning true unregisters the updater. Release the prefab references too.
        private bool Tick()
        {
            if (s_Pending != this) return true;
            try
            {
                if (_world.IsCreated && !TryFinish()) return false;
            }
            catch (Exception e)
            {
                log.Error(e, "LateMeshRetry: mesh lookup failed");
            }
            s_Pending = null;
            return true;
        }

        private bool TryFinish()
        {
            if (!_announced)
            {
                _announced = true;
                log.Info($"LateMeshRetry: waiting in the main menu for {_waiting.Count} late mesh(es): {string.Join(", ", _waiting.Keys)}");
            }

            var gm = GameManager.instance;
            if (gm == null) return false;

            bool loadStarted = (gm.gameMode & GameMode.GameOrEditor) != 0
                || (_seenReadyMenu && gm.state == GameManager.State.Loading);
            if (loadStarted)
            {
                log.Warn($"LateMeshRetry: a load started (mode={gm.gameMode}, state={gm.state}, menuSeen={_seenReadyMenu}) before these meshes appeared, keeping fallback meshes: {string.Join(", ", _waiting.Keys)}");
                return true;
            }
            if (gm.gameMode != GameMode.MainMenu || gm.state != GameManager.State.WorldReady) return false;
            _seenReadyMenu = true;

            int count = _meshPrefabQuery.CalculateEntityCount();
            if (count == _lastMeshCount) return false;
            _lastMeshCount = count;
            var appeared = LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, _waiting.Keys);
            if (appeared.Count == 0) return false;

            int refreshed = 0;
            int removed = 0;
            foreach (var entry in appeared)
            {
                foreach (var clone in _waiting[entry.Key])
                {
                    try
                    {
                        removed += LaneCloning.RefreshMesh(_prefabSystem, clone, entry.Value);
                        refreshed++;
                    }
                    catch (Exception e)
                    {
                        log.Error(e, $"LateMeshRetry: failed to refresh '{clone.name}'");
                    }
                }
                _waiting.Remove(entry.Key);
            }
            log.Info($"LateMeshRetry: late meshes appeared, refreshing {refreshed} clone(s), removed {removed} old host entries: {string.Join(", ", appeared.Keys)}");
            return _waiting.Count == 0;
        }
    }
}
