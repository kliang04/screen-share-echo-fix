using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RouteQuiet
{
    internal sealed class MuteRule
    {
        public string EndpointId;
        public string Application;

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
        public int ManagedCount;
        public int PendingRestores;
        public string Status;
    }

    internal sealed class AudioPolicy
    {
        private readonly SettingsStore settings;
        private readonly Func<AudioSessionInfo, bool, bool> setMute;

        public AudioPolicy(SettingsStore settings, Func<AudioSessionInfo, bool, bool> setMute)
        {
            this.settings = settings;
            this.setMute = setMute;
        }

        public PolicyResult Update(AudioSnapshot snapshot, MuteRule target)
        {
            var result = new PolicyResult();
            if (settings.LoadError != null)
            {
                result.Status = settings.LoadError;
                return result;
            }

            bool journalChanged = false;
            foreach (MuteReceipt entry in settings.State.Receipts.ToArray())
            {
                AudioSessionInfo session = snapshot.Sessions.FirstOrDefault(entry.Matches);
                if (session == null)
                {
                    // A device may be temporarily unavailable. Only drop receipts after a complete
                    // scan of a present endpoint confirms that this session instance has ended.
                    if (snapshot.SkippedEndpoints == 0
                        && snapshot.Endpoints.Any(endpoint =>
                            StringComparer.OrdinalIgnoreCase.Equals(endpoint.Id, entry.EndpointId)))
                        journalChanged |= settings.State.Receipts.Remove(entry);
                    else if (target == null)
                        result.PendingRestores++;
                    continue;
                }
                if (target != null && target.Matches(session) && session.IsMuted)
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

            if (target != null)
            {
                foreach (AudioSessionInfo session in snapshot.Sessions.Where(
                    item => item.Active && target.Matches(item)))
                {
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

            if (result.PendingRestores > 0)
                result.Status = "Some playback sessions are unavailable. The app will retry restoring them.";
            return result;
        }
    }
}
