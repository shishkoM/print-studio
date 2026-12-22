using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Drawing.Printing;
using System.Threading;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Security.Principal;

namespace PrintStudio {
 internal static class Incoming {
    public static bool Accept(string path){
       try{
          return Regex.IsMatch(Path.GetFileName(path),@"\Ajob-[0-9]{20}-[a-f0-9]{32}\.pdf\z",RegexOptions.CultureInvariant)
           &&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
       }catch{return false;}
    }
    public static string[] Files(string folder){
       return Directory.GetFiles(folder,"job-*.pdf").Where(Accept).OrderBy(f=>f,StringComparer.Ordinal).ToArray();
    }
    public static string Label(string path){
       if(path==null)return "מסמך מקומי";
       string id=Path.GetFileNameWithoutExtension(path);
       return File.GetCreationTime(path).ToString("HH:mm:ss")+"   ·   "+id.Substring(id.Length-6).ToUpperInvariant();
    }
    [STAThread]static void Main(string[] args){
      Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
      Application.ThreadException+=(s,e)=>Studio.Alert(e.Exception.Message);
      try{
        if(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
          Studio.Alert("פתחו את העורך בלחיצה רגילה, ללא הפעלה כמנהל.");return;
        }
        Directory.CreateDirectory(Studio.Inbox);
        if((new DirectoryInfo(Studio.Inbox).Attributes&FileAttributes.ReparsePoint)!=0)throw new Exception("תיקיית הקליטה היא קישור.");
        using(var owner=new Mutex(false,Studio.Instance))
        using(var pulse=new EventWaitHandle(false,EventResetMode.AutoReset,Studio.Instance+"_Jobs"))
        using(var gate=new Mutex(false,Studio.Instance+"_Gate")){
          bool enter=Take(gate,-1);
          try{
             if(!Take(owner,0)){pulse.Set();return;}
          }finally{if(enter)gate.ReleaseMutex();}
          using(var ui=new Workbench(owner,gate,pulse,args.Contains("/incoming"))) Application.Run(ui);
        }
      }catch(Exception e){Studio.Alert("פתיחת הסטודיו נכשלה.\n"+e.Message);}
    }
    public static bool Take(Mutex handle,int wait){
       try{return handle.WaitOne(wait);}catch(AbandonedMutexException){return true;}
    }
 }
 internal sealed class Workbench:ApplicationContext {
    readonly Dictionary<string,Window> active=new Dictionary<string,Window>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Window> windows=new List<Window>();
    readonly Control dispatcher=new Control();
    readonly RegisteredWaitHandle hook;
    readonly System.Windows.Forms.Timer monitor = new System.Windows.Forms.Timer { Interval=1800 };
    bool copying;
    async void Poll(object sender,EventArgs e){
        if(copying||finishing)return;
        copying=true;
        try{
            var count=await System.Threading.Tasks.Task.Run(()=>ManualJobs.Import(Studio.Drop,Studio.Inbox));
            if(count>0&&!finishing) Drain();
        }catch(Exception ex){monitor.Stop();Studio.Alert("ייבוא מתיקיית ההדפסה הופסק. ניתן לפתוח את הקובץ ידנית.\n"+ex.Message);}
        finally{copying=false;}
    }
    FileSystemWatcher visibleOnly;
    readonly Mutex owner,gate;
    readonly EventWaitHandle pulse;
    volatile bool finishing;
    const int MaxAuto=3;
    public Workbench(Mutex owner,Mutex gate,EventWaitHandle pulse,bool incoming){
      this.owner=owner;this.gate=gate;this.pulse=pulse;
      var handle=dispatcher.Handle;
      hook=ThreadPool.RegisterWaitForSingleObject(pulse,(o,t)=>{
          if(finishing)return;
          try{dispatcher.BeginInvoke(new Action(()=>{if(!finishing){Drain();if(windows.Count>0)Activate(windows.Last());}}));}
          catch(InvalidOperationException){}
      },null,Timeout.Infinite,false);
      // If a document arrives while a window is already open, refresh the queue
      // even on Windows configurations that decline a second foreground activation.
      try{
        visibleOnly=new FileSystemWatcher(Studio.Inbox,"*"){NotifyFilter=NotifyFilters.FileName};
        visibleOnly.Renamed+=(s,e)=>{if(!finishing&&e.FullPath.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))try{pulse.Set();}catch(ObjectDisposedException){}};
        visibleOnly.Created+=(s,e)=>{if(!finishing&&e.FullPath.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))try{pulse.Set();}catch(ObjectDisposedException){}};
        visibleOnly.EnableRaisingEvents=true;
      }catch(IOException){}
      Drain();
      if(windows.Count==0)Open(null);
      if(!Studio.Packaged){
          Directory.CreateDirectory(Studio.Drop);
          monitor.Tick+=Poll;
          monitor.Start();
      }
    }
    public int Count {get{return Incoming.Files(Studio.Inbox).Length;}}
    public void RefreshAll(){foreach(var w in windows.ToArray())w.UpdateJobs();}
    public void Drain(){
       foreach(string f in Incoming.Files(Studio.Inbox)){
          if(active.Count>=MaxAuto)break;
          if(!seen.Contains(f))Open(f);
       }
       RefreshAll();
    }
    static void Activate(Window w){
        if(w.ActivateExternal())return;
        if(w.WindowState==FormWindowState.Minimized)w.WindowState=FormWindowState.Normal;
        w.Show();w.BringToFront();w.Activate();
    }
    void Open(string file){
       if(finishing)return;
       if(file!=null){
          if(active.ContainsKey(file)){Activate(active[file]);return;}
          if(!Incoming.Accept(file))return;
       }
       var w=new Window(this,file);
       if(file!=null){active.Add(file,w);seen.Add(file);}
       windows.Add(w);
       w.FormClosed+=(s,e)=>{
          windows.Remove(w);
          if(file!=null)active.Remove(file);
          // Synchronize the last scan and process exit with concurrent activations.
          Incoming.Take(gate,-1);
          try{
             try{Drain();}catch(IOException ex){Studio.Alert(ex.Message);}
             if(windows.Count==0){
                finishing=true;hook.Unregister(null);owner.ReleaseMutex();ExitThread();
             }
          }finally{gate.ReleaseMutex();}
       };
       w.Show();w.Activate();
    }
    public void Manage(IWin32Window parent){
      using(var ui=new Form{Text="עבודות הדפסה  •  Print Studio 5",RightToLeft=RightToLeft.Yes,StartPosition=FormStartPosition.CenterParent,
         ClientSize=new Size(640,467),MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,Font=new Font("Segoe UI",10),BackColor=Color.White}){
        var status=new Label{Left=20,Top=20,Width=600,Height=42,Font=new Font("Segoe UI",14,FontStyle.Bold),ForeColor=Color.Teal};
        var info=new Label{Left=20,Top=65,Width=600,Height=63,Text=Studio.Packaged?
           "שלחו מסמך אל Print Studio 5. כל עבודה נשמרת בנפרד. עד שלוש עבודות נפתחות אוטומטית במקביל. לחצו פעמיים על עבודה כדי לפתוח אותה. סגירת החלון האחרון מסיימת את התוכנה.":
           "בחרו ב־Print Studio 5 (PDF) או ב־Microsoft Print to PDF ושמרו בשם חדש בתיקיית Print Studio PDF. בזמן שהעורך פתוח, הוא טוען עותק ושומר את המקור."};
        var list=new ListBox{Top=130,Left=20,Width=600,Height=192,IntegralHeight=false,Font=new Font("Segoe UI",11),ItemHeight=30};
        var open=Btn(ui,"פתיחת עבודה",454,332,166);
        var drop=Btn(ui,"מחיקת עבודה ממתינה",230,332,214);
        var folder=Btn(ui,"תיקיית הקליטה",20,332,200);
        var test=Btn(ui,"בדיקת קליטה רצופה",394,395,226);
        var choose=Btn(ui,"מדפסת פלט",190,395,194);
        var close=Btn(ui,"סגירה",20,395,160);
        ui.Controls.AddRange(new Control[]{status,info,list});
        string[] paths=null;
        Action refresh=()=>{
           paths=Incoming.Files(Studio.Inbox);list.Items.Clear();
           foreach(var f in paths)list.Items.Add((active.ContainsKey(f)?"פתוחה":"ממתינה")+"      "+Incoming.Label(f)+"       "+(new FileInfo(f).Length/1024.0).ToString("N0")+" KB");
           status.Text=paths.Length==0?"אין עבודות בתור":paths.Length+" עבודות  ·  "+active.Count+" בחלונות פתוחים";
           if(paths.Length>0)list.SelectedIndex=0;open.Enabled=paths.Length>0;drop.Enabled=paths.Length>0&&!active.ContainsKey(paths[0]);
        };
        list.SelectedIndexChanged+=(s,e)=>drop.Enabled=list.SelectedIndex>=0&&!active.ContainsKey(paths[list.SelectedIndex]);
        refresh();
        string next=null;
        open.Click+=(s,e)=>{if(list.SelectedIndex>=0){next=paths[list.SelectedIndex];ui.Close();}};
        list.DoubleClick+=(s,e)=>open.PerformClick();
        drop.Click+=(s,e)=>{
          if(list.SelectedIndex<0)return;string f=paths[list.SelectedIndex];
          if(!active.ContainsKey(f)&&Incoming.Accept(f)&&Studio.Confirm("למחוק את העותק הממתין של העבודה "+Incoming.Label(f)+" מהמחשב?")){File.Delete(f);refresh();RefreshAll();}
        };
        folder.Click+=(s,e)=>Studio.Folder();choose.Click+=(s,e)=>Studio.Choose(ui);close.Click+=(s,e)=>ui.Close();
        if(!Studio.Packaged)test.Text="תיקיית שמירת PDF";
        bool testing=false;
        test.Click+=(s,e)=>{if(!Studio.Packaged){Studio.Shell(Studio.Drop);return;}if(Studio.Confirm("לשלוח שלושה דפי ניסיון נפרדים למדפסת הווירטואלית Print Studio 5? ודאו שהמדפסת הזו אכן שייכת לסטודיו.")){testing=true;ui.Close();}};
        ui.ShowDialog(parent);
        if(next!=null){Open(next);RefreshAll();}
        if(testing)Test();
      }
    }
    static Button Btn(Form f,string title,int x,int y,int width){
       var b=new Button{Left=x,Top=y,Width=width,Height=40,Text=title,BackColor=Color.WhiteSmoke,FlatStyle=FlatStyle.Flat};
       b.FlatAppearance.BorderColor=Color.LightGray;f.Controls.Add(b);return b;
    }
    static void Test(){
       var port=Studio.GetPort(Studio.Queue);
       if(String.IsNullOrEmpty(port)||String.Equals(port,"PORTPROMPT:",StringComparison.OrdinalIgnoreCase))
          throw new Exception("התור של Print Studio 5 אינו זמין עדיין. בדקו את רשימת המדפסות ב־Windows.");
       for(int i=1;i<=3;i++){
         string k=i.ToString();
         using(var doc=new PrintDocument()){
           doc.PrinterSettings.PrinterName=Studio.Queue;
           if(!doc.PrinterSettings.IsValid)throw new Exception("מדפסת הבדיקה אינה זמינה.");
           doc.PrintController=new StandardPrintController();doc.DocumentName="Print Studio 5 - Test "+k;
           doc.PrintPage+=(s,e)=>{
              using(var face=new Font("Segoe UI",26,FontStyle.Bold)){
                e.Graphics.DrawString("Print Studio 5",face,Brushes.Teal,85,95);
                e.Graphics.DrawString("Test   "+k+" / 3",face,Brushes.Black,85,181);
              }
              e.HasMorePages=false;
           };
           doc.Print();
         }
       }
    }
    protected override void Dispose(bool disposing){
       if(disposing){finishing=true;monitor.Dispose();hook?.Unregister(null);visibleOnly?.Dispose();dispatcher.Dispose();}
       base.Dispose(disposing);
    }
 }
}
