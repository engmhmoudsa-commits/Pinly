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
        [DataMember] public int ShortcutCode;
        internal int Shortcut => KeyboardShortcut.IsValid(ShortcutCode) ? ShortcutCode : KeyboardShortcut.Default;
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
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                    stream.Flush(true);
                }
                // A transient file scanner or another reader may briefly prevent the atomic rename.
                for (int attempt = 0; ; attempt++)
                {
                    if (Native.MoveFileEx(temporary, file, 0x9)) return;
                    int error = Marshal.GetLastWin32Error();
                    if (attempt == 3 || (error != 5 && error != 32 && error != 33))
                        throw new IOException("Could not commit Pinly's local state.", new Win32Exception(error));
                    System.Threading.Thread.Sleep(12);
                }
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static string ReadStartup()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key?.GetValue("Pinly") as string;
        }

        internal static string StartupCommand(string executable) => "\"" + executable + "\"";

        internal static bool OwnsStartup(string executable, string command) =>
            string.Equals(StartupCommand(executable), command, StringComparison.OrdinalIgnoreCase);

        internal static void SetStartupCommand(string command)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (command == null) key.DeleteValue("Pinly", false);
                else key.SetValue("Pinly", command);
            }
        }

        internal static void RemoveOwnedStartup(string executable)
        {
            if (OwnsStartup(executable, ReadStartup())) SetStartupCommand(null);
        }
    }
}
