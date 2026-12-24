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
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int L,T,R,B;}
    static void Pump(int ms) {
        var sw=Stopwatch.StartNew();
        do {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate {}));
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
        try {
            if(gst_element_set_state(pipe,4)==0)return 3;
            w.Start(Process.GetCurrentProcess().Id);
            if(!Test(w,false))return 4;
            ((Button)Field(w,"button")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!Test(w,true))return 5;
            ((Button)Field(w,"button")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!Test(w,false))return 6;
            w.Stop();
            w.Start(Process.GetCurrentProcess().Id);
            if(!Test(w,false))return 7;
            Pump(2000);
            Console.WriteLine("Overlay hidden after idle: "+!((Window)Field(w,"tools")).IsVisible);
            return 0;
        } finally {
            w.Close();
            gst_element_set_state(pipe,1);
        }
    }
}
