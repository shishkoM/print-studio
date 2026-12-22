using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
namespace PrintStudio {
 internal sealed partial class Window {
   CancellationTokenSource converting;
   string convertId;
   void CancelConvert(){if(converting!=null)converting.Cancel();}
   void NativeFile(CoreWebView2WebMessageReceivedEventArgs args,string message){
     // Do not accept JavaScript-provided local paths. WebView supplies an actual
     // File object from a system drop or from the file picker.
     var request=Regex.Match(message,@"^convert\|([0-9]{1,10})\|(auto|office|libre)$");
     if(!request.Success)return;
     string id=request.Groups[1].Value,mode=request.Groups[2].Value,path=null;
     try{
        var files=args.AdditionalObjects;
        var file=files!=null&&files.Count==1?files[0] as CoreWebView2File:null;
        if(file!=null)path=file.Path;
     }catch{}
     BeginInvoke(new Action(async ()=>await NativeConvert(id,path,mode)));
   }
   async Task NativeConvert(string id,string path,string mode){
     if(IsDisposed)return;
     string prefix="convert|"+id+"|";
     if(String.IsNullOrWhiteSpace(path)){Send(prefix+"error|לא התקבל קובץ מקומי. שמרו אותו במחשב ובחרו אותו מתוך ״פתיחת מסמך״.");return;}
     if(converting!=null||spooling){Send(prefix+"error|הפעולה הקודמת עדיין מסתיימת. בדקו אם תוכנת המקור מחכה לתשובה.");return;}
     var local=new CancellationTokenSource();converting=local;convertId=id;
     try{
       var result=await OfficeConvert.ConvertAsync(path,mode,local.Token,engine=>{
         if(!IsDisposed)try{BeginInvoke(new Action(()=>{if(converting==local&&!local.IsCancellationRequested)Send(prefix+"engine|"+engine);}));}catch(InvalidOperationException){}
       });
       local.Token.ThrowIfCancellationRequested();
       Send(prefix+"size|"+result.Pdf.Length.ToString(CultureInfo.InvariantCulture));
       const int block=256*1024;
       for(int p=0;p<result.Pdf.Length;p+=block){
         local.Token.ThrowIfCancellationRequested();if(IsDisposed)return;
         Send(prefix+"data|"+Convert.ToBase64String(result.Pdf,p,Math.Min(block,result.Pdf.Length-p)));
         await Task.Delay(4);
       }
       if(!local.IsCancellationRequested)Send(prefix+"done|"+result.Engine);
     }catch(OperationCanceledException){Send(prefix+"error|ההמרה בוטלה.");}
     catch(Exception ex){
       while(ex is TargetInvocationException&&ex.InnerException!=null)ex=ex.InnerException;
       string detail=ex is OfficeConvert.Problem?ex.Message:
         ex is UnauthorizedAccessException||ex is IOException?"הגישה לקובץ נכשלה. ודאו שהוא שמור וזמין לקריאה.":
         "ההמרה נכשלה. בדקו שהתוכנה מותקנת ומופעלת ושהקובץ ניתן לפתיחה ללא סיסמה או חלון אישור. קוד "+ex.HResult.ToString("X8");
       Send(prefix+"error|"+detail);
     }finally{if(converting==local){convertId=null;converting=null;}local.Dispose();}
   }
 }
}
