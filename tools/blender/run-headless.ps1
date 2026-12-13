# Run a Blender Python script headless: tools\blender\run-headless.ps1 <script.py> [script args...]
# Blender path comes from $env:BLENDER_EXE or the default install on D:.
param([Parameter(Mandatory=$true)][string]$Script, [Parameter(ValueFromRemainingArguments=$true)][string[]]$ScriptArgs)
$blender = if ($env:BLENDER_EXE) { $env:BLENDER_EXE } else { 'D:\Program Files\Blender Foundation\Blender 5.3\blender.exe' }
& $blender --background --factory-startup --python $Script -- @ScriptArgs
exit $LASTEXITCODE
