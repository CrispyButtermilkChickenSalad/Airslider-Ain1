using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml.Serialization;

namespace Airslider
{
    [Serializable]
    public class LightingJournal
    {
        public string ShimPath;
        public string ShimConfig;
        public string GamePath;
        public string GameConfig;
        public string PreviousMode;
        public int PreviousShimPort;
        public bool PreviousGameEnabled;
        public int PreviousGamePort;
        public int RoutePort;
        public bool WasRunning;
    }

    sealed class LightingRoute
    {
        readonly string journalPath;
        readonly int port;
        LightingJournal journal;
        TrackedGame game;

        public LightingRoute(string journalPath, int port)
        {
            this.journalPath = journalPath;
            this.port = port;
        }

        public bool Active { get { return game != null; } }
        public bool NeedsRecovery { get { return File.Exists(journalPath); } }
        public bool GameExited { get { return game != null && game.ActiveProcesses == 0; } }

        static Dictionary<string, object> ReadJson(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Required configuration not found.", path);
            var value = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
            if (value == null) throw new InvalidDataException("Expected a JSON object in " + path);
            return value;
        }

        static Dictionary<string, object> ObjectAt(Dictionary<string, object> value, string name)
        {
            object child;
            if (!value.TryGetValue(name, out child) || !(child is Dictionary<string, object>))
                throw new InvalidDataException("Missing JSON object: " + name);
            return (Dictionary<string, object>)child;
        }

        static T Required<T>(Dictionary<string, object> value, string name)
        {
            object item;
            if (!value.TryGetValue(name, out item) || !(item is T))
                throw new InvalidDataException("Missing or invalid configuration value: " + name);
            return (T)item;
        }

        static void WriteJson(string path, Dictionary<string, object> value)
        {
            string temporary = path + ".airslider.tmp";
            if (File.Exists(temporary)) throw new IOException("Temporary file already exists: " + temporary);
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(value), new UTF8Encoding(false));
            try { File.Replace(temporary, path, null); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        void SaveJournal()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(journalPath));
            using (var stream = new FileStream(journalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                new XmlSerializer(typeof(LightingJournal)).Serialize(stream, journal);
        }

        static Process FindShim(string path)
        {
            string expected = Path.GetFullPath(path);
            Process found = null;
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                string actual;
                try { actual = process.MainModule.FileName; }
                catch { process.Dispose(); if (found != null) found.Dispose(); throw new InvalidOperationException("Cannot verify a running shim process. No process was stopped."); }
                if (!String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase) || found != null)
                {
                    process.Dispose();
                    if (found != null) found.Dispose();
                    throw new InvalidOperationException("Another shim instance is running. Close it before changing the lighting route.");
                }
                found = process;
            }
            return found;
        }

        static void StopShim(string path)
        {
            using (Process process = FindShim(path))
            {
                if (process == null) return;
                process.Kill();
                if (!process.WaitForExit(10000)) throw new InvalidOperationException("The selected shim did not exit.");
            }
        }

        static Process StartShim(string path)
        {
            var process = Process.Start(Logic.StartInfo(path));
            if (process == null) throw new InvalidOperationException("Could not start the selected shim.");
            return process;
        }

