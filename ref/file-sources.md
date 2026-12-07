## Module: reading flat files, bad rows to an error table

```csharp
var ff = lf.FlatFileSource("FFS", "Count File", @"C:\in\sample.csv", new[]{"Code:str(8)", "CityRaw:str(40)", "Counted:i4"},
                           pathExpression: "@[User::File]");               // CSV (header, '"' qualifier, 1252, CRLF) from the loop's file
var bad = lf.RedirectErrors(ff);                                            // bad lines -> bad (ErrorCode, ErrorColumn, RawRecord); good -> ff.Out()
var d = lf.Derived("DER", ff.Out(), new Col("City", "wstr(40)", "(DT_WSTR,40)CityRaw"));   // nvarchar destination: convert from str
lf.OleDbDest("DST Errors", bad, dw, "[etl].[CountError]");
```

```csharp
FlatFileSource(name, connName, initialPath, string[] columns, delimiter = ",", header = true, textQualifier = "\"", codePage = 1252,
               string pathExpression = null, bool emptyAsNull = true, string rowDelimiter = "\r\n")   // "\n" for Unix files
                                              // columns "Name:type" in file order; creates the FLATFILE connection;
                                              // pathExpression (e.g. "@[User::File]") sets its path at run time + delays validation
IDTSOutput100 RedirectErrors(Comp c)          // on a Flat File Source: ErrorCode, ErrorColumn, RawRecord = the failed line as text,
                                              // with its line ending
```

- List every column of the file in order; `str` for a 1252 file (`wstr` needs `codePage: 1200`, a UTF-16 file - the kit stops you
  otherwise). Column names are yours (the header row is skipped, not matched): for an `nvarchar` destination read `"CityRaw:str(40)"`
  and derive `new Col("City", "wstr(40)", "(DT_WSTR,40)CityRaw")`, so the destination maps `City` by name.
- Values that do not convert (e.g. `abc` in a numeric column) fail the package unless you call `f.RedirectErrors(src)` and send the
  returned output to a table (`ErrorCode int, ErrorColumn int, RawRecord varchar(max)` - the parsed columns are not in it).
- Empty fields become NULL (`emptyAsNull`). **Unix (LF) files need `rowDelimiter: "\n"`**: with the default CRLF such a file loads
  zero rows and succeeds - check row counts after runs.
- A Flat File Source in a loop reads the loop's file through `pathExpression`; `initialPath` only needs to exist at build time if you
  want the build to read it (it does not - the columns come from your list).
- **Numbers and dates in another locale** (`1.234,50`, `-188,25`, `31.12.2026`): pass the file's locale, `localeId: 1031` (de-DE;
  1036 fr-FR, 1040 it-IT, 1049 ru-RU, 2057 en-GB for `dd/MM/yyyy`), and read the columns as `numeric(p,s)` / `dbdate` directly.
  With the default 1033 a decimal comma fails the conversion (or is read as a thousands separator). Semicolon files: `delimiter: ";"`.
  `FlatFileDest` takes `localeId` too (how it writes numbers and dates).
