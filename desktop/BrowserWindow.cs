using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintStudio {
 internal sealed partial class Window {
    BrowserHost external;
    bool disconnected;
    static IEnumerable<string> Browsers(){
        foreach(string name in new[]{@"Microsoft\Edge\Application\msedge.exe",@"Google\Chrome\Application\chrome.exe"}){
            foreach(var root in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,
                                      Environment.SpecialFolder.LocalApplicationData}){
                string folder=Environment.GetFolderPath(root);
                if(String.IsNullOrEmpty(folder))continue;
                string path=Path.Combine(folder,name);
                if(!File.Exists(path))continue;
                FileVersionInfo version=null;
                try{version=FileVersionInfo.GetVersionInfo(path);}catch(IOException){}
                if(version!=null&&version.FileMajorPart>=109)yield return path;
            }
        }
    }
    internal static Func<string,string,bool> LaunchBrowser=(file,url)=>{
        using(var p=Process.Start(new ProcessStartInfo(file,"--app="+url+" --start-maximized"){
            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)
        }))return p!=null;
    };
    void StartExternal(){
        if(IsDisposed)return;
        if(view!=null){Controls.Remove(view);view.Dispose();view=null;}
        try{
            foreach(var file in Browsers().Distinct(StringComparer.OrdinalIgnoreCase)){
                external=new BrowserHost(Studio.Root,
                    msg=>BeginInvoke(new Action(()=>Dispatch(msg))),ReceiveOffice,
                    ext=>OfficeConvert.Kind(ext)!=null,
                    ()=>{try{BeginInvoke(new Action(Disconnected));}catch(InvalidOperationException){}});
                try{
                    if(LaunchBrowser(file,external.Url)){
                            WindowState=FormWindowState.Normal;MinimumSize=new System.Drawing.Size(420,140);
                            Size=new System.Drawing.Size(480,166);CenterToScreen();
                            Controls.Add(new Label{Dock=DockStyle.Fill,RightToLeft=RightToLeft.Yes,
                                TextAlign=System.Drawing.ContentAlignment.MiddleCenter,
                                Text="העורך נפתח בחלון יישום מקומי של "+(file.EndsWith("chrome.exe")?"Chrome":"Edge")+"…"});
                            return;
                    }
                }catch(System.ComponentModel.Win32Exception){}
                external.Dispose();external=null;
            }
            throw new InvalidOperationException("נדרש WebView2 או דפדפן Edge או Chrome עדכני שמותקן במחשב.");
        }catch(Exception ex){
            Studio.Alert("לא ניתן לפתוח את העורך המקומי. עבודות שהתקבלו נשמרות בתיקיית הקליטה.\n"+ex.Message);
            Close();
        }
    }
    void ReceiveOffice(string request,string path){
        // Invoke synchronously only to transfer ownership of the temporary copy to the UI.
        Invoke(new Action(async ()=>{
            try{
                var parts=request.Split('|');
                await NativeConvert(parts[1],path,parts[2]);
            }finally{BrowserHost.Clean(Path.GetDirectoryName(path));}
        }));
    }
    async void Disconnected(){
        disconnected=true;
        if(!everReady)Studio.Alert("חלון הדפדפן לא התחבר לעורך. ודאו שמותרת תקשורת מקומית במחשב. עבודות שהתקבלו נשמרות בתור.");
        while(!IsDisposed&&spooling)await Task.Delay(100);
        if(!IsDisposed)Close();
    }
    delegate bool EnumProc(IntPtr handle,IntPtr arg);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr arg);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder text,int size);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int cmd);
    sealed class BrowserOwner : IWin32Window { public IntPtr Handle {get;set;} }
    IWin32Window ParentWindow {
        get{
            if(external==null)return this;
            var owner=new BrowserOwner();
            EnumWindows((h,_)=>{
                var text=new StringBuilder(512);
                if(GetWindowText(h,text,text.Capacity)>0&&text.ToString().Contains(external.Tag)){
                    owner.Handle=h;return false;
                }
                return true;
            },IntPtr.Zero);
            if(owner.Handle==IntPtr.Zero)return this;
            return owner;
        }
    }
    public bool ActivateExternal(){
        if(external==null||!everReady)return false;
        var h=ParentWindow.Handle;
        if(h!=Handle){if(IsIconic(h))ShowWindowAsync(h,9);SetForegroundWindow(h);}
        return true;
    }
 }
}
