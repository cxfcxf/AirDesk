using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
class PowerTest {
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint Cont=0x80000000;
    static void Verify(string when,bool active) {
        uint previous=SetThreadExecutionState(Cont);
        if (previous==0) throw new Exception("Failed to query display request");
        SetThreadExecutionState(previous);
        Console.WriteLine("{0} previous state 0x{1:X8}",when,previous);
        if ((previous&3)!=(active?3u:0u)) throw new Exception("Wrong display state: "+when);
    }
    [STAThread] static void Main(string[] args) {
        var app = new Application();
        var t=typeof(AirDesk);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var c=Activator.CreateInstance(t,flags,null,new object[]{true},null);
        var win=(Window)t.GetField("window",flags).GetValue(c);
        if(win.FindName("Full")!=null)throw new Exception("Obsolete checkbox");
        Action<string> emit=m=>t.GetMethod("Event",flags).Invoke(c,new object[]{m});
        Verify("Waiting",false);
        emit("VIDEO"); Verify("Playing video",true);
        emit("IDLE"); Verify("Disconnected",false);
        emit("AUDIO"); Verify("Playing audio",true);
        emit("VIDEO"); Verify("Switch to video",true);
        t.GetMethod("Stop",flags).Invoke(c,null); Verify("Stopped receiver",false);
        emit("VIDEO");
        t.GetMethod("Fail",flags).Invoke(c,new object[]{"Test exit"}); Verify("Engine exited",false);
        emit("VIDEO");
        win.Close(); Verify("Closed app",false);
    }
}
