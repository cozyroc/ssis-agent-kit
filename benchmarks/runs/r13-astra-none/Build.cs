using System;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.Dts.Runtime;
using Microsoft.SqlServer.Dts.Pipeline.Wrapper;
using R=Microsoft.SqlServer.Dts.Runtime.Wrapper;
using Microsoft.SqlServer.Dts.Tasks.ExecutePackageTask;
using Microsoft.SqlServer.Dts.Runtime.Enumerators.File;
class Build {
 static Application app=new Application();
 static MainPipe pipe;
 static IDTSComponentMetaData100 component(string name){
 var c=pipe.ComponentMetaDataCollection.New(); c.ComponentClassID=app.PipelineComponentInfos.Cast<PipelineComponentInfo>().First(i=>i.Name==name && !i.CreationName.StartsWith("Cozy")).CreationName;c.Name=name;c.Instantiate().ProvideComponentProperties();return c;}
 static void Main(){
 var p=new Package(); pipe=(MainPipe)((TaskHost)p.Executables.Add("STOCK:PipelineTask")).InnerObject;
 foreach(string s in new[]{"ADO NET Source","ADO NET Destination","ODBC Source","ODBC Destination","OLE DB Destination","Flat File Source"}){
 var c=component(s);Console.WriteLine(s);foreach(IDTSCustomProperty100 x in c.CustomPropertyCollection)Console.WriteLine(x.Name+"="+x.Value);}
 foreach(var i in app.ForEachEnumeratorInfos)Console.WriteLine(i.Name+"="+i.CreationName);
 }
}
