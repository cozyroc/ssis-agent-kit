"""python -I -X utf8 mcp/tests/offline.py [unpacked-kit-folder]. No SSIS or SQL Server needed."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import uuid
import xml.etree.ElementTree as ET
import zipfile

KIT = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[2]
EXE = os.environ.get("SSIS_AGENT_KIT_MCP_EXE") or KIT / "mcp/SsisKit.Mcp/bin/Release/net48/ssis-agent-kit-mcp.exe"
S = "www.microsoft.com/SqlServer/SSIS"
D = "www.microsoft.com/SqlServer/Dts"
MANIFEST = f"""<SSIS:Project xmlns:SSIS="{S}" SSIS:ProtectionLevel="DontSaveSensitive">
  <SSIS:Properties><SSIS:Property SSIS:Name="Name">A&amp;B</SSIS:Property></SSIS:Properties>
  <SSIS:Packages><SSIS:Package SSIS:EntryPoint="0" SSIS:Name="Child Job.dtsx"/></SSIS:Packages>
  <SSIS:ConnectionManagers><SSIS:ConnectionManager SSIS:Name="Main.conmgr"/></SSIS:ConnectionManagers>
</SSIS:Project>"""
PARAMS = f"""<SSIS:Parameters xmlns:SSIS="{S}">
  <SSIS:Parameter SSIS:Name="Hidden"><SSIS:Properties>
    <SSIS:Property SSIS:Name="Value">secret-param</SSIS:Property>
    <SSIS:Property SSIS:Name="Sensitive">1</SSIS:Property>
  </SSIS:Properties></SSIS:Parameter>
  <SSIS:Parameter SSIS:Name="Visible"><SSIS:Properties>
    <SSIS:Property SSIS:Name="Value">public</SSIS:Property>
  </SSIS:Properties></SSIS:Parameter>
</SSIS:Parameters>"""
CONNECTION = f"""<DTS:ConnectionManager xmlns:DTS="{D}">
  <DTS:ObjectData><DTS:ConnectionManager DTS:ConnectionString="Server=local;PaSSword=&quot;secret-a;secret-b&quot;;Access Token=secret-c;SharedAccessKey='secret-d;secret-e';Database=demo"/>
  </DTS:ObjectData></DTS:ConnectionManager>"""
PACKAGE = f"""<DTS:Executable xmlns:DTS="{D}" xmlns:q="www.microsoft.com/sqlserver/dts/tasks/sqltask"
    DTS:DTSID="{{ABC}}" DTS:ProtectionLevel="1">
  <DTS:ConnectionManager DTS:ObjectName="Input" DTS:CreationName="FLATFILE">
    <DTS:ObjectData><DTS:ConnectionManager DTS:LocaleID="1031" DTS:ConnectionString="file.csv"/></DTS:ObjectData>
  </DTS:ConnectionManager>
  <DTS:ConnectionManager DTS:ObjectName="Local" DTS:CreationName="OLEDB">
    <DTS:PropertyExpression DTS:Name="ConnectionString">"Pwd=secret-expr;"</DTS:PropertyExpression>
    <DTS:ObjectData><DTS:ConnectionManager DTS:ConnectionString="Pwd = 'secret-f;secret-g';AccountKey=secret-h;Password=secret-i;Client Secret={{secret-j;secret-k}};Server=local"/></DTS:ObjectData>
  </DTS:ConnectionManager>
  <DTS:Executables>
    <DTS:Executable DTS:refId="SQL" DTS:ObjectName="SQL"><DTS:ObjectData><q:SqlTaskData/></DTS:ObjectData></DTS:Executable>
    <DTS:Executable DTS:refId="Flow" DTS:ObjectName="Flow"><DTS:ObjectData><pipeline>
      <component componentClassID="Microsoft.OLEDBSource" name="Source"><output name="Rows" refId="Rows"/></component>
      <component componentClassID="Microsoft.OLEDBDestination" name="Sink">
        <externalMetadataColumn name="Code" refId="Code"/>
      </component>
    </pipeline></DTS:ObjectData></DTS:Executable>
  </DTS:Executables>
