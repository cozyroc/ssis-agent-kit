## Module: Union All, Merge Join, SCD, OLE DB Command, other components

```csharp
var ua = f.UnionAll("UA", a.Out(), b.Out());                                // columns matched by name
var mj = f.MergeJoin("MJ", left, right, "inner", 1, new[]{"Id","Amount"}, new[]{"Name"});  // sorted inputs (f.Sort or f.MarkSorted)
var scd = f.Scd("SCD", s.Out(), dw, "dw.DimProduct", keys: new[]{"ProductID"}, changing: new[]{"ListPrice"});  // + New/Changing outputs
```

```csharp
UnionAll(name, params IDTSOutput100[] outputs)   // first input defines the columns; others matched by name (WARN for missing ones)
MarkSorted(output, params string[] keys)        // declare a source sorted (its SQL has ORDER BY); "-Col" = descending
MergeJoin(name, left, right, "inner"|"left"|"full", int keyCount, string[] leftColumns = null, string[] rightColumns = null)
                                              // keys = first keyCount sort keys of each side; columns "Col" or "OutName=Col"; null = all
OleDbCommand(name, from, cm, "UPDATE t SET A = ? WHERE Id = ?", params string[] paramColumns)   // row by row: small update sets only
Scd(name, from, cm, "dim.Table", string[] keys, string[] changing = null, string[] historical = null, string[] fixedColumns = null, string currentRowWhere = null)
                                              // outputs "New Output", "Changing Attribute Updates Output", "Historical Attribute Inserts Output",
                                              // "Unchanged Output", "Fixed Attribute Output". Type 1: New -> OleDbDest, Changing -> OleDbCommand UPDATE
// Low level, for components without a helper (class IDs: Microsoft.UnionAll, Microsoft.MergeJoin, Microsoft.Merge,
// Microsoft.OLEDBCommand, Microsoft.CharacterMap, ...):
Comp c = f.Add(classId, name);  f.Connect(output, c);  f.Use(c, column[, DTSUsageType.UT_READWRITE]);  c.W.SetComponentProperty(prop, value);  Flow.Reinit(c);  // reads metadata
```

- Low level: enumerate COM collections into a list before calling `SetUsageType`/`InsertOutputColumnAt` in a loop - changing the
  input while iterating throws `0xC0047041`. `ProvideComponentProperties()` resets the component name - set the name after it.
- Low-level Aggregate: types 0 GroupBy, 1 Count, 2 CountAll, 3 CountDistinct, 4 Sum, 5 Avg, 6 Min, 7 Max; Count/CountAll output
  `DT_UI8`, CountDistinct `DT_UI4` ("Invalid output data type for aggregate type" otherwise); `AggregationColumnId` must be the
  input column's lineage ID ("AggregationColumnId is incorrect" otherwise). `f.Aggregate` does all this for you.
