using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

class AirDesk {
    readonly Window window;
    readonly TextBox receiver;
    readonly Button toggle;
    readonly CheckBox sound, access;
    readonly MirrorWindow mirror;
    SessionAccess firewall;
    int interfaceIndex;
    bool closing;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    readonly string engine = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
    readonly string[] storage;
    Process child;
    DateTime started;
    bool ready, streaming;
    const uint Continuous=0x80000000, SystemRequired=1, DisplayRequired=2;
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    // Stream transitions and all cleanup paths run on the same WPF dispatcher thread.
    void SetStreaming(bool active) {
        window.Dispatcher.VerifyAccess();
        if (active==streaming) return;
        uint flags=active ? Continuous|DisplayRequired|SystemRequired : Continuous;
        if (SetThreadExecutionState(flags)!=0) streaming=active;
        else Find<TextBlock>("Network").Text="Windows could not update the display idle timer.";
    }
    string token, failure;
    T Find<T>(string id) where T: class { return (T)window.FindName(id); }
    static Brush ColorOf(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
    static bool Valid(string name) { return Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9 _-]{0,29}$"); }

    AirDesk(bool testing) {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        storage = testing
            ? new[] { Path.Combine(Directory.GetCurrentDirectory(),"test-cache"),
                      Path.Combine(Directory.GetCurrentDirectory(),"test-portable") }
            : new[] { String.IsNullOrEmpty(local) ? null : Path.Combine(local,"AirDesk"),
                      Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data") };
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            window = (Window)XamlReader.Load(stream);
        receiver = Find<TextBox>("Receiver");
        toggle = Find<Button>("Toggle");
        sound = Find<CheckBox>("Sound");
        access = Find<CheckBox>("Access");
        if (testing) access.IsChecked=false;
        mirror=new MirrorWindow();
        receiver.TextChanged += delegate { Find<Run>("Target").Text = receiver.Text.Trim().Length==0 ? "your receiver" : receiver.Text.Trim(); };
        LoadPreferences();
        toggle.Click += delegate { if (child == null) Start(); else Stop(); };
        window.Closing += delegate {
            closing=true;
            Stop();
            if (firewall!=null) firewall.Dispose();
            mirror.Close();
        };
        Find<Button>("Help").Click += delegate {
            MessageBox.Show(window, "Connect the PC and iPad to the same trusted network. Anyone who can reach this receiver can connect without a password.\n\n" +
                "Allow local devices asks for administrator approval once per app session. Start temporarily allows this receiver on the selected Private adapter for local IPv4 devices. Stop removes the rule. Close AirDesk to end the helper.\n\n"+
                "If the PC changes networks, stop the receiver and start it again. Keep this window open during mirroring.\n\n"+
                "Move the pointer over the video for the full-screen button. F11 or Alt+Enter switches modes. Esc exits full screen. To disconnect, tap Stop Mirroring on iPad. Protected video may appear black."+
                (String.IsNullOrEmpty(failure) ? "" : "\n\nLast error\n" + failure), "Connection help", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        timer.Tick += delegate {
            if (child == null) return;
            if (child.HasExited) { Fail("Receiver exited with code " + child.ExitCode + "."); return; }
            if (access.IsChecked==true && firewall!=null && !firewall.Active)
                Find<TextBlock>("Network").Text="Temporary access ended. Stop and start to restore it.";
            if (!ready && (DateTime.UtcNow-started).TotalSeconds > 25) Fail("The receiver took too long to start.");
        };
        Network();
        var body = Find<StackPanel>("Body");
        body.Measure(new Size(438,Double.PositiveInfinity));
        double scale = Math.Min(1, (SystemParameters.WorkArea.Height-105)/body.DesiredSize.Height);
        if (scale < 1 && scale > 0) {
            body.LayoutTransform = new ScaleTransform(scale,scale);
            window.Width = 16+488*scale;
        }
    }

    void LoadPreferences() {
        foreach (string folder in storage) {
            if (folder==null) continue;
            try {
                var lines = File.ReadAllLines(Path.Combine(folder,"settings.txt"));
                // Older versions stored the full-screen checkbox on line three.
                if (lines.Length < 2 || !Valid(lines[0])) continue;
                receiver.Text = lines[0];
                sound.IsChecked = lines[1] == "True";
                return;
            } catch (IOException) {} catch (UnauthorizedAccessException) {} catch (System.Security.SecurityException) {}
        }
    }

    // Both the UI preferences and GStreamer registry are optional caches.
    string SavePreferences(string name) {
        foreach (string folder in storage) {
            if (folder==null) continue;
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllLines(Path.Combine(folder,"settings.txt"),
                    new[]{name,sound.IsChecked.ToString()});
                return Path.Combine(folder,"gst-registry.bin");
            } catch (IOException) {} catch (UnauthorizedAccessException) {} catch (System.Security.SecurityException) {}
        }
        // Let GStreamer scan the bundled plugins in memory when storage is read-only.
        return "NUL";
    }

    string Network() {
        var label = Find<TextBlock>("Network");
        label.Text = "No active local IPv4 network";
        try {
            var choices = from nic in NetworkInterface.GetAllNetworkInterfaces()
                where nic.OperationalStatus == OperationalStatus.Up && nic.SupportsMulticast
                      && (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                          nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                let props = nic.GetIPProperties()
                from u in props.UnicastAddresses
                where u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254.")
                orderby props.GatewayAddresses.Any(g=>g.Address.AddressFamily == AddressFamily.InterNetwork) descending,
                        nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 descending,
                        Regex.IsMatch(nic.Description, "Virtual|Hyper-V|Tailscale|VPN", RegexOptions.IgnoreCase)
                select new { Name=nic.Name, IP=u.Address.ToString(), Index=props.GetIPv4Properties().Index };
            var selected = choices.FirstOrDefault();
            if (selected != null) {
                interfaceIndex=selected.Index;
                label.Text = selected.Name + "    ·    " + selected.IP;
                return selected.IP;
            }
        } catch (NetworkInformationException) {}
        return null;
    }

    void Status(string state, string title, string note, string color) {
        Find<TextBlock>("State").Text=state;
        Find<TextBlock>("Headline").Text=title;
        Find<TextBlock>("Note").Text=note;
        Find<Ellipse>("Light").Fill=ColorOf(color);
    }

    void Waiting() {
        SetStreaming(false);
        Status("Receiver on","Ready to connect","No password required. Use only on a trusted network.","#68ECC1");
    }
    void Event(string msg) {
        if (msg.StartsWith("READY ")) { ready=true; mirror.Start(child.Id); Waiting(); }
        else if (msg=="VIDEO" || msg=="AUDIO") {
            SetStreaming(true);
            Status("Connected", msg=="VIDEO" ? "Mirroring" : "Audio connected",
                msg=="VIDEO" ? "Move the mouse over the video for full screen, or press F11." : "For video, tap Screen Mirroring in Control Center on your iPad.", "#68ECC1");
        } else if (msg=="IDLE") Waiting();
    }

    async void Start() {
        string name=receiver.Text.Trim();
        if (!Valid(name)) {
            Status("Check receiver name","Choose a name","Start with a letter or number. Use A–Z, 0–9, spaces, _ or -.", "#FFBE80");
            receiver.Focus(); return;
        }
        string ip=Network();
        if (ip==null) { Fail("Connect to Wi-Fi or Ethernet and try again."); return; }
        receiver.Text=name;
        failure=null;
        try {
            if (!File.Exists(Path.Combine(engine,"uxplay.exe")) || !Directory.Exists(Path.Combine(engine,"plugins"))) {
                Fail("Extract the entire ZIP, then open AirDesk.exe next to the engine folder.");
                return;
            }
            string registry=SavePreferences(name);
            if (registry=="NUL") Find<TextBlock>("Network").Text+="    ·    Settings not saved";
            receiver.IsEnabled=sound.IsEnabled=access.IsEnabled=toggle.IsEnabled=false;
            if (access.IsChecked==true) {
                Status("Private network","Preparing access","Approve the Windows prompt for this AirDesk session.","#79E2FF");
                if (firewall!=null && firewall.InterfaceIndex!=interfaceIndex) { firewall.Dispose(); firewall=null; }
                if (firewall==null) firewall=new SessionAccess(interfaceIndex);
                await firewall.Enable();
                if (closing) return;
                Find<TextBlock>("Network").Text+="    ·    Local access on";
            }
            string args="-n \"" + name + "\" -nh -vs \"d3d11videosink fullscreen-toggle-mode=none\"" + (sound.IsChecked==true ? "" : " -as 0");
            var info=new ProcessStartInfo(Path.Combine(engine,"uxplay.exe"),args) {
                WorkingDirectory=engine, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
            };
            var env=info.EnvironmentVariables;
            env["AIRDESK_IPV4"]=ip;
            env["AIRDESK_TOKEN"]=token=Guid.NewGuid().ToString("N")+"X";
            env["GST_PLUGIN_SYSTEM_PATH_1_0"]=Path.Combine(engine,"plugins");
            env["GST_PLUGIN_PATH_1_0"]="";
            env["GST_REGISTRY_1_0"]=registry;
            env["GST_REGISTRY_FORK"]="no";
            var p=new Process{StartInfo=info};
            string prefix=token+" ";
            p.ErrorDataReceived += delegate(object sender,DataReceivedEventArgs e) {
                if (e.Data==null || !e.Data.StartsWith(prefix,StringComparison.Ordinal)) return;
                window.Dispatcher.BeginInvoke(new Action(delegate {
                    if (child==p) Event(e.Data.Substring(prefix.Length));
                }));
            };
            // Discard console output, which can include client details.
            p.OutputDataReceived += delegate {};
            p.Start();
            child=p;
            started=DateTime.UtcNow;
            toggle.Content="Stop receiver";
            toggle.Background=ColorOf("#344769");
            toggle.IsEnabled=true;
            Status("Starting receiver","Getting ready","Allow private network access if Windows asks.","#79E2FF");
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            timer.Start();
        } catch(System.ComponentModel.Win32Exception ex) {
            if (!closing) Fail(ex.NativeErrorCode==1223 ? "Access canceled. Uncheck Allow local devices to start without it." : ex.Message);
        } catch(Exception ex) { if (!closing) Fail(ex.Message); }
    }
    void Stop() {
        timer.Stop();
        SetStreaming(false);
        mirror.Stop();
        if (firewall!=null) firewall.Disable();
        var p=child;
        child=null; ready=false;
        if (p!=null) {
            try {
                if (!p.HasExited) {
                    try { p.StandardInput.Close(); } catch(IOException) {}
                    if (!p.WaitForExit(2500)) { p.Kill(); p.WaitForExit(1000); }
                }
            } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
            p.Dispose();
        }
        toggle.Content="Start receiver";
        toggle.Background=ColorOf("#2059D9");
        receiver.IsEnabled=sound.IsEnabled=access.IsEnabled=toggle.IsEnabled=true;
        if (!closing) Network();
        Status("Receiver off","Mirror your iPad","Start the receiver on a trusted Wi-Fi network to connect.","#B7CBE8");
    }
    void Fail(string error) {
        bool wasReady=ready;
        Stop();
        failure=error;
        string detail=error.Length<=80 ? error : "Open Connection help for the full error message.";
        Status("Receiver off",wasReady ? "Receiver stopped" : "Couldn’t start",detail,"#FFBE80");
    }

    void Preview(string path) {
        var body=Find<StackPanel>("Body");
        body.Measure(new Size(488,Double.PositiveInfinity));
        int h=(int)Math.Ceiling(body.DesiredSize.Height);
        var root=new Border { Background=window.Background, Resources=window.Resources, UseLayoutRounding=true };
        TextElement.SetFontFamily(root,window.FontFamily);
        TextElement.SetFontSize(root,window.FontSize);
        TextElement.SetForeground(root,window.Foreground);
        window.Content=null; root.Child=body;
        root.Measure(new Size(488,h)); root.Arrange(new Rect(0,0,488,h)); root.UpdateLayout();
        var bitmap=new RenderTargetBitmap(488,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file=File.Create(path)) encoder.Save(file);
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            var app=new Application();
            var controller=new AirDesk(args.Length>0 && args[0]!="--start");
            if(args.Length==2 && args[0]=="--preview") { controller.Preview(args[1]); return 0; }
            if(args.Length==1 && args[0]=="--check") {
                var c=controller;
                c.Start();
                var until=DateTime.UtcNow.AddSeconds(22);
                while (!c.ready && c.child!=null && DateTime.UtcNow<until) {
                    c.window.Dispatcher.Invoke(DispatcherPriority.Background,new Action(delegate {}));
                    Thread.Sleep(40);
                }
                bool ok=c.ready;
                if (!ok) Console.Error.WriteLine(c.failure ?? "Receiver startup timed out.");
                c.Stop();
                return ok ? 0 : 1;
            }
            bool first;
            using(var mutex=new Mutex(true,@"Local\AirDesk-iPad-Receiver",out first)) {
                if (!first) { MessageBox.Show("AirDesk is already open. Select it on your taskbar.","AirDesk"); return 0; }
                if (args.Length==1 && args[0]=="--start") controller.window.ContentRendered+=controller.InitialStart;
                return app.Run(controller.window);
            }
        } catch(Exception ex) {
            if (args.Length!=0) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message,"AirDesk");
            return 1;
        }
    }
    void InitialStart(object sender, EventArgs args) {
        window.ContentRendered-=InitialStart;
        Start();
    }
}