</DTS:Executable>"""
PARTS = {"@Project.manifest": MANIFEST, "Child%20Job.dtsx": PACKAGE, "Main.conmgr": CONNECTION, "Project.params": PARAMS}


def rpc(method, params, notify=False):
    message = {"jsonrpc": "2.0", "method": method, "params": params}
    if not notify:
        message["id"] = 1  # one outstanding call
    server.stdin.write(json.dumps(message) + "\n")
    server.stdin.flush()
    if not notify:
        for line in server.stdout:
            response = json.loads(line)
            if "id" in response:
                return response["result"]
        raise RuntimeError("MCP server closed stdout")


def call(name, **args):
    result = rpc("tools/call", {"name": name, "arguments": args})
    return "".join(c["text"] for c in result["content"]), bool(result.get("isError"))


def script(name, *args):
    run = subprocess.run([sys.executable, "-I", "-X", "utf8", KIT / "scripts" / name, *args],
                         capture_output=True, encoding="utf-8", timeout=30)
    return run.stdout + run.stderr, run.returncode != 0


def archive(parts):
    with zipfile.ZipFile(ispac, "w") as z:
        for n, data in parts.items():
            z.writestr(n, data)


def writers():
    target = "SQL&Test"
    for label, write in [
        ("python", lambda d: script("dtproj.py", ispac, d, "--target", target)),
        ("mcp", lambda d: call("ssis_write_dtproj", ispac=str(ispac), folder=str(d), target=target)),
    ]:
        dest = work / label
        archive(PARTS)
        text, error = write(dest)
        assert not error and "CONSISTENT:" in text, text
        project = ET.parse(dest / "A&B.dtproj")
        assert project.findtext("Database/FullPath") == "A&B.database"
        assert project.findtext(".//TargetServerVersion") == target
        assert ET.parse(dest / "A&B.database").findtext("{*}ID") == "A&B"
        assert project.find(f".//{{{S}}}Package").get(f"{{{S}}}EntryPoint") == "0"
        guid = str(uuid.uuid5(uuid.NAMESPACE_URL, "ssis-kit/A&B")).upper()
        assert '"A&B", "A&B.dtproj", "{' + guid + '}"' in (dest / "A&B.sln").read_text(encoding="utf-8-sig")
        assert (dest / "Child Job.dtsx").read_text() == PACKAGE
        for n in ("Excluded.dtsx", "Excluded.conmgr"):
            (dest / n).write_text("excluded")
        text, error = write(dest)
        assert not error and "Excluded" not in (dest / "A&B.dtproj").read_text(), text
        (dest / "Child Job.dtsx").write_text("keep")
        snapshot = {p.name: p.read_bytes() for p in dest.iterdir()}
        for reason, parts in [
            ("outside", {**PARTS, "..%2fescaped.dtsx": "x"}),
            ("duplicate", {**PARTS, "Child Job.dtsx": "x"}),
            ("duplicate", {**PARTS, "CHILD%20JOB.dtsx": "x"}),
            ("unsafe project name", {**PARTS, "@Project.manifest": MANIFEST.replace("A&amp;B", "Bad&quot;Name")}),
            ("INCONSISTENT", {k: v for k, v in PARTS.items() if not k.endswith(".dtsx")}),
            ("invalid project manifest", {**PARTS, "@Project.manifest": "<other/>"}),
        ]:
            archive(parts)
            fresh = work / "fresh"
            for folder in (fresh, dest):
                text, error = write(folder)
                assert error and reason in text, (label, reason, text)
                assert not fresh.exists() and not (work / "escaped.dtsx").exists()
                assert snapshot == {p.name: p.read_bytes() for p in dest.iterdir()}
        print("PASS", label, "writer")


def outlines():
    archive(PARTS)
    py, err = script("inspect.py", ispac, "Child Job")
    mcp, failed = call("ssis_inspect", path=str(ispac), package="Child Job")
    assert not err and not failed and py.splitlines() == mcp.splitlines(), (py, mcp)
    assert "secret-" not in py
    for part in ("=== Child Job.dtsx  DTSID {ABC}", "Hidden = <redacted>", "Visible = public",
                 "PaSSword=<redacted>", "Access Token=<redacted>", "SharedAccessKey=<redacted>",
                 "Pwd = <redacted>", "AccountKey=<redacted>", "Password=<redacted>", "Client Secret=<redacted>", "Database=demo"):
        assert part in py, part
    spec = work / "spec.md"
    spec.write_text("- Verify the count\n")
    py, err = script("review.py", ispac, spec)
    mcp, failed = call("ssis_review", path=str(ispac), spec_path=str(spec))
    assert failed, mcp
    assert err and "REVIEW: 5 warning(s)" in py, py
    for part in ("ProtectionLevel", "locale 1031", "not mapped", "go nowhere", "has no connection"):
        for output in (py, mcp):
            assert any(line.startswith("WARN") and part in line for line in output.splitlines()), output
            assert "[ ] Verify the count" in output
    print("PASS inspection and review")


def guide():
    text, error = call("ssis_guide")
    assert not error
    leak = re.search(r".*(?:\.ps1|inspect\.py|review\.py|dtproj\.py|<kit>|powershell).*", text, re.I)
    assert not leak, leak.group()
    for part in ("## Pick the workflow", "**Create**", "**Change**", "**Diagnose**", "**Deploy**", "## Checking a run"):
        assert part in text, part
    text, error = call("ssis_guide", section="source Open")
    assert not error and "public static SsisProject Open(" in text and "SsisKit.cs line" in text
    text, error = call("ssis_guide", section="workflow")
    assert not error and all(tool in text for tool in ("ssis_build", "ssis_run", "ssis_review", "ssis_write_dtproj"))
    text, error = call("ssis_guide", section="source NoSuchHelper")
    assert "No declaration named 'NoSuchHelper'" in text
    print("PASS guide")


with tempfile.TemporaryDirectory() as tmp, subprocess.Popen(
        [EXE], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8") as server:
    work = Path(tmp)
    ispac = work / "test.ispac"
    try:
        rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "offline", "version": "1"}})
        rpc("notifications/initialized", {}, notify=True)
        writers()
        outlines()
        guide()
    finally:
        server.terminate()
print("ALL OK")
