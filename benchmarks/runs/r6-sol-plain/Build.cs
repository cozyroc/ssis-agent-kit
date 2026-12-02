using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using RW = Microsoft.SqlServer.Dts.Runtime.Wrapper;
using Flow = Microsoft.SqlServer.Dts.Pipeline.Wrapper.MainPipe;

static class Build {
 static Project project;
 static ConnectionManager source, warehouse;
 static Package pkg;
 static Flow flow;
 static void Main(string[] args) {
  Directory.CreateDirectory("out");
  using(project=Project.CreateProject()) {
   project.Name="CustomerSales";
   project.ProtectionLevel=DTSProtectionLevel.DontSaveSensitive;
   project.TargetServerVersion=DTSTargetServerVersion.SQLServer2025;
   project.Parameters.Add("LoadDate",TypeCode.DateTime).Value=new DateTime(2026,11,1);
   project.Parameters.Add("ExportFolder",TypeCode.String).Value=Path.GetFullPath("out");
   source=Connect("Source","SsisCmp_Source");
   warehouse=Connect("Warehouse","SsisCmp_R6_Sol");
   Stage();
   Export();
   project.SaveTo(Path.GetFullPath("CustomerSales.ispac"));
  }
  using(var zip=ZipFile.OpenRead("CustomerSales.ispac"))
   foreach(var entry in zip.Entries.Where(e=>e.Name.EndsWith(".dtsx") || e.Name.EndsWith(".conmgr") || e.Name=="Project.params"))
    entry.ExtractToFile(entry.Name,true);
 }
 static ConnectionManager Connect(string name,string db) {
  var cm=project.ConnectionManagerItems.Add("OLEDB",name+".conmgr").ConnectionManager;
  cm.Name=name;
  cm.ConnectionString="Provider=MSOLEDBSQL;Data Source=localhost;Initial Catalog="+db+";Integrated Security=SSPI;Trust Server Certificate=True;";
  return cm;
 }
 static TaskHost Begin(string name) {
  pkg=new Package {Name=name, ProtectionLevel=DTSProtectionLevel.DontSaveSensitive, DelayValidation=true, LocaleID=1033};
  project.PackageItems.Add(pkg,name+".dtsx");
  pkg.Variables.Add("RowsLoaded",false,"User",0);
  pkg.Variables.Add("RowsRejected",false,"User",0);
  var task=(TaskHost)pkg.Executables.Add("STOCK:PipelineTask");
  task.Name="Data Flow";
  flow=(Flow)task.InnerObject;
  return task;
 }
 static TaskHost Sql(string name,string sql) {
  var task=(TaskHost)pkg.Executables.Add("STOCK:SQLTask");
  task.Name=name;
  task.Properties["Connection"].SetValue(task,warehouse.ID);
  task.Properties["SqlStatementSource"].SetValue(task,sql);
  return task;
 }
 const string Date=" @[$Project::LoadDate]";
 const string Year=@"(DT_WSTR,4)YEAR(@[$Project::LoadDate])";
 const string Month=@"RIGHT(""0""+(DT_WSTR,2)MONTH(@[$Project::LoadDate]),2)";
 static void Log(TaskHost data) {
  var task=Sql("Log run","SELECT 1");
  task.SetExpression("SqlStatementSource",@"""INSERT etl.PackageRun (PackageName,LoadDate,RowsLoaded,RowsRejected) VALUES (N'"" + @[System::PackageName] + ""','"" + LEFT((DT_WSTR,30)(DT_DBDATE)@[$Project::LoadDate],10) + ""',"" + (DT_WSTR,12)@[User::RowsLoaded] + "","" + (DT_WSTR,12)@[User::RowsRejected] + "")""");
  pkg.PrecedenceConstraints.Add(data,task);
 }
 static IDTSComponentMetaData100 Component(string kind,string name) {
  var c=flow.ComponentMetaDataCollection.New();
  c.ComponentClassID="Microsoft."+kind;
  c.Instantiate().ProvideComponentProperties();
  c.Name=name;
  return c;
 }
 static void Bind(IDTSComponentMetaData100 c, ConnectionManager cm) {
  var rc=c.RuntimeConnectionCollection[0];
  rc.ConnectionManager=DtsConvert.GetExtendedInterface(cm);
  rc.ConnectionManagerID=cm.ID;
 }
 static void Set(IDTSComponentMetaData100 c,string name,object value) {
  c.Instantiate().SetComponentProperty(name,value);
 }
 static void Refresh(IDTSComponentMetaData100 c) {
  var d=c.Instantiate();
  d.AcquireConnections(null);
  try {d.ReinitializeMetaData();} finally {d.ReleaseConnections();}
 }
 static IDTSComponentMetaData100 Source(string sql) {
  var c=Component("OLEDBSource","Read source");
  Bind(c,source);
  Set(c,"AccessMode",2);
  Set(c,"SqlCommand",sql);
  Refresh(c);
  return c;
 }
 static IDTSInput100 Join(IDTSOutput100 output,IDTSComponentMetaData100 c) {
  var i=c.InputCollection[0];
  flow.PathCollection.New().AttachPathAndPropagateNotifications(output,i);
  return i;
 }
 static IDTSInputColumn100 Select(IDTSComponentMetaData100 c,string name) {
  var i=c.InputCollection[0];
  var v=i.GetVirtualInput();
  var col=v.VirtualInputColumnCollection[name];
  var existing=i.InputColumnCollection.Cast<IDTSInputColumn100>().FirstOrDefault(x=>x.LineageID==col.LineageID);
  return existing ?? c.Instantiate().SetUsageType(i.ID,v,col.LineageID,DTSUsageType.UT_READONLY);
 }
 static void Count(IDTSOutput100 from,string variable,Action<IDTSOutput100> next=null) {
  var c=Component("RowCount",variable);
  Join(from,c);
  Set(c,"VariableName","User::"+variable);
  if(next!=null) next(c.OutputCollection[0]);
 }
 static void WriteTable(IDTSOutput100 from,string table) {
  var c=Component("OLEDBDestination","Write "+table.Replace('.',' '));
  Bind(c,warehouse);
  Set(c,"AccessMode",0);
  Set(c,"OpenRowset",table);
  var i=Join(from,c);
  Refresh(c);
  foreach(IDTSExternalMetadataColumn100 col in i.ExternalMetadataColumnCollection)
   c.Instantiate().MapInputColumn(i.ID,Select(c,col.Name).ID,col.ID);
 }

