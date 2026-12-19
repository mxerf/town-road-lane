using System;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;
using UnityEngine.Scripting;

namespace TownRoadLane.Systems.UI
{
    /// <summary>
    /// Shows the release note once per <see cref="kNoteVersion"/>, in the game's own message
    /// dialog, when a city finishes loading. Closing it stores the version in
    /// <see cref="TownRoadLaneSetting.WhatsNewSeenVersion"/>. The text lives in the locales under
    /// <see cref="kTitleId"/> and <see cref="kBodyId"/>, so it follows the game language.
    /// </summary>
    public partial class WhatsNewSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Bump together with the note text in the locales. A release without a note keeps the old
        // value, and players who closed that note are not asked again.
        public const string kNoteVersion = "2.6.0";
        public const string kTitleId = "TownRoadLane.WhatsNew.Title";
        public const string kBodyId = "TownRoadLane.WhatsNew.Body";

        [Preserve]
        public WhatsNewSystem() { }

        protected override void OnCreate()
        {
            base.OnCreate();
            // Nothing to do per frame; the work happens in OnGameLoadingComplete.
            Enabled = false;
        }

        protected override void OnUpdate() { }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game) return;
            var settings = Mod.Settings;
            if (settings == null || settings.WhatsNewSeenVersion == kNoteVersion) return;

            try
            {
                var dialog = new MessageDialog(LocalizedString.Id(kTitleId), LocalizedString.Id(kBodyId), LocalizedString.Id("Common.OK"));
                GameManager.instance.userInterface.appBindings.ShowMessageDialog(dialog, _ =>
                {
                    settings.WhatsNewSeenVersion = kNoteVersion;
                    settings.Apply();
                });
            }
            catch (Exception e)
            {
                // Not worth breaking a load over; the note simply shows next time.
                log.Warn($"what's new dialog failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
