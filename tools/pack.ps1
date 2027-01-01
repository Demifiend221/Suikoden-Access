# Packs the built mod into dist/, ready to hand out. Build first: see README.md.
# Only the files named here go in: no game files, no settings, no names a player typed.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dll = Join-Path $root 'src/bin/Release/net6.0/SuikodenAccessibility.dll'
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
$stage = Join-Path ([IO.Path]::GetTempPath()) ("suikoden-pack-" + [guid]::NewGuid())
$mod = Join-Path $stage 'SuikodenAccessibility'
New-Item -ItemType Directory $mod | Out-Null
Copy-Item $dll, "$root/third_party/prism/bin/prism.dll", "$root/src/LICENSE-Suikoden-Access.txt", "$root/LICENSE", "$root/CREDITS.md" $mod
Copy-Item "$root/docs/GUIDE.md" $mod
Copy-Item "$root/third_party/prism/LICENSES" "$mod/prism-licenses" -Recurse
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$zip = Join-Path $dist "SuikodenAccessibility-$version.zip"
Compress-Archive $mod $zip -Force
Remove-Item $stage -Recurse -Force
"$zip"
