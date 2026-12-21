using System;
using System.Windows.Forms;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Security.Principal;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using Microsoft.Win32;

[assembly:AssemblyVersion("5.4.0.0")]
[assembly:AssemblyTitle("Print Studio Setup")]
[assembly:AssemblyDescription("Print Studio • Windows x64")]
namespace PrintStudio.Setup {
    internal static class Program {
        internal static bool Admin { get {return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);} }
        internal static bool CanRegister { get {return Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","0"))>=26100;} }
        internal static void Error(Exception ex){
            var body=ex.GetBaseException();
            string message=ex.Message+(ex==body?"":"\n"+body.Message)+"\n0x"+body.HResult.ToString("X8");
            MessageBox.Show(message+"\n\nניתן להעתיק את ההודעה בעזרת Ctrl+C.",Payload.Title,MessageBoxButtons.OK,MessageBoxIcon.Error,MessageBoxDefaultButton.Button1,MessageBoxOptions.RtlReading|MessageBoxOptions.RightAlign);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Register() { Auto.Register(); }
        internal static void MachineTask(string action){
            if(!Admin)throw new UnauthorizedAccessException("נדרש אישור מנהל להוספת המדפסת.");
            if(action=="--add-pdf")Printer.Add();
            else if(action=="--register-auto"&&CanRegister)Register();
            else throw new NotSupportedException("להתקנה האוטומטית נדרש Windows 11 בגרסת 24H2 ומעלה.");
        }
        internal static int Elevate(string action){
            var info=new ProcessStartInfo(Application.ExecutablePath,action){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            using(var p=Process.Start(info)){p.WaitForExit();return p.ExitCode;}
        }
        [STAThread]public static int Main(string[] args){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
                if(args.Length==1 && (args[0]=="--add-pdf"||args[0]=="--register-auto")){
                    if(!Admin)return 2;
                    // Confirm the particular action even when this endpoint was opened directly.
                    string text=args[0]=="--add-pdf"?
                       "להוסיף למחשב את המדפסת Print Studio 5 (PDF) באמצעות מנהל ההתקן של Microsoft?":
                       "לרשום את חבילת הניסיון הלא חתומה של Print Studio 5 ואת המדפסת האוטומטית במחשב?";
                    if(MessageBox.Show(text,Payload.Title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2,MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading)!=DialogResult.Yes)return 2;
                    Task.Run(()=>MachineTask(args[0])).GetAwaiter().GetResult(); return 0;
                }
                if(args.Length!=0)return 2;
                if(Admin)throw new InvalidOperationException("פתחו את המתקין בלחיצה רגילה. אם יידרש אישור מנהל, Windows יבקש אותו בהמשך.");
                Application.Run(new Wizard()); return 0;
            } catch(Exception ex){Error(ex);return 1;}
        }
    }
}
