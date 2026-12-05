using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Sleeper
{
    internal sealed class ProcResult
    {
        public int ExitCode;
        public string StdOut = string.Empty;
        public string StdErr = string.Empty;
        public bool TimedOut;
        public string CommandLine = string.Empty;

        public string Combined
        {
            get
            {
                var builder = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(StdOut))
                {
                    builder.Append(StdOut.Trim());
                }

                if (!string.IsNullOrWhiteSpace(StdErr))
                {
                    if (builder.Length > 0)
                    {
                        builder.Append(" | ");
                    }

                    builder.Append(StdErr.Trim());
                }

                return builder.ToString();
            }
        }
    }

    internal static class Proc
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static ProcResult Run(string fileName, string arguments, int timeoutMs,
            IDictionary<string, string> environment = null)
        {
            var result = new ProcResult
            {
                CommandLine = QuoteForDisplay(fileName) + " " + (arguments ?? string.Empty)
            };

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            if (environment != null)
            {
                foreach (KeyValuePair<string, string> pair in environment)
                {
                    startInfo.EnvironmentVariables[pair.Key] = pair.Value;
                }
            }

            try
            {
                using (var process = new Process())
                {
                    process.StartInfo = startInfo;
                    if (!process.Start())
                    {
                        result.ExitCode = -1;
                        result.StdErr = "не удалось запустить процесс";
                        return result;
                    }

                    Task<byte[]> stdoutTask = Task.Run(() => ReadAll(process.StandardOutput.BaseStream));
                    Task<byte[]> stderrTask = Task.Run(() => ReadAll(process.StandardError.BaseStream));

                    bool exited = process.WaitForExit(Math.Max(1000, timeoutMs));
                    if (!exited)
                    {
                        result.TimedOut = true;
                        Log.Warn("process timed out after " + timeoutMs + " ms: " + result.CommandLine);

                        // Kill the whole tree while the parent still exists, otherwise
                        // taskkill can no longer discover the children.
                        KillTree(process.Id);

                        try
                        {
                            process.Kill();
                        }
                        catch (Exception ex)
                        {
                            Log.Warn("kill failed for " + result.CommandLine + ": " + ex.Message);
                        }

                        try
                        {
                            process.WaitForExit(3000);
                        }
                        catch
                        {
                            // Ignore.
                        }
                    }

                    try
                    {
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("reading process output failed: " + ex.Message);
                    }

                    result.StdOut = Decode(stdoutTask);
                    result.StdErr = Decode(stderrTask);
                    result.ExitCode = result.TimedOut ? -1 : process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                result.ExitCode = -1;
                result.StdErr = ex.Message;
                Log.Warn("failed to run " + result.CommandLine + ": " + ex.Message);
            }

            return result;
        }

        private static string Decode(Task<byte[]> task)
        {
            if (task == null || task.Status != TaskStatus.RanToCompletion)
            {
                return string.Empty;
            }

            byte[] bytes = task.Result;
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            int offset = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
            }

            try
            {
                return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
            }
            catch (DecoderFallbackException)
            {
                try
                {
                    Encoding encoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                    return encoding.GetString(bytes, offset, bytes.Length - offset);
                }
                catch
                {
                    return Encoding.Default.GetString(bytes, offset, bytes.Length - offset);
                }
            }
        }

        private static byte[] ReadAll(Stream stream)
        {
            using (var memory = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    memory.Write(buffer, 0, read);
                }

                return memory.ToArray();
            }
        }

        private static void KillTree(int processId)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = "/PID " + processId.ToString(CultureInfo.InvariantCulture) + " /T /F",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process killer = Process.Start(startInfo))
                {
                    if (killer != null)
                    {
                        if (killer.WaitForExit(5000))
                        {
                            try
                            {
                                // Drain the pipes so taskkill diagnostics never reach our
                                // --json stdout and the child cannot block on a full pipe.
                                killer.StandardOutput.ReadToEnd();
                                killer.StandardError.ReadToEnd();
                            }
                            catch
                            {
                                // Ignore cleanup diagnostics.
                            }
                        }
                        else
                        {
                            try
                            {
                                killer.Kill();
                            }
                            catch
                            {
                                // Ignore.
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("taskkill failed for pid " + processId + ": " + ex.Message);
            }
        }

        private static string QuoteForDisplay(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.IndexOf(' ') >= 0 ? "\"" + value + "\"" : value;
        }
    }
}
