using System;
using System.IO;
using System.Text;

namespace Sleeper
{
    internal static class ConsoleHost
    {
        private static bool _initialized;

        public static bool HasConsole
        {
            get
            {
                try
                {
                    return NativeMethods.GetConsoleWindow() != IntPtr.Zero;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static void AttachForCli()
        {
            try
            {
                if (!HasConsole)
                {
                    NativeMethods.AttachConsole(NativeMethods.AttachParentProcess);
                }

                SetupWriters();
                _initialized = true;
            }
            catch
            {
                // A WinExe without a console is a valid tray/startup/URL launch.
            }
        }

        public static void Ensure()
        {
            if (!_initialized)
            {
                AttachForCli();
            }
        }

        public static bool IsInteractive
        {
            get { return HasConsole; }
        }

        private static void SetupWriters()
        {
            if (HasConsole)
            {
                try
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                }
                catch
                {
                    // Older consoles may reject UTF-8; fall back to the default encoding.
                }
            }

            try
            {
                Stream stdout = Console.OpenStandardOutput();
                if (stdout != null && !ReferenceEquals(stdout, Stream.Null))
                {
                    var writer = new StreamWriter(stdout, new UTF8Encoding(false)) { AutoFlush = true };
                    Console.SetOut(writer);
                }
            }
            catch
            {
                // Keep the default writer.
            }

            try
            {
                Stream stderr = Console.OpenStandardError();
                if (stderr != null && !ReferenceEquals(stderr, Stream.Null))
                {
                    var writer = new StreamWriter(stderr, new UTF8Encoding(false)) { AutoFlush = true };
                    Console.SetError(writer);
                }
            }
            catch
            {
                // Keep the default writer.
            }
        }
    }
}
