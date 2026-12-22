using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Linq;

namespace PrintStudio.Setup {
    internal static class Payload {
        internal const string Title="Print Studio "+BuildInfo.Version;
        static readonly string[] Files={
            "PrintStudio.exe","WebView2Loader.dll","Microsoft.Web.WebView2.WinForms.dll",
            "Microsoft.Web.WebView2.Core.dll","WebView2-LICENSE.txt","WebView2-NOTICE.txt"
        };
        internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PrintStudio5",Package.Sha.Substring(0,16));
        internal static readonly string Drop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PrintStudioDesk5","Print Studio PDF");
        internal static string Editor {get{return Path.Combine(Folder,"PrintStudio.exe");}}
        internal static void Verify(Stream input) {
            input.Position=0;
            using(var h=SHA256.Create())
                if(BitConverter.ToString(h.ComputeHash(input)).Replace("-","")!=Package.Sha)
                    throw new InvalidDataException("חבילת היישום אינה תואמת למתקין. הורידו את הקובץ מחדש.");
            input.Position=0;
        }
        internal static void WriteVerified(Stream output) {
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("PrintStudio5.msix")){
                Verify(input);
                input.CopyTo(output);
            }
        }
        static bool Matches(string dir,ZipArchive bundle) {
            foreach(string file in Files){
                string target=Path.Combine(dir,file);
                if(!File.Exists(target)||(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)return false;
                using(var f=File.OpenRead(target))
                using(var expected=bundle.GetEntry(file).Open())
                using(var h=SHA256.Create())
                    if(!h.ComputeHash(f).SequenceEqual(h.ComputeHash(expected)))return false;
            }
            return true;
        }
        internal static void Extract(string dir) {
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("PrintStudio5.msix")){
                Verify(input);
                using(var bundle=new ZipArchive(input,ZipArchiveMode.Read)){
                    if(Directory.Exists(dir)){
                        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0||!Matches(dir,bundle))
                            throw new IOException("קיימת תיקיית התקנה שונה. סגרו את הסטודיו ושנו את שמה לפני ניסיון נוסף.\n"+dir);
                        return;
                    }
                    string stage=dir+".stage-"+Guid.NewGuid().ToString("N");
                    Directory.CreateDirectory(stage);
                    try {
                        foreach(string file in Files)
                            using(var source=bundle.GetEntry(file).Open())
                            using(var dest=new FileStream(Path.Combine(stage,file),FileMode.CreateNew,FileAccess.Write))
                                source.CopyTo(dest);
                        if(!Matches(stage,bundle))throw new InvalidDataException("בדיקת קובצי ההתקנה נכשלה.");
                        Directory.Move(stage,dir);
                    } finally { if(Directory.Exists(stage)) Directory.Delete(stage,true); }
                }
            }
        }
        // Windows Script Host COM creates .lnk files in process. No script or console host is launched.
        static void Link(string parent,string name,string target,bool folder=false) {
            Directory.CreateDirectory(parent);
            string path=Path.Combine(parent,name+".lnk");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            try {
                dynamic item=shell.CreateShortcut(path);
                try {
                    if(File.Exists(path)){
                        string existing=(string)item.TargetPath;
                        string root=Path.GetDirectoryName(Folder)+Path.DirectorySeparatorChar;
                        if(folder ? !String.Equals(existing,target,StringComparison.OrdinalIgnoreCase) :
                           (!existing.StartsWith(root,StringComparison.OrdinalIgnoreCase) || !existing.EndsWith("\\PrintStudio.exe",StringComparison.OrdinalIgnoreCase)))
                           throw new IOException("קיים קיצור דרך בשם זה ליעד אחר.\n"+path);
                    }
                    item.TargetPath=target;
                    item.Arguments="";
                    item.WorkingDirectory=folder?target:Path.GetDirectoryName(target);
                    item.IconLocation=folder?Path.Combine(Environment.SystemDirectory,"shell32.dll")+",3":target+",0";
                    item.Save();
                } finally {Marshal.FinalReleaseComObject(item);}
            } finally {Marshal.FinalReleaseComObject(shell);}
        }
        internal static void InstallUser(bool desktop) {
            Directory.CreateDirectory(Drop);
            var start=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Link(start,"Print Studio 5 (PDF)",Editor);
            Link(start,"Print Studio PDF",Drop,true);
            if(desktop){
                string d=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                Link(d,"Print Studio 5 (PDF)",Editor);
                Link(d,"Print Studio PDF",Drop,true);
            }
        }
    }
}
