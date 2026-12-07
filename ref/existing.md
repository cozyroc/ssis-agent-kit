## Module: changing an existing project or package in place

Use this when the project was **not** generated from your own `Build.cs` (made in Visual Studio, or by someone else) and package
IDs, task and component names must stay - deployments, logging and monitoring often key on them. Open the project, change what
the request asks for, save a new `.ispac`. Everything you do not touch stays as it was.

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

- Inspect first: `python -I <kit>/scripts/inspect.py <folder or .dtsx or .ispac>` lists tasks, components, columns and expressions,
  so you know the exact names to `Find`/`Get`.
- Change components through their properties: `c.W.SetComponentProperty(name, value)` for component properties, and for a
  Derived Column expression the output column's `CustomPropertyCollection["Expression"]` **and** `["FriendlyExpression"]`.
  Components inserted with the Flow helpers get new IDs - that is expected; existing ones keep theirs.
- Renaming a source column breaks the components that use it: add columns (or alias new ones) instead of changing existing names.
- Never edit the `.dtsx` XML by hand and never rebuild the project from scratch: both lose IDs or settings you were not asked to change.
