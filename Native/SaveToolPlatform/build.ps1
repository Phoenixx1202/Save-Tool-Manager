param([string]$SdkRoot='C:\Program Files (x86)\SCE\Prospero SDKs\2.000')
$ErrorActionPreference='Stop'
$env:SCE_PROSPERO_SDK_DIR=$SdkRoot
$compiler=Join-Path $SdkRoot 'host_tools/bin/prospero-clang.exe'
$archiver=Join-Path $SdkRoot 'host_tools/bin/prospero-llvm-ar.exe'
$objects=Join-Path $PSScriptRoot 'out/Activity'
$plugins=Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'Assets/Plugins/PS5'
New-Item -ItemType Directory -Path $objects -Force | Out-Null
$sqliteObject=Join-Path $objects 'Sqlite.o'
$activityObject=Join-Path $objects 'Activity.o'
& $compiler -I (Join-Path $PSScriptRoot 'compat') -DSQLITE_OMIT_WINDOWFUNC=1 -DSQLITE_OMIT_WAL=1 -DSQLITE_ENABLE_LOCKING_STYLE=0 -include (Join-Path $PSScriptRoot 'SqlitePlatform.h') -DSQLITE_MAX_MMAP_SIZE=0 -O2 -fPIC -ffunction-sections -fdata-sections -DSQLITE_THREADSAFE=0 -DSQLITE_OMIT_LOAD_EXTENSION -DSQLITE_TEMP_STORE=3 -DSQLITE_DEFAULT_MEMSTATUS=0 -include (Join-Path $PSScriptRoot 'SqlitePrefix.h') -c (Join-Path $PSScriptRoot 'third_party/sqlite/sqlite3.c') -o $sqliteObject
if($LASTEXITCODE -ne 0){throw 'Activity SQLite build failed'}
& $compiler -O2 -fPIC -c (Join-Path $PSScriptRoot 'SaveToolActivity.c') -o $activityObject
if($LASTEXITCODE -ne 0){throw 'Activity reader build failed'}
& $archiver rcs (Join-Path $plugins 'libSaveToolActivity.a') $sqliteObject $activityObject
if($LASTEXITCODE -ne 0){throw 'Activity archive failed'}
$indexSqlite=Join-Path $objects 'IndexSqlite.o'
$indexObject=Join-Path $objects 'SaveIndex.o'
& $compiler -I (Join-Path $PSScriptRoot 'compat') -DSQLITE_OMIT_WINDOWFUNC=1 -DSQLITE_ENABLE_LOCKING_STYLE=0 -include (Join-Path $PSScriptRoot 'SaveIndexPlatform.h') -DSQLITE_MAX_MMAP_SIZE=0 -O2 -fPIC -ffunction-sections -fdata-sections -DSQLITE_THREADSAFE=0 -DSQLITE_OMIT_LOAD_EXTENSION -DSQLITE_TEMP_STORE=3 -DSQLITE_DEFAULT_MEMSTATUS=0 -include (Join-Path $PSScriptRoot 'SaveIndexPrefix.h') -c (Join-Path $PSScriptRoot 'third_party/sqlite/sqlite3.c') -o $indexSqlite
if($LASTEXITCODE -ne 0){throw 'Save index SQLite build failed'}
& $compiler -O2 -fPIC -c (Join-Path $PSScriptRoot 'SaveToolSaveIndex.c') -o $indexObject
if($LASTEXITCODE -ne 0){throw 'Save index build failed'}
& $archiver rcs (Join-Path $plugins 'libSaveToolSaveIndex.a') $indexSqlite $indexObject
if($LASTEXITCODE -ne 0){throw 'Save index archive failed'}
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild=& $vswhere -latest -version '[16.0,17.0)' -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if(-not $msbuild){throw 'MSBuild 2019 not found'}
& $msbuild (Join-Path $PSScriptRoot 'SaveToolPlatform.vcxproj') /t:Build /p:Configuration=Release /p:Platform=Prospero /m /v:minimal
if($LASTEXITCODE -ne 0){throw 'Native build failed'}
$plugins=Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'Assets\Plugins\PS5'
foreach($name in @('SaveToolPlatform.prx','SaveToolPlatform_stub.a')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot "out\Release\$name") -Destination $plugins -Force}
