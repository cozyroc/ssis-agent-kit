using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

// Generates a skeleton project (.ispac) with the project-level parts (params, conmgrs, manifest) via the managed object model.
// Finish.ps1 then swaps in the real package files.
static class Proj
{
    static int Main(string[] args)
    {
        string outPath = args[0]; string exportFolder = args[1];
        var proj = Project.CreateProject();
        proj.Name = "CustomerSales";
        proj.ProtectionLevel = DTSProtectionLevel.DontSaveSensitive;
        var ld = proj.Parameters.Add("LoadDate", TypeCode.DateTime); ld.Value = new DateTime(2026, 11, 1);
        var ef = proj.Parameters.Add("ExportFolder", TypeCode.String); ef.Value = exportFolder;
        var s = proj.ConnectionManagerItems.Add("OLEDB", "Source.conmgr");
        s.ConnectionManager.Name = "Source";
        s.ConnectionManager.ConnectionString = "Data Source=localhost;Initial Catalog=SsisCmp_Source;Provider=MSOLEDBSQL;Integrated Security=SSPI;Application Name=SSIS-CustomerSales;";
        var w = proj.ConnectionManagerItems.Add("OLEDB", "Warehouse.conmgr");
        w.ConnectionManager.Name = "Warehouse";
        w.ConnectionManager.ConnectionString = "Data Source=localhost;Initial Catalog=SsisCmp_R2_SonnetPlain;Provider=MSOLEDBSQL;Integrated Security=SSPI;Application Name=SSIS-CustomerSales;";
        foreach (var n in new[] { "Stg_Customer", "Export_TerritorySales" })
        {
            var p = new Package(); p.Name = n;
            proj.PackageItems.Add(p, n + ".dtsx");
            if (n == "Stg_Customer") {
                var pk = proj.PackageItems[0].Package;
                Console.WriteLine("conns in pkg: " + pk.Connections.Count);
                foreach (ConnectionManager c in pk.Connections) Console.WriteLine("  " + c.Name + " " + c.ID);
                var th = (TaskHost)pk.Executables.Add("STOCK:SQLTask"); th.Name = "T";
                th.Properties["Connection"].SetValue(th, pk.Connections["Warehouse"].ID);
                th.Properties["SqlStatementSource"].SetValue(th, "select 1");
            }
        }
        if (File.Exists(outPath)) File.Delete(outPath);
        proj.SaveTo(outPath);
        Console.WriteLine("saved " + outPath);
        return 0;
    }
}

