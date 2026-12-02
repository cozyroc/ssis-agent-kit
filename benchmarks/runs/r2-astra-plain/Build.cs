using System;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using W=Microsoft.SqlServer.Dts.Runtime.Wrapper;
class Build {
 static Project project; static Package p; static MainPipe pipe; static ConnectionManager src,wh,flat; static TaskHost flow; static Executable last;
 static string folder=Path.GetFullPath("out"), date="@[$Project::LoadDate]";
 static ConnectionManager Conn(string name,string db){var c=project.ConnectionManagerItems.Add("OLEDB",name+".conmgr").ConnectionManager;c.Name=name;c.ConnectionString="Provider=MSOLEDBSQL;Data Source=localhost;Integrated Security=SSPI;Initial Catalog="+db+";Trust Server Certificate=True;";return c;}
 static void Package(string name){p=new Package();p.LocaleID=1033;p.Name=name;p.ProtectionLevel=DTSProtectionLevel.DontSaveSensitive;project.PackageItems.Add(p,name+".dtsx"); foreach(string v in new[]{"RowsLoaded","RowsRejected"})p.Variables.Add(v,false,"User",0);last=null;}
 static TaskHost Task(string id,string name){var h=(TaskHost)p.Executables.Add(id);h.Name=name;if(last!=null)p.PrecedenceConstraints.Add(last,h);last=h;return h;}
 static void Sql(string name,string sql,string expr=null){var h=Task("STOCK:SQLTask",name);h.Properties["Connection"].SetValue(h,wh.ID);h.Properties["SqlStatementSource"].SetValue(h,sql);if(expr!=null)h.SetExpression("SqlStatementSource",expr);}
 static void Log(){Sql("Log run","select 1","\"INSERT INTO etl.PackageRun(PackageName,LoadDate,RowsLoaded,RowsRejected) VALUES ('\" + @[System::PackageName] + \"','\" + (DT_WSTR,10)(DT_DBDATE)"+date+" + \"',\" + (DT_WSTR,12)@[User::RowsLoaded] + \",\" + (DT_WSTR,12)@[User::RowsRejected] + \")\"");}
 static void Flow(){flow=Task("STOCK:PipelineTask","Data Flow");pipe=(MainPipe)flow.InnerObject;}
 class C {public IDTSComponentMetaData100 m; public CManagedComponentWrapper d; public IDTSInput100 i {get{return m.InputCollection[0];}} public IDTSOutput100 o {get{return m.OutputCollection[0];}}
 public C(string id,string name){m=pipe.ComponentMetaDataCollection.New();m.ComponentClassID="Microsoft."+id;d=m.Instantiate();d.ProvideComponentProperties();m.LocaleID=1033;m.Name=name;}
 public void prop(string key,object val){d.SetComponentProperty(key,val);}
 public void conn(ConnectionManager c){var r=m.RuntimeConnectionCollection[0];r.ConnectionManager=DtsConvert.GetExtendedInterface(c);r.ConnectionManagerID=c.ID;}
 public void refresh(){d.AcquireConnections(null);try{d.ReinitializeMetaData();}finally{d.ReleaseConnections();}}
 public C attach(IDTSOutput100 from){pipe.PathCollection.New().AttachPathAndPropagateNotifications(from,i);return this;}
 public IDTSInputColumn100 use(string n){var v=i.GetVirtualInput();var c=v.VirtualInputColumnCollection[n];return d.SetUsageType(i.ID,v,c.LineageID,DTSUsageType.UT_READONLY);}
 public void expr(string name,string e,W.DataType type,int len=0){var col=d.InsertOutputColumnAt(o.ID,o.OutputColumnCollection.Count,name,"");d.SetOutputColumnDataTypeProperties(o.ID,col.ID,type,len,0,0,0);d.SetOutputColumnProperty(o.ID,col.ID,"FriendlyExpression",e);d.SetOutputColumnProperty(o.ID,col.ID,"Expression",e);}
 }
 static C Source(string q,string variable=null){var c=new C("OLEDBSource","Source");c.conn(src);c.prop("AccessMode",variable==null?2:3);if(variable==null)c.prop("SqlCommand",q);else c.prop("SqlCommandVariable",variable);c.refresh();return c;}
 static C Count(IDTSOutput100 from,string name){var c=new C("RowCount",name).attach(from);c.prop("VariableName","User::"+name);return c;}
 static void Dest(IDTSOutput100 from,string table){var c=new C("OLEDBDestination",table).attach(from);c.conn(wh);c.prop("AccessMode",3);c.prop("OpenRowset","[stg].["+table+"]");c.refresh();foreach(IDTSExternalMetadataColumn100 x in c.i.ExternalMetadataColumnCollection)c.d.MapInputColumn(c.i.ID,c.use(x.Name).ID,x.ID);}
 static void Stage(){Package("Stg_Customer");Sql("Clear staging","TRUNCATE TABLE stg.Customer; TRUNCATE TABLE stg.CustomerReject");Flow();var s=Source("SELECT c.CustomerID,c.AccountNumber,c.StoreID,c.TerritoryID,p.FirstName,p.LastName,e.EmailAddress FROM Sales.Customer c JOIN Person.Person p ON p.BusinessEntityID=c.PersonID LEFT JOIN Person.EmailAddress e ON e.BusinessEntityID=p.BusinessEntityID");
 var d=new C("DerivedColumn","Customer attributes").attach(s.o);Func<string,string> u=n=>"#"+d.use(n).LineageID;string ln=u("LastName"),fn=u("FirstName"),store=u("StoreID"),email=u("EmailAddress");
 d.expr("FullName","(DT_WSTR,110)(UPPER(TRIM("+ln+")) + \", \" + TRIM("+fn+"))",W.DataType.DT_WSTR,110);
 d.expr("CustomerType","(DT_WSTR,10)(ISNULL("+store+") ? \"Individual\" : \"Store\")",W.DataType.DT_WSTR,10);
 d.expr("EmailDomain","(DT_WSTR,50)(ISNULL("+email+") ? \"(none)\" : LOWER(SUBSTRING("+email+",FINDSTRING("+email+",\"@\",1)+1,50)))",W.DataType.DT_WSTR,50);
 d.expr("LoadDate","(DT_DBDATE)"+date,W.DataType.DT_DBDATE);d.expr("RejectReason","(DT_WSTR,50)\"Missing TerritoryID\"",W.DataType.DT_WSTR,50);
 var split=new C("ConditionalSplit","Check territory").attach(d.o);var standard=split.o;var bad=split.d.InsertOutput(DTSInsertPlacement.IP_BEFORE,standard.ID);bad.Name="Missing territory";string cond="ISNULL(#"+split.use("TerritoryID").LineageID+")";split.d.SetOutputProperty(bad.ID,"Expression",cond);split.d.SetOutputProperty(bad.ID,"FriendlyExpression",cond);split.d.SetOutputProperty(bad.ID,"EvaluationOrder",0);Dest(Count(standard,"RowsLoaded").o,"Customer");Dest(Count(bad,"RowsRejected").o,"CustomerReject");Log();}
 static void Main(){Directory.CreateDirectory(folder);project=Project.CreateProject();project.Name="CustomerSales";project.ProtectionLevel=DTSProtectionLevel.DontSaveSensitive;project.Parameters.Add("LoadDate",TypeCode.DateTime).Value=new DateTime(2026,11,1);project.Parameters.Add("ExportFolder",TypeCode.String).Value=folder;src=Conn("Source","SsisCmp_Source");wh=Conn("Warehouse","SsisCmp_R2_AstraPlain");Stage();Export();project.SaveAs(Path.GetFullPath("CustomerSales.ispac"));project.Dispose();}
  static void Export(){Package("Export_TerritorySales");string ym="(DT_WSTR,4)YEAR("+date+") + RIGHT(\"0\" + (DT_WSTR,2)MONTH("+date+"),2)";
 var f=p.Variables.Add("ExportFile",false,"User","");f.EvaluateAsExpression=true;f.Expression="@[$Project::ExportFolder] + \"\\\\TerritorySales_\" + "+ym+" + \".csv\"";
 var q=p.Variables.Add("OrderQuery",false,"User","");q.EvaluateAsExpression=true;q.Expression="\"SELECT CustomerID,TotalDue FROM Sales.SalesOrderHeader WHERE OrderDate >= '\" + "+ym+" + \"01' AND OrderDate < DATEADD(month,1,CONVERT(date,'\" + "+ym+" + \"01',112))\"";
 Flow();var s=Source(null,"User::OrderQuery");var l=new C("Lookup","Customer lookup").attach(s.o);l.conn(wh);l.prop("SqlCommand","SELECT CustomerID,TerritoryID,CustomerType FROM stg.Customer");l.prop("NoMatchBehavior",1);l.refresh();l.d.SetInputColumnProperty(l.i.ID,l.use("CustomerID").ID,"JoinToReferenceColumn","CustomerID");
 foreach(string n in new[]{"TerritoryID","CustomerType"}){var col=l.d.InsertOutputColumnAt(l.o.ID,l.o.OutputColumnCollection.Count,n,"");l.d.SetOutputColumnProperty(l.o.ID,col.ID,"CopyFromReferenceColumn",n);col.SetDataTypeProperties(n=="CustomerType"?W.DataType.DT_WSTR:W.DataType.DT_I4,n=="CustomerType"?10:0,0,0,0);}
 Count(l.m.OutputCollection[1],"RowsRejected");var a=new C("Aggregate","Territory totals").attach(l.o);
 foreach(string n in new[]{"TerritoryID","CustomerType","TotalDue","OrderCount"}){var col=a.d.InsertOutputColumnAt(a.o.ID,a.o.OutputColumnCollection.Count,n,"");if(n!="OrderCount")a.d.SetOutputColumnProperty(a.o.ID,col.ID,"AggregationColumnId",a.use(n).LineageID);a.d.SetOutputColumnProperty(a.o.ID,col.ID,"AggregationType",n=="OrderCount"?2:n=="TotalDue"?4:0);}
 var d=new C("DerivedColumn","Sales metrics").attach(a.o);string total="#"+d.use("TotalDue").LineageID,cnt="#"+d.use("OrderCount").LineageID;d.expr("AvgOrderValue","(DT_CY)ROUND("+total+" / "+cnt+",2)",W.DataType.DT_CY);d.expr("SalesBand","(DT_WSTR,6)("+total+" >= 50000 ? \"High\" : \"Normal\")",W.DataType.DT_WSTR,6);
 var sort=new C("Sort","Sort territory and type").attach(d.o);int pos=0;string[] names={"TerritoryID","CustomerType","OrderCount","TotalDue","AvgOrderValue","SalesBand"};foreach(string n in names){var ic=sort.use(n);if(pos<2)sort.d.SetInputColumnProperty(sort.i.ID,ic.ID,"NewSortKeyPosition",++pos);}
 var rc=Count(sort.o,"RowsLoaded");flat=p.Connections.Add("FLATFILE");flat.Name="Sales file";flat.ConnectionString=Path.Combine(folder,"TerritorySales_202611.csv");flat.SetExpression("ConnectionString","@[User::ExportFile]");var ff=(W.IDTSConnectionManagerFlatFile100)flat.InnerObject;ff.LocaleID=1033;ff.Format="Delimited";ff.CodePage=65001;ff.ColumnNamesInFirstDataRow=true;ff.HeaderRowDelimiter="\r\n";foreach(string n in names){var col=ff.Columns.Add();((W.IDTSName100)col).Name=n;col.ColumnType="Delimited";col.ColumnDelimiter=n=="SalesBand"?"\r\n":",";col.DataType=W.DataType.DT_STR;col.MaximumWidth=100;}
 var dest=new C("FlatFileDestination","Write CSV").attach(rc.o);dest.conn(flat);dest.refresh();foreach(IDTSExternalMetadataColumn100 x in dest.i.ExternalMetadataColumnCollection)dest.d.MapInputColumn(dest.i.ID,dest.use(x.Name).ID,x.ID);Log();}


}





