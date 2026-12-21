using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using PrintStudio;
public static class Intake {
  public static int Main(string[] args) {
    string root=Path.Combine(Path.GetTempPath(), "StudioQA-"+Guid.NewGuid().ToString("N"));
    string source=Directory.CreateDirectory(Path.Combine(root,"מקור עם רווח")).FullName;
    string target=Path.Combine(root,"Inbox");
    try {
      var data=File.ReadAllBytes(args[0]);
      File.WriteAllText(Path.Combine(source,"incomplete.pdf"),"%PDF-1.7\nstartxref");
      File.WriteAllText(Path.Combine(source,"unrelated.pdf"),"invalid document %%EOF");
      File.WriteAllBytes(Path.Combine(source,"skip.part"),data);
      if(ManualJobs.Import(source,target)!=0)throw new Exception("partial input");
      Parallel.For(0,250,i=>File.WriteAllBytes(Path.Combine(source,"עבודה "+i+".pdf"),data));
      if(ManualJobs.Import(source,target)!=250 || ManualJobs.Import(source,target)!=0)throw new Exception("lost or repeated import");
      var jobs=Directory.GetFiles(target,"*.pdf");
      if(jobs.Length!=250 || jobs.Any(n=>!Regex.IsMatch(Path.GetFileName(n),@"^job-[0-9]{20}-[a-f0-9]{32}\.pdf$")|| !data.SequenceEqual(File.ReadAllBytes(n))))throw new Exception("job identity");
      foreach(string job in jobs)File.Delete(job);
      if(ManualJobs.Import(source,target)!=0 || Directory.GetFiles(source).Length!=253)throw new Exception("original/receipt");
      File.WriteAllBytes(Path.Combine(source,"incomplete.pdf"),data);
      if(ManualJobs.Import(source,target)!=1)throw new Exception("retry");
      Console.WriteLine("PASS: 250 PDF jobs, Hebrew names, partial file retry, stable receipts, preserved sources");
      OfficeChecks.Run(root);
      return 0;
    } finally {Directory.Delete(root,true);}
  }
}
