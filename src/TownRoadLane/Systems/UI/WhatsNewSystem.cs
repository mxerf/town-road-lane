using System;
using Colossal.Serialization.Entities;
using Game;
using UnityEngine.Scripting;

namespace TownRoadLane.Systems.UI
{
    /// <summary>
    /// Shows the release note once per <see cref="kNoteVersion"/> when a city finishes loading.
    /// The note is our own React dialog (WhatsNewDialog.tsx) rather than the game's
    /// MessageDialog: that one centres its text, has no height limit, and shares one callback
    /// slot with every other mod's dialog. The text lives in the UI string table. Closing the
    /// dialog stores the version in <see cref="TownRoadLaneSetting.WhatsNewSeenVersion"/>.
    /// </summary>
    public partial class WhatsNewSystem : ExtendedUISystemBase
    {
        // Bump together with the note text in strings.ts. A release without a note keeps the
        // old value, and players who closed that note are not asked again.
        public const string kNoteVersion = "2.6.0";

        private ValueBindingHelper<bool> _visible;

        [Preserve]
        public WhatsNewSystem() { }

        protected override void OnCreate()
        {
            base.OnCreate();
            _visible = CreateBinding("WhatsNewVisible", false);
            CreateTrigger("WhatsNewClose", OnClose);
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            var settings = Mod.Settings;
            _visible.Value = mode == GameMode.Game && settings != null && settings.WhatsNewSeenVersion != kNoteVersion;
        }

        private void OnClose()
        {
            _visible.Value = false;
            var settings = Mod.Settings;
            if (settings == null) return;
            string previous = settings.WhatsNewSeenVersion;
            try
            {
                settings.WhatsNewSeenVersion = kNoteVersion;
                settings.Apply();
            }
            catch (Exception e)
            {
                // The save was not scheduled; keep the in-memory flag in step with the file so
                // the note shows again next load.
                settings.WhatsNewSeenVersion = previous;
                Mod.log.Warn($"what's new: could not save the closed state: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
