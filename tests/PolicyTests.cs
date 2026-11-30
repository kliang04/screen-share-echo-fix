using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RouteQuiet
{
    internal static class PolicyTests
    {
        private const string Discord = "Discord.exe";
        private const string Driver = " (SteelSeries Sonar Virtual Audio Device)";

        private static int Main()
        {
            string directory = Path.Combine(Path.GetTempPath(), "RouteQuiet-tests-" + Guid.NewGuid());
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "test-settings.json");
            try
            {
                CheckScopeAndRestore(path);
                File.Delete(path);
                CheckUnsupportedRoutes(path);
                File.Delete(path);
                CheckPersistentOptions(path);
                File.Delete(path);
                CheckSettingsRollback(path);
                File.Delete(path);
                CheckLegacyRecovery(path);
                CheckUnreadableSettings(path);
                Console.WriteLine("Passed exact route targeting, late sessions, mute ownership, unavailable and ambiguous routes, persistent options, settings rollback, legacy recovery, and unreadable settings.");
                return 0;
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
                Directory.Delete(directory);
            }
        }

        private static void CheckScopeAndRestore(string path)
        {
            var snapshot = new AudioSnapshot();
            AddEndpoint(snapshot, "mic", "SteelSeries Sonar - Microphone" + Driver);
            AddEndpoint(snapshot, "chat", "SteelSeries Sonar \u2013 Chat" + Driver);
            AddEndpoint(snapshot, "game", "SteelSeries Sonar - Gaming" + Driver);
            AddEndpoint(snapshot, "speaker", "Speakers (Other Device)");
            var echo = AddSession(snapshot, "mic", "echo", Discord, false, false);
            var previousMute = AddSession(snapshot, "mic", "existing", Discord, true, true);
            var chat = AddSession(snapshot, "chat", "chat", Discord, false, false);
            var game = AddSession(snapshot, "game", "game", Discord, true, false);
            var speaker = AddSession(snapshot, "speaker", "direct", Discord, true, false);
            var otherApp = AddSession(snapshot, "mic", "other-app", "DiscordRecording.exe", true, false);
            var nonDiscord = AddSession(snapshot, "mic", "music", "Player.exe", true, false);
            var writes = new List<string>();
            var settings = new SettingsStore(path);
            int reads = 0;
            var fix = new SonarEchoFix(settings, () => { reads++; return snapshot; }, (session, muted) =>
            {
                if (muted)
                    Assert(new SettingsStore(path).State.Receipts.Any(receipt => receipt.Matches(session)),
                        "Journal records the original state before muting.");
                writes.Add(session.InstanceId + (muted ? ":mute" : ":restore"));
                return true;
            });

            Assert(!fix.AutoFixEnabled && !fix.NeedsPolling && fix.Update(false).ManagedCount == 0 && reads == 0,
                "Idle starts without polling or changing audio.");
            fix.SetAutoFix(true);
            Assert(fix.NeedsPolling && fix.Update(false).ManagedCount == 0 && writes.Count == 0,
                "Waits for active playback and preserves an existing mute.");
            echo.Active = true;
            Assert(fix.Update(false).ManagedCount == 1 && echo.IsMuted, "The target becomes managed when active.");
            Assert(!chat.IsMuted && !game.IsMuted && !speaker.IsMuted && !otherApp.IsMuted && !nonDiscord.IsMuted,
                "Only exact Discord apps on the named Sonar playback path are muted.");

            var late = AddSession(snapshot, "mic", "later", "discord.exe", true, false);
            Assert(fix.Update(false).ManagedCount == 2 && late.IsMuted, "New sessions on the same path are covered.");
            fix.SetAutoFix(false);
            Assert(!fix.AutoFixEnabled && fix.Update(false).PendingRestores == 0 && !fix.NeedsPolling,
                "Turning off detection clears owned mutes and stops regular polling.");
            Assert(!echo.IsMuted && !late.IsMuted && previousMute.IsMuted, "Existing mute survives disabling detection.");
            Assert(writes.SequenceEqual(new[] { "echo:mute", "later:mute", "echo:restore", "later:restore" }),
                "Only the session changes owned by the fix are written.");
            Assert(!new SettingsStore(path).State.AutoFix, "Detection remains off after reload.");
        }

        private static void CheckUnsupportedRoutes(string path)
        {
            var snapshot = new AudioSnapshot();
            AddEndpoint(snapshot, "other-mic", "Microphone (USB)");
            AddEndpoint(snapshot, "mic", "SteelSeries Sonar - Microphone");
            AddEndpoint(snapshot, "chat", "SteelSeries Sonar - Chat");
            var candidate = AddSession(snapshot, "mic", "echo", Discord, true, false);
            var wrongMic = AddSession(snapshot, "other-mic", "usb-mic", Discord, true, false);
            var settings = new SettingsStore(path);
            int writes = 0;
            var fix = new SonarEchoFix(settings, () => snapshot, (session, muted) => { writes++; return true; });
            fix.SetAutoFix(true);
            Assert(fix.Update(false).ManagedCount == 0 && writes == 0, "No mute without separate Sonar listening.");
            var chat = AddSession(snapshot, "chat", "listen", Discord, true, false);
            snapshot.SkippedEndpoints = 1;
            Assert(fix.Update(false).ManagedCount == 0 && writes == 0, "Incomplete scans do not introduce a mute.");
            snapshot.SkippedEndpoints = 0;
            var alternate = AddSession(snapshot, "mic", "secondary-client", "DiscordCanary.exe", true, false);
            AddSession(snapshot, "chat", "secondary-chat", "DiscordCanary.exe", true, false);
            Assert(fix.Update(false).ManagedCount == 0 && writes == 0, "Ambiguous routes do not introduce a mute.");
            snapshot.Sessions.Remove(alternate);
            Assert(fix.Update(false).ManagedCount == 1 && writes == 1 && !wrongMic.IsMuted,
                "A unique route can be muted with an ordinary microphone untouched.");
            snapshot.Sessions.Remove(chat);
            Assert(fix.Update(false).ManagedCount == 0 && writes == 2 && !candidate.IsMuted,
                "Loss of the separate listening route restores the mute.");
        }

        private static void CheckPersistentOptions(string path)
        {
            var settings = new SettingsStore(path);
            Assert(!settings.State.AutoFix && !settings.State.StartInTray.HasValue,
                "A fresh installation leaves detection off and has no tray preference.");
            settings.SetStartInTray(true);
            settings = new SettingsStore(path);
            Assert(settings.State.StartInTray == true && !settings.State.AutoFix,
                "Turning on tray startup persists without enabling detection.");
            settings.SetAutoFix(true);
            settings = new SettingsStore(path);
            Assert(settings.State.StartInTray == true && settings.State.AutoFix,
                "Enabling detection keeps the existing tray startup preference.");
            settings.SetStartInTray(false);
            settings = new SettingsStore(path);
            Assert(settings.State.StartInTray == false && settings.State.AutoFix,
                "Explicitly turning off tray startup persists and keeps detection enabled.");

            var snapshot = new AudioSnapshot();
            AddEndpoint(snapshot, "mic", "SteelSeries Sonar - Microphone");
            AddEndpoint(snapshot, "chat", "SteelSeries Sonar - Chat");
            var echo = AddSession(snapshot, "mic", "echo", Discord, true, false);
            var listening = AddSession(snapshot, "chat", "listening", Discord, true, false);
            var writes = new List<bool>();
            var fix = new SonarEchoFix(settings, () => snapshot, (session, mute) =>
            {
                Assert(session == echo, "Only the echo session can be changed.");
                writes.Add(mute);
                return true;
            });
            Assert(fix.AutoFixEnabled && fix.NeedsPolling && fix.Update(false).ManagedCount == 1 && echo.IsMuted,
                "Loaded detection enables the automatic fix on the first update.");
            Assert(fix.Update(true).PendingRestores == 0 && !echo.IsMuted && !listening.IsMuted,
                "The quit update restores the echo session and leaves the listening session available.");
            Assert(writes.SequenceEqual(new[] { true, false }), "The quit update only restores owned mutes.");
            var quitState = new SettingsStore(path).State;
            Assert(quitState.AutoFix && quitState.StartInTray == false && quitState.Receipts.Count == 0,
                "Quitting clears the mute receipt while retaining both preferences.");
        }

        private static void CheckSettingsRollback(string path)
        {
            var settings = new SettingsStore(path);
            settings.SetAutoFix(true);
            string temporaryPath = path + ".tmp";
            Directory.CreateDirectory(temporaryPath);
            try
            {
                AssertWriteRejected(() => settings.SetAutoFix(false));
                AssertWriteRejected(() => settings.SetStartInTray(true));
                Assert(settings.State.AutoFix && !settings.State.StartInTray.HasValue,
                    "Failed writes roll back both options in memory.");
                var persisted = new SettingsStore(path).State;
                Assert(persisted.AutoFix && !persisted.StartInTray.HasValue,
                    "Failed writes leave the saved preferences intact.");
            }
            finally
            {
                Directory.Delete(temporaryPath);
            }
        }

        private static void AssertWriteRejected(Action write)
        {
            try { write(); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            throw new InvalidOperationException("The test settings path should reject writes.");
        }

        private static void CheckLegacyRecovery(string path)
        {
            var snapshot = new AudioSnapshot();
            AddEndpoint(snapshot, "old", "Speakers (USB)");
            File.WriteAllText(path,
                "{\"Rule\":{\"EndpointId\":\"old\",\"Application\":\"Player.exe\"},\"Enabled\":true,\"Receipts\":["
                + "{\"EndpointId\":\"old\",\"InstanceId\":\"legacy\",\"Application\":\"Player.exe\",\"ProcessId\":42}]}");
            var existing = AddSession(snapshot, "old", "legacy", "Player.exe", false, true);
            var manual = AddSession(snapshot, "old", "manual", "Player.exe", true, true);
            var settings = new SettingsStore(path);
            Assert(!settings.State.AutoFix && !settings.State.StartInTray.HasValue,
                "Old rule fields leave the new preferences at their defaults.");
            int writes = 0;
            var fix = new SonarEchoFix(settings, () => snapshot, (session, mute) =>
            {
                Assert(!mute && session == existing, "An old setting cannot start the old rule.");
                writes++;
                return true;
            });
            snapshot.Endpoints.Clear();
            snapshot.Sessions.Clear();
            Assert(fix.Update(false).PendingRestores == 1 && fix.NeedsPolling, "Unavailable recovery remains queued.");
            AddEndpoint(snapshot, "old", "Speakers (USB)");
            snapshot.Sessions.AddRange(new[] { existing, manual });
            Assert(fix.Update(false).PendingRestores == 0 && writes == 1 && !fix.AutoFixEnabled
                && !existing.IsMuted && manual.IsMuted,
                "An interrupted old session can be recovered without reviving the old rule.");
        }

        private static void CheckUnreadableSettings(string path)
        {
            const string corruptSettings = "{\"AutoFix\":true,\"Receipts\":[";
            File.WriteAllText(path, corruptSettings);
            var settings = new SettingsStore(path);
            var fix = new SonarEchoFix(settings,
                () => { throw new InvalidOperationException("Unreadable settings must pause audio scans."); },
                (session, mute) => { throw new InvalidOperationException("Unreadable settings must pause audio writes."); });
            Assert(settings.LoadError != null && !fix.NeedsPolling && fix.Update(false).Status == settings.LoadError
                && fix.Update(true).Status == settings.LoadError,
                "Unreadable settings pause detection and restoration and surface the error.");
            Assert(File.ReadAllText(path) == corruptSettings, "Unreadable settings are left intact for recovery.");
        }

        private static void AddEndpoint(AudioSnapshot snapshot, string id, string name)
        {
            snapshot.Endpoints.Add(new AudioEndpointInfo { Id = id, Name = name });
        }

        private static AudioSessionInfo AddSession(AudioSnapshot snapshot, string endpoint, string instance,
            string app, bool active, bool mute)
        {
            var session = new AudioSessionInfo {
                EndpointId = endpoint, InstanceId = instance, Application = app, ProcessId = 42,
                Active = active, IsMuted = mute
            };
            snapshot.Sessions.Add(session);
            return session;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
