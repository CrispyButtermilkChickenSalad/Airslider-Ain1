using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;

class MockProcess
{
    static int Main(string[] args)
    {
#if MOCK_SHIM
        string path = Environment.GetEnvironmentVariable("AIRSLIDER_TEST_SHIM_CONFIG");
        var config = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path));
        if ((string)config["ledMode"] == "umgr-websocket")
        {
            if (Environment.GetEnvironmentVariable("AIRSLIDER_TEST_SHIM_FAIL") == "1") return 7;
            var listener = new TcpListener(IPAddress.Loopback, (int)config["ledUmgrWebsocketPort"]);
            listener.Start();
            Thread.Sleep(30000);
            listener.Stop();
        }
        else Thread.Sleep(30000);
#else
        if (args.Length == 0)
        {
            Process.Start(new ProcessStartInfo {
                FileName = Process.GetCurrentProcess().MainModule.FileName,
                Arguments = "child",
                UseShellExecute = false
            });
        }
        else
        {
            Thread.Sleep(2500);
            File.WriteAllText(Environment.GetEnvironmentVariable("AIRSLIDER_TEST_GAME_MARKER"), "child finished");
        }
#endif
        return 0;
    }
}
