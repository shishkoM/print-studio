using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Xml;

namespace PrintStudio
{
    // Only a native WebView2 File selected or dropped by the user can start a conversion.
    internal static class OfficeConvert
    {
        internal sealed class Problem : Exception { internal Problem(string reason) : base(reason) { } }
        internal sealed class Result { internal byte[] Pdf; internal string Engine; }
        static readonly SemaphoreSlim Serial = new SemaphoreSlim(1, 1);
        static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");
        const long MaxBytes = 180L * 1024 * 1024;
        static readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase){
     {".doc","Word"},{".docx","Word"},{".dot","Word"},{".dotx","Word"},{".rtf","Word"},{".odt","Word"},{".ott","Word"},
     {".xlsx","Excel"},{".xls","Excel"},{".xltx","Excel"},{".ods","Excel"},{".ots","Excel"},
     {".ppt","PowerPoint"},{".pptx","PowerPoint"},{".pps","PowerPoint"},{".ppsx","PowerPoint"},{".potx","PowerPoint"},{".odp","PowerPoint"},{".otp","PowerPoint"},
     {".vsdx","Visio"},{".vsd","Visio"},{".vstx","Visio"},
     {".odg","LibreOffice"},{".otg","LibreOffice"},{".sxw","LibreOffice"},{".sxc","LibreOffice"},{".sxi","LibreOffice"},{".wpd","LibreOffice"},{".wps","LibreOffice"},{".pub","LibreOffice"},{".fodt","LibreOffice"},{".fods","LibreOffice"},{".fodp","LibreOffice"}
   };
        internal static string Kind(string ext) { string name; return Types.TryGetValue(ext, out name) ? name : null; }
        static string Prog(string engine) { return engine == "Visio" ? "Visio.InvisibleApp" : engine + ".Application"; }
        static Type ComType(string engine)
        {
            if (engine == "LibreOffice") return null;
            try { return Type.GetTypeFromProgID(Prog(engine), false); } catch { return null; }
        }
        static string LibrePath()
        {
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                var root = Environment.GetFolderPath(folder); if (string.IsNullOrWhiteSpace(root)) continue;
                var path = Path.Combine(root, "LibreOffice", "program", "soffice.com");
                if (File.Exists(path)) return path;
            }
            return null;
        }
        internal static string Engines()
        {
            var list = new List<string>();
            foreach (var name in new[] { "Word", "Excel", "PowerPoint", "Visio" }) if (ComType(name) != null) list.Add(name);
            if (LibrePath() != null) list.Add("LibreOffice");
            return String.Join(",", list);
        }
        internal static async Task<Result> ConvertAsync(string file, string mode, CancellationToken token, Action<string> progress)
        {
            await Serial.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var tcs = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
                var thread = new Thread(() =>
                {
                    try { tcs.SetResult(ConvertOne(file, mode, token, progress)); }
                    catch (OperationCanceledException) { tcs.TrySetCanceled(); }
                    catch (Exception e) { tcs.TrySetException(e); }
                });
                thread.IsBackground = false; thread.SetApartmentState(ApartmentState.STA); thread.Start();
                return await tcs.Task.ConfigureAwait(false);
            }
            finally { Serial.Release(); }
        }
        static Result ConvertOne(string original, string mode, CancellationToken token, Action<string> progress)
        {
            token.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(original) || !Path.IsPathRooted(original)) throw new Problem("יש לבחור קובץ שנשמר במחשב.");
            string ext = Path.GetExtension(original).ToLowerInvariant(), engine = Kind(ext);
            if (engine == null) throw new Problem("סוג הקובץ אינו מתאים להמרה אוטומטית.");
            var attr = File.GetAttributes(original);
            if ((attr & FileAttributes.Directory) != 0 || original.StartsWith(@"\\.\") || original.IndexOf(':', 2) >= 0) throw new Problem("נדרש קובץ רגיל.");
            long size = new FileInfo(original).Length; if (size <= 0 || size > MaxBytes) throw new Problem("גודל הקובץ להמרה מוגבל ל־180 מ״ב.");
            var com = ComType(engine);
            bool od = ext.StartsWith(".od") || ext.StartsWith(".ot");
            var libre = LibrePath();
            if (mode == "office" && engine == "LibreOffice") throw new Problem("לסוג הקובץ הזה נדרשת LibreOffice. אפשר לעבור להמרה אוטומטית.");
            if (mode == "libre" || engine == "LibreOffice" || (mode == "auto" && libre != null && (com == null || od)))
            {
                if (libre == null) throw new Problem("LibreOffice לא נמצא בתיקיית ההתקנה הרגילה.");
                engine = "LibreOffice";
            }
            else if (com == null) throw new Problem(engine + " אינו זמין במחשב. נדרשת תוכנת שולחן עבודה מותקנת.");
            progress(engine);
            var work = Path.Combine(Path.GetTempPath(), "PrintStudio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                // Keep the name for file-name fields. Never SaveAs over a user's source.
                var copy = Path.Combine(work, Path.GetFileName(original));
                if (copy.Length >= 212) copy = Path.Combine(work, "Document" + ext);
                File.Copy(original, copy, false);
                if (new FileInfo(copy).Length > MaxBytes) throw new Problem("הקובץ גדול מדי להמרה.");
                InspectPackage(copy);
                token.ThrowIfCancellationRequested();
                string output = Path.Combine(work, "out");
                Directory.CreateDirectory(output);
                string pdf = Path.Combine(output, Path.GetFileNameWithoutExtension(copy) + ".pdf");
                if (engine == "LibreOffice") UseLibre(libre, work, copy, output, token);
                else
                {
                    object app = Activator.CreateInstance(com);
                    try { ExportWith(app, engine, copy, pdf, token); } finally { Release(app); }
                }
                token.ThrowIfCancellationRequested();
                if (!File.Exists(pdf)) throw new Problem(engine + " לא החזיר PDF. בדקו אם המסמך מוגן או דורש אישור פתיחה.");
                var info = new FileInfo(pdf);
                if (info.Length < 12 || info.Length > MaxBytes) throw new Problem("קובץ הפלט ריק או גדול מ־180 מ״ב.");
                var bytes = File.ReadAllBytes(pdf);
                if (Encoding.ASCII.GetString(bytes, 0, 5) != "%PDF-") throw new Problem("תוכנת המקור לא החזירה קובץ PDF תקין.");
                return new Result { Engine = engine, Pdf = bytes };
            }
            finally
            {
                for (int i = 0; i < 4; i++)
                {
                    try { RemoveWork(work); break; } catch { Thread.Sleep(140 * (i + 1)); }
                }
            }
        }
        static void RemoveWork(string dir)
        {
            if (!Directory.Exists(dir)) return;
            var root = new DirectoryInfo(dir);
            if ((root.Attributes & FileAttributes.ReparsePoint) != 0) return;
            foreach (var f in root.GetFiles())
            {
                if ((f.Attributes & FileAttributes.ReparsePoint) == 0) f.IsReadOnly = false;
                f.Delete();
            }
            foreach (var d in root.GetDirectories())
            {
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) d.Delete(); else RemoveWork(d.FullName);
            }
            root.Delete();
        }
        internal static void InspectPackage(string path)
        {
            const string risky = "נמצא קישור לעדכון חיצוני, מאקרו או רכיב פעיל. פתחו את הקובץ בתוכנה המקורית ושלחו ל־Print Studio 5.";
            using (var file = File.OpenRead(path))
            {
                if (file.ReadByte() != 80 || file.ReadByte() != 75) return;
                file.Position = 0;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count > 30000) throw new Problem("המסמך מורכב מדי להמרה.");
                    long total = 0;
                    foreach (var entry in zip.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/').ToLowerInvariant();
                        if (name.EndsWith("vbaproject.bin") || name.Contains("/macrosheets/") || name.Contains("/activex/") ||
                           name.StartsWith("basic/") || name.StartsWith("scripts/") || name.StartsWith("xl/externallinks/") || name == "xl/connections.xml" || name.Contains("/querytables/")) throw new Problem(risky);
                        if (!name.EndsWith(".rels") && name != "content.xml" && !(name.StartsWith("word/") && name.EndsWith(".xml"))) continue;
                        total += entry.Length; if (total > 100L * 1024 * 1024) throw new Problem("קובץ המקור מורכב מדי לבדיקה אוטומטית.");
                        using (var input = entry.Open())
                        using (var r = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 100L * 1024 * 1024 }))
                        {
                            while (r.Read()) if (r.NodeType == XmlNodeType.Element)
                                {
                                    if (r.LocalName == "Relationship" && String.Equals(r.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase) &&
                                        !(r.GetAttribute("Type") ?? "").EndsWith("/hyperlink", StringComparison.OrdinalIgnoreCase)) throw new Problem(risky);
                                    if (r.LocalName == "image" || r.LocalName == "object")
                                    {
                                        string href = r.GetAttribute("href", "http://www.w3.org/1999/xlink") ?? "";
                                        if (href.Contains(":") || href.StartsWith("/") || href.StartsWith("../")) throw new Problem(risky);
                                    }
                                    if (r.LocalName == "instrText" || r.LocalName == "fldSimple")
                                    {
                                        string field = (r.LocalName == "instrText" ? r.ReadString() : r.GetAttribute("instr", "http://schemas.openxmlformats.org/wordprocessingml/2006/main") ?? "").TrimStart().ToUpperInvariant();
                                        if (field.StartsWith("DDE") || field.StartsWith("INCLUDETEXT") || field.StartsWith("INCLUDEPICTURE") || field.StartsWith("LINK ")) throw new Problem(risky);
                                    }
                                }
                        }
                    }
                }
            }
        }
        static object Invoke(object target, string member, BindingFlags action, params object[] args)
        {
            return target.GetType().InvokeMember(member, action | BindingFlags.Public | BindingFlags.Instance | BindingFlags.OptionalParamBinding, null, target, args, Culture);
        }
        static object Get(object target, string member) { return Invoke(target, member, BindingFlags.GetProperty); }
        static void Set(object target, string member, object value) { Invoke(target, member, BindingFlags.SetProperty, value); }
        static object Call(object target, string member, params object[] args) { return Invoke(target, member, BindingFlags.InvokeMethod, args); }
        static void Release(object o) { if (o != null && Marshal.IsComObject(o)) try { Marshal.ReleaseComObject(o); } catch { } }
        static void Quiet(Action a) { try { a(); } catch { } }
        internal static void ExportWith(object app, string engine, string path, string pdf, CancellationToken token)
        {
            bool word = engine == "Word", excel = engine == "Excel", ppt = engine == "PowerPoint", visio = engine == "Visio";
            object collection = null, document = null, options = null;
            var restore = new Stack<Action>();
            Action<object, string, object> value = (o, n, v) =>
            {
                object old = Get(o, n); if (Object.Equals(old, v)) return;
                restore.Push(() => Set(o, n, old)); Set(o, n, v);
            };
            bool owned = false;
            try
            {
                collection = Get(app, excel ? "Workbooks" : ppt ? "Presentations" : "Documents");
                // PowerPoint can share the user's instance. Only close our own presentation.
                owned = !ppt && Convert.ToInt32(Get(collection, "Count")) == 0;
                if (owned && !visio) owned = !Convert.ToBoolean(Get(app, "Visible"));
                if (!visio) value(app, "AutomationSecurity", 3);
                if (word)
                {
                    options = Get(app, "Options");
                    value(options, "UpdateLinksAtOpen", false);
                    value(options, "UpdateFieldsAtPrint", false);
                    value(options, "UpdateLinksAtPrint", false);
                    value(app, "DisplayAlerts", 0);
                }
                else if (excel)
                {
                    value(app, "EnableEvents", false); value(app, "DisplayAlerts", false);
                }
                token.ThrowIfCancellationRequested();
                object m = Type.Missing;
                var password = Guid.NewGuid().ToString("N").Substring(0, 14);
                if (word)
                {
                    document = Call(collection, "Open", path, false, true, false, password, m, false, m, m, m, m, false, m, false, m, true);
                }
                else if (excel)
                {
                    document = Call(collection, "Open", path, 0, true, m, password, m, true, m, m, m, false, m, false, true);
                }
                else if (ppt)
                {
                    document = Call(collection, "Open", path, -1, 0, 0);
                    if (restore.Count != 0) Quiet(restore.Pop());
                }
                else if (visio)
                {
                    document = Call(collection, "OpenEx", path, (short)(2 | 8 | 64 | 128 | 256 | 1024));
                }
                if (document == null) throw new Problem("הפתיחה נחסמה. בדקו אם הקובץ מוגן בתוכנת המקור.");
                token.ThrowIfCancellationRequested();
                if (word) Call(document, "ExportAsFixedFormat", pdf, 17, false, 0, 0, 1, 1, 0, false);
                else if (excel) Call(document, "ExportAsFixedFormat", 0, pdf, 0, false, false, m, m, false);
                else if (ppt) Call(document, "SaveCopyAs", pdf, 32, 0);
                else if (visio) Call(document, "ExportAsFixedFormat", 1, pdf, 1, 0);
            }
            finally
            {
                if (document != null)
                {
                    if (word) Quiet(() => Call(document, "Close", 0));
                    else if (excel) Quiet(() => Call(document, "Close", false));
                    else Quiet(() => Call(document, "Close"));
                    Release(document);
                }
                while (restore.Count > 0) Quiet(restore.Pop());
                if (owned) Quiet(() =>
                {
                    if (Convert.ToInt32(Get(collection, "Count")) == 0 && (visio || !Convert.ToBoolean(Get(app, "Visible")))) Call(app, "Quit");
                });
                Release(options); Release(collection);
            }
        }
        static string Quote(string value) { return "\"" + value + "\""; }
        static void UseLibre(string program, string dir, string copy, string output, CancellationToken token)
        {
            var profile = Path.Combine(dir, "profile");
            var user = Path.Combine(profile, "user"); Directory.CreateDirectory(user);
            File.WriteAllText(Path.Combine(user, "registrymodifications.xcu"),
              "<?xml version=\"1.0\" encoding=\"UTF-8\"?><oor:items xmlns:oor=\"http://openoffice.org/2001/registry\">" +
              "<item oor:path=\"/org.openoffice.Office.Common/Security/Scripting\"><prop oor:name=\"MacroSecurityLevel\" oor:op=\"fuse\"><value>3</value></prop></item></oor:items>", new UTF8Encoding(false));
            var args = Quote("-env:UserInstallation=" + new Uri(profile).AbsoluteUri) + " --headless --nologo --norestore --nodefault --convert-to pdf --outdir " + Quote(output) + " " + Quote(copy);
            using (var worker = Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir }))
            {
                if (worker == null) throw new Problem("לא ניתן להפעיל את LibreOffice.");
                for (int n = 0; !worker.WaitForExit(300); n++)
                {
                    if (n < 600 && !token.IsCancellationRequested) continue;
                    Quiet(() => worker.Kill()); token.ThrowIfCancellationRequested(); throw new Problem("ההמרה ארכה יותר משלוש דקות.");
                }
                if (worker.ExitCode != 0) throw new Problem("LibreOffice לא הצליח להמיר את הקובץ.");
            }
        }
    }
}
