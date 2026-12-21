using System;
using System.Text;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Printing;
using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Linq;
[assembly: AssemblyTitle("Print Studio")]
[assembly: AssemblyDescription("Local print layout editor for Windows")]
[assembly: AssemblyVersion("5.7.0.0")]
namespace PrintStudio {
 internal static class Studio {
    internal const string Queue="Print Studio 5", PdfQueue="Print Studio 5 (PDF)", Key=@"Software\PrintStudioDesk";
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetCurrentPackageFamilyName(ref int len, StringBuilder dest);
    static string Family(){
        int n=0; if(GetCurrentPackageFamilyName(ref n,null)!=122||n<1||n>512)return null;
        var buf=new StringBuilder(n);return GetCurrentPackageFamilyName(ref n,buf)==0?buf.ToString():null;
    }
    internal static readonly string FamilyName=Family();
    internal static readonly bool Packaged=FamilyName!=null;
    static string StatePath(){
        if(Packaged){
           var data=Type.GetType("Windows.Storage.ApplicationData, Windows.Storage, ContentType=WindowsRuntime",false);
           var folder=Type.GetType("Windows.Storage.StorageFolder, Windows.Storage, ContentType=WindowsRuntime",false);
           if(data!=null&&folder!=null){
              try{
                var store=data.GetProperty("Current").GetValue(null,null);
                var dir=data.GetProperty("LocalFolder").GetValue(store,null);
                var full=(string)folder.GetProperty("Path").GetValue(dir,null);
                if(!String.IsNullOrEmpty(full))return full;
              }catch{}
           }
           return Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"),"Packages",FamilyName,"LocalState");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PrintStudioDesk5");
    }
    internal static readonly string Root=StatePath();
    internal static readonly string Inbox=Path.Combine(Root,"Inbox");
    internal static readonly string Drop=Path.Combine(Root,"Print Studio PDF");
    internal static readonly string Sid=WindowsIdentity.GetCurrent().User.Value;
    internal static readonly string Instance=@"Local\PrintStudio5_"+Sid+(Packaged?"_installed":"_portable");
    internal static void Alert(string message){
      MessageBox.Show(message,Queue,MessageBoxButtons.OK,MessageBoxIcon.Information,MessageBoxDefaultButton.Button1,MessageBoxOptions.RtlReading|MessageBoxOptions.RightAlign);
    }
    internal static bool Confirm(string text){
      return MessageBox.Show(text,Queue,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2,MessageBoxOptions.RtlReading|MessageBoxOptions.RightAlign)==DialogResult.Yes;
    }
    internal static void Shell(string path){Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
    internal static void Folder(){Shell(Inbox);}
    [DllImport("winspool.drv",EntryPoint="OpenPrinterW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool OpenPrinter(string name,out IntPtr handle,IntPtr defaults);
    [DllImport("winspool.drv",EntryPoint="GetPrinterW",SetLastError=true)]
    static extern bool GetPrinter(IntPtr handle,int level,IntPtr data,int count,out int needed);
    [DllImport("winspool.drv")]static extern bool ClosePrinter(IntPtr handle);
    internal static string GetPort(string name){
       IntPtr h;if(String.IsNullOrWhiteSpace(name)||!OpenPrinter(name,out h,IntPtr.Zero))return null;
       try{
         int size;GetPrinter(h,5,IntPtr.Zero,0,out size);
         if(size<16||size>1024*1024)return null;
         var data=Marshal.AllocHGlobal(size);
         try{if(!GetPrinter(h,5,data,size,out size))return null;
             return Marshal.PtrToStringUni(Marshal.ReadIntPtr(data,IntPtr.Size));}
         finally{Marshal.FreeHGlobal(data);}
       }finally{ClosePrinter(h);}
    }
    internal static bool IsUs(string printer){
       if(String.IsNullOrWhiteSpace(printer))return true;
       string leaf=printer.Substring(printer.LastIndexOf('\\')+1).Trim();
       return leaf.Equals(Queue,StringComparison.OrdinalIgnoreCase)
           ||leaf.Equals("Print Studio",StringComparison.OrdinalIgnoreCase)
           ||leaf.StartsWith(Queue+" (",StringComparison.OrdinalIgnoreCase);
    }
    static bool InputPort(string port){
       return !String.IsNullOrEmpty(port) &&
              (port.StartsWith("Local.PrintStudio5.Preview_",StringComparison.OrdinalIgnoreCase) ||
               port.IndexOf("printstudio5:",StringComparison.OrdinalIgnoreCase)>=0 ||
               port.IndexOf(@"\PrintStudioDesk\Inbox\",StringComparison.OrdinalIgnoreCase)>=0 ||
               port.IndexOf(@"\PrintStudioDesk5\Inbox\",StringComparison.OrdinalIgnoreCase)>=0);
    }
    // Discover renamed local input queues in a single spooler call. Do not
    // open every network printer while populating the picker.
    [StructLayout(LayoutKind.Sequential)]
    struct LocalQueue { public IntPtr Name,Port; public uint Attributes,DeviceTimeout,RetryTimeout; }
    [DllImport("winspool.drv", EntryPoint="EnumPrintersW", ExactSpelling=true, SetLastError=true)]
    static extern bool EnumLocal(uint flags,IntPtr server,uint level,IntPtr data,uint size,out uint needed,out uint count);
    static HashSet<string> InputNames(){
       var blocked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
       uint bytes,count,needed;
       EnumLocal(2,IntPtr.Zero,5,IntPtr.Zero,0,out bytes,out count);
       if(bytes==0||bytes>16777216)return blocked;
       var buffer=Marshal.AllocHGlobal((int)bytes);
       try{
          int size=Marshal.SizeOf(typeof(LocalQueue));
          if(EnumLocal(2,IntPtr.Zero,5,buffer,bytes,out needed,out count)&&count<=bytes/size){
             for(int index=0;index<count;index++){
                var item=(LocalQueue)Marshal.PtrToStructure(IntPtr.Add(buffer,index*size),typeof(LocalQueue));
                if(InputPort(Marshal.PtrToStringUni(item.Port)))blocked.Add(Marshal.PtrToStringUni(item.Name));
             }
          }
       }finally{Marshal.FreeHGlobal(buffer);}
       return blocked;
    }
    internal static void Verify(string printer){
       if(IsUs(printer))throw new Exception("בחרו מדפסת יעד אחרת. שליחה בחזרה ל־Print Studio חסומה.");
       var port=GetPort(printer);
       if(string.IsNullOrEmpty(port))throw new Exception("לא ניתן לוודא את יציאת המדפסת. בדקו את החיבור ובחרו מדפסת זמינה.");
       if(InputPort(port)||(!port.Equals("PORTPROMPT:",StringComparison.OrdinalIgnoreCase)&&String.Equals(GetPort(Queue),port,StringComparison.OrdinalIgnoreCase)))
           throw new Exception("אי אפשר להדפיס אל יציאת הקלט של הסטודיו.");
    }
    internal static string[] Targets(){
       var blocked=InputNames();
       return PrinterSettings.InstalledPrinters.Cast<string>().Where(n=>!IsUs(n)&&!blocked.Contains(n))
         .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static string RequireTarget(string name){
       if(IsUs(name)||!Targets().Contains(name))
           throw new InvalidOperationException("מדפסת הפלט אינה זמינה. רעננו את הרשימה ובחרו מדפסת אחרת.");
       Verify(name);
       return name;
    }
    internal static string Preferred(string[] targets=null){
        if(targets==null)targets=Targets();
        string saved;using(var k=Registry.CurrentUser.OpenSubKey(Key))saved=k?.GetValue("Target") as string;
        if(targets.Contains(saved))return saved;
        var def=new PrinterSettings().PrinterName;
        string[] virtuals={"PDF","XPS","OneNote","Fax","Print Studio"};
        Func<string,bool> normal=x=>!virtuals.Any(v=>x.IndexOf(v,StringComparison.OrdinalIgnoreCase)>=0);
        return (targets.Contains(def)&&normal(def)?def:null)??targets.FirstOrDefault(normal)??targets.FirstOrDefault();
    }
    internal static void Remember(string name){
       Verify(name);using(var k=Registry.CurrentUser.CreateSubKey(Key))k.SetValue("Target",name);
    }
    public static void Choose(IWin32Window parent){
      using(var w=new Form{Text="מדפסת הפלט של הסטודיו",Width=485,Height=210,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,StartPosition=FormStartPosition.CenterParent,RightToLeft=RightToLeft.Yes,Font=new Font("Segoe UI",10)}){
         var box=new ComboBox{Left=20,Top=59,Width=427,DropDownStyle=ComboBoxStyle.DropDownList};
         box.Items.AddRange(Targets());box.SelectedItem=Preferred();
         var ok=new Button{Left=307,Top=106,Width=140,Height=35,Text="שמירה",DialogResult=DialogResult.OK};
         w.Controls.AddRange(new Control[]{new Label{Left=20,Top=15,Width=427,Height=40,Text="בחירה זו תחול בסטודיו בלבד. אפשר לשנות יעד גם בכל הדפסה."},box,ok});
         w.AcceptButton=ok;ok.Enabled=box.Items.Count>0;
         if(w.ShowDialog(parent)==DialogResult.OK&&box.SelectedItem!=null)Remember((string)box.SelectedItem);
      }
    }
 }
}
