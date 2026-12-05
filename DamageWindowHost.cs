using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace NineKings
{
    internal static class DamageWindowHost
    {
        private static readonly object Gate = new object();
        private static readonly HashSet<string> Loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<DamageLedger.Cell> Allies = new List<DamageLedger.Cell>();
        private static readonly List<DamageLedger.Cell> Enemies = new List<DamageLedger.Cell>();
        private static int _started;
        private static bool _failed;
        private static bool _haveVisible;
        private static bool _lastVisible;
        private static string _desktopDir;
        private static MethodInfo _setVisible;
        private static MethodInfo _apply;
        private static PropertyInfo _lastError;

        internal static void Sync(bool visible)
        {
            EnsureStarted();
            if (_failed)
                return;

            if (!_haveVisible || _lastVisible != visible)
            {
                _haveVisible = true;
                _lastVisible = visible;
                Invoke(_setVisible, new object[] { visible });
            }

            Publish();
        }

        private static void EnsureStarted()
        {
            if (System.Threading.Interlocked.Exchange(ref _started, 1) != 0)
                return;

            try
            {
                _desktopDir = FindDesktopPack();
                if (_desktopDir == null)
                {
                    Fail("The .NET 6 Desktop Runtime is not installed, so the damage window stays closed.");
                    return;
                }

                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                AssemblyLoadContext.Default.Resolving += ResolveContext;
                string path = WindowDllPath();
                if (!File.Exists(path))
                {
                    Fail("DamageWindow.dll was not found at " + path);
                    return;
                }

                Assembly window = Assembly.LoadFrom(path);
                Type view = window.GetType("NineKings.DamageWindow.DamageView");
                if (view == null)
                {
                    Fail("DamageWindow.dll does not contain DamageView.");
                    return;
                }

                _setVisible = view.GetMethod("SetVisible");
                _apply = view.GetMethod("Apply");
                _lastError = view.GetProperty("LastError");
                MethodInfo start = view.GetMethod("Start");
                if (_setVisible == null || _apply == null || start == null)
                {
                    Fail("DamageView is missing Start, SetVisible, or Apply.");
                    return;
                }

                FieldInfo report = view.GetField("Report");
                if (report != null)
                    report.SetValue(null, (Action<string>)(message => NineKingsPlugin.LogSource?.LogInfo(message)));

                start.Invoke(null, null);
                NineKingsPlugin.LogSource?.LogInfo("Damage window loaded from " + _desktopDir);
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        private static void Publish()
        {
            if (_apply == null)
                return;

            if (_lastError != null && _lastError.GetValue(null) is string error && error.Length > 0)
            {
                Fail(error);
                return;
            }

            DamageLedger.Copy(Allies, Enemies);
            string[] allyReceivers = new string[Allies.Count];
            string[] allyAuthors = new string[Allies.Count];
            double[] allyAmounts = new double[Allies.Count];
            for (int i = 0; i < Allies.Count; i++)
            {
                allyReceivers[i] = Allies[i].Receiver;
                allyAuthors[i] = Allies[i].Author;
                allyAmounts[i] = Allies[i].Amount;
            }

            string[] enemyReceivers = new string[Enemies.Count];
            string[] enemyAuthors = new string[Enemies.Count];
            double[] enemyAmounts = new double[Enemies.Count];
            for (int i = 0; i < Enemies.Count; i++)
            {
                enemyReceivers[i] = Enemies[i].Receiver;
                enemyAuthors[i] = Enemies[i].Author;
                enemyAmounts[i] = Enemies[i].Amount;
            }

            TroopPanel.CopyRoster(out string header, out string allyCaption, out string enemyCaption, out string[] allyCells, out string[] enemyCells);
            Invoke(_apply, new object[]
            {
                allyReceivers, allyAuthors, allyAmounts,
                enemyReceivers, enemyAuthors, enemyAmounts,
                header, allyCaption, enemyCaption, allyCells, enemyCells
            });
        }

        private static void Invoke(MethodInfo method, object[] args)
        {
            if (method == null)
                return;
            try
            {
                method.Invoke(null, args);
            }
            catch (Exception ex)
            {
                Fail(ex.InnerException == null ? ex.ToString() : ex.InnerException.ToString());
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            return LoadDesktop(new AssemblyName(args.Name));
        }

        private static Assembly ResolveContext(AssemblyLoadContext context, AssemblyName name)
        {
            return LoadDesktop(name);
        }

        private static Assembly LoadDesktop(AssemblyName name)
        {
            if (_failed || name == null || string.IsNullOrEmpty(name.Name) || string.IsNullOrEmpty(_desktopDir))
                return null;

            string file = Path.Combine(_desktopDir, name.Name + ".dll");
            if (!File.Exists(file))
                return null;

            lock (Gate)
            {
                if (!Loading.Add(name.Name))
                    return null;
            }

            try
            {
                return Assembly.LoadFrom(file);
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning("Could not load " + name.Name + " from the .NET 6 desktop pack: " + ex.Message);
                return null;
            }
            finally
            {
                lock (Gate)
                    Loading.Remove(name.Name);
            }
        }

        private static string FindDesktopPack()
        {
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet",
                "shared",
                "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(root))
                return null;

            string best = null;
            Version bestVersion = null;
            foreach (string dir in Directory.GetDirectories(root))
            {
                if (!Version.TryParse(Path.GetFileName(dir), out Version version) || version.Major != 6)
                    continue;
                if (bestVersion == null || version > bestVersion)
                {
                    bestVersion = version;
                    best = dir;
                }
            }

            return best;
        }

        private static string WindowDllPath()
        {
            string plugins = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string bepinex = Path.GetDirectoryName(plugins);
            return Path.Combine(bepinex, "ninekings", "DamageWindow.dll");
        }

        private static void Fail(string message)
        {
            if (_failed)
                return;
            _failed = true;
            NineKingsPlugin.LogSource?.LogWarning(message);
        }
    }
}
