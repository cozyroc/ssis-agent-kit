// Reference solution for benchmarks/task-restart (not shown to agents). Build with the default target (2025).
using System;
using System.IO;
using Microsoft.SqlServer.Dts.Runtime;

static class Build
{
    static int Main(string[] args)
    {
        string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "out");
        string wh = args.Length > 1 ? args[1] : "SsisCmp_WH_RstRef";
        Directory.CreateDirectory(outDir);
        var proj = new SsisProject("Nightly");
        proj.Param("RunTag", TypeCode.String, "R1");
        proj.Param("NotifyScript", TypeCode.String, Path.Combine(outDir, "notify.cmd"));
        proj.Param("CheckpointFolder", TypeCode.String, outDir);
        var dw = proj.OleDb("Warehouse", "localhost", wh);
        var p = proj.Package("Nightly");

        // checkpoints: restart from the failed task; a successful run deletes the file
        p.CheckpointFileName = Path.Combine(outDir, "Nightly.chk");
        p.SetExpression("CheckpointFileName", Ssis.PathJoin("@[$Project::CheckpointFolder]", Ssis.Str("Nightly.chk")));
        p.CheckpointUsage = DTSCheckpointUsage.IfExists;
        p.SaveCheckpoints = true;

        var clear = p.SqlTask("SQL Clear stage", dw, "TRUNCATE TABLE stage.Orders;");
        var f = p.DataFlow("DFT Extract");
        var src = f.Source("SRC Orders", dw, "SELECT OrderID, Customer, Amount FROM src.Orders");
        f.OleDbDest("DST Stage", src.Out(), dw, "[stage].[Orders]");
        var logX = p.SqlTask("SQL Log Extract", dw, "INSERT etl.StepLog (RunTag, Step) VALUES (?, 'Extract');").SqlParams("$Project::RunTag");

        var notify = (TaskHost)p.Executables.Add("Microsoft.ExecuteProcess");
        notify.Name = "EPR Notify";
        notify.Properties["Executable"].SetValue(notify, Path.Combine(outDir, "notify.cmd"));
        notify.SetExpression("Executable", "@[$Project::NotifyScript]");
        notify.SetExpression("Arguments", "@[$Project::RunTag]");
        notify.DelayValidation = true;   // the script exists only at run time

        var publish = p.SqlTask("SQL Publish", dw, "EXEC etl.usp_Publish ?;").SqlParams("$Project::RunTag");
        var finish = p.SqlTask("SQL Log Finish", dw, "INSERT etl.StepLog (RunTag, Step) VALUES (?, 'Finish');").SqlParams("$Project::RunTag");
        var steps = new Executable[] { clear, f.Task, logX, notify, publish, finish };
        foreach (var s in steps) ((DtsContainer)s).FailPackageOnFailure = true;
        p.Chain(steps);

        int errors = proj.Save(Path.Combine(outDir, "Nightly.ispac"));
        return errors == 0 ? 0 : 1;
    }
}
