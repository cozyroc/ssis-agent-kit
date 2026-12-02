from pathlib import Path
from zipfile import ZipFile
with ZipFile("CustomerSales.ispac") as z:
    for n in z.namelist():
        if n.endswith((".dtsx",".conmgr",".params")):
            Path(n).write_bytes(z.read(n))
    manifest=z.read("@Project.manifest").decode("utf-8-sig")
Path("CustomerSales.dtproj").write_text('<Project><DeploymentModel>Project</DeploymentModel><ProductVersion>17.0</ProductVersion><SchemaVersion>9.0.1.0</SchemaVersion><ModelType>SSIS</ModelType><DeploymentModelSpecificContent><Manifest>'+manifest+'</Manifest></DeploymentModelSpecificContent><Configurations><Configuration><Name>Development</Name><Options><OutputPath>bin</OutputPath><TargetServerVersion>SQLServer2025</TargetServerVersion></Options></Configuration></Configurations></Project>',encoding="utf-8-sig")

