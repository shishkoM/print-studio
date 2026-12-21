using System;
using System.IO;
using System.Threading;
using Windows.Management.Deployment;
using Windows.Foundation;
namespace PrintStudio.Setup {
    internal static class Auto {
        // Called only by the elevated task. The input path is always internal to the installer.
        internal static void Register() {
            string path=Path.Combine(Path.GetTempPath(),"PrintStudio-"+Guid.NewGuid().ToString("N")+".msix");
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read)) {
                try { Payload.WriteVerified(file); file.Flush(true); }
                catch { file.Dispose(); File.Delete(path); throw; }
            }
            try {
                using(var read=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    Payload.Verify(read);
                    var options=new AddPackageOptions { AllowUnsigned=true };
                    var operation=new PackageManager().AddPackageByUriAsync(new Uri(path),options);
                    while(operation.Status==AsyncStatus.Started) Thread.Sleep(150);
                    try {
                        var result=operation.GetResults();
                        if(result.ExtendedErrorCode!=null || !result.IsRegistered)
                            throw new InvalidOperationException(result.ErrorText+"\n"+result.ActivityId,result.ExtendedErrorCode);
                    } finally {operation.Close();}
                }
            } finally {try { File.Delete(path); } catch(IOException) {}}
        }
    }
}