 static IDTSOutputColumn100 AddColumn(IDTSComponentMetaData100 c,string name,RW.DataType type,int length=0,int precision=0,int scale=0) {
  var o=c.OutputCollection[0];
  var col=c.Instantiate().InsertOutputColumnAt(o.ID,o.OutputColumnCollection.Count,name,"");
  col.SetDataTypeProperties(type,length,precision,scale,0);
  return col;
 }
 static string Lineage(IDTSComponentMetaData100 c,string name) {return "#"+Select(c,name).LineageID;}
 static void Expression(IDTSCustomPropertyCollection100 p,string expression,params string[] inputs) {
  p["FriendlyExpression"].Value=expression;
  foreach(string input in inputs) {
   var parts=input.Split('|');
   expression=System.Text.RegularExpressions.Regex.Replace(expression,@"\["+parts[0]+@"\]",parts[1]);
  }
  p["Expression"].Value=expression;
 }
 static void Derive(IDTSComponentMetaData100 c,string name,RW.DataType type,int length,string expr,params string[] inputs) {
  var col=AddColumn(c,name,type,length);
  Expression(col.CustomPropertyCollection,expr,inputs.Select(x=>x+"|"+Lineage(c,x)).ToArray());
 }
 static void Stage() {
  var task=Begin("Stg_Customer");
  var clear=Sql("Clear staging","TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject;");
  pkg.PrecedenceConstraints.Add(clear,task);
  var src=Source("SELECT c.CustomerID,c.AccountNumber,p.FirstName,p.LastName,c.StoreID,c.TerritoryID,e.EmailAddress FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID=c.PersonID LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
  var derive=Component("DerivedColumn","Format customer");
  Join(src.OutputCollection[0],derive);
  Derive(derive,"FullName",RW.DataType.DT_WSTR,110,@"(DT_WSTR,110)(UPPER(TRIM([LastName])) + "", "" + TRIM([FirstName]))","LastName","FirstName");
  Derive(derive,"CustomerType",RW.DataType.DT_WSTR,10,@"(DT_WSTR,10)(ISNULL([StoreID]) ? ""Individual"" : ""Store"")","StoreID");
  Derive(derive,"EmailDomain",RW.DataType.DT_WSTR,50,@"(DT_WSTR,50)(ISNULL([EmailAddress]) ? ""(none)"" : LOWER(SUBSTRING([EmailAddress],FINDSTRING([EmailAddress],""@"",1)+1,50)))","EmailAddress");
  Derive(derive,"LoadDate",RW.DataType.DT_DBDATE,0,"(DT_DBDATE)"+Date);
  Derive(derive,"RejectReason",RW.DataType.DT_WSTR,50,@"(DT_WSTR,50)""Missing TerritoryID""");
  var split=Component("ConditionalSplit","Route missing territories");
  Join(derive.OutputCollection[0],split);
  var good=split.OutputCollection[0];
  good.Name="Valid territory";
  var bad=split.Instantiate().InsertOutput(DTSInsertPlacement.IP_BEFORE,good.ID);
  bad.Name="Missing territory";
  Expression(bad.CustomPropertyCollection,"ISNULL([TerritoryID])","TerritoryID|"+Lineage(split,"TerritoryID"));
  Count(good,"RowsLoaded",o=>WriteTable(o,"stg.Customer"));
  Count(bad,"RowsRejected",o=>WriteTable(o,"stg.CustomerReject"));
  Log(task);
 }
 static void LookupOutput(IDTSComponentMetaData100 c,string name,RW.DataType type,int length=0) {
  var col=AddColumn(c,name,type,length);
  col.CustomPropertyCollection["CopyFromReferenceColumn"].Value=name;
 }
 static void AggregateColumn(IDTSComponentMetaData100 c,string name,string input,int aggregation,RW.DataType type,int length=0,int precision=0,int scale=0) {
  var col=AddColumn(c,name,type,length,precision,scale);
  var designer=c.Instantiate();
  var output=c.OutputCollection[0];
  designer.SetOutputColumnProperty(output.ID,col.ID,"AggregationColumnId",Select(c,input).LineageID);
  designer.SetOutputColumnProperty(output.ID,col.ID,"AggregationType",aggregation);

 }
 static void Export() {
  var task=Begin("Export_TerritorySales");
  string prefix="SELECT CustomerID,CAST(TotalDue AS decimal(19,4)) AS TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '";
  var src=Source(prefix+"20261101' AND OrderDate < DATEADD(month,1,'20261101')");
  var query=pkg.Variables.Add("OrderQuery",false,"User",prefix+"20261101' AND OrderDate < DATEADD(month,1,'20261101')");
  string start=Year+" + "+Month+@" + ""01""";
  query.Expression="\""+prefix+"\" + "+start+@" + ""' AND OrderDate < DATEADD(month,1,'"" + "+start+@" + ""')""";
  query.EvaluateAsExpression=true;
  Set(src,"SqlCommandVariable","User::OrderQuery");
  Set(src,"AccessMode",3);
  var lookup=Component("Lookup","Find staged customer");
  Join(src.OutputCollection[0],lookup);
  Bind(lookup,warehouse);
  Set(lookup,"SqlCommand","SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer");
  Set(lookup,"NoMatchBehavior",1);
  Refresh(lookup);
  Select(lookup,"CustomerID").CustomPropertyCollection["JoinToReferenceColumn"].Value="CustomerID";
  LookupOutput(lookup,"TerritoryID",RW.DataType.DT_I4);
  LookupOutput(lookup,"CustomerType",RW.DataType.DT_WSTR,10);
  Count(lookup.OutputCollection[1],"RowsRejected");
  var agg=Component("Aggregate","Summarize territory sales");
  Join(lookup.OutputCollection[0],agg);
  AggregateColumn(agg,"TerritoryID","TerritoryID",0,RW.DataType.DT_I4);
  AggregateColumn(agg,"CustomerType","CustomerType",0,RW.DataType.DT_WSTR,10);
  AggregateColumn(agg,"OrderCount","CustomerID",1,RW.DataType.DT_UI8);
  AggregateColumn(agg,"TotalDue","TotalDue",4,RW.DataType.DT_NUMERIC,0,38,4);
  var derived=Component("DerivedColumn","Calculate average and sales band");
  Join(agg.OutputCollection[0],derived);
  Derive(derived,"AvgOrderValue",RW.DataType.DT_R8,0,@"ROUND((DT_R8)[TotalDue] / (DT_R8)[OrderCount],2)","TotalDue","OrderCount");
  Derive(derived,"SalesBand",RW.DataType.DT_WSTR,6,@"(DT_WSTR,6)([TotalDue] >= 50000 ? ""High"" : ""Normal"")","TotalDue");
  var sort=Component("Sort","Order by territory and customer type");
  Join(derived.OutputCollection[0],sort);
  foreach(var name in Columns) Select(sort,name);
  var sortInput=sort.InputCollection[0];
  var sortDesigner=sort.Instantiate();
  sortDesigner.SetInputColumnProperty(sortInput.ID,Select(sort,"TerritoryID").ID,"NewSortKeyPosition",1);
  sortDesigner.SetInputColumnProperty(sortInput.ID,Select(sort,"CustomerType").ID,"NewSortKeyPosition",2);
  Count(sort.OutputCollection[0],"RowsLoaded",WriteCsv);
  Log(task);
 }
 static readonly string[] Columns={"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"};
 static void WriteCsv(IDTSOutput100 from) {
  var file=pkg.Variables.Add("ExportFile",false,"User",Path.GetFullPath(@"out\TerritorySales_202611.csv"));
  file.Expression=@"@[$Project::ExportFolder] + ""\\TerritorySales_"" + "+Year+" + "+Month+@" + "".csv""";
  file.EvaluateAsExpression=true;
  var cm=pkg.Connections.Add("FLATFILE");
  cm.Name="Territory sales CSV";
  cm.ConnectionString=Path.GetFullPath(@"out\TerritorySales_202611.csv");
  cm.SetExpression("ConnectionString","@[User::ExportFile]");
  var ff=(RW.IDTSConnectionManagerFlatFile100)cm.InnerObject;
  ff.Format="Delimited";
  ff.CodePage=65001; ff.LocaleID=1033;
  ff.HeaderRowDelimiter="\r\n";
  ff.ColumnNamesInFirstDataRow=true;
  var c=Component("FlatFileDestination","Write territory sales CSV");
  Bind(c,cm);
  var i=Join(from,c);
  foreach(string name in Columns) {
   var input=Select(c,name);
   var col=ff.Columns.Add();
   col.ColumnType="Delimited";
   ((RW.IDTSName100)col).Name=name;
   col.ColumnDelimiter=name=="SalesBand" ? "\r\n" : ",";
   col.DataType=input.DataType==RW.DataType.DT_WSTR ? RW.DataType.DT_STR : input.DataType;
   col.MaximumWidth=input.Length;
   col.DataPrecision=input.Precision;
   col.DataScale=input.Scale;
  }
  Refresh(c);
  foreach(IDTSExternalMetadataColumn100 col in i.ExternalMetadataColumnCollection)
   c.Instantiate().MapInputColumn(i.ID,Select(c,col.Name).ID,col.ID);
 }
}







