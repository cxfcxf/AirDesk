using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;

// Only manage the visible GStreamer window belonging to our receiver process.
internal sealed class MirrorWindow {
    // Allow normal jitter and only skip stale pictures after decoding.
    // GStreamer expresses max-lateness in nanoseconds.
    internal const string VideoSink="d3d11videosink fullscreen-toggle-mode=none max-lateness=180000000 qos=false";
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential)] struct Placement {
        public int Size, Flags, Show;
        public Point Min, Max;
        public Rect Normal;
    }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {
        public int Size;
        public Rect Bounds,Work;
        public int Flags;
    }
    delegate bool Visit(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder buf,int length);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h,int index,int style);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h,ref Placement p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint mode);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr h,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int mode);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    const int Style=-16, Frame=0x00CF0000;
    static readonly IntPtr Top=IntPtr.Zero;
    readonly DispatcherTimer tick=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(40) };
    readonly Window tools;
    readonly Button button;
    IntPtr video, panel;
    int processId, savedStyle;
    bool expanded, keyHeld, inside;
    Placement saved;
    Point previous;
    readonly Stopwatch idle=new Stopwatch();

    internal MirrorWindow() {
        tools=(Window)XamlReader.Parse(
@"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
 WindowStyle='None' AllowsTransparency='True' Background='Transparent' ShowInTaskbar='False'
 Topmost='True' ShowActivated='False' Focusable='False' ResizeMode='NoResize' Width='144' Height='38'>
 <Button Focusable='False' Cursor='Hand' Foreground='White' FontSize='13' FontWeight='SemiBold'>
  <Button.Template><ControlTemplate TargetType='Button'>
   <Border CornerRadius='9' BorderBrush='#60FFFFFF' BorderThickness='1' Background='#E019253E' Name='Box'>
    <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' VerticalAlignment='Center'>
     <Path Stroke='White' StrokeThickness='1.6' Data='M0,5 V0 H5 M11,0 H16 V5 M16,11 V16 H11 M5,16 H0 V11' Margin='0,1,9,0'/>
     <ContentPresenter/>
    </StackPanel>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='Background' Value='#2059D9'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Button.Template>
 </Button>
</Window>");
        button=(Button)tools.Content;
        button.Click+=delegate { Toggle(); };
        tick.Tick+=delegate { Refresh(); };
    }
    internal void Start(int pid) {
        processId=pid;
        tick.Start();
    }
    internal void Stop() {
        tick.Stop();
        tools.Hide();
        processId=0;
        video=IntPtr.Zero;
        inside=expanded=keyHeld=false;
    }
    internal void Close() { Stop(); tools.Close(); }
    bool Ours(IntPtr h) {
        int pid;
        if (h==IntPtr.Zero || !IsWindowVisible(h) || GetWindowThreadProcessId(h,out pid)==0 || pid!=processId) return false;
        var cls=new StringBuilder(64);
        GetClassName(h,cls,cls.Capacity);
        return cls.ToString()=="GSTD3D11";
    }
    void Toggle() {
        if (!Ours(video)) return;
        if (IsIconic(video)) ShowWindow(video,9);
        if (!expanded) {
            saved=new Placement {Size=Marshal.SizeOf(typeof(Placement))};
            var info=new MonitorInfo {Size=Marshal.SizeOf(typeof(MonitorInfo))};
            if (!GetWindowPlacement(video,ref saved) || !GetMonitorInfoW(MonitorFromWindow(video,2),ref info)) return;
            if (IsZoomed(video)) ShowWindow(video,9);
            savedStyle=GetWindowLongW(video,Style);
            SetWindowLongW(video,Style,savedStyle & ~Frame);
            var r=info.Bounds;
            expanded=SetWindowPos(video,Top,r.L,r.T,r.R-r.L,r.B-r.T,0x20);
            if (!expanded) SetWindowLongW(video,Style,savedStyle);
        } else {
            SetWindowLongW(video,Style,savedStyle);
            SetWindowPlacement(video,ref saved);
            SetWindowPos(video,Top,0,0,0,0,0x23);
            expanded=false;
        }
        button.Content=expanded ? "Exit full screen" : "Full screen";
        SetForegroundWindow(video);
        tools.Hide();
        idle.Reset();
    }
    void Refresh() {
        if (!Ours(video)) {
            video=IntPtr.Zero;
            tools.Hide();
            expanded=inside=keyHeld=false;
            EnumWindows(delegate(IntPtr h,IntPtr unused) {
                if (!Ours(h)) return true;
                video=h; return false;
            },IntPtr.Zero);
            if (video==IntPtr.Zero) return;
            button.Content="Full screen";
            SetForegroundWindow(video);
        }
        IntPtr active=GetForegroundWindow();
        bool focused=active==video || (panel!=IntPtr.Zero && active==panel);
        if (IsIconic(video) || !focused) {
            tools.Hide(); inside=keyHeld=false; return;
        }
        // Only check the video shortcuts while its own window has focus.
        bool toggle=GetAsyncKeyState(0x7A)<0 || (GetAsyncKeyState(0x12)<0 && GetAsyncKeyState(0x0D)<0);
        bool escape=GetAsyncKeyState(0x1B)<0;
        if (!keyHeld && (toggle || (escape && expanded))) Toggle();
        keyHeld=toggle || escape;
        Point p;
        if (!GetCursorPos(out p)) { tools.Hide();return; }
        IntPtr at=WindowFromPoint(p);
        bool over=at==video || (panel!=IntPtr.Zero && at==panel);
        if (!over) { tools.Hide();inside=false;return; }
        if (!inside || p.X!=previous.X || p.Y!=previous.Y) idle.Restart();
        inside=true;
        previous=p;
        if (!idle.IsRunning || idle.ElapsedMilliseconds>1700) { tools.Hide();return; }
        Rect box;
        Point origin=new Point();
        if (!GetClientRect(video,out box) || !ClientToScreen(video,ref origin)) { tools.Hide();return; }
        if (panel==IntPtr.Zero) {
            panel=new WindowInteropHelper(tools).EnsureHandle();
            SetWindowLongW(panel,-20,GetWindowLongW(panel,-20)|0x08000000|0x80);
        }
        double scale=HwndSource.FromHwnd(panel).CompositionTarget.TransformToDevice.M11;
        int gap=(int)(12*scale), width=(int)Math.Ceiling(tools.Width*scale);
        if (box.R<width+gap*2 || box.B<64*scale) { tools.Hide();return; }
        SetWindowPos(panel,IntPtr.Zero,origin.X+box.R-gap-width,origin.Y+gap,0,0,0x15);
        if (!tools.IsVisible) tools.Show();
    }
}
