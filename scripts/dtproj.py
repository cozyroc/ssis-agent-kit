"""Turns an .ispac into a Visual Studio SSIS project folder: unpacks the packages, connection managers
and Project.params, and writes <Name>.dtproj (+ .database and .sln) in the layout VS 2026/SSDT saves.
The .dtproj embeds the .ispac's own @Project.manifest, so package IDs/versions are consistent by construction.

Usage: python -I dtproj.py <path\\Project.ispac> <project folder> [--target SQLServer2019]
"""
import argparse, html, os, re, sys, urllib.parse, uuid, zipfile
import xml.etree.ElementTree as ET

ap = argparse.ArgumentParser()
ap.add_argument("ispac"); ap.add_argument("folder")
ap.add_argument("--target", help="TargetServerVersion, e.g. SQLServer2019, SQLServer2022, SQLServer2025 "
                                   "(default: the SSIS version that built the .ispac, else SQLServer2025)")
a = ap.parse_args()

z = zipfile.ZipFile(a.ispac)
if not a.target:
    years = {13: "2016", 14: "2017", 15: "2019", 16: "2022", 17: "2025"}
    first = next((i for i in z.infolist() if i.filename.lower().endswith(".dtsx")), None)
    m = re.search(rb'LastModifiedProductVersion="(\d+)\.', z.read(first)[:4096]) if first else None
    a.target = "SQLServer" + years.get(int(m.group(1)) if m else 0, "2025")
manifest = z.read("@Project.manifest").decode("utf-8-sig")
S = "{www.microsoft.com/SqlServer/SSIS}"
if "<!DOCTYPE" in manifest: sys.exit("invalid project manifest")
project = ET.fromstring(manifest)
if project.tag != S + "Project": sys.exit("invalid project manifest")
name = project.findtext(f"{S}Properties/{S}Property[@{S}Name='Name']", "")
if not name.strip(". ") or re.search(r'[<>:"/\\|?*\x00-\x1f]', name):
    sys.exit(f"unsafe project name in the manifest: {name!r}")
root = os.path.abspath(a.folder)
def safe(n):
    # SSIS project parts are flat files. Refuse subpaths, device names, ADS and existing links.
    if re.search(r'[<>:"/\\|?*\x00-\x1f]', n) or re.match(r"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9]) *\.", n):
        sys.exit(f"refusing to write an .ispac entry outside the project folder: {n!r}")
    full = os.path.join(root, n)
    if os.path.islink(full) or (os.path.lexists(full) and not os.path.isfile(full)):
        sys.exit(f"unsafe destination: {full}")
    return full

dtproj_path, database_path, solution_path = (safe(name + ext) for ext in (".dtproj", ".database", ".sln"))
entries = []
destinations = set()
for entry in z.infolist():
    logical = urllib.parse.unquote(entry.filename)
    if not logical.lower().endswith((".dtsx", ".conmgr", ".params")): continue
    path = safe(logical)
    if path.upper() in destinations: sys.exit(f"duplicate decoded destination: {logical}")
    destinations.add(path.upper())
    entries.append((entry, logical, path))
files = [n for _, n, _ in entries]
listed = set()
for group, part in (("Packages", "Package"), ("ConnectionManagers", "ConnectionManager")):
    for e in project.findall(f"{S}{group}/{S}{part}"):
        member = e.get(S + "Name")
        if not member or member in listed: sys.exit("invalid project manifest member")
        listed.add(member)
missing = sorted(listed.difference(files))
extra = [f for f in files if f.lower().endswith((".dtsx", ".conmgr")) and f not in listed]
if missing or extra:
    sys.exit(f"INCONSISTENT manifest vs files: missing={missing} extra={extra}")
manifest = re.sub(r"^\s*<\?xml[^>]*\?>\s*", "", manifest)
xml_name = html.escape(name)

dtproj = f"""<?xml version="1.0" encoding="utf-8"?>
<Project xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <DeploymentModel>Project</DeploymentModel>
  <ProductVersion>17.0.1010.2</ProductVersion>
  <SchemaVersion>9.0.1.0</SchemaVersion>
  <Database>
    <Name>{xml_name}.database</Name>
    <FullPath>{xml_name}.database</FullPath>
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
        <TargetServerVersion>{html.escape(a.target)}</TargetServerVersion>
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
ET.fromstring(dtproj)  # includes the caller-supplied target
os.makedirs(root, exist_ok=True)
for entry, _, path in entries:
    with open(path, "wb") as stream: stream.write(z.read(entry))
open(dtproj_path, "w", encoding="utf-8").write(dtproj)
open(database_path, "w", encoding="utf-8").write(
    '<Database xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
    f'xmlns="http://schemas.microsoft.com/analysisservices/2003/engine"><ID>{xml_name}</ID><Name>{xml_name}</Name></Database>\n')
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
open(solution_path, "w", encoding="utf-8-sig", newline="\r\n").write(sln)

print(f"WROTE {dtproj_path} ({len(files)} files)")
print("CONSISTENT: manifest lists", ", ".join(sorted(listed)) + (" (+ Project.params)" if "Project.params" in files else ""))
