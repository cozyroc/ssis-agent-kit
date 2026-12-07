## Module: control flow (loops, File System, Expression Task, Execute Package)

```csharp
var loop = p.ForEachFile("FEL Files", "@[$Project::InboxFolder]", "*.csv", "User::File");  // each full path -> User::File (create it: p.Var("File", ""))
var lf = loop.DataFlow(p, "DFT Load file");                                 // tasks INSIDE the loop: loop.DataFlow(p, ...), loop.SqlTask(...)
loop.Chain(lf.Task, loop.FileTask("FST Move to done", FileOp.MoveFile, "User::File", "User::DoneFolder"));
var fl = p.ForLoop("FLC", "@[User::w] = 1", "@[User::w] <= 3", "@[User::w] = @[User::w] + 1");  // add tasks inside: fl.SqlTask(...)
fl.ExpressionTask("EXP Sum", "@[User::Total] = @[User::Total] + @[User::w]");
child.PackageParam("Wave", TypeCode.Int32, 0);  fl.ExecutePackage("EPT Child", "Child", "Wave=User::w");  // project reference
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
string    Ssis.FileName(pathExpr)        // file name of a full path: "counts.csv" from C:\in\counts.csv (also UNC and / paths)
```

- **Paths known only at run time** (a loop's file variable is empty when the package is validated) need `DelayValidation`:
  `FileTask` and `FlatFileSource(pathExpression: ...)` set it; set `task.DelayValidation = true` yourself on other tasks that read such a variable.
- **Execute Package** uses a project reference: the child must be in the same project. Bind each child parameter
  (`p.PackageParam`) to a parent variable or parameter; values flow parent -> child only. SSIS ignores bindings to parameters the
  child does not have, so `Save` reports them (and a missing child package) as errors.
- The file name of the loop's path as a column: `new Col("SourceFile", "wstr(260)", "(DT_WSTR,260)" + Ssis.FileName("@[User::File]"))` in a Derived Column.

**Event handlers** (log every error, act when a task fails):

```csharp
p.OnEvent("OnError").SqlTask("SQL Log error", dw, "INSERT shop.LoadIssue (Package, Task, Code, Message) VALUES (?, ?, ?, ?)")
 .SqlParams("System::PackageName", "System::SourceName", "System::ErrorCode", "System::ErrorDescription");
```

```csharp
DtsEventHandler container.OnEvent(string eventName)   // on a Package, task (TaskHost) or container; created on first use, then reused.
                                                      // "OnError", "OnWarning", "OnTaskFailed", "OnPreExecute", "OnPostExecute", "OnInformation"
```

- Add tasks to the handler as to a package (`SqlTask`, `DataFlow(p, ...)`, `Chain`). In `OnError`/`OnWarning` handlers
  `System::ErrorCode`, `System::ErrorDescription` and `System::SourceName` (the task that raised it) are set.
- `OnError` fires once **per error message** (a failing task often raises two or three) and bubbles up: a package-level handler
  also runs for errors of every task and container inside. The handler does not stop the failure - the package still fails.
