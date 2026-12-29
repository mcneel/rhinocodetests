using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using System.Diagnostics;
using System.Threading;

using NUnit.Framework;

using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Languages;
using Rhino.Runtime.Code.Logging;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Storage;

namespace RhinoCodePlatform.Rhino3D.Tests
{
    [SetUpFixture]
    public sealed class SetupFixture : Rhino.Testing.Fixtures.RhinoSetupFixture
    {
        public const string RHINOCODE_LOG_LEVEL_ENVVAR = "RHINOCODE_LOG_LEVEL";
        public const string RHINOCODE_PYTHON_VENV_PREFIX = "test_";

        public static bool LOAD_COMPUTE { get; set; } = false;

        static readonly TestSettings s_settings;

        static SetupFixture()
        {
            string settingsFile = Rhino.Testing.Configs.Current.SettingsFile;

            if (File.Exists(settingsFile))
            {
                try
                {
                    XmlSerializer serializer = new(typeof(TestSettings));
                    s_settings = Rhino.Testing.Configs.Deserialize<TestSettings>(serializer, settingsFile);
                    s_settings.TestFilesDirectory =
                        Path.GetFullPath(Path.Combine(Rhino.Testing.Configs.Current.SettingsDir, s_settings.TestFilesDirectory));

                    return;
                }
                catch (Exception) { }
            }

            s_settings = new TestSettings();
        }

        public static bool TryGetTestFiles(out string filesDir)
        {
            filesDir = default;

            if (Directory.Exists(s_settings.TestFilesDirectory))
            {
                filesDir = s_settings.TestFilesDirectory;
                return true;
            }

            return false;
        }

        public override void OneTimeSetup()
        {
            // hops tests only run on Windows, so leave the user's settings alone elsewhere
            if (OperatingSystem.IsWindows())
                PatchHopsConfigs();

            base.OneTimeSetup();

            if (!Directory.Exists(Rhino.Testing.Configs.Current.RhinoSystemDir))
            {
                throw new DirectoryNotFoundException(Rhino.Testing.Configs.Current.RhinoSystemDir);
            }

            LoadRhinoCode();
            LoadLanguages();
            InvokeOnUI(LoadRhinoPlugins);
            LoadGrasshopperPlugins();
            LoadGrasshopper2Plugins();

            StartComputeInstance();

            // the shared pip folder is not writable on macOS
            if (OperatingSystem.IsWindows())
                PatchPIPConfigs();

            // test runners start in different folders, but test scripts expect this one
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        }

        /// <summary>
        /// Runs the action on Rhino's main thread. Use the InvokeOnUI attribute for whole tests, unless they are async.
        /// </summary>
        public static void InvokeOnUI(Action action)
        {
#if WINDOWS
            action();
#else
            Rhino.Testing.RhinoLauncher.Current.InvokeOnUI(action);
#endif
        }

        public override void OneTimeTearDown()
        {
            base.OneTimeTearDown();

            s_compute?.Kill();
        }

