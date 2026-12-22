using System;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
namespace PrintStudio {
 internal sealed partial class Window {
   bool everReady;
   PrinterSettings options;
   int deviceGeneration;
   [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
   [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
   [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
   [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr h);
   [DllImport("winspool.drv",EntryPoint="OpenPrinterW",ExactSpelling=true,CharSet=CharSet.Unicode)] static extern bool DeviceOpen(string n,out IntPtr p,IntPtr d);
   [DllImport("winspool.drv",EntryPoint="ClosePrinter")]static extern bool DeviceClose(IntPtr p);
   [DllImport("winspool.drv",EntryPoint="DocumentPropertiesW",ExactSpelling=true,CharSet=CharSet.Unicode)]
   static extern int PropertiesDialog(IntPtr parent,IntPtr printer,string name,IntPtr output,IntPtr input,int flags);
   static string ResolutionID(PrinterResolution r){return ((int)r.Kind)+"_"+r.X+"_"+r.Y;}
   static string RLabel(PrinterResolution r){
      if(r.X>0&&r.Y>0)return (r.X==r.Y?r.X.ToString():r.X+" × "+r.Y)+" DPI";
      return r.Kind==PrinterResolutionKind.Draft?"טיוטה":r.Kind==PrinterResolutionKind.Low?"נמוכה":r.Kind==PrinterResolutionKind.Medium?"רגילה":r.Kind==PrinterResolutionKind.High?"גבוהה":r.ToString();
   }
   async void FetchDevice(){
      int gen=++deviceGeneration;
      try{
         var name=Studio.Preferred();
         if(options!=null&&options.PrinterName!=name)options=null;
         if(String.IsNullOrWhiteSpace(name)){Send("device|{}");return;}
         var json=await Task.Run(()=>ReadDevice(name,true));
         if(gen==deviceGeneration)Send("device|"+json);
      }catch{if(gen==deviceGeneration)Send("device|{}");}
   }
   static string ReadDevice(string name,bool withTargets){
            var p=new PrinterSettings{PrinterName=name};
            if(!p.IsValid)throw new Exception();
            return new JavaScriptSerializer().Serialize(new{
              name,targets=withTargets?Studio.Targets():null,duplex=p.CanDuplex,color=p.SupportsColor,limit=p.MaximumCopies,
              trays=p.PaperSources.Cast<PaperSource>().GroupBy(x=>x.RawKind).Select(g=>new{id="id:"+g.Key,label=g.First().SourceName}).ToArray(),
              resolutions=p.PrinterResolutions.Cast<PrinterResolution>().GroupBy(ResolutionID).Select(g=>new{id=g.Key,label=RLabel(g.First())}).ToArray(),
              paper=p.PaperSizes.Cast<PaperSize>().Where(q=>q.Width>117&&q.Height>117&&q.Width<3938&&q.Height<3938)
                .Select(q=>new{w=Math.Round(q.Width*.254,1),h=Math.Round(q.Height*.254,1),label=q.PaperName}).ToArray()
            });
   }
   // Querying a candidate printer never changes the window or user preference.
   async Task ProbePrinter(string message){
      var args=message.Split('|');
      int id;
      if(args.Length!=3||!Int32.TryParse(args[1],out id)||id<1)return;
      string response="probe|"+id.ToString(CultureInfo.InvariantCulture)+"|";
      try{
         string json=await Task.Run(()=>{
            if(args[2].Length==0){
               var names=Studio.Targets();
               return new JavaScriptSerializer().Serialize(new {targets=names,preferred=Studio.Preferred(names)});
            }
            return ReadDevice(Studio.RequireTarget(Uri.UnescapeDataString(args[2])),false);
         });
         Send(response+json);
      }catch{Send(response+"{}");}
   }
   void EditDriver(string name=null){
      name=Studio.RequireTarget(name??Studio.Preferred());
      var ps=options!=null&&options.PrinterName==name?options:new PrinterSettings{PrinterName=name};
      IntPtr hp;
      if(!DeviceOpen(name,out hp,IntPtr.Zero))throw new Exception("אין גישה למאפייני המדפסת.");
      try{
        var h=ps.GetHdevmode();
        try{
          int size=PropertiesDialog(ParentWindow.Handle,hp,name,IntPtr.Zero,IntPtr.Zero,0);
          if(size<1||GlobalSize(h).ToUInt64()<(ulong)size)throw new Exception("מנהל ההתקן לא סיפק נתוני מדפסת תקינים. בדקו את הגדרות ההתקן.");
          var ptr=GlobalLock(h);
          if(ptr==IntPtr.Zero)throw new Exception("אין גישה להגדרות.");
          int result;
          try{result=PropertiesDialog(ParentWindow.Handle,hp,name,ptr,ptr,14);}
          finally{GlobalUnlock(h);}
          if(result<0)throw new Exception("ההתקן לא החזיר הגדרות.");
          if(result==1){
             ps.SetHdevmode(h);ps.DefaultPageSettings.SetHdevmode(h);options=ps;
             Send("driverok|");
          }
        }finally{GlobalFree(h);}
      }finally{DeviceClose(hp);}
   }
   static void ApplyDriver(PrinterSettings src,PrinterSettings dest,PageSettings page){
      IntPtr mode=src.GetHdevmode(src.DefaultPageSettings);
      try{dest.SetHdevmode(mode);page.SetHdevmode(mode);}
      finally{GlobalFree(mode);}
   }
 }
}
