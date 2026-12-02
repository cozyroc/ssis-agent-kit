using System;
using Microsoft.SqlServer.Dts.Runtime;

static class Load
{
    static int Main(string[] args)
    {
        var proj = Project.OpenProject(args[0]);
        foreach (PackageItem pi in proj.PackageItems)
        {
            Console.WriteLine("package " + pi.StreamName);
            try
            {
                var p = pi.Package;
                Console.WriteLine("  loaded: " + p.Name);
                var r = p.Validate(null, null, null, null);
                Console.WriteLine("  validate: " + r);
                foreach (DtsError e in p.Errors) Console.WriteLine("   ERR " + e.ErrorCode.ToString("X") + " " + e.Description);
                foreach (DtsWarning w in p.Warnings) Console.WriteLine("   WARN " + w.Description);
            }
            catch (Exception ex) { Console.WriteLine("  EXC " + ex.Message); }
        }
        return 0;
    }
}
