using System;
using System.IO;
using System.Text;

namespace Sleeper
{
    internal static class FileUtil
    {
        public static void EnsureDirectory(string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                Directory.CreateDirectory(path);
            }
        }

        public static string ReadAllText(string path)
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }

        public static void WriteAtomic(string path, string content)
        {
            string error;
            if (!TryWriteAtomic(path, content, out error))
            {
                throw new IOException(error);
            }
        }

        public static bool TryWriteAtomic(string path, string content, out string error)
        {
            error = null;
            string directory = Path.GetDirectoryName(path);
            string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                           FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(content);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temporary, path, null, true);
                        return true;
                    }
                    catch (Exception replaceException)
                    {
                        Log.Warn("atomic replace failed for " + path + ": " + replaceException.Message +
                                 "; falling back to delete+move");
                        File.Delete(path);
                        File.Move(temporary, path);
                        return true;
                    }
                }

                File.Move(temporary, path);
                return true;
            }
            catch (Exception ex)
            {
                error = "не удалось записать " + path + ": " + ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(temporary))
                    {
                        File.Delete(temporary);
                    }
                }
                catch
                {
                    // Ignore cleanup failures.
                }
            }
        }
    }
}
