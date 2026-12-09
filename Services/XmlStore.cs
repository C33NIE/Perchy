using System;
using System.IO;
using System.Threading;
using System.Xml.Serialization;

namespace DesktopDisplayBoard.Services
{
    /// <summary>Small, crash-safe XML load/save with retries (shared folders can be briefly locked by sync clients).</summary>
    public static class XmlStore
    {
        public static T Load<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        return (T)new XmlSerializer(typeof(T)).Deserialize(stream);
                }
                catch (IOException) { Thread.Sleep(80); }
                catch (InvalidOperationException) { return null; } // corrupt / half-synced file
                catch (UnauthorizedAccessException) { return null; }
            }
            return null;
        }

        public static void Save<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            using (var stream = File.Create(temp))
                new XmlSerializer(typeof(T)).Serialize(stream, value);

            Exception last = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temp, path, null, true);
                    else File.Move(temp, path);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    last = ex;
                    Thread.Sleep(100);
                }
            }

            // Some sync providers don't support File.Replace; fall back to a plain overwrite.
            try
            {
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
            catch
            {
                try { File.Delete(temp); } catch { }
                throw last ?? new IOException("Could not save " + path);
            }
        }
    }
}