        sealed class TestContextStatusResponder : LanguageQueryResponder
        {
            public override void LoadProgressChanged(LanguageLoadProgressReport value)
            {
                if (value.IsComplete)
                    TestContext.Progress.WriteLine($"Loading Languages Complete");
                else
                    TestContext.Progress.WriteLine($"Loading {value.LanguageSpec} ...");
            }
            public override void StatusChanged(ILanguage language, ProgressChangedEventArgs args)
            {
                // e.g.
                // Initializing Python 3.9.10: 6% - Deploying runtime
                int progress = Convert.ToInt32(language.Status.Progress.Value * 100);
                if (progress < 100)
                    TestContext.Progress.WriteLine($"Initializing {language.Id.Name} {language.Id.Version}: {progress,3}% - {language.Status.Progress.Message}");
                else
                    TestContext.Progress.WriteLine($"Initializing {language.Id.Name} {language.Id.Version}: Complete");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        static void LoadRhinoCode()
        {
            if (Environment.GetEnvironmentVariable(RHINOCODE_LOG_LEVEL_ENVVAR) is string level)
            {
                LogLevel logLevel = (LogLevel)0xFF;

                switch (level)
                {
                    case "trace":
                        logLevel = LogLevel.Trace;
                        break;

                    case "debug":
                        logLevel = LogLevel.Debug;
                        break;

                    case "info":
                        logLevel = LogLevel.Info;
                        break;

                    case "warn":
                    case "warning":
                        logLevel = LogLevel.Warn;
                        break;

                    case "error":
                        logLevel = LogLevel.Error;
                        break;

                    case "exception":
                    case "critical":
                        logLevel = LogLevel.Critical;
                        break;
                }

                TestContext.Progress.WriteLine($"RhinoCode Log Level: {logLevel}");
                RhinoCode.Logger.MessageLogged += (_, a) =>
                {
                    if (a.Level >= logLevel)
                        TestContext.Progress.WriteLine(a.Message);
                };
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        static void LoadLanguages()
        {
            Registrar.StartScripting();
            RhinoCode.ReportProgressToConsole = true;

            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84389
            string netfwRefNuget = Path.Combine(RhinoCode.UserProfile, ".nuget", "packages", "microsoft.netframework.referenceassemblies.net48");
            if (Directory.Exists(netfwRefNuget))
            {
                Directory.Delete(netfwRefNuget, recursive: true);
            }

            RhinoCode.Languages.WaitStatusComplete(LanguageSpec.Any, new TestContextStatusResponder());
            foreach (ILanguage language in RhinoCode.Languages)
            {
                if (language.Status.IsErrored)
                {
                    throw new Exception($"Language init error | {RhinoCode.Logger.Text}");
                }

                TestContext.Progress.WriteLine($"Successfully Loaded {language.Id}");

                // cleanup all python 3 environments before running tests
                if (LanguageSpec.Python3.Matches(language.Id))
                {
                    IEnvirons environs = language.Environs;
                    foreach (IEnviron environ in environs.QueryEnvirons()
                                                         .Where(e => e.Id.StartsWith(RHINOCODE_PYTHON_VENV_PREFIX)))
                    {
                        environs.DeleteEnviron(environ);
                    }
                }
            }

            string libsCache = RhinoCode.Stage.LanguageLibraries.Directory;
            if (Directory.Exists(libsCache))
            {
                Directory.Delete(libsCache, true);
                Directory.CreateDirectory(libsCache);
            }

            string yaklibsCache = Path.Combine(RhinoCode.Directory, "libs-yak");
            if (Directory.Exists(yaklibsCache))
            {
                Directory.Delete(yaklibsCache, true);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        static void LoadRhinoPlugins()
        {
            string testPluginsPath = Path.GetFullPath(Path.Combine(s_settings.TestFilesDirectory, "rhinoPlugins"));

            if (Directory.Exists(testPluginsPath))
            {
                string libsdir = Path.Combine(testPluginsPath, "libs");
                if (Directory.Exists(libsdir))
                {
                    Directory.Delete(libsdir, true);
                }

                foreach (string rhpFile in Directory.GetFiles(testPluginsPath, "*.rhp", SearchOption.AllDirectories))
                {
                    TestContext.Progress.WriteLine($"Loading Rhino plugin: {rhpFile}");
                    Rhino.PlugIns.LoadPlugInResult res = Rhino.PlugIns.PlugIn.LoadPlugIn(rhpFile, out Guid _);
                    if (Rhino.PlugIns.LoadPlugInResult.Success != res)
                    {
                        string err = $"Error loading Rhino plugin {rhpFile}";
                        TestContext.Progress.WriteLine(err);
                        throw new Exception(err);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        static void LoadGrasshopperPlugins()
        {
            string testPluginsPath = Path.GetFullPath(Path.Combine(s_settings.TestFilesDirectory, "gh1Plugins"));

            if (Directory.Exists(testPluginsPath))
            {
                string libsdir = Path.Combine(testPluginsPath, "libs");
                if (Directory.Exists(libsdir))
                {
                    Directory.Delete(libsdir, true);
                }

                string[] ghaFiles = Directory.GetFiles(testPluginsPath, "*.gha", SearchOption.AllDirectories).ToArray();
                foreach (var ghaFile in ghaFiles)
                    TestContext.Progress.WriteLine($"Loading GH1 plugin: {ghaFile}");
                LoadGHA(ghaFiles);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        static void LoadGrasshopper2Plugins()
        {
        }

        static Process s_compute;

        static void StartComputeInstance()
        {
            if (!LOAD_COMPUTE)
            {
                return;
            }

            string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string hops = Path.Combine(appdata, "McNeel", "Rhinoceros", "packages", "8.0", "Hops");
            string hopsmanifest = Path.Combine(hops, "manifest.txt");
            string currenthops = Path.Combine(hops, File.ReadAllText(hopsmanifest).Trim());

            bool started = false;
            var token = new CancellationTokenSource();
            s_compute =
            RhinoCode.RunBackgroundProcess(
                                 Path.Combine(currenthops, "compute.geometry", "compute.geometry.exe"),
                                 $"-rhinosysdir:\"{Rhino.Testing.Configs.Current.RhinoSystemDir}\"",
                                 (object sender, DataReceivedEventArgs e) =>
                                 {
                                     if (e.Data is string line)
                                     {
                                         TestContext.Progress.WriteLine(line);
                                         started |= line.Contains("Application started.");
                                     }
                                 },
                                 (object sender, DataReceivedEventArgs e) =>
                                 {
                                     if (e.Data is string line)
                                     {
                                         TestContext.Progress.WriteLine(line);
                                     }
                                 },
                                 (ProcessStartInfo s) =>
                                 {
                                     s.EnvironmentVariables["RHINO_COMPUTE_DEBUG"] = "True";
                                 });

            // give compute enough time to launch, or break after 10
            int counter = 10;
            while (!started)
            {
                Thread.Sleep(1000);
                counter--;

                if (0 >= counter)
                {
                    break;
                }
            }

            if (s_compute.HasExited)
            {
                string err = $"Rhino.Compute launch failed with exit code {s_compute.ExitCode}";
                TestContext.Progress.WriteLine(err);
                throw new Exception(err);
            }
        }

        static void PatchHopsConfigs()
        {
            string userAppdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string ghAppdata = Path.Combine(userAppdata, "Grasshopper");
            string ghKernelCfgFile = Path.Combine(ghAppdata, "grasshopper_kernel.xml");

            const string HOPS_SERVER = "http://localhost:5000";
            const string HOPS_SERVER_CFG = $"<item name=\"Hops:Servers\" type_name=\"gh_string\" type_code=\"10\">{HOPS_SERVER}</item>";

            string ghKernelCfg;

            // if there is a setting file that contains an existing server config
            // lets override that (this is for local tests)
            Regex cfgFinder = new(@"\<item\s+name\s*=\s*""Hops:Servers""\s+type_name\s*=\s*""gh_string""\s+type_code\s*=\s*""10""\>.+\<\/item\>");
            if (File.Exists(ghKernelCfgFile)
                    && File.ReadAllText(ghKernelCfgFile) is string existingGhKernelCfg
                    && cfgFinder.IsMatch(existingGhKernelCfg))
            {
                ghKernelCfg = cfgFinder.Replace(existingGhKernelCfg, HOPS_SERVER_CFG);
            }

            // otherwise create a new settings file (this is for CI/CD test build)
            else
            {
                if (!Directory.Exists(ghAppdata))
                {
                    Directory.CreateDirectory(ghAppdata);
                }

                const string ghKernelCfgWithHops = $@"
<Fragment name=""Settings"">
  <items count=""1"">
    {HOPS_SERVER_CFG}
  </items>
</Fragment>
";
                ghKernelCfg = ghKernelCfgWithHops;
            }

            File.WriteAllText(ghKernelCfgFile, ghKernelCfg);
        }

        static void PatchPIPConfigs()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83985
            string pdata = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string pipdata = Path.Combine(pdata, "pip");

            pipdata.EnsureDirectory();

            string pipini = Path.Combine(pipdata, "pip.ini");
            File.WriteAllText(pipini, @"
[global]
user = true
");
        }
    }
}
