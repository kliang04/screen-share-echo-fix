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
                CheckLegacyRecovery(path);
                Console.WriteLine("Passed: no idle scanning, exact Sonar and Discord targeting, late sessions, mute restoration, unavailable and ambiguous routes, legacy recovery.");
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

            Assert(!fix.NeedsPolling && fix.Update(false).ManagedCount == 0 && reads == 0,
                "Idle starts without polling or changing audio.");
            fix.Toggle();
            Assert(fix.NeedsPolling && fix.Update(false).ManagedCount == 0 && writes.Count == 0,
                "Waits for active playback and preserves an existing mute.");
            echo.Active = true;
            Assert(fix.Update(false).ManagedCount == 1 && echo.IsMuted, "The target becomes managed when active.");
            Assert(!chat.IsMuted && !game.IsMuted && !speaker.IsMuted && !otherApp.IsMuted && !nonDiscord.IsMuted,
                "Only exact Discord apps on the named Sonar playback path are muted.");

            var late = AddSession(snapshot, "mic", "later", "discord.exe", true, false);
            Assert(fix.Update(false).ManagedCount == 2 && late.IsMuted, "New sessions on the same path are covered.");
            fix.Toggle();
            Assert(fix.Update(false).PendingRestores == 0 && !fix.NeedsPolling, "Stopping clears owned mutes.");
            Assert(!echo.IsMuted && !late.IsMuted && previousMute.IsMuted, "Existing mute survives a stop.");
            Assert(writes.SequenceEqual(new[] { "echo:mute", "later:mute", "echo:restore", "later:restore" }),
                "Only the session changes owned by the fix are written.");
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
            fix.Toggle();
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
            Assert(fix.Update(false).PendingRestores == 0 && writes == 1 && !fix.Armed && manual.IsMuted,
                "An interrupted old session can be recovered without reviving the old rule.");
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
