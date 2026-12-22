# NativeAOT locates the linker through the Visual Studio environment scripts, and some
# Visual Studio versions expect vswhere.exe on PATH. Affects the current process only.
$installerPath = Join-Path -Path ${env:ProgramFiles(x86)} -ChildPath 'Microsoft Visual Studio\Installer'
if ((Test-Path -LiteralPath (Join-Path -Path $installerPath -ChildPath 'vswhere.exe')) -and
    -not (Get-Command -Name 'vswhere.exe' -ErrorAction SilentlyContinue)) {
    $env:PATH = "$env:PATH;$installerPath"
}
