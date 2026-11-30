using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RouteQuiet
{
    [DataContract]
    internal sealed class SavedState
    {
        [DataMember] public MuteRule Rule;
        [DataMember] public bool Enabled;
        [DataMember] public List<MuteReceipt> Receipts = new List<MuteReceipt>();
    }

    internal sealed class SettingsStore
    {
        private readonly string path;
        private readonly DataContractJsonSerializer serializer =
            new DataContractJsonSerializer(typeof(SavedState));

        public SavedState State { get; private set; }
        public string LoadError { get; private set; }

        public SettingsStore(string path)
        {
            this.path = path;
            State = new SavedState();
            try
            {
                using (var file = File.OpenRead(path))
                    State = (SavedState)serializer.ReadObject(file);
                if (State == null)
                    throw new SerializationException("Empty settings.");
                if (State.Receipts == null)
                    State.Receipts = new List<MuteReceipt>();
                State.Receipts.RemoveAll(entry => entry == null);
                if (State.Rule != null && (String.IsNullOrWhiteSpace(State.Rule.EndpointId)
                    || String.IsNullOrWhiteSpace(State.Rule.Application)))
                    throw new SerializationException("Invalid rule.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error)
            {
                State = new SavedState();
                LoadError = "Settings could not be read. Audio controls are paused. " + error.Message;
            }
        }

        public void ChangeRule(MuteRule rule, bool enabled)
        {
            MuteRule previousRule = State.Rule;
            bool previousEnabled = State.Enabled;
            State.Rule = rule;
            State.Enabled = enabled;
            try { Save(); }
            catch
            {
                State.Rule = previousRule;
                State.Enabled = previousEnabled;
                throw;
            }
        }

        public void Save()
        {
            if (LoadError != null)
                throw new InvalidOperationException(LoadError);

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            try
            {
                using (var file = File.Create(temporary))
                {
                    serializer.WriteObject(file, State);
                    file.Flush(true);
                }
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
