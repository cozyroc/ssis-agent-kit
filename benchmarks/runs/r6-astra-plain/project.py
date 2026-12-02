from pathlib import Path
import zipfile
with zipfile.ZipFile('CustomerSales.ispac') as z:
    for name in z.namelist():
        if name.endswith(('.conmgr','.params','.dtsx')):
            z.extract(name)
    manifest=z.read('@Project.manifest').decode('utf-8-sig')
Path('CustomerSales.dtproj').write_text('<Project><DeploymentModel>Project</DeploymentModel><ProductVersion>17.0.1000.7</ProductVersion><SchemaVersion>9.0.1.0</SchemaVersion><Database><Name>CustomerSales</Name></Database><DataSources/><DataSourceViews/><DeploymentModelSpecificContent><Manifest>'+manifest+'</Manifest></DeploymentModelSpecificContent><Configurations><Configuration><Name>Development</Name><Options><OutputPath>bin</OutputPath><TargetServerVersion>SQLServer2025</TargetServerVersion><ProtectionLevel>DontSaveSensitive</ProtectionLevel></Options></Configuration></Configurations></Project>',encoding='utf-8-sig')

