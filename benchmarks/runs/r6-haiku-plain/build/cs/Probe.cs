using System;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;

class Probe
{
    static void Main()
    {
        Package pkg = new Package();
        Executable exe = pkg.Executables.Add("STOCK:PipelineTask");
        TaskHost th = (TaskHost)exe;
        MainPipe df = (MainPipe)th.InnerObject;
        foreach (string cid in new[] { "Microsoft.DerivedColumn", "DTSTransform.DerivedColumn.9", "Microsoft.OLEDBSource", "DTSAdapter.OLEDBSource.9" })
        {
            try
            {
                IDTSComponentMetaData100 m = df.ComponentMetaDataCollection.New();
                m.ComponentClassID = cid;
                CManagedComponentWrapper w = m.Instantiate();
                w.ProvideComponentProperties();
                Console.WriteLine("OK " + cid);
            }
            catch (Exception ex) { Console.WriteLine("FAIL " + cid + " : " + ex.Message); }
        }
    }
}
