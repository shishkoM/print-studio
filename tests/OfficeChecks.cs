using System;
using System.IO;
using System.Threading;
using System.Reflection;
using PrintStudio;
using System.IO.Compression;

// Late-bound stand-in. No dependency on an Office installation or on an interactive desktop.
public sealed class OfficeChecks
{
    public OfficeChecks Documents => this; public OfficeChecks Workbooks => this; public OfficeChecks Presentations => this; public OfficeChecks Options => this;
    public bool Visible { get; set; } = false;
    public bool EnableEvents { get; set; } = true;
    public int AutomationSecurity { get; set; } = 2;
    public bool UpdateLinksAtOpen { get; set; } = true;
    public bool UpdateFieldsAtPrint { get; set; } = true;
    public bool UpdateLinksAtPrint { get; set; } = true;
    public object DisplayAlerts { get; set; } = 111;
    public int Count { get; set; } = 0;
    public string Engine;
    public bool Closed, QuitCalled, Exported, Fail;
    public static void Check(bool ok) { if (!ok) throw new Exception("check failed"); }
    public OfficeChecks Open(string file, bool confirm, bool read, bool recent, string pw, object a = null, bool rev = true, object b = null, object c = null, object d = null, object e = null, bool visible = true, object f = null, bool repair = true, object g = null, bool silent = false)
    {
        Check(Engine == "Word" && !confirm && read && !recent && !rev && !visible && !repair && silent);
        Check(!UpdateLinksAtOpen && !UpdateLinksAtPrint && !UpdateFieldsAtPrint && AutomationSecurity == 3); return this;
    }
    public OfficeChecks Open(string file, int upd, bool read, object a = null, string pw = "", object b = null, bool ignore = false, object c = null, object d = null, object e = null, bool notify = true, object f = null, bool recent = true, bool local = false)
    {
        Check(Engine == "Excel" && upd == 0 && read && !recent && !notify && local && !EnableEvents && AutomationSecurity == 3); return this;
    }
    public OfficeChecks Open(string file, int read, int untitled, int window) { Check(Engine == "PowerPoint" && read == -1 && window == 0 && AutomationSecurity == 3); return this; }
    public OfficeChecks OpenEx(string path, short flags) { Check(Engine == "Visio" && (flags & 458) == 458); return this; }
    void Complete(bool ok) { Check(ok); Exported = true; if (Fail) throw new ApplicationException(); }
    public void ExportAsFixedFormat(string path, int type, bool open, int optimize, int range, int from, int to, int item, bool props) { Complete(type == 17 && path == "result.pdf" && !open && range == 0 && item == 0 && !props && Engine == "Word"); }
    public void ExportAsFixedFormat(int type, string path, int quality, bool prop, bool ignore, object from = null, object to = null, bool open = true) { Complete(type == 0 && path == "result.pdf" && !open && !ignore && Engine == "Excel"); }
    public void SaveCopyAs(string path, int format, int embed) { Complete(format == 32 && path == "result.pdf" && Engine == "PowerPoint"); }
    public void ExportAsFixedFormat(int format, string path, int intent, int range) { Complete(format == 1 && range == 0 && path == "result.pdf" && Engine == "Visio"); }
    public void Close(object changes) { Check(Convert.ToInt32(changes) == 0); Closed = true; }
    public void Close() { Closed = true; }
    public void Quit() { QuitCalled = true; }
    public static void Run(string root)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "packages")).FullName;
        void Package(string filename, string part, string xml)
        {
            using var package = ZipFile.Open(Path.Combine(directory, filename), ZipArchiveMode.Create);
            using var output = new StreamWriter(package.CreateEntry(part).Open());
            output.Write(xml);
        }
        Package("allow.docx", "word/document.xml", "<doc><instrText>PAGE</instrText></doc>");
        Package("link.docx", "word/_rels/document.xml.rels", "<Relationship TargetMode='External' Type='a/hyperlink'/>");
        Package("block1.docx", "word/_rels/document.xml.rels", "<Relationship TargetMode='External' Type='a/image'/>");
        Package("block2.docx", "word/vbaProject.bin", "");
        Package("block3.xlsx", "xl/connections.xml", "");
        Package("block4.docx", "word/header1.xml", "<doc><instrText>INCLUDETEXT a</instrText></doc>");
        var args = Directory.GetFiles(directory);
        foreach (var file in args)
        {
            bool block = Path.GetFileName(file).StartsWith("block"); bool caught = false;
            try { OfficeConvert.InspectPackage(file); } catch (OfficeConvert.Problem) { caught = true; }
            Check(caught == block);
        }
        foreach (var engine in new string[] { "Word", "Excel", "PowerPoint", "Visio" }) for (int i = 0; i < 4; i++)
            {
                var mock = new OfficeChecks { Engine = engine, Fail = i == 1, Count = i == 2 ? 1 : 0 };
                bool failed = false, cancelled = false;
                try { OfficeConvert.ExportWith(mock, engine, "original", "result.pdf", new CancellationToken(i == 3)); }
                catch (TargetInvocationException e) when (e.InnerException is ApplicationException) { failed = true; }
                catch (OperationCanceledException) { cancelled = true; }
                Check(failed == mock.Fail && cancelled == (i == 3));
                Check(mock.Closed == !cancelled && mock.Exported == !cancelled && mock.QuitCalled == (mock.Count == 0 && engine != "PowerPoint"));
                Check(mock.EnableEvents && mock.AutomationSecurity == 2 && mock.UpdateLinksAtOpen && mock.UpdateFieldsAtPrint && mock.UpdateLinksAtPrint && (int)mock.DisplayAlerts == 111);
                Console.WriteLine("PASS mock " + engine + " " + new string[] { "export", "export error", "existing instance", "cancelled" }[i]);
            }
        Console.WriteLine($"PASS package filters {args.Length}");
    }
}
