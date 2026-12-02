using System;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
public static class Probe {
  public static void Run(string[] names) {
    var app = new Application();
    foreach (var nm in names) {
      var pk = new Package();
      var th = (TaskHost)pk.Executables.Add("STOCK:PipelineTask");
      var pl = (MainPipe)th.InnerObject;
      var c = pl.ComponentMetaDataCollection.New();
      c.ComponentClassID = app.PipelineComponentInfos[nm].CreationName;
      var inst = c.Instantiate();
      inst.ProvideComponentProperties();
      Console.WriteLine("== " + nm);
      foreach (IDTSCustomProperty100 p in c.CustomPropertyCollection) Console.WriteLine("  prop " + p.Name + " = " + p.Value);
      foreach (IDTSRuntimeConnection100 r in c.RuntimeConnectionCollection) Console.WriteLine("  conn " + r.Name);
      foreach (IDTSOutput100 o in c.OutputCollection) Console.WriteLine("  out " + o.Name + " err=" + o.IsErrorOut);
      foreach (IDTSInput100 o in c.InputCollection) Console.WriteLine("  in " + o.Name);
    }
  }
}
