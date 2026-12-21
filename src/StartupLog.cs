using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;

namespace Pinly
{
    internal static class StartupLog
    {
        private const int Limit = 65536;

        internal static void Write(string status, Exception error = null)
        {
            try
            {
                string directory = Path.Combine(Path.GetDirectoryName(StateStore.DefaultPath), "Logs");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "startup.log");
                using (var process = Process.GetCurrentProcess())
                using (var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                {
                    if (file.Length >= Limit) file.SetLength(0);
                    file.Seek(0, SeekOrigin.End);
                    using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                    {
                        writer.Write(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                        writer.Write(" pid=" + process.Id + " file=" + process.MainModule.FileVersionInfo.FileVersion + " " + status);
                        if (error != null) writer.Write(" type=" + error.GetType().Name + " hr=0x" + error.HResult.ToString("X8"));
                        writer.WriteLine();
                    }
                }
            }
            catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException ||
                failure is SecurityException || failure is System.ComponentModel.Win32Exception) { }
        }
    }
}
