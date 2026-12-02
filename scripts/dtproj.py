"""Turns an .ispac into a Visual Studio SSIS project folder: unpacks the packages, connection managers
and Project.params, and writes <Name>.dtproj (+ .database and .sln) in the layout VS 2026/SSDT saves.
The .dtproj embeds the .ispac's own @Project.manifest, so package IDs/versions are consistent by construction.

Usage: python -I dtproj.py <path\\Project.ispac> <project folder> [--target SQLServer2025]
"""
import argparse, html, os, re, sys, urllib.parse, uuid, zipfile

ap = argparse.ArgumentParser()
ap.add_argument("ispac"); ap.add_argument("folder")
ap.add_argument("--target", default="SQLServer2025", help="TargetServerVersion, e.g. SQLServer2019, SQLServer2022, SQLServer2025")
a = ap.parse_args()

z = zipfile.ZipFile(a.ispac)
manifest = z.read("@Project.manifest").decode("utf-8-sig")
name = re.search(r'SSIS:Name="Name">([^<]+)<', manifest)
name = html.unescape(name.group(1)) if name else os.path.splitext(os.path.basename(a.ispac))[0]
if not name.strip(". ") or re.search(r'[<>:"/\\|?*\x00-\x1f]', name): sys.exit(f"unsafe project name in the manifest: {name!r}")
root = os.path.abspath(a.folder)
def safe(n):  # refuse entries that would land outside the project folder
    full = os.path.abspath(os.path.join(root, n))
    if ":" in n or os.path.isabs(n) or os.path.commonpath([root, full]) != root or full == root:
        sys.exit(f"refusing to write an .ispac entry outside the project folder: {n!r}")
    return full
# .ispac entries are URI-escaped ("Make%20Folder.dtsx"); the manifest and Visual Studio use the logical name
entries = [(n, urllib.parse.unquote(n)) for n in z.namelist() if n.endswith((".dtsx", ".conmgr", ".params"))]
for _, logical in entries: safe(logical)  # validate everything before writing anything
os.makedirs(root, exist_ok=True)
files = []
for n, logical in entries:
    open(safe(logical), "wb").write(z.read(n)); files.append(logical)
manifest = re.sub(r"^\s*<\?xml[^>]*\?>\s*", "", manifest)

dtproj = f"""<?xml version="1.0" encoding="utf-8"?>
<Project xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <DeploymentModel>Project</DeploymentModel>
  <ProductVersion>17.0.1010.2</ProductVersion>
  <SchemaVersion>9.0.1.0</SchemaVersion>
  <Database>
    <Name>{name}.database</Name>
    <FullPath>{name}.database</FullPath>
  </Database>
  <DataSources />
  <DataSourceViews />
  <DeploymentModelSpecificContent>
    <Manifest>
      {manifest}
    </Manifest>
  </DeploymentModelSpecificContent>
  <ControlFlowParts />
  <Miscellaneous />
  <Configurations>
    <Configuration>
      <Name>Development</Name>
      <Options>
        <OutputPath>bin</OutputPath>
        <ConnectionMappings />
        <ConnectionProviderMappings />
        <ConnectionSecurityMappings />
        <DatabaseStorageLocations />
        <TargetServerVersion>{a.target}</TargetServerVersion>
        <AzureMode>false</AzureMode>
        <LinkedAzureTenantId />
        <LinkedAzureAccountId />
        <LinkedAzureSSISIR />
        <LinkedAzureStorage />
        <RemoteExecutionFolder />
        <ParameterConfigurationValues />
      </Options>
    </Configuration>
  </Configurations>
</Project>
"""
open(os.path.join(a.folder, name + ".dtproj"), "w", encoding="utf-8").write(dtproj)
open(os.path.join(a.folder, name + ".database"), "w", encoding="utf-8").write(
    '<Database xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
    f'xmlns="http://schemas.microsoft.com/analysisservices/2003/engine"><ID>{name}</ID><Name>{name}</Name></Database>\n')
g = "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, "ssis-kit/" + name)).upper() + "}"
sln = f"""
Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio Version 17
VisualStudioVersion = 17.0.31903.59
MinimumVisualStudioVersion = 10.0.40219.1
Project("{{159641D6-6404-4A2A-AE62-294DE0FE8301}}") = "{name}", "{name}.dtproj", "{g}"
EndProject
Global
\tGlobalSection(SolutionConfigurationPlatforms) = preSolution
\t\tDevelopment|Default = Development|Default
\tEndGlobalSection
\tGlobalSection(ProjectConfigurationPlatforms) = postSolution
\t\t{g}.Development|Default.ActiveCfg = Development
\t\t{g}.Development|Default.Build.0 = Development
\tEndGlobalSection
EndGlobal
"""
open(os.path.join(a.folder, name + ".sln"), "w", encoding="utf-8-sig", newline="\r\n").write(sln)

# consistency check: every package/connection/params file named in the manifest exists, and vice versa
listed = {html.unescape(x) for x in re.findall(r'SSIS:(?:Package|ConnectionManager) SSIS:Name="([^"]+)"', manifest)}
missing = [f for f in listed if f not in files]  # against the .ispac itself, not older files already in the folder
extra = [f for f in files if f.endswith((".dtsx", ".conmgr")) and f not in listed]
print(f"WROTE {os.path.join(a.folder, name + '.dtproj')} ({len(files)} files)")
if missing or extra:
    print("INCONSISTENT manifest vs files: missing=", missing, "extra=", extra); sys.exit(1)
print("CONSISTENT: manifest lists", ", ".join(sorted(listed)) + (" (+ Project.params)" if "Project.params" in files else ""))
