param([switch]$Verify,[switch]$Bench,[string]$OutputPath)
$ErrorActionPreference='Stop'
$vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -version '[17.0,18.0)' -latest -products '*' -property installationPath
if(!$vs){throw 'Visual Studio 2022 is required.'}
$fx="${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
$d=$PSScriptRoot
$extra=@()
$out="$d/GenesisStudio.exe"
if($Verify){$extra=@('/define:VERIFY',"$PWD/Tests/Verify07.cs","$PWD/Tests/Bench081.cs","$PWD/Tests/Road082.cs","$PWD/Tests/ContourTest.cs","$PWD/Tests/HoudiniLargeTest.cs","$PWD/Tests/RoadMoveTest.cs");$out="$PWD/Tests/Verify081.exe"}
if($Bench -and $Verify){$out="$PWD/Tests/Bench081.exe"}
if($OutputPath){$out=$OutputPath}
$moduleSources=@(Get-ChildItem -LiteralPath "$d/Modules" -Recurse -Filter "*.cs" -File | Sort-Object FullName | ForEach-Object FullName)
& "$vs\MSBuild\Current\Bin\Roslyn\csc.exe" /nologo /langversion:latest /target:winexe /platform:x64 /optimize+ "/resource:$d/Studio.xaml,Studio.xaml" "/resource:$d/skills.json,skills.json" "/resource:$d/Modules/Patterns/IranianPatterns.json,IranianPatterns.json" "/lib:$fx" '/r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Net.Http.dll,System.Web.Extensions.dll,System.Core.dll,System.dll,System.Xml.dll' "$d/Studio.cs" "$d/Planner.cs" "$d/Live.cs" "$d/Desktop.cs" @moduleSources @extra "/out:$out"
if($LASTEXITCODE){throw 'Studio compilation failed.'}
