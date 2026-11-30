using System;
using System.IO;
using System.Linq;

namespace RouteQuiet
{
    internal static class PolicyTests
    {
        private static int Main()
        {
            string dataDirectory = Path.Combine(Path.GetTempPath(), "RouteQuiet-tests-" + Guid.NewGuid());
            Directory.CreateDirectory(dataDirectory);
            string dataPath = Path.Combine(dataDirectory, "test-settings.json");
            try
            {
                CheckRuleAndRecovery(dataPath);
                File.Delete(dataPath);
                CheckChangedSession(dataPath);
                Console.WriteLine("Passed: opt-in, rule scope, pre-muted sessions, late sessions, recovery, unavailable endpoints, and failed writes.");
                return 0;
            }
            finally
            {
                File.Delete(dataPath);
                File.Delete(dataPath + ".tmp");
                Directory.Delete(dataDirectory);
            }
        }

        private static void CheckRuleAndRecovery(string dataPath)
        {
            var snapshot = new AudioSnapshot();
            snapshot.Endpoints.Add(new AudioEndpointInfo { Id = "headset", Name = "Headset" });
            snapshot.Endpoints.Add(new AudioEndpointInfo { Id = "speakers", Name = "Speakers" });
            var selected = Session("headset", "voice", "Discord.exe", false, true);
            var priorMute = Session("headset", "already-muted", "Discord.exe", true, true);
            var otherDevice = Session("speakers", "other-device", "Discord.exe", false, true);
            var otherApplication = Session("headset", "media", "Player.exe", false, true);
            var inactive = Session("headset", "inactive", "Discord.exe", false, false);
            snapshot.Sessions.AddRange(new[] { selected, priorMute, otherDevice, otherApplication, inactive });

            var settings = new SettingsStore(dataPath);
            var policy = new AudioPolicy(settings, () => snapshot, (session, value) =>
            {
                if (value)
                {
                    var journal = new SettingsStore(dataPath);
                    Assert(journal.State.Receipts.Any(receipt => receipt.Matches(session)),
                        "A new mute must have a durable recovery receipt before the write.");
                }
                return true;
            });
            Assert(policy.Update(false).ManagedCount == 0 && !selected.IsMuted, "New state is read-only.");
            policy.SelectRule(selected);
            Assert(policy.Update(false).ManagedCount == 0 && !selected.IsMuted, "Choosing a rule does not activate it.");
            policy.Toggle();
            Assert(policy.Update(false).ManagedCount == 1 && selected.IsMuted, "Chosen session is managed.");
            Assert(!otherDevice.IsMuted && !otherApplication.IsMuted && !inactive.IsMuted,
                "The rule only matches active sessions on the selected application and endpoint.");

            var newSession = Session("headset", "later", "discord.exe", false, true);
            snapshot.Sessions.Add(newSession);
            Assert(policy.Update(false).ManagedCount == 2 && newSession.IsMuted, "New sessions match the enabled rule.");
            policy.Toggle();
            var restarted = new SettingsStore(dataPath);
            Assert(!restarted.State.Enabled && restarted.State.Receipts.Count == 2, "Pause and recovery receipts persist.");

            snapshot.Endpoints.Clear();
            snapshot.Sessions.Clear();
            var recovery = new AudioPolicy(restarted, () => snapshot, (session, value) => true);
            Assert(recovery.Update(false).PendingRestores == 2, "Removed hardware leaves recovery receipts intact.");
            snapshot.Endpoints.Add(new AudioEndpointInfo { Id = "headset", Name = "Headset" });
            snapshot.Sessions.AddRange(new[] { selected, newSession, priorMute });
            Assert(recovery.Update(false).PendingRestores == 0, "Available owned sessions are restored.");
            Assert(!selected.IsMuted && !newSession.IsMuted && priorMute.IsMuted,
                "Recovery preserves an existing mute.");
            Assert(new SettingsStore(dataPath).State.Receipts.Count == 0, "Successful restores clear the journal.");
        }

        private static void CheckChangedSession(string dataPath)
        {
            var snapshot = new AudioSnapshot();
            snapshot.Endpoints.Add(new AudioEndpointInfo { Id = "headset", Name = "Headset" });
            var selected = Session("headset", "voice", "Discord.exe", false, true);
            snapshot.Sessions.Add(selected);
            var settings = new SettingsStore(dataPath);
            var policy = new AudioPolicy(settings, () => snapshot, (session, value) => false);
            policy.SelectRule(selected);
            policy.Toggle();
            Assert(policy.Update(false).ManagedCount == 0 && !selected.IsMuted, "A failed write does not count as a mute.");
            Assert(settings.State.Receipts.Count == 0, "An unchanged session has no recovery receipt.");
        }

        private static AudioSessionInfo Session(string endpoint, string instance, string app, bool mute, bool active)
        {
            return new AudioSessionInfo {
                EndpointId = endpoint, EndpointName = endpoint, InstanceId = instance,
                Application = app, ProcessId = 42, IsMuted = mute, Active = active
            };
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
