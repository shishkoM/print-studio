using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Drawing.Printing;
using System.Linq;
using System.Threading;

namespace PrintStudio.Setup {
    internal static class Printer {
        internal const string Name="Print Studio 5 (PDF)", Driver="Microsoft Print To PDF", Port="PORTPROMPT:";
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct PrinterInfo {
            public string Server,Name,Share,Port,Driver,Comment,Location;
            public IntPtr DevMode;
            public string Separator,Processor,Type,Parameters;
            public IntPtr Security;
            public uint Attributes,Priority,DefaultPriority,Start,Until,Status,Jobs,PPM;
        }
        [DllImport("winspool.drv",EntryPoint="AddPrinterW",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
        static extern IntPtr AddPrinter(string server,uint level,ref PrinterInfo info);
        [DllImport("winspool.drv",EntryPoint="OpenPrinterW",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool OpenPrinter(string name,out IntPtr handle,IntPtr defaults);
        [DllImport("winspool.drv",EntryPoint="GetPrinterW",ExactSpelling=true,SetLastError=true)]
        static extern bool GetPrinter(IntPtr handle,uint level,IntPtr data,uint length,out uint needed);
        [DllImport("winspool.drv")]
        static extern bool ClosePrinter(IntPtr handle);
        internal static bool Present(string name){
            return PrinterSettings.InstalledPrinters.Cast<string>().Any(x=>String.Equals(x,name,StringComparison.OrdinalIgnoreCase));
        }
        internal static bool Matches(){
            IntPtr h;
            if(!OpenPrinter(Name,out h,IntPtr.Zero))return false;
            try {
                uint size;
                GetPrinter(h,2,IntPtr.Zero,0,out size);
                if(size<Marshal.SizeOf(typeof(PrinterInfo))||size>4194304)return false;
                IntPtr data=Marshal.AllocHGlobal((int)size);
                try{
                    if(!GetPrinter(h,2,data,size,out size))return false;
                    var v=(PrinterInfo)Marshal.PtrToStructure(data,typeof(PrinterInfo));
                    return String.Equals(v.Port,Port,StringComparison.OrdinalIgnoreCase)&&String.Equals(v.Driver,Driver,StringComparison.OrdinalIgnoreCase);
                } finally {Marshal.FreeHGlobal(data);}
            } finally {ClosePrinter(h);}
        }
        internal static void Add(){
            if(Present(Name)){
                if(Matches()) return;
                throw new InvalidOperationException("כבר קיימת מדפסת בשם זה עם הגדרות אחרות. לא שינינו אותה.");
            }
            var info=new PrinterInfo {Name=Name,Port=Port,Driver=Driver,Processor="winprint",Type="RAW",Comment="Print Studio • Save as PDF",Attributes=0x40,Priority=1,DefaultPriority=1};
            var h=AddPrinter(null,2,ref info);
            if(h==IntPtr.Zero){
                int code=Marshal.GetLastWin32Error();
                string note=code==1797?"הפעילו את Microsoft Print to PDF בתכונות Windows ונסו שוב.":"בדקו ששירות ההדפסה פעיל ושמנהל ההתקן Microsoft Print to PDF מותקן.";
                throw new Win32Exception(code,note+"\n"+new Win32Exception(code).Message+" ("+code+")");
            }
            ClosePrinter(h);
            for(int i=0;i<20;i++){if(Matches())return;Thread.Sleep(250);}
            throw new InvalidOperationException("Windows טרם אישר את יצירת מדפסת ה־PDF. בדקו בהגדרות המדפסות.");
        }
    }
}
