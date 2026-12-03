## Module: ADO.NET and ODBC

```csharp
var ado = proj.AdoNet("Src", "localhost", "Db"); var odbc = proj.Odbc("Dw", "localhost", "Db");  // ODBC: newest SQL Server driver
f.OdbcDest("DST", f.AdoNetSource("SRC", ado, "SELECT ...").Out(), odbc, "dbo.X");   // also f.OdbcSource, f.AdoNetDest(..., "\"dbo\".\"X\"")
```

```csharp
ConnectionManager AdoNet(string name, string server, string database)                       // ADO.NET SqlClient, Windows auth
ConnectionManager Odbc(string name, string server, string database, bool trustServerCertificate = true)
                                                                                            // SQL Server, Windows auth, Encrypt=Yes, newest installed "ODBC Driver NN for SQL Server"
ConnectionManager Odbc(string name, string connectionString)                                // any ODBC string, e.g. "DSN=MyDsn;"
AdoNetSource(name, adoCm, sql)                OdbcSource(name, odbcCm, sql, bool unicode = false)   // unicode: varchar as wstr (keeps all characters)
AdoNetDest(name, from, adoCm, "\"dbo\".\"X\"", batchSize = 0, bool bulk = true)   // maps by column name; bulk: false when error
                                                                // redirection must reject single rows (a failed bulk batch redirects all its rows)
OdbcDest(name, from, odbcCm, "dbo.X", batchSize = 1000)         // batch insert; maps by column name
```

- The kit finds the built-in components by creation name (third-party ones with the same display name are skipped).
- ODBC needs the 64-bit driver on the machine that runs the package (dtexec is 64-bit); `Odbc(name, server, database)` saves
  the driver name found on the build machine and uses `TrustServerCertificate=Yes` (pass `false` for a server with a trusted certificate).
- ADO.NET destination table names are quoted `"dbo"."X"`.
- ODBC Source gives varchar as code page 1252 `str`: characters outside it change silently - use `unicode: true` for other languages.
