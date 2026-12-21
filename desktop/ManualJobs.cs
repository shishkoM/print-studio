using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

namespace PrintStudio {
    // Only pick up complete PDFs saved to this user's dedicated drop folder.
    // Never rename or delete a user's input. A receipt survives removal of the queue copy.
    internal static class ManualJobs {
        static void SafeDirectory(string path) {
            if ((Directory.CreateDirectory(path).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("תיקיית הקליטה אינה יכולה להיות קישור.");
        }
        static bool Complete(FileStream f) {
            if (f.Length < 12 || f.Length > 180L*1024*1024) return false;
            byte[] header = new byte[5];
            if (f.Read(header,0,5)!=5 || Encoding.ASCII.GetString(header)!="%PDF-") return false;
            byte[] end=new byte[(int)Math.Min(1024L,f.Length)];
            f.Position=f.Length-end.Length;
            if(f.Read(end,0,end.Length)!=end.Length) return false;
            return Encoding.ASCII.GetString(end).TrimEnd('\0',' ','\r','\n','\t','\f').EndsWith("%%EOF",StringComparison.Ordinal);
        }
        public static int Import(string folder, string inbox) {
            SafeDirectory(folder); SafeDirectory(inbox);
            string records=Path.Combine(inbox,"Imported");
            SafeDirectory(records);
            int count=0;
            foreach (var path in Directory.EnumerateFiles(folder,"*.pdf",SearchOption.TopDirectoryOnly)) {
                try {
                    var info=new FileInfo(path);
                    if(!info.Extension.Equals(".pdf",StringComparison.OrdinalIgnoreCase) ||
                       (info.Attributes & FileAttributes.ReparsePoint)!=0)continue;
                    var key=info.Name+"\n"+info.LastWriteTimeUtc.Ticks+"\n"+info.Length;
                    string id;
                    using(var hash=SHA256.Create())
                        id=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","").ToLowerInvariant();
                    string marker=Path.Combine(records,id);
                    if (File.Exists(marker)) continue;
                    using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                        if(info.LastWriteTimeUtc.Ticks<621355968000000000L || !Complete(f) || f.Length!=info.Length || File.GetLastWriteTimeUtc(path)!=info.LastWriteTimeUtc)continue;
                        string stem="job-"+((info.LastWriteTimeUtc.Ticks-621355968000000000L)/10).ToString("D20",System.Globalization.CultureInfo.InvariantCulture)+"-"+id.Substring(0,32);
                        string final=Path.Combine(inbox,stem+".pdf");
                        if (!File.Exists(final)) {
                            string temp=Path.Combine(inbox,Guid.NewGuid().ToString("N")+".part");
                            try {
                                f.Position=0;
                                using(var w=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                                    f.CopyTo(w); w.Flush(true);
                                }
                                File.Move(temp,final); count++;
                            } finally {if(File.Exists(temp))File.Delete(temp);}
                        }
                        using(File.Open(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                    }
                } catch(IOException ex) when (ex is FileNotFoundException || (ex.HResult & 65535)==32 || (ex.HResult & 65535)==33) {
                    // A PDF is still being saved or moved. Retry on the next scan.
                }
            }
            return count;
        }
    }
}
