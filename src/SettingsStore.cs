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
        [DataMember] public List<MuteReceipt> Receipts = new List<MuteReceipt>();
        [DataMember(EmitDefaultValue = false)] public bool AutoFix;
        [DataMember(EmitDefaultValue = false)] public bool? StartInTray;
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
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error)
            {
                State = new SavedState();
                LoadError = "Settings could not be read. Audio controls are paused. " + error.Message;
            }
        }

        public void SetAutoFix(bool enabled)
        {
            bool previous = State.AutoFix;
            State.AutoFix = enabled;
            try { Save(); }
            catch
            {
                State.AutoFix = previous;
                throw;
            }
        }

        public void SetStartInTray(bool enabled)
        {
            bool? previous = State.StartInTray;
            State.StartInTray = enabled;
            try { Save(); }
            catch
            {
                State.StartInTray = previous;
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
