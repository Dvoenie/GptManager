param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$outputName = if ($Staged) { 'GptManager.next.exe' } else { 'GptManager.exe' }
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
Set-Location $PSScriptRoot
$icon = 'assets\GptManager.ico'
$version = (Get-Content VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid VERSION' }
$info = Join-Path ([IO.Path]::GetTempPath()) ("GptVersion-" + [guid]::NewGuid() + ".cs")
try {
    "[assembly: System.Reflection.AssemblyVersion(`"$version.0`")]" | Set-Content -LiteralPath $info -Encoding ascii
    & "$fx\csc.exe" /nologo /target:winexe /optimize+ "/win32icon:$icon" "/resource:$icon,GptManager.ico" "/out:$outputName" /r:"$fx\WPF\WindowsBase.dll" /r:"$fx\WPF\PresentationCore.dll" /r:"$fx\WPF\PresentationFramework.dll" /r:System.Xaml.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /resource:RELEASE.md,RELEASE.md /resource:RELEASE.en.md,RELEASE.en.md /resource:assets\skills.zip,skills.zip /resource:assets\skills-online.json,skills-online.json Skills.cs SkillPackages.cs Team.cs TeamGit.cs TeamView.cs TeamTests.cs TeamServer.cs TeamAutomation.cs TeamServerTests.cs TeamMemory.cs Language.cs Appearance.cs Manager.cs Dashboard.cs Desktop.cs Switching.cs Access.cs FeatureTests.cs Backup.cs Context.cs MemoryMcp.cs Rules.cs Detection.cs Projects.cs Options.cs Usage.cs Updates.cs /r:System.IO.Compression.dll $info /r:System.Net.Http.dll
    $result = $LASTEXITCODE
} finally {
    Remove-Item -LiteralPath $info -ErrorAction SilentlyContinue
}
exit $result