        static void RequireNoGame(string gamePath)
        {
            string root = Path.GetDirectoryName(Path.GetFullPath(gamePath));
            string core = Path.Combine(root, @"core\bin\app.exe");
            foreach (string path in new[] { Path.GetFullPath(gamePath), core })
                foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                    using (process)
                    {
                        string actual;
                        try { actual = process.MainModule.FileName; }
                        catch { throw new InvalidOperationException("Cannot verify whether UMIGURI is running."); }
                        if (String.Equals(path, actual, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Close UMIGURI before changing or restoring its lighting route.");
                    }
        }

        public void Start(string shimPath, string shimConfig, string gamePath, string gameConfig)
        {
            if (NeedsRecovery) throw new InvalidOperationException("A previous lighting handoff needs recovery before another launch.");
            Logic.StartInfo(shimPath);
            Logic.StartInfo(gamePath);
            if (!String.Equals(Path.GetExtension(gamePath), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Automatic UMIGURI lighting requires its launcher .exe.");
            RequireNoGame(gamePath);
            var shim = ReadJson(shimConfig);
            var led = ObjectAt(ObjectAt(ReadJson(gameConfig), "devices"), "led_controller");
            Required<string>(shim, "deviceMode");
            Required<string>(shim, "outputMode");
            Required<bool>(shim, "ledFaster");
            var savedMode = Required<string>(shim, "ledMode");
            int savedShimPort = Required<int>(shim, "ledUmgrWebsocketPort");
            bool savedEnabled = Required<bool>(led, "enabled");
            int savedGamePort = Required<int>(led, "port");
            int owner = TcpOwner.Listener(port);
            bool running;
            using (var process = FindShim(shimPath))
            {
                running = process != null;
                if (owner != 0 && (process == null || owner != process.Id))
                    throw new InvalidOperationException("The UMIGURI lighting port is already in use by another process.");
            }
            journal = new LightingJournal {
                ShimPath = Path.GetFullPath(shimPath), ShimConfig = Path.GetFullPath(shimConfig),
                GamePath = Path.GetFullPath(gamePath), GameConfig = Path.GetFullPath(gameConfig),
                PreviousMode = savedMode, PreviousShimPort = savedShimPort,
                PreviousGameEnabled = savedEnabled, PreviousGamePort = savedGamePort,
                RoutePort = port, WasRunning = running
            };
            SaveJournal();
            try
            {
                StopShim(journal.ShimPath);
                shim = ReadJson(journal.ShimConfig);
                if (Required<string>(shim, "ledMode") != journal.PreviousMode ||
                    Required<int>(shim, "ledUmgrWebsocketPort") != journal.PreviousShimPort)
                    throw new InvalidOperationException("Shim lighting settings changed during handoff; automatic recovery requires review.");
                shim["ledMode"] = "umgr-websocket";
                shim["ledUmgrWebsocketPort"] = port;
                WriteJson(journal.ShimConfig, shim);
                var gameSettings = ReadJson(journal.GameConfig);
                led = ObjectAt(ObjectAt(gameSettings, "devices"), "led_controller");
                if (Required<bool>(led, "enabled") != journal.PreviousGameEnabled ||
                    Required<int>(led, "port") != journal.PreviousGamePort)
                    throw new InvalidOperationException("UMIGURI lighting settings changed during handoff; automatic recovery requires review.");
                led["enabled"] = true;
                led["port"] = port;
                WriteJson(journal.GameConfig, gameSettings);
                using (Process started = StartShim(journal.ShimPath))
                {
                    bool ready = false;
                    for (int i = 0; i < 100; i++)
                    {
                        if (started.HasExited) throw new InvalidOperationException("The shim exited while starting.");
                        if (TcpOwner.Listener(port) == started.Id) { ready = true; break; }
                        Thread.Sleep(100);
                    }
                    if (!ready) throw new InvalidOperationException("The selected shim did not open the UMIGURI websocket port.");
                }
                game = TrackedGame.Start(journal.GamePath);
            }
            catch (Exception ex)
            {
                try { Restore(); }
                catch (Exception recovery) { throw new InvalidOperationException("Lighting setup failed: " + ex.Message + "\nRecovery also failed: " + recovery.Message + "\nThe recovery record was retained.", ex); }
                throw;
            }
        }

        public void Restore()
        {
            if (game != null)
            {
                if (game.ActiveProcesses != 0) throw new InvalidOperationException("UMIGURI is still running.");
                game.Dispose();
                game = null;
            }
            if (journal == null)
            {
                using (var stream = File.OpenRead(journalPath))
                    journal = (LightingJournal)new XmlSerializer(typeof(LightingJournal)).Deserialize(stream);
            }
            RequireNoGame(journal.GamePath);
            var shim = ReadJson(journal.ShimConfig);
            var gameSettings = ReadJson(journal.GameConfig);
            var led = ObjectAt(ObjectAt(gameSettings, "devices"), "led_controller");
            string mode = Required<string>(shim, "ledMode");
            int shimPort = Required<int>(shim, "ledUmgrWebsocketPort");
            bool enabled = Required<bool>(led, "enabled");
            int gamePort = Required<int>(led, "port");
            if ((mode != "umgr-websocket" && mode != journal.PreviousMode) ||
                (shimPort != journal.RoutePort && shimPort != journal.PreviousShimPort) ||
                (enabled != true && enabled != journal.PreviousGameEnabled) ||
                (gamePort != journal.RoutePort && gamePort != journal.PreviousGamePort))
                throw new InvalidOperationException("A lighting setting changed during the handoff; restore it manually instead of overwriting it.");
            StopShim(journal.ShimPath);
            shim = ReadJson(journal.ShimConfig);
            mode = Required<string>(shim, "ledMode");
            shimPort = Required<int>(shim, "ledUmgrWebsocketPort");
            if ((mode != "umgr-websocket" && mode != journal.PreviousMode) ||
                (shimPort != journal.RoutePort && shimPort != journal.PreviousShimPort))
                throw new InvalidOperationException("Shim lighting settings changed during recovery; they were not overwritten.");
            shim["ledMode"] = journal.PreviousMode;
            shim["ledUmgrWebsocketPort"] = journal.PreviousShimPort;
            WriteJson(journal.ShimConfig, shim);
            led["enabled"] = journal.PreviousGameEnabled;
            led["port"] = journal.PreviousGamePort;
            WriteJson(journal.GameConfig, gameSettings);
            if (journal.WasRunning) using (Process restored = StartShim(journal.ShimPath))
            {
                Thread.Sleep(500);
                if (restored.HasExited) throw new InvalidOperationException("The restored shim exited; the recovery record was retained.");
            }
            File.Delete(journalPath);
            journal = null;
        }
    }

    static class TcpOwner
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, int reserved);

        public static int Listener(int port)
        {
            int size = 0;
            uint result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 3, 0);
            if (result != 122) throw new InvalidOperationException("Could not inspect TCP listeners: " + result);
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                result = GetExtendedTcpTable(buffer, ref size, false, 2, 3, 0);
                if (result != 0) throw new InvalidOperationException("Could not inspect TCP listeners: " + result);
                int count = Marshal.ReadInt32(buffer);
                for (int i = 0; i < count; i++)
                {
                    int row = 4 + i * 24;
                    int actual = (ushort)IPAddress.NetworkToHostOrder((short)Marshal.ReadInt32(buffer, row + 8));
                    if (actual == port) return Marshal.ReadInt32(buffer, row + 20);
                }
                return 0;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    sealed class TrackedGame : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int cb;
            public string reserved, desktop, title;
            public int x, y, xSize, ySize, xChars, yChars, fill, flags;
            public short show, reserved2;
            public IntPtr reservedPtr, input, output, error;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation { public IntPtr process, thread; public int processId, threadId; }
        [StructLayout(LayoutKind.Sequential)]
        struct Accounting
        {
            public long totalUser, totalKernel, periodUser, periodKernel;
            public int pageFaults, totalProcesses, activeProcesses, terminatedProcesses;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcess(string app, StringBuilder command, IntPtr processAttrs, IntPtr threadAttrs, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation info);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int type, out Accounting info, int size, IntPtr length);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        IntPtr handle;

        public static TrackedGame Start(string path)
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            var startup = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)) };
            ProcessInformation info;
            if (!CreateProcess(path, new StringBuilder("\"" + path + "\""), IntPtr.Zero, IntPtr.Zero, false, 4, IntPtr.Zero, Path.GetDirectoryName(path), ref startup, out info))
            {
                CloseHandle(job);
                throw new System.ComponentModel.Win32Exception();
            }
            try
            {
                if (!AssignProcessToJobObject(job, info.process) || ResumeThread(info.thread) == 0xffffffff)
                {
                    int error = Marshal.GetLastWin32Error();
                    TerminateProcess(info.process, 1);
                    CloseHandle(job);
                    throw new System.ComponentModel.Win32Exception(error, "Could not track the UMIGURI process tree.");
                }
                return new TrackedGame { handle = job };
            }
            finally { CloseHandle(info.thread); CloseHandle(info.process); }
        }

        public int ActiveProcesses
        {
            get
            {
                Accounting info;
                if (!QueryInformationJobObject(handle, 1, out info, Marshal.SizeOf(typeof(Accounting)), IntPtr.Zero))
                    throw new System.ComponentModel.Win32Exception();
                return info.activeProcesses;
            }
        }

        public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }
    }
}
