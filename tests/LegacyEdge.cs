using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.Web.UI.Interop;
using Windows.Web.Http;
using Windows.UI.Xaml.Hosting;
using XView = Windows.UI.Xaml.Controls.WebView;

internal static class LegacyEdge {
    [ComImport, Guid("3CBCF1BF-2F76-4E9C-96AB-E84B37972554"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWindowXamlSourceNative {
        void AttachToWindow(IntPtr parent);
        IntPtr get_WindowHandle();
    }
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    static WebViewControlProcess process;
    static WindowsXamlManager manager;
    static DesktopWindowXamlSource island;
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
    static async Task<int> Run(Form host,bool xaml,string html) {
        Func<string> title;
        Action<string> navigate;
        if(!xaml){
            process=new WebViewControlProcess();
            var operation=process.CreateWebViewControlAsync(host.Handle.ToInt64(),new Windows.Foundation.Rect(0,0,1320,800));
            while(operation.Status==Windows.Foundation.AsyncStatus.Started)await Task.Delay(50);
            var view=operation.GetResults();
            view.WebResourceRequested+=(s,e)=>e.Response=Deny();
            view.Settings.IsJavaScriptEnabled=true;
            view.IsVisible=true;
            view.NavigationCompleted+=(s,e)=>Console.WriteLine("Navigation "+e.IsSuccess+" "+e.WebErrorStatus);
            title=()=>view.DocumentTitle;
            navigate=view.NavigateToString;
        } else {
            manager=WindowsXamlManager.InitializeForCurrentThread();
            island=new DesktopWindowXamlSource();
            var native=(IDesktopWindowXamlSourceNative)(object)island;
            native.AttachToWindow(host.Handle);
            SetWindowPos(native.get_WindowHandle(),IntPtr.Zero,0,0,1320,800,0x0040);
            var view=new XView(Windows.UI.Xaml.Controls.WebViewExecutionMode.SameThread);
            view.WebResourceRequested+=(s,e)=>e.Response=Deny();
            view.Settings.IsJavaScriptEnabled=true;
            view.NavigationCompleted+=(s,e)=>Console.WriteLine("Navigation "+e.IsSuccess+" "+e.WebErrorStatus);
            island.Content=view;
            title=()=>view.DocumentTitle;
            navigate=view.NavigateToString;
        }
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
        string html=TestPage(args[1]);
        var host=new Form();
        host.ClientSize=new System.Drawing.Size(1320,800);
        host.Shown+=async delegate {
            try{Environment.Exit(await Run(host,args[0]=="xaml",html));}
            catch(Exception ex){Console.Error.WriteLine(ex);Environment.Exit(3);}
        };
        Application.Run(host);
    }
}
