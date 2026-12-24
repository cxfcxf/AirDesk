using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

// An optional helper holds only a dynamic rule, scoped to this receiver, LAN and adapter.
// The helper receives no shell input from the UI, the network or saved settings.
internal sealed class SessionAccess : IDisposable {
    readonly string key=Guid.NewGuid().ToString("N");
    readonly EventWaitHandle want,live,quit;
    Process watcher;
    internal readonly int InterfaceIndex;

    internal SessionAccess(int index) {
        InterfaceIndex=index;
        string root=@"Local\AirDesk."+key;
        want=new EventWaitHandle(false,EventResetMode.ManualReset,root+".want");
        live=new EventWaitHandle(false,EventResetMode.ManualReset,root+".live");
        quit=new EventWaitHandle(false,EventResetMode.ManualReset,root+".quit");
    }
    internal bool Active { get { return watcher!=null && !watcher.HasExited && live.WaitOne(0); } }
    internal async Task Enable() {
        if (watcher==null || watcher.HasExited) {
            if (watcher!=null) watcher.Dispose();
            live.Reset();
            string script;
            using (var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("SessionFirewall.ps1")))
                script=reader.ReadToEnd();
            using (var host=Process.GetCurrentProcess()) {
                script=script.Replace("OWNER_PID",host.Id.ToString()).Replace("OWNER_TIME",host.StartTime.ToFileTimeUtc().ToString())
                             .Replace("LINK_INDEX",InterfaceIndex.ToString()).Replace("SESSION_KEY",key);
            }
            string system=Environment.SystemDirectory;
            var psi=new ProcessStartInfo(Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -Command \""+script+"\"") {
                WorkingDirectory=system, Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden
            };
            watcher=Process.Start(psi);
        }
        want.Set();
        for (int i=0;i<150 && watcher!=null;i++) {
            if (watcher.HasExited) {
                int code=watcher.ExitCode;
                throw new InvalidOperationException(code==34 ? "Select a trusted Private network to use temporary access." :
                    "Windows could not enable temporary access (code "+code+").");
            }
            if (live.WaitOne(0)) return;
            await Task.Delay(100);
        }
        throw new InvalidOperationException("Windows did not confirm temporary access. Try again.");
    }
    internal void Disable() { want.Reset(); }
    public void Dispose() {
        want.Reset(); quit.Set();
        if (watcher!=null) { watcher.Dispose(); watcher=null; }
        want.Dispose();live.Dispose();quit.Dispose();
    }
}
