using System;
using System.Text;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Printing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
namespace PrintStudio {
 internal sealed partial class Window:Form {
   const string Address="https://printstudio.invalid/index.html";
   readonly Workbench app;
   WebView2 view;
   string job;
   bool received=false;
   bool starting=true,everSent=false,spooling=false;
   PrintDocument printDoc;
   MemoryStream part;
   int count;
   long bytes;
   bool fit,rememberOutput;
   string confirmedOutput;
   List<byte[]> images=new List<byte[]>();
   public Window(Workbench app,string pending){
      this.app=app;job=pending;
      Text="Print Studio "+BuildInfo.Version+"  |  סטודיו להדפסה";
      if(job!=null)Text="Print Studio "+BuildInfo.Version+"    |    "+Incoming.Label(job);
      Width=1350;Height=870;MinimumSize=new Size(770,590);StartPosition=FormStartPosition.CenterScreen;WindowState=FormWindowState.Maximized;
      Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
      Shown+=Start;
      FormClosing+=(s,e)=>{
         if(spooling){e.Cancel=true;return;}
         if(job==null||!received||!File.Exists(job)||e.CloseReason==CloseReason.WindowsShutDown)return;
         var reply=MessageBox.Show(this,"להסיר את העבודה מתור הסטודיו?\n\nכן — הסרת העותק הזמני.\nלא — שמירת המסמך המקורי בתור לפתיחה מחדש.\n\nעריכות שלא יוצאו ל־PDF לא יישמרו.","סיום עבודה",disconnected?MessageBoxButtons.YesNo:MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2,MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading);
         if(reply==DialogResult.Cancel)e.Cancel=true;
         if(reply==DialogResult.Yes)try{File.Delete(job);}catch(Exception ex){e.Cancel=!disconnected;Studio.Alert(ex.Message);}
      };
      FormClosed+=(s,e)=>{CancelConvert();ResetPrint();external?.Dispose();view?.Dispose();};
   }
   async void Start(object sender,EventArgs e){
     try{
        if(Environment.GetCommandLineArgs().Contains("--browser")){StartExternal();return;}
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Studio.Root,"Browser"));
        if(IsDisposed)return;
        view=new WebView2{Dock=DockStyle.Fill,AllowExternalDrop=true};
        Controls.Add(view);
        await view.EnsureCoreWebView2Async(env);
        if(IsDisposed)return;
        var web=view.CoreWebView2;
        web.Settings.AreDefaultContextMenusEnabled=false;
        web.Settings.AreHostObjectsAllowed=false;
        web.Settings.AreDevToolsEnabled=false;
        web.Settings.AreBrowserAcceleratorKeysEnabled=false;
        web.Settings.IsWebMessageEnabled=true;
        web.Settings.IsStatusBarEnabled=false;
        web.Settings.IsGeneralAutofillEnabled=false;
        web.Settings.IsPasswordAutosaveEnabled=false;
        web.NavigationStarting+=(s,a)=>{if(!String.Equals(a.Uri,Address,StringComparison.Ordinal)||!starting)a.Cancel=true;};
        web.NavigationCompleted+=(s,a)=>{starting=false;if(!a.IsSuccess&&a.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)Studio.Alert("העורך המקומי לא נטען. "+a.WebErrorStatus);};
        web.NewWindowRequested+=(s,a)=>a.Handled=true;
        web.PermissionRequested+=(s,a)=>a.State=CoreWebView2PermissionState.Deny;
        web.AddWebResourceRequestedFilter("https://*",CoreWebView2WebResourceContext.All);
        web.AddWebResourceRequestedFilter("http://*",CoreWebView2WebResourceContext.All);
        web.WebResourceRequested+=(s,a)=>{
           if(a.Request.Uri==Address&&a.Request.Method=="GET"){
             Stream source=BrowserHost.Editor();
             a.Response=env.CreateWebResourceResponse(source,200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
           }else a.Response=env.CreateWebResourceResponse(new MemoryStream(),403,"Blocked","Content-Type: text/plain");
        };
        web.DownloadStarting+=(s,a)=>{
           if(!a.DownloadOperation.Uri.StartsWith("blob:https://printstudio.invalid/",StringComparison.OrdinalIgnoreCase)){a.Cancel=true;return;}
           var d=a.GetDeferral();a.Handled=true;
           BeginInvoke(new Action(()=>{
             try{
               bool json=a.DownloadOperation.MimeType.Contains("json")||a.ResultFilePath.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
               using(var dialog=new SaveFileDialog{FileName=Path.GetFileNameWithoutExtension(a.ResultFilePath)+(json?".json":".pdf"),Filter=json?"Print settings|*.json":"PDF|*.pdf",AddExtension=true,OverwritePrompt=true}){
                 if(dialog.ShowDialog(this)==DialogResult.OK&&dialog.FileName.EndsWith(json?".json":".pdf",StringComparison.OrdinalIgnoreCase)&&!dialog.FileName.StartsWith(Studio.Inbox+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))a.ResultFilePath=dialog.FileName;
                 else a.Cancel=true;
               }
             }catch{a.Cancel=true;}finally{d.Complete();}
           }));
        };
        web.WebMessageReceived+=(s,a)=>{
          if(a.Source!=Address||web.Source!=Address)return;
          string msg;try{msg=a.TryGetWebMessageAsString();}catch{return;}
          if(msg!=null&&msg.StartsWith("convert|",StringComparison.Ordinal)){NativeFile(a,msg);return;}
          if(msg!=null)BeginInvoke(new Action(()=>Dispatch(msg)));
        };
        web.Navigate(Address);
     }catch(Exception ex){
       if(IsDisposed)return;
       if(!everReady){StartExternal();return;}
       Studio.Alert("לא ניתן לפתוח את העורך. העבודה נשמרה בתור.\n"+ex.Message);
       Close();
     }
   }
   void Send(string msg){
      if(external!=null){external.Send(msg);return;}
      if(!IsDisposed&&view!=null&&view.CoreWebView2!=null&&view.CoreWebView2.Source==Address)view.CoreWebView2.PostWebMessageAsString(msg);
   }
   public void UpdateTarget(){
     try{Send("target|"+(Studio.Preferred()??"אין מדפסת פלט זמינה"));}catch{Send("target|בחירת מדפסת");}
     UpdateJobs();
     FetchDevice();
   }
   public void UpdateJobs(){
      if(!everReady||IsDisposed)return;
      Send("jobs|"+app.Count);
      if(job!=null)Send("identity|"+Incoming.Label(job));
   }
   async Task Deliver(){
     if(job==null||everSent)return;
     everSent=true;
     try{
       using(var f=new FileStream(job,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true)){
         if(f.Length<12||f.Length>180L*1024*1024)throw new Exception("הייבוא האוטומטי תומך בקובץ PDF עד 180 מ״ב.");
         var h=new byte[5];
         if(f.Read(h,0,5)!=5||Encoding.ASCII.GetString(h)!="%PDF-")throw new Exception("המדפסת לא החזירה PDF. בדקו את התקן Microsoft Print to PDF.");
         f.Position=0;Send("job|"+f.Length.ToString(CultureInfo.InvariantCulture));
         byte[] data=new byte[384*1024];int n;
         while((n=await f.ReadAsync(data,0,data.Length))>0){
           if(IsDisposed)return;
           Send("part|"+Convert.ToBase64String(data,0,n));
           await Task.Delay(4);
         }
       }
       Send("finish|");
     }catch(Exception ex){Send("interrupted|");Studio.Alert(ex.Message+"\nהמסמך שמור כאן\n"+job);}
   }
   async void Dispatch(string msg){
     if(IsDisposed||disconnected||(external==null&&(view==null||view.CoreWebView2==null||view.CoreWebView2.Source!=Address)))return;
     try{
       if(msg=="engines"){Send("engines|"+OfficeConvert.Engines());return;}
       if(convertId!=null&&msg=="convertStop|"+convertId){CancelConvert();return;}
       if(msg=="ready"){if(external!=null)Hide();everReady=true;UpdateTarget();await Deliver();return;}
       if(msg=="received"&&job!=null&&everSent){
          received=true;
          return;
       }
       if(msg=="failed"){if(job!=null)Studio.Alert("העבודה לא נטענה אוטומטית. הקובץ נשמר כאן\n"+job);return;}
       if(msg=="manage"){app.Manage(ParentWindow);UpdateTarget();return;}
       if(msg=="queuecheck"){
         try{
           var queues=await Task.Run(()=>PrinterSettings.InstalledPrinters.Cast<string>().ToArray());
           var wanted=Studio.Packaged?Studio.Queue:Studio.PdfQueue;
           bool present=queues.Contains(wanted,StringComparer.OrdinalIgnoreCase);
           Send("queuecheck|"+(Studio.Packaged?(present?"found":"missing"):(present?"manual":"save")));
         }catch{Send("queuecheck|error");}
         return;
       }
       if(msg.StartsWith("probe|",StringComparison.Ordinal)){await ProbePrinter(msg);return;}
       if(msg.StartsWith("properties|",StringComparison.Ordinal)){
          try{EditDriver(Uri.UnescapeDataString(msg.Substring(11)));}
          catch(Exception ex){Studio.Alert(ex.Message);}
          return;
       }
       if(msg=="driver"){EditDriver();return;}
       if(msg=="refresh"){UpdateTarget();return;}
       if(msg=="choose"){Studio.Choose(ParentWindow);UpdateTarget();return;}
       if(msg.StartsWith("targetset|",StringComparison.Ordinal)){
          try {
             string target=msg.Substring(10);
             if(!Studio.Targets().Contains(target))throw new Exception("המדפסת אינה מופיעה ברשימת היעדים.");
             Studio.Remember(target);
          }catch(Exception ex){ Send("targeterror|"+ex.Message); }
          UpdateTarget();return;
       }
       if(spooling)return;
       if(msg=="abort"){ResetPrint();return;}
       if(msg.StartsWith("print|",StringComparison.Ordinal)){
          ResetPrint();Prepare(msg.Split('|'));Send("ok|accepted");return;
       }
       if(printDoc==null)return;
       if(msg.StartsWith("page|",StringComparison.Ordinal)){
         if(msg.Length>530000||images.Count>=count)throw new Exception("נתוני עמוד לא תקינים.");
         var block=Convert.FromBase64String(msg.Substring(5));
         bytes+=block.Length;
         if(bytes>390L*1024*1024||part.Length>95L*1024*1024)throw new Exception("נפח העבודה גדול. בחרו טווח גיליונות קצר יותר.");
         part.Write(block,0,block.Length);Send("ok|");return;
       }
       if(msg=="next"){
         if(part.Length==0||images.Count>=count)throw new Exception("התקבל עמוד ריק.");
         images.Add(part.ToArray());part.SetLength(0);part.Position=0;Send("ok|");return;
       }
       if(msg=="commit"){
         if(images.Count!=count||part.Length!=0)throw new Exception("מספר העמודים שהתקבל שונה מהכמות המבוקשת.");
         VerifyOutput();
         spooling=true;
         try{await Task.Run(()=>printDoc.Print());}finally{spooling=false;}
         // The spooler accepted the job. A preference write failure must not
         // turn a successful print into a retry and duplicate the job.
         bool saved=true;
         if(rememberOutput)try{Studio.Remember(confirmedOutput);}catch{saved=false;}
         bool refresh=rememberOutput&&saved;
         ResetPrint();Send(saved?"ok|":"ok|unsaved");
         if(refresh)UpdateTarget();
         return;
       }
     }catch(Exception ex){
       ResetPrint();
       if(msg=="choose"||msg=="manage"||msg=="driver")Studio.Alert(ex.Message);
       else Send("error|"+ex.Message);
     }
   }
   void ResetPrint(){
      if(spooling)return;
      confirmedOutput=null;rememberOutput=false;
      part?.Dispose();part=null;images.Clear();printDoc?.Dispose();printDoc=null;bytes=0;count=0;
   }
   static double SizeArg(string s){
      double x=double.Parse(s,CultureInfo.InvariantCulture);
      if(!(x>=29.99&&x<=1000.1))throw new Exception("מידת הנייר לא נתמכת.");return x;
   }
   void VerifyOutput(){
      var settings=printDoc.PrinterSettings;
      if(settings.PrintToFile||!settings.IsValid||
          !String.Equals(settings.PrinterName,confirmedOutput,StringComparison.OrdinalIgnoreCase))
         throw new Exception("יעד ההדפסה השתנה. בחרו שוב את המדפסת בסטודיו.");
      Studio.RequireTarget(confirmedOutput);
   }
   void Prepare(string[] a){
      if(a.Length!=13||!(new[]{"direct","once","save","once-driver","save-driver"}).Contains(a[12]))
          throw new Exception("יש לאשר מדפסת פלט בסטודיו.");
      bool direct=a[12]=="direct";
      bool driverDuplex=a[12].EndsWith("-driver",StringComparison.Ordinal);
      rememberOutput=a[12]=="save"||a[12]=="save-driver";
      count=int.Parse(a[1]);if(count<1||count>12000)throw new Exception("מספר עמודים לא תקין.");
      double w=SizeArg(a[2]),h=SizeArg(a[3]);fit=a[8]=="fit";
      string target=confirmedOutput=Studio.RequireTarget(Uri.UnescapeDataString(a[11]));
      if(direct&&!String.Equals(Studio.Preferred(),target,StringComparison.Ordinal)){
         UpdateTarget();throw new Exception("מדפסת הפלט השתנתה. בדקו את היעד ובחרו שוב בהדפסה.");
      }
      var ps=new PrinterSettings{PrinterName=target};
      printDoc=new PrintDocument{PrinterSettings=ps,DocumentName="Print Studio",PrintController=new StandardPrintController(),OriginAtMargins=false};
      if(!ps.IsValid)throw new Exception("המדפסת אינה זמינה כרגע.");
      if(options!=null&&options.PrinterName==target)ApplyDriver(options,ps,printDoc.DefaultPageSettings);
      int nx=(int)Math.Round(Math.Min(w,h)/.254),ny=(int)Math.Round(Math.Max(w,h)/.254);
      var set=printDoc.DefaultPageSettings;
      var paper=ps.PaperSizes.Cast<PaperSize>().FirstOrDefault(q=>Math.Abs(q.Width-nx)<=4&&Math.Abs(q.Height-ny)<=4);
      if(paper!=null)set.PaperSize=paper;
      set.Landscape=w>h;set.Margins=new Margins(0,0,0,0);
      bool reqDuplex=a[4]!="none";
      if(reqDuplex&&!ps.CanDuplex&&!driverDuplex)
         throw new Exception("אין אישור להדפסה דו־צדדית בהתקן זה. בדקו את מאפייני המדפסת בסטודיו.");
      if(a[4]!="none"&&a[4]!="long"&&a[4]!="short")throw new Exception("כיוון ההיפוך אינו תקין.");
      if(ps.CanDuplex)ps.Duplex=a[4]=="long"?Duplex.Vertical:a[4]=="short"?Duplex.Horizontal:Duplex.Simplex;
      short copies=short.Parse(a[5]);
      if(copies<1||copies>999||(ps.MaximumCopies>0&&copies>ps.MaximumCopies))
          throw new Exception("הכמות חורגת ממגבלת העותקים של המדפסת.");
      ps.Copies=copies;ps.Collate=a[6]=="1";
      if(ps.SupportsColor)set.Color=a[7]=="1";
      if(a[9]!="default"){
         var kind=a[9]=="upper"?PaperSourceKind.Upper:a[9]=="lower"?PaperSourceKind.Lower:PaperSourceKind.Manual;
         var src=ps.PaperSources.Cast<PaperSource>().FirstOrDefault(x=>a[9].StartsWith("id:")?a[9]=="id:"+x.RawKind:x.Kind==kind);
         if(src!=null)set.PaperSource=src;
         else throw new Exception("המגש אינו זמין. בחרו מגש אחר בחלון הסטודיו.");
      }
      if(a[10]!="default"){
         var res=ps.PrinterResolutions.Cast<PrinterResolution>().FirstOrDefault(x=>ResolutionID(x)==a[10]);
         if(res==null)throw new Exception("הרזולוציה אינה זמינה. בחרו איכות אחרת בחלון הסטודיו.");
         set.PrinterResolution=res;
      }
      if(paper==null)throw new Exception("גודל הנייר המבוקש אינו זמין במדפסת. בחרו נייר או מדפסת אחרת.");
      if(ps.Copies!=copies)throw new Exception("מנהל ההתקן שינה את מספר העותקים. בדקו את מאפייני המדפסת.");
      VerifyOutput();
      var issues=new List<string>();
      if(Math.Abs(set.Bounds.Width-w/.254)>5||Math.Abs(set.Bounds.Height-h/.254)>5)issues.Add("מידות הנייר או כיוון הנייר שונים מהתצוגה.");
      if(reqDuplex&&ps.CanDuplex&&ps.Duplex!=(a[4]=="long"?Duplex.Vertical:Duplex.Horizontal))
        issues.Add("ההדפסה הדו־צדדית או הקצה שנבחרו אינם תואמים לפריסה.");
      if(!reqDuplex&&ps.CanDuplex&&(ps.Duplex==Duplex.Horizontal||ps.Duplex==Duplex.Vertical))issues.Add("הוגדרה הדפסה דו־צדדית לפריסה חד־צדדית.");
      if(issues.Count>0)throw new Exception(string.Join("\n",issues)+" בדקו את מאפייני המדפסת בסטודיו.");
      part=new MemoryStream();int printed=0;
      printDoc.PrintPage+=(s,e)=>{
        using(var png=new MemoryStream(images[printed],false))
        using(var im=Image.FromStream(png,false,true)){
          var g=e.Graphics;
          g.PageUnit=GraphicsUnit.Display;
          g.InterpolationMode=InterpolationMode.HighQualityBicubic;
          float intendedW=(float)(w/.254),intendedH=(float)(h/.254);
          var area=e.PageSettings.PrintableArea;
          float z=fit?Math.Min(1f,Math.Min(area.Width/intendedW,area.Height/intendedH)):1f;
          float dw=intendedW*z,dh=intendedH*z;
          float left=fit?(area.Width-dw)/2:(e.PageBounds.Width-dw)/2-e.PageSettings.HardMarginX;
          float top=fit?(area.Height-dh)/2:(e.PageBounds.Height-dh)/2-e.PageSettings.HardMarginY;
          g.DrawImage(im,new RectangleF(left,top,dw,dh),new RectangleF(0,0,im.Width,im.Height),GraphicsUnit.Pixel);
        }
        printed++;e.HasMorePages=printed<images.Count;
      };
   }
 }
}
