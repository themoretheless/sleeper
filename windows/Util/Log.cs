using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Sleeper
{
    internal static class Log
    {
        private const long MaxBytes = 1024L * 1024L;
        private static readonly object Sync = new object();

        public static bool DebugEnabled
        {
            get { return string.Equals(Environment.GetEnvironmentVariable("SLEEPER_DEBUG"), "1", StringComparison.OrdinalIgnoreCase); }
        }

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        public static void Error(string message)
        {
            Write("ERROR", message, null);
        }

        public static void Error(string message, Exception exception)
        {
            Write("ERROR", message, exception);
        }

        public static void Debug(string message)
        {
            if (DebugEnabled)
            {
                Write("DEBUG", message, null);
            }
        }

        public static string LastError()
        {
            try
            {
                string path = Paths.LogFile;
                if (!File.Exists(path))
                {
                    return null;
                }

                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                {
                    const int tailBytes = 64 * 1024;
                    long start = Math.Max(0, stream.Length - tailBytes);
                    stream.Seek(start, SeekOrigin.Begin);
                    byte[] buffer = new byte[(int)(stream.Length - start)];
                    int read = 0;
                    while (read < buffer.Length)
                    {
                        int chunk = stream.Read(buffer, read, buffer.Length - read);
                        if (chunk <= 0)
                        {
                            break;
                        }

                        read += chunk;
                    }

                    string text = Encoding.UTF8.GetString(buffer, 0, read);
                    string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = lines.Length - 1; i >= 0; i--)
                    {
                        if (lines[i].IndexOf(" ERROR ", StringComparison.Ordinal) >= 0)
                        {
                            return lines[i].Trim();
                        }
                    }
                }
            }
            catch
            {
                // Reading the log is diagnostic only.
            }

            return null;
        }

        private static void Write(string level, string message, Exception exception)
        {
            try
            {
                lock (Sync)
                {
                    string path = Paths.LogFile;
                    string directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    RotateIfNeeded(path);

                    var line = new StringBuilder();
                    line.Append(DateTime.UtcNow.ToString(TimeUtil.IsoFormat, CultureInfo.InvariantCulture));
                    line.Append(' ');
                    line.Append(level.PadRight(5));
                    line.Append(' ');
                    line.Append(message ?? string.Empty);
                    if (exception != null)
                    {
                        line.Append(" | ");
                        line.Append(exception.GetType().Name);
                        line.Append(": ");
                        line.Append(exception.Message);
                    }

                    line.AppendLine();

                    using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write,
                               FileShare.ReadWrite | FileShare.Delete))
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    {
                        writer.Write(line.ToString());
                        writer.Flush();
                        stream.Flush();
                    }
                }
            }
            catch
            {
                // Logging must never take the application down.
            }
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length < MaxBytes)
                {
                    return;
                }

                string backup = path + ".1";
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Move(path, backup);
            }
            catch
            {
                // If another process holds the file, keep appending.
            }
        }
    }
}
