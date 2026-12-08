## Module: changing an existing project or package in place

Use this when the project was **not** generated from your own `Build.cs` (made in Visual Studio, or by someone else) and package
IDs, task and component names must stay - deployments, logging and monitoring often key on them. Open the project, change what
the request asks for, save a new `.ispac`. What you do not touch keeps its IDs and names (check it with the
preservation check at the end). As for any task, know the entry points and what a run changes before
the first run.

```csharp
var proj = SsisProject.Open(@"C:\work\Shop");                     // folder with the .dtproj, or the .dtproj, or an .ispac
var src = proj.Connection("ShopDb");                               // existing project connection
src.ConnectionString = src.ConnectionString.Replace("ShopDev", "ShopTest");   // only if you must point it elsewhere
proj.Param("MinQty", TypeCode.Int32, 0);                           // new parameter (an existing one keeps its type, gets the value)
var p = proj.Package("LoadSales");                                 // the existing package (same DTSID)
p.Var("RowsDropped", 0);
var f = p.OpenFlow("DFT Sales");                                   // existing data flow, connections bound for Reinit
var s = f.Get("SRC Sale"); var d = f.Get("DER Clean"); var dst = f.Get("DST Sale");
s.W.SetComponentProperty("SqlCommand", "SELECT SaleID, StoreID, Qty, Channel FROM shop.Sale");   // add columns; keep the old ones
Flow.Reinit(s);                                                    // re-read the source's columns
f.Unlink(d, dst);                                                  // insert new steps between two components
var sp = f.Split("SPL Min qty", d.Out(), "Dropped", "Keep", "Qty >= @[$Project::MinQty]");
f.RowCount("CNT Dropped", sp.Out("Dropped"), "User::RowsDropped");
f.Connect(sp.Out("Keep"), dst);
f.MapColumn(dst, "Channel");                                       // map a new upstream column on the existing destination
((TaskHost)p.Find("SQL Log")).Expr("SqlStatementSource", "...");  // any task or container by name, also inside containers
return proj.Save(@"C:\work\out\Shop.ispac") == 0 ? 0 : 2;          // then -Dtproj / dtproj.py for the project files
```

```csharp
SsisProject SsisProject.Open(string path)     // .ispac, .dtproj or its folder; keeps package IDs, connection IDs, parameters, names
ConnectionManager proj.Connection(string name)
Package   proj.Package(string name)           // existing package if there is one, else a new one
Parameter proj.Param(...)                     // existing parameter: sets Value/Required; new: adds it
Executable container.Find(string name)        // cast to TaskHost / Sequence / ForEachLoop / ForLoop
Flow      p.OpenFlow(string dataFlowName)
Comp      f.Get(string componentName)
void      f.Unlink(Comp from, Comp to)        // remove the path between them
void      f.MapColumn(Comp destination, string column, string destColumn = null)
```

- Inspect first: `python -I <kit>/scripts/inspect.py <.dtsx or .ispac>` lists tasks, components, columns and expressions,
  so you know the exact names to `Find`/`Get`. Save that output: it is the "before" for the preservation check below.
- Change components through their properties: `c.W.SetComponentProperty(name, value)` for component properties, and for a
  Derived Column expression the output column's `CustomPropertyCollection["Expression"]` **and** `["FriendlyExpression"]`.
  Components inserted with the Flow helpers get new IDs - that is expected; existing ones keep theirs.
- Renaming a source column breaks the components that use it: add columns (or alias new ones) instead of changing existing names.
- Do not rebuild the project from scratch: new packages and tasks get new IDs, and settings you did not know about are lost.
- Prefer the object model (this module) to editing `.dtsx` XML. Editing XML does not by itself change IDs, but nothing checks it
  until a run, and data-flow XML is easy to break: columns, lineage IDs and paths must agree with each other. Change XML by hand only
  when the API cannot reach a property, keep the edit minimal (one attribute or value), and never restructure a data flow that way.
  Afterwards open the project with `SsisProject.Open` and save it (that validates every package), then run it.
- **Preservation check** when done: `inspect.py` on the new `.ispac` should show the same package `DTSID` values and task and
  component names except for requested changes (compare with the "before" output). This checks only fields the inspector
  reports, not all project metadata. Compare the project manifest and other required settings separately. In particular,
  opening a `.dtproj` currently reconstructs the project without copying its `SSIS:EntryPoint` flags; use the original
  `.ispac` when those flags must be retained, or explicitly restore and verify them before delivery.
