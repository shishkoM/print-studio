using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PrintStudio {
 // A private, short-lived endpoint for one editor. No URL ACL, firewall rule or admin rights.
 internal sealed class BrowserHost : IDisposable {
    readonly TcpListener server = new TcpListener(IPAddress.Loopback,0);
    readonly SemaphoreSlim clients=new SemaphoreSlim(12), available=new SemaphoreSlim(0);
    readonly ConcurrentQueue<string> replies=new ConcurrentQueue<string>();
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly string ticket=Secret(), key=Secret(), authority;
    readonly Action<string> dispatch;
    readonly Action<string,string> office;
    readonly Action ended;
    readonly Func<string,bool> allowed;
    readonly string prefs;
    static readonly object prefLock=new object();
    readonly System.Threading.Timer expiry;
    int opened,reading,upload,disposed,watching;
    public readonly string Tag="PS-"+Guid.NewGuid().ToString("N").Substring(0,8);
    public string Url {get{return "http://"+authority+"/"+ticket;}}
    static string Secret(){
        var b=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);
        return BitConverter.ToString(b).Replace("-","");
    }
    public BrowserHost(string folder,Action<string> dispatch,Action<string,string> office,
                       Func<string,bool> allowed,Action ended){
        this.dispatch=dispatch;this.office=office;this.allowed=allowed;this.ended=ended;
        prefs=Path.Combine(folder,"BrowserPreferences.json");
        server.ExclusiveAddressUse=true;
        server.Start(12);
        authority="127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port;
        expiry=new System.Threading.Timer(_=>Finish(),null,90000,Timeout.Infinite);
        Task.Run(Accept);
    }
    public static Stream Editor(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("studio.html.gz"))
        using(var gz=new GZipStream(s,CompressionMode.Decompress)){
            var copy=new MemoryStream();gz.CopyTo(copy);copy.Position=0;return copy;
        }
    }
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=16*1024*1024,RecursionLimit=8};}
    Dictionary<string,string> Load(){
        lock(prefLock){
            try{
                if(new FileInfo(prefs).Length<=8*1024*1024)
                    return Json().Deserialize<Dictionary<string,string>>(File.ReadAllText(prefs))??new Dictionary<string,string>();
            } catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
            return new Dictionary<string,string>();
        }
    }
    void Preference(string text){
        var pair=Json().Deserialize<string[]>(text);
        if(pair==null||pair.Length!=2||pair[0]==null||pair[0].Length>1024||
           !Regex.IsMatch(pair[0],@"\A(?:he\.printstudio\.|printstudio5?\.)"))throw new InvalidDataException();
        lock(prefLock){
            var d=Load();
            if(pair[1]==null)d.Remove(pair[0]);else d[pair[0]]=pair[1];
            string temp=prefs+"."+Tag;
            try{
                var data=Encoding.UTF8.GetBytes(Json().Serialize(d));
                if(data.Length>8*1024*1024)throw new IOException();
                File.WriteAllBytes(temp,data);
                if(File.Exists(prefs))File.Replace(temp,prefs,null);else File.Move(temp,prefs);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
    static string Digest(string source){
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(source)));
    }
    byte[] Page(){
        string html,bridge;
        using(var reader=new StreamReader(Editor()))html=reader.ReadToEnd();
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("browser.js")))
            bridge=reader.ReadToEnd().Replace("\r\n","\n");
        int i=html.IndexOf("<script>",StringComparison.Ordinal)+8,j=html.IndexOf("</script>",i,StringComparison.Ordinal);
        string original=html.Substring(i,j-i);
        const string guard="const windowsHost=location.origin==='https://printstudio.invalid'&&!!window.chrome?.webview;";
        if(!original.Contains(guard)||!html.Contains("connect-src 'none'"))throw new InvalidDataException();
        string code=bridge+"\n"+original.Replace(guard,"const windowsHost=true;")
            .Replace("window.chrome.webview","window.studioBridge").Replace("localStorage.","window.studioPreferences.");
        var config=Convert.ToBase64String(Encoding.UTF8.GetBytes(Json().Serialize(new{token=key,tag=Tag,prefs=Load(),version=Assembly.GetExecutingAssembly().GetName().Version.ToString()})));
        string head=html.Substring(0,i-8).Replace(Digest(original),Digest(code)).Replace("connect-src 'none'","connect-src 'self'");
        return Encoding.UTF8.GetBytes(head+"<script data-config=\""+config+"\">"+code+html.Substring(j));
    }
    public void Send(string message){
        if(disposed!=0)return;
        replies.Enqueue(message);available.Release();
    }
    async Task<string> Read(){
        if(Interlocked.Exchange(ref reading,1)!=0)throw new InvalidDataException();
        try{
            var batch=new List<string>();int size=0;
            if(await available.WaitAsync(10000,stop.Token)){
                do{
                    string s;if(!replies.TryDequeue(out s))throw new InvalidDataException();
                    batch.Add(s);size+=s.Length;
                }while(size<1000000&&batch.Count<64&&available.Wait(0));
            }
            return Json().Serialize(batch);
        }finally{Volatile.Write(ref reading,0);}
    }
    async Task Accept(){
        try{
            while(!stop.IsCancellationRequested){
                var client=await server.AcceptTcpClientAsync();
                if(!clients.Wait(0)){client.Close();continue;}
                _=Task.Run(()=>Serve(client));
            }
        }catch(Exception){if(disposed==0)Finish();}
    }
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static async Task Respond(Stream s,byte[] data,string status="200 OK",string mime="application/json"){
        var meta=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nConnection: close\r\nContent-Length: "+data.Length+
            "\r\nContent-Type: "+mime+"; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer"+
            "\r\nX-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\nX-Frame-Options: DENY"+
            "\r\nContent-Security-Policy: frame-ancestors 'none'\r\n\r\n");
        await s.WriteAsync(meta,0,meta.Length);
        if(data.Length>0)await s.WriteAsync(data,0,data.Length);
    }
    // Only a single length-delimited request per socket. No proxy, redirects, CORS or paths on disk.
    async Task Serve(TcpClient client){
        using(client)
        using(stop.Token.Register(client.Close))
        using(var timeout=new System.Threading.Timer(_=>client.Close(),null,30000,Timeout.Infinite))
        try{
            var stream=client.GetStream();
            using(var input=new BufferedStream(stream,65536)){
                var buf=new byte[16384];int n=0;
                do{
                    if(n==buf.Length||await input.ReadAsync(buf,n,1)==0)return;
                    n++;
                }while(n<4||buf[n-1]!=10||buf[n-2]!=13||buf[n-3]!=10||buf[n-4]!=13);
                var lines=Encoding.ASCII.GetString(buf,0,n-4).Split(new[]{"\r\n"},StringSplitOptions.None);
                var h=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(string line in lines.Skip(1)){
                    int sep=line.IndexOf(':');if(sep<=0)return;
                    h.Add(line.Substring(0,sep),line.Substring(sep+1).Trim());
                }
                string header(string name){string value;return h.TryGetValue(name,out value)?value:"";}
                var r=lines[0].Split(' ');
                if(r.Length!=3||r[2]!="HTTP/1.1"||header("Host")!=authority||h.ContainsKey("Transfer-Encoding"))return;
                if(r[0]=="GET"&&r[1]=="/"+ticket&&Interlocked.Exchange(ref opened,1)==0){
                    await Respond(stream,Page(),"200 OK","text/html");return;
                }
                int len;
                if(Volatile.Read(ref opened)==0||r[0]!="POST"||header("Origin")!="http://"+authority||
                    (r[1]!="/end"&&header("X-Studio")!=key)||
                    !Int32.TryParse(header("Content-Length"),out len)||len<0||len>180*1024*1024){
                    await Respond(stream,new byte[0],"403 Forbidden");return;
                }
                // Monitor a dedicated connection. Closing a tab, a cancelled navigation
                // request or a terminated browser need not deliver the final beacon.
                if(r[1]=="/lifetime"&&len==0){
                    if(Interlocked.Exchange(ref watching,1)!=0)return;
                    timeout.Change(Timeout.Infinite,Timeout.Infinite);
                    expiry.Change(Timeout.Infinite,Timeout.Infinite);
                    try{
                        var head=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nCache-Control: no-store\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n\r\nready\n");
                        await stream.WriteAsync(head,0,head.Length);
                        await stream.ReadAsync(buf,0,1);
                    }finally{Finish();}
                    return;
                }
                if(Volatile.Read(ref watching)==0)expiry.Change(90000,Timeout.Infinite);
                if(r[1]=="/office"){
                    timeout.Change(180000,Timeout.Infinite);
                    await Upload(input,len,header("X-Request"),header("X-Name"));
                }else{
                    if(len>1024*1024||(r[1]=="/end"&&len!=key.Length))return;
                    var body=new byte[len];using(var dest=new MemoryStream(body))await Copy(input,dest,len);
                    if(disposed!=0)return;
                    switch(r[1]){
                      case "/read":await Respond(stream,Utf8.GetBytes(await Read()));return;
                      case "/call":
                        string message=Utf8.GetString(body);
                        if(message.Length>530000||message.StartsWith("convert|",StringComparison.Ordinal))return;
                        dispatch(message);break;
                      case "/pref":
                        try{Preference(Utf8.GetString(body));}catch(Exception){Send("settingsError|");}
                        break;
                      case "/end":
                        if(Utf8.GetString(body)!=key)return;
                        try{await Respond(stream,new byte[0]);}finally{Finish();}
                        return;
                      default:return;
                    }
                }
                await Respond(stream,new byte[0]);
            }
        }catch(Exception){/* Disconnects and malformed requests close only this socket. */}
        finally{clients.Release();}
    }
    static async Task Copy(Stream input,Stream dest,int count){
        var buffer=new byte[Math.Min(count,65536)];
        while(count>0){
            int n=await input.ReadAsync(buffer,0,Math.Min(count,buffer.Length));
            if(n==0)throw new EndOfStreamException();
            await dest.WriteAsync(buffer,0,n);count-=n;
        }
    }
    // A browser can provide bytes, never a local source path or a command line.
    async Task Upload(Stream input,int len,string request,string encoded){
        var m=Regex.Match(request,@"\Aconvert\|([0-9]{1,10})\|(auto|office|libre)\z");
        if(!m.Success||Interlocked.Exchange(ref upload,1)!=0)throw new InvalidDataException();
        string dir=null;
        try{
            string name=Uri.UnescapeDataString(encoded);
            if(len<1||name.Length>255||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
              name.IndexOfAny(new[]{'/','\\',':'})>=0||name!=Path.GetFileName(name)||!allowed(Path.GetExtension(name))||
              Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\.",RegexOptions.IgnoreCase))
                throw new InvalidDataException();
            dir=Path.Combine(Path.GetTempPath(),"PrintStudio-Browser-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,name);
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                await Copy(input,f,len);
            if(disposed==0){office(request,path);dir=null;}
        }catch(Exception){Send("convert|"+m.Groups[1].Value+"|error|המסמך לא הועבר. בדקו את שם הקובץ ואת המקום הפנוי.");}
        finally{if(dir!=null)Clean(dir);Volatile.Write(ref upload,0);}
    }
    public static void Clean(string dir){
        try{
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return;
            foreach(var f in Directory.GetFiles(dir))File.Delete(f);
            Directory.Delete(dir);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void Finish(){Close(true);}
    void Close(bool notify){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        expiry.Dispose();
        try{if(notify)ended();}
        finally{
            server.Stop();
            // Dispose HTTP streams off the closing callback, including its own socket.
            Task.Run(()=>stop.Cancel());
        }
    }
    public void Dispose(){Close(false);}
 }
}
