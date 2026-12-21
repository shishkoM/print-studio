using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using PrintStudio.Setup;
internal static class TestWindows {
    [STAThread] static int Main(string[] args){
        try {
            if(args.Length==1 && args[0]=="printer"){
                if(!Program.Admin)throw new Exception("Administrator privileges required on the test VM.");
                Printer.Add(); Printer.Add();
                if(!Printer.Matches())throw new Exception("unexpected queue");
                Console.WriteLine("PASS: verified real PDF queue, driver and port twice");return 0;
            }
            if(args.Length==1 && args[0]=="auto"){
                Task.Run(()=>Program.MachineTask("--register-auto")).GetAwaiter().GetResult();
                Console.WriteLine("PASS: registered virtual printer package via WinRT");
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var wizard=new Wizard()){
                wizard.Show();Application.DoEvents();
                if(!wizard.Visible || !wizard.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<RadioButton>()).Any(r=>r.Checked))throw new Exception("mode missing");
                using(var b=new Bitmap(wizard.ClientSize.Width,wizard.ClientSize.Height)){
                    wizard.DrawToBitmap(b,wizard.ClientRectangle);b.Save("out/Wizard.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                wizard.Close();
            }
            var tmp=Path.Combine(Path.GetTempPath(),"PrintStudio-test-"+Guid.NewGuid().ToString("N"));
            try{
                Payload.Extract(tmp); Payload.Extract(tmp);
                string path=Path.Combine(tmp,"PrintStudio.exe");
                if(!File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes("out/PrintStudio.exe")))throw new Exception("payload mismatch");
                File.AppendAllText(path,"test");
                bool refused=false;
                try {Payload.Extract(tmp);} catch(IOException){refused=true;}
                if(!refused)throw new Exception("modified file accepted");
            } finally {if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
            Console.WriteLine("PASS: setup window, extraction, idempotent install, modified file rejected");
            return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
