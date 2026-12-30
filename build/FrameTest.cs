using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.IO;
class FrameTest {
    const string gst="libgstreamer-1.0-0.dll";
    [DllImport(gst)] static extern void gst_init(IntPtr a,IntPtr b);
    [DllImport(gst)] static extern IntPtr gst_parse_launch(string pipeline,out IntPtr error);
    [DllImport(gst)] static extern int gst_element_set_state(IntPtr pipeline,int state);
    [DllImport(gst)] static extern IntPtr gst_bin_get_by_name(IntPtr bin,string name);
    [DllImport(gst)] static extern bool gst_structure_get_uint64(IntPtr stats,string name,out ulong value);
    [DllImport(gst)] static extern void gst_structure_free(IntPtr obj);
    [DllImport(gst)] static extern void gst_object_unref(IntPtr obj);
    [DllImport("libgstbase-1.0-0.dll")] static extern IntPtr gst_base_sink_get_stats(IntPtr sink);
    [DllImport("libgstvideo-1.0-0.dll")] static extern void gst_video_overlay_set_window_handle(IntPtr overlay,IntPtr hwnd);
    static void Run(IntPtr hwnd,int lateMs) {
        IntPtr error;
        // Pace 320x180 BGRA at 30 FPS. Make each buffer late at the sink
        // without changing the arrival rate or requiring a connected device.
        string description="fakesrc num-buffers=90 sizetype=fixed sizemax=230400 filltype=zero format=time datarate=6912000 " +
            "! video/x-raw,format=BGRA,width=320,height=180,framerate=30/1 ! identity sync=true ! " +
            MirrorWindow.VideoSink+" name=video sync=true ts-offset=-"+(lateMs*1000000);
        IntPtr pipeline=gst_parse_launch(description,out error);
        if(error!=IntPtr.Zero||pipeline==IntPtr.Zero)throw new Exception("Parse: "+(error==IntPtr.Zero ? "null" : Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(error,8))));
        IntPtr sink=gst_bin_get_by_name(pipeline,"video");
        try {
            gst_video_overlay_set_window_handle(sink,hwnd);
            if(gst_element_set_state(pipeline,4)==0)throw new Exception("Video failed");
            var sw=Stopwatch.StartNew();
            ulong rendered=0,dropped=0;
            while(sw.ElapsedMilliseconds<8000 && rendered+dropped<90) {
                Application.DoEvents();
                Thread.Sleep(20);
                var stats=gst_base_sink_get_stats(sink);
                try {
                    if(!gst_structure_get_uint64(stats,"rendered",out rendered) ||
                       !gst_structure_get_uint64(stats,"dropped",out dropped))
                        throw new Exception("Missing GStreamer sink statistics");
                } finally { gst_structure_free(stats); }
            }
            Console.WriteLine("Late frame test: {0} rendered, {1} dropped in {2} ms",rendered,dropped,sw.ElapsedMilliseconds);
            if(rendered+dropped!=90)throw new Exception("Frame test timed out");
            if(lateMs==150 && dropped!=0)throw new Exception("Recoverable frames lost");
            if(lateMs==450 && (dropped==0 || rendered==0))throw new Exception("Stale frame policy failed");
        } finally {
            gst_element_set_state(pipeline,1);
            gst_object_unref(sink); gst_object_unref(pipeline);
        }
    }
    [STAThread] static void Main(string[] args) {
        var dir=Path.GetFullPath(@"..\app\engine");
        Environment.SetEnvironmentVariable("PATH",dir+";"+Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("GST_PLUGIN_SYSTEM_PATH_1_0",Path.Combine(dir,"plugins"));
        Environment.SetEnvironmentVariable("GST_REGISTRY_1_0",Path.GetFullPath("test.bin"));
        Environment.SetEnvironmentVariable("GST_REGISTRY_FORK","no");
        gst_init(IntPtr.Zero,IntPtr.Zero);
        using(var form=new Form()) {
            form.ClientSize=new System.Drawing.Size(320,180);
            Run(form.Handle,150);
            Run(form.Handle,450);
        }
    }
}
