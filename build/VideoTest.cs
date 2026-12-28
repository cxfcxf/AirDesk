using System;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Diagnostics;
using System.Threading;
using System.IO;

internal static class VideoTest {
    const string gst="libgstreamer-1.0-0.dll";
    [DllImport(gst)] static extern void gst_init(IntPtr a,IntPtr b);
    [DllImport(gst)] static extern IntPtr gst_parse_launch(string pipeline,out IntPtr error);
    [DllImport(gst)] static extern int gst_element_set_state(IntPtr pipeline,int state);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Rect r);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect r);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("TestCursor.dll")] static extern void PollCursor(int playing);
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo {
        public int Size,Flags;
        public IntPtr Handle;
        public int X,Y;
    }
    static CursorInfo Cursor() {
        var info=new CursorInfo {Size=Marshal.SizeOf(typeof(CursorInfo))};
        if(!GetCursorInfo(ref info))throw new Exception("Cannot check pointer");
        return info;
    }
    static void ExpectCursor(string step,bool expected) {
        var info=Cursor();
        bool visible=(info.Flags & 1)!=0 && info.Handle!=IntPtr.Zero;
        Console.WriteLine("{0}, pointer visible={1}",step,visible);
        if(visible!=expected)throw new Exception("Unexpected pointer state: "+step);
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int L,T,R,B;}
    static void Pump(int ms) {
        var sw=Stopwatch.StartNew();
        long next=0;
        do {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate {}));
            if(sw.ElapsedMilliseconds>=next) { PollCursor(1); next=sw.ElapsedMilliseconds+150; }
            Thread.Sleep(12);
        }while(sw.ElapsedMilliseconds<ms);
    }
    static object Field(MirrorWindow w,string n){return typeof(MirrorWindow).GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);}
    static bool Test(MirrorWindow w,bool expected){
        Pump(520);
        IntPtr window=(IntPtr)Field(w,"video");
        Rect box;
        if(window==IntPtr.Zero || !GetClientRect(window,out box)){ Console.WriteLine("Missing video window"); return false; }
        var full=(GetWindowLongW(window,-16)&0x00C00000)==0;
        Console.WriteLine("Borderless={0}, client={1}x{2}",full,box.R,box.B);
        return full==expected && box.R>0 && box.B>0;
    }
    [STAThread] static int Main() {
        var app=new Application();
        var folder=Path.GetFullPath(@"..\app\engine");
        Environment.SetEnvironmentVariable("PATH",folder+";"+Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("GST_PLUGIN_SYSTEM_PATH_1_0",Path.Combine(folder,"plugins"));
        Environment.SetEnvironmentVariable("GST_REGISTRY_1_0",Path.GetFullPath("test.bin"));
        Environment.SetEnvironmentVariable("GST_REGISTRY_FORK","no");
        var w=new MirrorWindow();
        gst_init(IntPtr.Zero,IntPtr.Zero);
        IntPtr e;
        var pipe=gst_parse_launch("fakesrc sizetype=fixed sizemax=921600 filltype=zero num-buffers=1 ! video/x-raw,format=BGRA,width=640,height=360,framerate=30/1 ! d3d11videosink fullscreen-toggle-mode=none sync=false",out e);
        if(e!=IntPtr.Zero || pipe==IntPtr.Zero) return 2;
        var original=Cursor();
        int x=-1,y=-1;
        try {
            if(gst_element_set_state(pipe,4)==0)return 3;
            w.Start(Process.GetCurrentProcess().Id);
            if(!Test(w,false))return 4;
            ((Button)Field(w,"button")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!Test(w,true))return 5;
            Rect bounds;
            if(!GetWindowRect((IntPtr)Field(w,"video"),out bounds))return 8;
            x=(bounds.L+bounds.R)/2; y=(bounds.T+bounds.B)/2;
            if(!SetCursorPos(x,y))return 9;
            Pump(450);
            ExpectCursor("Entering full screen",true);
            Pump(2200);
            ExpectCursor("Idle in full screen",false);
            if(!SetCursorPos(++x,y))return 10;
            Pump(320);
            ExpectCursor("Moved one pixel",true);
            Pump(2250);
            ExpectCursor("Idle again",false);
            ((Button)Field(w,"button")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!Test(w,false))return 6;
            ExpectCursor("Exited full screen",true);
            w.Stop();
            w.Start(Process.GetCurrentProcess().Id);
            if(!Test(w,false))return 7;
            Pump(2300);
            ExpectCursor("Idle in windowed mode",true);
            if(((Window)Field(w,"tools")).IsVisible)return 11;
            return 0;
        } finally {
            PollCursor(0);
            w.Close();
            gst_element_set_state(pipe,1);
            var current=Cursor();
            if(current.X==x && current.Y==y)SetCursorPos(original.X,original.Y);
        }
    }
}
