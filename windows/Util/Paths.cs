using System;
using System.IO;
using System.Reflection;

namespace Sleeper
{
    internal static class Paths
    {
        public static string Home
        {
            get
            {
                string overrideHome = Environment.GetEnvironmentVariable("SLEEPER_HOME");
                if (!string.IsNullOrWhiteSpace(overrideHome))
                {
                    return Path.GetFullPath(overrideHome.Trim());
                }

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(appData))
                {
                    appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        "AppData", "Roaming");
                }

                return Path.Combine(appData, "Sleeper");
            }
        }

        public static string ConfigFile
        {
            get
            {
                string overrideConfig = Environment.GetEnvironmentVariable("SLEEPER_CONFIG");
                if (!string.IsNullOrWhiteSpace(overrideConfig))
                {
                    return Path.GetFullPath(overrideConfig.Trim());
                }

                return Path.Combine(Home, "config.json");
            }
        }

        public static string StateFile
        {
            get { return Path.Combine(Home, "state.json"); }
        }

        public static string LogFile
        {
            get { return Path.Combine(Home, "sleeper.log"); }
        }

        public static string ExecutablePath
        {
            get
            {
                try
                {
                    string path = ProcessPath();
                    if (!string.IsNullOrEmpty(path))
                    {
                        return Path.GetFullPath(path);
                    }
                }
                catch
                {
                    // Fall through to the assembly location.
                }

                try
                {
                    string location = Assembly.GetExecutingAssembly().Location;
                    if (!string.IsNullOrEmpty(location))
                    {
                        return Path.GetFullPath(location);
                    }
                }
                catch
                {
                    // Ignore and use the raw command line below.
                }

                string[] args = Environment.GetCommandLineArgs();
                return args.Length > 0 ? Path.GetFullPath(args[0]) : "sleeper.exe";
            }
        }

        private static string ProcessPath()
        {
            using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
            {
                return process.MainModule != null ? process.MainModule.FileName : null;
            }
        }

        public static string EnsureHome()
        {
            string home = Home;
            Directory.CreateDirectory(home);
            return home;
        }

        public static string EnsureStateDirectory()
        {
            return EnsureDirectory(Path.GetDirectoryName(StateFile));
        }

        public static string EnsureConfigDirectory()
        {
            return EnsureDirectory(Path.GetDirectoryName(ConfigFile));
        }

        public static string EnsureDirectory(string directory)
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return directory;
        }
    }
}
