using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Web.Script.Serialization;

namespace Airslider
{
    static class RouteTest
    {
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        static Dictionary<string, object> Read(string path)
        {
            return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path));
        }
        static void Write(string path, Dictionary<string, object> data)
        {
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(data));
        }
        static Dictionary<string, object> Led(Dictionary<string, object> root)
        {
            return (Dictionary<string, object>)((Dictionary<string, object>)root["devices"])["led_controller"];
        }
        static void StopMock(string path)
        {
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                using (process)
                    if (String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
        }

        public static int Run(string directory, string shimPath, string gamePath, int port)
        {
            string shimConfig = Path.Combine(directory, "shim.json");
            string gameConfig = Path.Combine(directory, "game.json");
            string journal = Path.Combine(directory, "journal.xml");
            string marker = Path.Combine(directory, "child-finished.txt");
            Environment.SetEnvironmentVariable("AIRSLIDER_TEST_SHIM_CONFIG", shimConfig);
            Environment.SetEnvironmentVariable("AIRSLIDER_TEST_GAME_MARKER", marker);
            try
            {
                File.WriteAllText(shimConfig, "{\"deviceMode\":\"openithm\",\"outputMode\":\"none\",\"ledFaster\":false,\"ledMode\":\"reactive-16\",\"ledUmgrWebsocketPort\":7001,\"openithmSerialPort\":\"COM-test\",\"extra\":42}");
                File.WriteAllText(gameConfig, "{\"devices\":{\"led_controller\":{\"enabled\":false,\"port\":8090}},\"other\":\"keep\"}");
                using (var initial = Process.Start(Logic.StartInfo(shimPath)))
                {
                    Thread.Sleep(300);
                    Check(!initial.HasExited, "initial mock shim");
                }
                var busy = new TcpListener(IPAddress.Loopback, port);
                busy.Start();
                try
                {
                    bool rejected = false;
                    try { new LightingRoute(journal, port).Start(shimPath, shimConfig, gamePath, gameConfig); }
                    catch (InvalidOperationException) { rejected = true; }
                    Check(rejected && !File.Exists(journal), "busy port must be rejected before changes");
                    Check((string)Read(shimConfig)["ledMode"] == "reactive-16", "busy port preserved shim config");
                }
                finally { busy.Stop(); }
                var route = new LightingRoute(journal, port);
                route.Start(shimPath, shimConfig, gamePath, gameConfig);
                var activeShim = Read(shimConfig);
                var activeGame = Read(gameConfig);
                Check((string)activeShim["ledMode"] == "umgr-websocket" && (int)activeShim["ledUmgrWebsocketPort"] == port, "shim route");
                Check((bool)Led(activeGame)["enabled"] && (int)Led(activeGame)["port"] == port, "game route");
                Process[] running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(shimPath));
                Check(running.Length == 1 && TcpOwner.Listener(port) == running[0].Id, "one selected shim owns the listener");
                foreach (Process process in running) process.Dispose();
                Check(route.Active && !route.GameExited, "child process is tracked");
                activeShim["extra"] = 99;
                activeGame["other"] = "changed";
                Write(shimConfig, activeShim);
                Write(gameConfig, activeGame);
                for (int i = 0; i < 80 && !route.GameExited; i++) Thread.Sleep(100);
                Check(route.GameExited && File.Exists(marker), "waited for child process");
                route.Restore();
                var restoredShim = Read(shimConfig);
                var restoredGame = Read(gameConfig);
                Check((string)restoredShim["ledMode"] == "reactive-16" && (int)restoredShim["ledUmgrWebsocketPort"] == 7001, "shim restored");
                Check(!(bool)Led(restoredGame)["enabled"] && (int)Led(restoredGame)["port"] == 8090, "game restored");
                Check((int)restoredShim["extra"] == 99 && (string)restoredGame["other"] == "changed", "unrelated changes preserved");
                Check(!File.Exists(journal), "journal removed on successful restoration");
                Environment.SetEnvironmentVariable("AIRSLIDER_TEST_SHIM_FAIL", "1");
                bool failed = false;
                try { new LightingRoute(journal, port).Start(shimPath, shimConfig, gamePath, gameConfig); }
                catch { failed = true; }
                Check(failed && !File.Exists(journal), "shim startup failure rolls back");
                Check((string)Read(shimConfig)["ledMode"] == "reactive-16" && !(bool)Led(Read(gameConfig))["enabled"], "failed setup restores both configs");
                Environment.SetEnvironmentVariable("AIRSLIDER_TEST_SHIM_FAIL", null);
                StopMock(shimPath);
                var recovery = new LightingRoute(journal, port);
                recovery.Start(shimPath, shimConfig, gamePath, gameConfig);
                var changed = Read(shimConfig);
                changed["ledMode"] = "rainbow";
                Write(shimConfig, changed);
                for (int i = 0; i < 80 && !recovery.GameExited; i++) Thread.Sleep(100);
                Check(recovery.GameExited, "second mock game exited");
                bool refused = false;
                try { recovery.Restore(); } catch (InvalidOperationException) { refused = true; }
                Check(refused && File.Exists(journal), "conflicting change kept for manual recovery");
                changed["ledMode"] = "umgr-websocket";
                Write(shimConfig, changed);
                recovery.Restore();
                Check(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(shimPath)).Length == 0, "previously stopped shim stays stopped");
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
                return 1;
            }
            finally { StopMock(shimPath); }
        }
    }
}
