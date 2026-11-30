using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RouteQuiet
{
    [DataContract]
    internal sealed class MuteRule
    {
        [DataMember] public string EndpointId;
        [DataMember] public string EndpointName;
        [DataMember] public string Application;

        public bool Matches(AudioSessionInfo session)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(EndpointId, session.EndpointId)
                && StringComparer.OrdinalIgnoreCase.Equals(Application, session.Application);
        }
    }

    [DataContract]
    internal sealed class MuteReceipt
    {
        [DataMember] public string EndpointId;
        [DataMember] public string InstanceId;
        [DataMember] public string Application;
        [DataMember] public int ProcessId;

        public MuteReceipt(AudioSessionInfo session)
        {
            EndpointId = session.EndpointId;
            InstanceId = session.InstanceId;
            Application = session.Application;
            ProcessId = session.ProcessId;
        }

        public bool Matches(AudioSessionInfo session)
        {
            return ProcessId == session.ProcessId
                && StringComparer.OrdinalIgnoreCase.Equals(EndpointId, session.EndpointId)
                && StringComparer.Ordinal.Equals(InstanceId, session.InstanceId)
                && StringComparer.OrdinalIgnoreCase.Equals(Application, session.Application);
        }
    }

    internal sealed class PolicyResult
    {
        public AudioSnapshot Snapshot;
        public int ManagedCount;
        public int PendingRestores;
        public string Status;
    }

    internal sealed class AudioPolicy
    {
        private readonly SettingsStore settings;
        private readonly Func<AudioSnapshot> scan;
        private readonly Func<AudioSessionInfo, bool, bool> setMute;

        public AudioPolicy(SettingsStore settings, Func<AudioSnapshot> scan,
            Func<AudioSessionInfo, bool, bool> setMute)
        {
            this.settings = settings;
            this.scan = scan;
            this.setMute = setMute;
        }

        public MuteRule Rule { get { return settings.State.Rule; } }
        public bool Enabled { get { return settings.State.Enabled && Rule != null; } }

        public void SelectRule(AudioSessionInfo session)
        {
            if (session == null)
            {
                settings.ChangeRule(null, false);
                return;
            }
            if (String.IsNullOrWhiteSpace(session.Application) || String.IsNullOrWhiteSpace(session.EndpointId))
                throw new InvalidOperationException("Select a session with an identifiable application.");

            settings.ChangeRule(new MuteRule {
                EndpointId = session.EndpointId,
                EndpointName = session.EndpointName,
                Application = session.Application
            }, false);
        }

        public void Toggle()
        {
            if (Rule != null)
                settings.ChangeRule(Rule, !Enabled);
        }

        public PolicyResult Update(bool restoreOnly)
        {
            var result = new PolicyResult { Snapshot = scan() };
            if (settings.LoadError != null)
            {
                result.Status = settings.LoadError;
                return result;
            }

            bool protecting = Enabled && !restoreOnly;
            bool journalChanged = false;
            foreach (MuteReceipt entry in settings.State.Receipts.ToArray())
            {
                AudioSessionInfo session = result.Snapshot.Sessions.FirstOrDefault(entry.Matches);
                if (session == null)
                {
                    // A device may be temporarily unavailable. Only drop receipts after a complete
                    // scan of a present endpoint confirms that this session instance has ended.
                    if (result.Snapshot.SkippedEndpoints == 0
                        && result.Snapshot.Endpoints.Any(endpoint =>
                            StringComparer.OrdinalIgnoreCase.Equals(endpoint.Id, entry.EndpointId)))
                        journalChanged |= settings.State.Receipts.Remove(entry);
                    else if (!protecting)
                        result.PendingRestores++;
                    continue;
                }
                if (protecting && Rule.Matches(session) && session.IsMuted)
                {
                    result.ManagedCount++;
                    continue;
                }
                if (!session.IsMuted || setMute(session, false))
                {
                    session.IsMuted = false;
                    journalChanged |= settings.State.Receipts.Remove(entry);
                }
                else
                {
                    result.PendingRestores++;
                }
            }
            if (journalChanged)
                settings.Save();

            int matched = 0;
            if (protecting)
            {
                foreach (AudioSessionInfo session in result.Snapshot.Sessions.Where(
                    item => item.Active && Rule.Matches(item)))
                {
                    matched++;
                    if (session.IsMuted)
                        continue;

                    // Persist ownership before a mute, so interruption never prevents a later
                    // launch from finding and restoring this exact session.
                    var receipt = new MuteReceipt(session);
                    settings.State.Receipts.Add(receipt);
                    try { settings.Save(); }
                    catch
                    {
                        settings.State.Receipts.Remove(receipt);
                        throw;
                    }

                    if (setMute(session, true))
                    {
                        session.IsMuted = true;
                        result.ManagedCount++;
                    }
                    else
                    {
                        settings.State.Receipts.Remove(receipt);
                        settings.Save();
                    }
                }
            }

            result.Status = GetStatus(result, protecting, matched);
            return result;
        }

        private string GetStatus(PolicyResult result, bool protecting, int matched)
        {
            if (result.PendingRestores > 0)
                return "Some tracked sessions are unavailable. RouteQuiet will retry when they return.";
            if (result.Snapshot.SkippedEndpoints > 0)
                return "Some Windows audio entries could not be read. Refresh to try again.";
            if (!protecting)
                return Rule == null ? "Choose an application session to create a rule." : "Protection paused.";
            if (matched == 0)
                return "Waiting for the selected application to play on the selected device.";
            return result.ManagedCount > 0
                ? "Protection is applying your rule to the selected playback path."
                : "Matching sessions are already muted or changed while being checked.";
        }
    }
}
