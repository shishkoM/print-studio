using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.Web.UI.Interop;
using Windows.Web.Http;

internal static class LegacyEdge {
    // The legacy browser's own JS engine is present even on some Windows
    // Server images which cannot instantiate the desktop EdgeHTML WebView.
    [DllImport("Chakra.dll")] static extern int JsCreateRuntime(int attributes,IntPtr callback,out IntPtr runtime);
    [DllImport("Chakra.dll")] static extern int JsCreateContext(IntPtr runtime,out IntPtr context);
    [DllImport("Chakra.dll")] static extern int JsSetCurrentContext(IntPtr context);
    [DllImport("Chakra.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int JsParseScript(string code,UIntPtr source,string url,out IntPtr value);
    [DllImport("Chakra.dll")] static extern int JsGetAndClearException(out IntPtr error);
    [DllImport("Chakra.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int JsGetPropertyIdFromName(string name,out IntPtr id);
    [DllImport("Chakra.dll")] static extern int JsGetProperty(IntPtr obj,IntPtr id,out IntPtr value);
    [DllImport("Chakra.dll")] static extern int JsConvertValueToString(IntPtr value,out IntPtr str);
    [DllImport("Chakra.dll")] static extern int JsStringToPointer(IntPtr value,out IntPtr ptr,out UIntPtr length);
    static void Check(int status){if(status!=0)throw new Exception("JSRT error 0x"+status.ToString("x"));}
    static string Property(IntPtr obj,string name){
        IntPtr id,v,s,p;UIntPtr len;
        Check(JsGetPropertyIdFromName(name,out id));
        Check(JsGetProperty(obj,id,out v));
        Check(JsConvertValueToString(v,out s));
        Check(JsStringToPointer(s,out p,out len));
        return Marshal.PtrToStringUni(p,(int)len);
    }
    delegate void Continuation(IntPtr job,IntPtr state);
    [DllImport("Chakra.dll")] static extern int JsSetPromiseContinuationCallback(Continuation callback,IntPtr state);
    [DllImport("Chakra.dll")] static extern int JsGetUndefinedValue(out IntPtr value);
    [DllImport("Chakra.dll")] static extern int JsCallFunction(IntPtr job,IntPtr[] args,ushort count,out IntPtr value);
    [DllImport("Chakra.dll")] static extern int JsAddRef(IntPtr job,out uint count);
    [DllImport("Chakra.dll")] static extern int JsRelease(IntPtr job,out uint count);
    [DllImport("Chakra.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int JsRunScript(string code,UIntPtr source,string url,out IntPtr value);
    static void Verify(int status,string source){
        if(status==0)return;
        IntPtr error;
        if(JsGetAndClearException(out error)==0){
            Console.WriteLine("FAIL Chakra "+source+" "+Property(error,"message")+" "+Property(error,"stack"));
        }
        Check(status);
    }
    static int Execute(string[] args){
        var jobs=new System.Collections.Generic.Queue<IntPtr>();
        Continuation schedule=(job,state)=>{uint count;Check(JsAddRef(job,out count));jobs.Enqueue(job);};
        Check(JsSetPromiseContinuationCallback(schedule,IntPtr.Zero));
        IntPtr value,undefined;
        Check(JsGetUndefinedValue(out undefined));
        for(int i=1;i<args.Length;i++){
            Console.WriteLine("Chakra executing "+args[i]);
            Verify(JsRunScript(File.ReadAllText(args[i]),(UIntPtr)i,args[i],out value),args[i]);
        }
        int steps=0;
        while(jobs.Count>0){
            if(++steps>100000)throw new Exception("Too many pending promises");
            var job=jobs.Dequeue();uint count;
            Verify(JsCallFunction(job,new[]{undefined},1,out value),"promise");
            Check(JsRelease(job,out count));
        }
        Verify(JsRunScript("({result:outcome})",(UIntPtr)100,"result.js",out value),"result");
        string result=Property(value,"result");
        Console.WriteLine(result);
        GC.KeepAlive(schedule);
        return result.StartsWith("PASS Chakra ")?0:2;
    }
    static int Syntax(string[] args) {
        IntPtr runtime,context,value;
        Check(JsCreateRuntime(0,IntPtr.Zero,out runtime));
        Check(JsCreateContext(runtime,out context));
        Check(JsSetCurrentContext(context));
        if(args[0]=="execute")return Execute(args);
        int errors=0;
        for(int i=1;i<args.Length;i++){
            string code=File.ReadAllText(args[i]);
            int result=JsParseScript(code,(UIntPtr)i,args[i],out value);
            if(result==0){Console.WriteLine("PASS Chakra parse "+args[i]);continue;}
            errors++;
            IntPtr error;
            Check(JsGetAndClearException(out error));
            string line=Property(error,"line"),column=Property(error,"column");
            Console.WriteLine("FAIL Chakra parse "+args[i]+" "+Property(error,"message")+" line "+line+" column "+column);
            int l,c;
            if(int.TryParse(line,out l)&&int.TryParse(column,out c)){
                string row=code.Split('\n')[l];int a=Math.Max(0,c-65);
                Console.WriteLine(row.Substring(a,Math.Min(130,row.Length-a)));
            }
        }
        return errors;
    }
    static WebViewControlProcess process;
    static int requests;
    static string Data(string file){
        return Convert.ToBase64String(File.ReadAllBytes(file));
    }
    static string TestPage(string file) {
        string html=File.ReadAllText(file).Replace("\r\n","\n");
        string js=File.ReadAllText("tests/legacy-edge.js").Replace("\r\n","\n").Replace("__SAMPLE__",Data("tests/sample.pdf"));
        string hash;
        using(var sha=SHA256.Create())hash=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(js)));
        if(!html.Contains("connect-src 'none'")||!html.Contains("script-src 'sha256-"))throw new Exception("Missing offline policy");
        // Keep the app's script and hash intact. Authorize only the extra test observer.
        html=html.Replace("script-src 'sha256-","script-src 'sha256-"+hash+"' 'sha256-");
        return html.Replace("</title>","</title><script>"+js+"</script>");
    }
    static HttpResponseMessage Deny() {
        System.Threading.Interlocked.Increment(ref requests);
        return new HttpResponseMessage(HttpStatusCode.Forbidden);
    }
    static async Task<int> Run(Form host,string html) {
        Func<string> title;
        Action<string> navigate;
        process=new WebViewControlProcess();
        var operation=process.CreateWebViewControlAsync(host.Handle.ToInt64(),new Windows.Foundation.Rect(0,0,1320,800));
        while(operation.Status==Windows.Foundation.AsyncStatus.Started)await Task.Delay(50);
        var view=operation.GetResults();
        view.WebResourceRequested+=(s,e)=>{
            var scheme=e.Request.RequestUri.Scheme;
            if(scheme!="blob"&&scheme!="data"&&scheme!="about")e.Response=Deny();
        };
        view.Settings.IsJavaScriptEnabled=true;
        view.IsVisible=true;
        view.NavigationCompleted+=(s,e)=>Console.WriteLine("Navigation "+e.IsSuccess+" "+e.WebErrorStatus);
        title=()=>view.DocumentTitle;
        navigate=view.NavigateToString;
        navigate("<!doctype html><title>init</title><script>document.title=navigator.userAgent</script>");
        string ua="";
        for(int i=0;i<65;i++){
            await Task.Delay(100);ua=title()??"";
            if(ua.Contains("Mozilla/"))break;
        }
        Console.WriteLine("Browser "+ua);
        if(!ua.Contains("Edge/")||ua.Contains("Edg/"))return 3;
        navigate(html);
        string last=ua;
        for(int i=0;i<320;i++){
            await Task.Delay(250);
            var status=title()??"";
            if(status==last)continue;
            last=status;
            Console.WriteLine(status.Substring(0,Math.Min(status.Length,400)));
            if(status.StartsWith("FAIL "))return 2;
            if(status.StartsWith("PASS ")){
                Console.WriteLine("External requests attempted "+requests);
                return requests==0?0:2;
            }
        }
        Console.WriteLine("Timed out waiting for EdgeHTML");
        return 2;
    }
    [STAThread]
    static void Main(string[] args) {
        if(args[0]=="syntax"||args[0]=="execute"){Environment.Exit(Syntax(args));return;}
        if(args.Length>2){
            var log=new StreamWriter(args[2]){AutoFlush=true};
            Console.SetOut(log);Console.SetError(log);
        }
        Console.WriteLine("WebView test process started");
        string html=TestPage(args[1]);
        var host=new Form();
        host.ClientSize=new System.Drawing.Size(1320,800);
        host.Shown+=async delegate {
            try{Environment.Exit(await Run(host,html));}
            catch(Exception ex){Console.Error.WriteLine(ex);Environment.Exit(3);}
        };
        Application.Run(host);
    }
}
