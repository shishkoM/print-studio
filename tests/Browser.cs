using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
namespace PrintStudio {
 // Separate test entry point, never shipped. Only the external browser process is driven by Playwright.
 internal static class BrowserTest {
    [STAThread]static void Main(){
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true"||
           Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")throw new InvalidOperationException();
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using(var reader=new StreamReader(BrowserHost.Editor()))
            if(reader.ReadToEnd()!=File.ReadAllText("studio/Cards-Duplex-A4.html"))throw new Exception("Editor mismatch");
        var port=Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"),"studio-picker-result.pdf");
        const string target="Studio Output Test";
        if(Studio.GetPort(target)!=port||File.Exists(port))throw new Exception("Unexpected test port.");
        Studio.Remember(target);
        Directory.CreateDirectory(Studio.Inbox);
        if(Incoming.Files(Studio.Inbox).Length!=0)throw new Exception("Test inbox must be empty");
        var job=Path.Combine(Studio.Inbox,"job-00000000000000000001-11111111111111111111111111111111.pdf");
        File.Copy("tests/sample.pdf",job,false);
        string missing=Path.GetFullPath("out/NoWebViewRuntime");
        Directory.CreateDirectory(missing);
        Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER",missing);
        var watchdog=new System.Windows.Forms.Timer {Interval=3000};
        watchdog.Tick+=(o,e)=>{
            if(File.Exists(job))return;
            foreach(System.Windows.Forms.Form form in Application.OpenForms)
                Console.Error.WriteLine("Waiting for host teardown: "+form.GetType().Name+" visible="+form.Visible);
        };
        watchdog.Start();
        Application.ApplicationExit+=(o,e)=>Console.Error.WriteLine("Windows host exit");
        Window.LaunchBrowser=(file,url)=>{
            if(!File.Exists(file))throw new Exception("No installed browser");
            Console.WriteLine(url);Console.Out.Flush();return true;
        };
        using(var owner=new Mutex(true))
        using(var gate=new Mutex(false))
        using(var pulse=new EventWaitHandle(false,EventResetMode.AutoReset))
        using(var ui=new Workbench(owner,gate,pulse,true))Application.Run(ui);
    }
 }
}
