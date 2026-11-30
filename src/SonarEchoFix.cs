using System;
using System.Collections.Generic;
using System.Linq;

namespace RouteQuiet
{
    internal sealed class SonarEchoFix
    {
        public const string ReadyMessage = "Turn on automatic detection to watch the Sonar playback path.";
        private const string SonarDriver = " (SteelSeries Sonar Virtual Audio Device)";
        private static readonly StringComparer DeviceNames = StringComparer.OrdinalIgnoreCase;
        private static readonly HashSet<string> DiscordExecutables =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe"
            };

        private readonly SettingsStore settings;
        private readonly Func<AudioSnapshot> scan;
        private readonly AudioPolicy policy;

        public SonarEchoFix(SettingsStore settings, Func<AudioSnapshot> scan,
            Func<AudioSessionInfo, bool, bool> setMute)
        {
            this.settings = settings;
            this.scan = scan;
            policy = new AudioPolicy(settings, setMute);
        }

        public bool AutoFixEnabled { get { return settings.State.AutoFix; } }
        public bool NeedsPolling
        {
            get { return settings.LoadError == null && (AutoFixEnabled || settings.State.Receipts.Count != 0); }
        }

        public void SetAutoFix(bool enabled)
        {
            settings.SetAutoFix(enabled);
        }

        public PolicyResult Update(bool restoreOnly)
        {
            if (settings.LoadError != null)
                return new PolicyResult { Status = settings.LoadError };
            bool fixRequested = AutoFixEnabled && !restoreOnly;
            if (!fixRequested && settings.State.Receipts.Count == 0)
                return new PolicyResult { Status = ReadyMessage };

            AudioSnapshot snapshot = scan();
            string status = ReadyMessage;
            MuteRule target = fixRequested ? FindTarget(snapshot, out status) : null;
            PolicyResult result = policy.Update(snapshot, target);
            if (result.Status == null)
            {
                result.Status = status;
                if (target != null)
                {
                    var active = snapshot.Sessions.Where(session => session.Active && target.Matches(session)).ToArray();
                    if (active.Any(session => !session.IsMuted))
                        result.Status = "Waiting to recheck the Discord playback session.";
                    else if (result.ManagedCount > 0)
                        result.Status = "The Sonar playback path is muted.";
                    else if (active.Length > 0)
                        result.Status = "The Sonar playback path is already muted.";
                }
            }
            return result;
        }

        private static MuteRule FindTarget(AudioSnapshot snapshot, out string status)
        {
            if (snapshot.SkippedEndpoints != 0)
            {
                status = "Windows audio could not be checked fully. Checking again shortly.";
                return null;
            }

            var microphoneIds = new HashSet<string>(snapshot.Endpoints
                .Where(endpoint => HasSonarName(endpoint.Name, "Microphone"))
                .Select(endpoint => endpoint.Id), DeviceNames);
            if (microphoneIds.Count == 0)
            {
                status = "Waiting for the Sonar Microphone playback path. Turn on Sonar in SteelSeries GG.";
                return null;
            }

            var candidateSessions = snapshot.Sessions.Where(session =>
                microphoneIds.Contains(session.EndpointId) && DiscordExecutables.Contains(session.Application)).ToArray();
            if (candidateSessions.Length == 0)
            {
                status = "Waiting for Discord on the Sonar Microphone playback path. Start sharing with sound.";
                return null;
            }

            var listeningIds = new HashSet<string>(snapshot.Endpoints.Where(endpoint =>
                HasSonarName(endpoint.Name, "Chat") || HasSonarName(endpoint.Name, "Gaming")
                || HasSonarName(endpoint.Name, "Game")).Select(endpoint => endpoint.Id), DeviceNames);
            var audibleClients = new HashSet<string>(snapshot.Sessions.Where(session =>
                listeningIds.Contains(session.EndpointId) && !session.IsMuted
                && DiscordExecutables.Contains(session.Application)).Select(session => session.Application), DeviceNames);
            var candidates = candidateSessions.Where(session => audibleClients.Contains(session.Application)).ToArray();
            if (candidates.Length == 0)
            {
                status = "Waiting for a separate Discord listening path. Choose Sonar Chat as Discord's output.";
                return null;
            }
            AudioSessionInfo first = candidates[0];
            if (candidates.Any(session => !DeviceNames.Equals(first.EndpointId, session.EndpointId)
                || !DeviceNames.Equals(first.Application, session.Application)))
            {
                status = "More than one Discord playback path matches. Leave one Discord desktop client running.";
                return null;
            }

            status = "Sonar playback path found. Waiting for its Discord session to become active.";
            return new MuteRule { EndpointId = first.EndpointId, Application = first.Application };
        }

        private static bool HasSonarName(string name, string channel)
        {
            if (String.IsNullOrWhiteSpace(name))
                return false;
            string actual = name.Trim().Replace('\u2013', '-').Replace('\u2014', '-');
            string expected = "SteelSeries Sonar - " + channel;
            return DeviceNames.Equals(actual, expected) || DeviceNames.Equals(actual, expected + SonarDriver);
        }
    }
}
