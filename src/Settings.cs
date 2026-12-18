using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Pinly
{
    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public string Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";
        [DataMember] public string Theme = "system";
        [DataMember] public int ButtonSize = 38;
        [DataMember] public int Offset = 2;
        [DataMember] public bool Hotkey;
        [DataMember] public bool Paused;
        [DataMember] public List<string> Exclusions = new List<string>();

        internal void Normalize()
        {
            if (Language != "ar") Language = "en";
            if (Theme != "light" && Theme != "dark") Theme = "system";
            ButtonSize = Math.Max(24, Math.Min(48, ButtonSize == 0 ? 38 : ButtonSize));
            Offset = Math.Max(0, Math.Min(32, Offset));
            Exclusions = (Exclusions ?? new List<string>()).FindAll(value => !string.IsNullOrWhiteSpace(value));
        }

        internal bool Arabic => Language == "ar";
        internal string Text(string en, string ar) => Arabic ? ar : en;
    }

    internal sealed class StateStore
    {
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal readonly string Path;
        internal static string DefaultPath => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pinly", "State");
        internal StateStore(string path) { Path = path; }

        internal T Read<T>(string name) where T : class
        {
            try
            {
                using (var stream = File.OpenRead(System.IO.Path.Combine(Path, name)))
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (SerializationException) { return null; }
        }

        internal void Write<T>(string name, T value)
        {
            Directory.CreateDirectory(Path);
            string file = System.IO.Path.Combine(Path, name);
            string temporary = file + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                    stream.Flush(true);
                }
                // Replace by an atomic rename on the same volume and wait for the write to complete.
                if (!Native.MoveFileEx(temporary, file, 0x9))
                    throw new IOException("Could not commit Pinly's local state.", new Win32Exception(Marshal.GetLastWin32Error()));
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal static bool IsStartupEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key?.GetValue("Pinly") is string;
        }

        internal static void SetStartup(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue("Pinly", "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                else key.DeleteValue("Pinly", false);
            }
        }
    }
}
