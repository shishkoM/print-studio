using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;

namespace PrintStudio {
  internal static class OutputTest {
    [STAThread]
    static void Main() {
      if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true" ||
          Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")
        throw new Exception("Requires the disposable hosted Windows test VM.");
      const string target="Studio Output Test";
      string port=Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"),"studio-picker-result.pdf");
      if(!String.Equals(Studio.GetPort(target),port,StringComparison.OrdinalIgnoreCase)||File.Exists(port))
        throw new Exception("Unexpected test port.");
      string previous=new PrinterSettings().PrinterName;
      using(var window=new Window(null,null)) window.ExercisePicker(target);
      if(previous!=new PrinterSettings().PrinterName)throw new Exception("Changed Windows default.");
    }
  }

  internal sealed partial class Window {
    internal void ExercisePicker(string target) {
      var visible=Studio.Targets();
      if(!visible.Contains(target)||visible.Any(Studio.IsUs))throw new Exception("Unexpected output queue list.");
      string[] request={"print","1","210","297","none","1","1","1","fit","default","default","","once"};
      foreach(string name in new[]{"",Studio.Queue,Studio.PdfQueue,@"\\server\Print Studio 5","Missing Output Queue"}){
        request[11]=Uri.EscapeDataString(name);
        try{Prepare(request);}
        catch(InvalidOperationException){ResetPrint();continue;}
        throw new Exception("Unconfirmed or recursive destination accepted.");
      }
      request[11]=Uri.EscapeDataString(target);
      Prepare(request);
      if(rememberOutput || printDoc.PrinterSettings.PrinterName!=target)
        throw new Exception("Job-only destination was not respected.");
      printDoc.PrinterSettings.PrinterName=Studio.PdfQueue;
      bool rejected=false;
      try{VerifyOutput();}catch(Exception){rejected=true;}
      if(!rejected)throw new Exception("Destination change was not blocked.");
      ResetPrint();

      Prepare(request);
      using(var stream=new MemoryStream())
      using(var canvas=new Bitmap(210,297)){
        using(var g=Graphics.FromImage(canvas)){
          g.Clear(Color.White);
          g.DrawString("Print Studio output",SystemFonts.DefaultFont,Brushes.Black,10,15);
        }
        canvas.Save(stream,ImageFormat.Png);
        images.Add(stream.ToArray());
      }
      VerifyOutput();
      printDoc.Print();
      ResetPrint();
    }
  }
}
