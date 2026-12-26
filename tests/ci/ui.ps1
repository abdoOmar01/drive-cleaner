# Helpers for driving the app's window through UI Automation, as a screen reader would.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Native {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint p, ref HighContrast h, uint f);
    public struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct HighContrast { public int Size; public int Flags; public string Scheme; }
}
'@
$script:A = [System.Windows.Automation.AutomationElement]
$script:Below = [System.Windows.Automation.TreeScope]::Descendants

function Start-App([string]$exe, [string[]]$arguments = @()) {
    $script:App = if ($arguments) { Start-Process $exe -ArgumentList $arguments -PassThru } else { Start-Process $exe -PassThru }
    $null = $App.Handle # keeps the exit code readable
    for ($i = 0; $i -lt 150; $i++) {
        $App.Refresh()
        if ($App.HasExited) { throw "the app stopped by itself, exit code $($App.ExitCode)" }
        if ($App.MainWindowHandle -ne 0) { $script:Window = $A::FromHandle($App.MainWindowHandle); return }
        Start-Sleep -Milliseconds 200
    }
    throw 'no window appeared'
}
function Find-Named([string]$name, $from = $Window) {
    $from.FindFirst($Below, (New-Object System.Windows.Automation.PropertyCondition $A::NameProperty, $name))
}
function Get-Kind([string]$kind) {
    $type = [System.Windows.Automation.ControlType]::$kind
    @($Window.FindAll($Below, (New-Object System.Windows.Automation.PropertyCondition $A::ControlTypeProperty, $type)))
}
function Get-Texts { Get-Kind Text | ForEach-Object { try { $_.Current.Name } catch { } } }
function Wait-Text([string]$pattern, [int]$seconds, [switch]$Report) {
    $watch = [Diagnostics.Stopwatch]::StartNew(); $last = ''
    while ($watch.Elapsed.TotalSeconds -lt $seconds) {
        if ($App.HasExited) { throw "the app stopped by itself, exit code $($App.ExitCode)" }
        $texts = Get-Texts
        $hit = $texts | Where-Object { $_ -match $pattern } | Select-Object -First 1
        if ($hit) { return $hit }
        $status = $texts | Where-Object { $_ -match '^(Cleaning|Waiting|Scanning)' } | Select-Object -Last 1
        if ($Report -and $status -ne $last) { Write-Host ("  {0,5:N0}s  {1}" -f $watch.Elapsed.TotalSeconds, $status); $last = $status }
        Start-Sleep -Milliseconds 400
    }
    Save-Window 'timeout'
    throw "waited $seconds seconds for '$pattern'. On screen: $((Get-Texts) -join ' | ')"
}
function Invoke-Button([string]$name) {
    for ($i = 0; $i -lt 50; $i++) {
        $button = Find-Named $name
        if ($button -and $button.Current.IsEnabled) { $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return }
        Start-Sleep -Milliseconds 200
    }
    throw "no usable button '$name'"
}
function Select-Tab([string]$name) {
    (Find-Named $name).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500
}
function Save-Window([string]$name) {
    $r = New-Object Native+Rect; [void][Native]::GetWindowRect($App.MainWindowHandle, [ref]$r)
    if ($r.R -le $r.L) { return }
    $bitmap = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($bitmap)
    $dc = $g.GetHdc(); [void][Native]::PrintWindow($App.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc)
    New-Item -ItemType Directory -Force "$env:GITHUB_WORKSPACE\shots" | Out-Null
    $bitmap.Save("$env:GITHUB_WORKSPACE\shots\$name.png"); $g.Dispose(); $bitmap.Dispose()
}
function Assert([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "ok    $what" } else { Write-Host "::error::$what"; $script:Failures++ }
}
$script:Failures = 0
