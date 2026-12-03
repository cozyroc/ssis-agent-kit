## Module: control flow (loops, File System, Expression Task, Execute Package)

```csharp
var loop = p.ForEachFile("FEL Files", "@[$Project::ImportFolder]", "*.csv", "User::File");  // each full path -> User::File (create it: p.Var("File", ""))
var lf = loop.DataFlow(p, "DFT Load file");                                 // tasks INSIDE the loop: loop.DataFlow(p, ...), loop.SqlTask(...)
loop.Chain(lf.Task, loop.FileTask("FST Archive", FileOp.MoveFile, "User::File", "User::ArchiveFolder"));
var fl = p.ForLoop("FLC", "@[User::i] = 0", "@[User::i] < 3", "@[User::i] = @[User::i] + 1");  // add tasks inside: fl.SqlTask(...)
fl.ExpressionTask("EXP Sum", "@[User::Total] = @[User::Total] + @[User::i]");
child.PackageParam("Batch", TypeCode.Int32, 0);  fl.ExecutePackage("EPT Child", "Child", "Batch=User::i");  // project reference
```

```csharp
ForEachLoop parent.ForEachFile(string name, string folderExpr, string fileSpec, string fileVariable, bool recurse = false)
ForLoop   parent.ForLoop(string name, string init, string condition, string step)   // tasks go inside, like ForEachFile
TaskHost  parent.ExpressionTask(string name, string expression)              // "@[User::Total] = @[User::Total] + 1"
TaskHost  parent.FileTask(string name, FileOp op, string sourceVariable, string destinationVariable = null, bool overwrite = true)
                                                                             // FileOp.CopyFile MoveFile RenameFile DeleteFile CreateFolder CopyFolder
                                                                             // MoveFolder DeleteFolder DeleteFolderContent; paths in String variables;
                                                                             // copy/move destination = a folder variable, rename destination = full path
TaskHost  parent.ExecutePackage(string name, string childPackage, params string[] bindings)   // same project; bindings "ChildParam=User::Var"
                                                                             // or "ChildParam=$Project::P"; the child declares it with p.PackageParam
Parameter p.PackageParam(string name, TypeCode type, object value, bool required = false)    // $Package::Name
string    Ssis.FileName(pathExpr)        // file name of a full path: "orders.csv" from C:\in\orders.csv (also UNC and / paths)
```

- **Paths known only at run time** (a loop's file variable is empty when the package is validated) need `DelayValidation`:
  `FileTask` and `FlatFileSource(pathExpression: ...)` set it; set `task.DelayValidation = true` yourself on other tasks that read such a variable.
- **Execute Package** uses a project reference: the child must be in the same project. Bind each child parameter
  (`p.PackageParam`) to a parent variable or parameter; values flow parent -> child only. SSIS ignores bindings to parameters the
  child does not have, so `Save` reports them (and a missing child package) as errors.
- The file name of the loop's path as a column: `new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)" + Ssis.FileName("@[User::File]"))` in a Derived Column.
