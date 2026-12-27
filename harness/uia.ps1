# Everything that a screen reader would see in one window, with its place on the screen, as JSON. For ui.py.
param([long]$Window, [int]$MostChildren = 40)
[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$walker = [Windows.Automation.TreeWalker]::ControlViewWalker
$out = New-Object Collections.ArrayList
function Walk($e, [int]$parent, [int]$depth) {
    try { $c = $e.Current; $r = $c.BoundingRectangle } catch { return }
    $me = $out.Count
    $type = $c.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    if ($type -eq 'Pane') {                     # an older program does not say what its controls are, only which window class they have
        foreach ($p in @(('BUTTON', 'Button'), ('STATIC', 'Text'), ('COMBOBOX', 'ComboBox'), ('EDIT', 'Edit'))) { if ($c.ClassName -match "\b$($p[0])\b") { $type = $p[1]; break } }
    }
    $box = if ($r.IsEmpty -or [double]::IsInfinity($r.Width)) { $null } else { @([int]$r.Left, [int]$r.Top, [int]$r.Right, [int]$r.Bottom) }
    [void]$out.Add([ordered]@{ i = $me; parent = $parent; type = $type; name = [string]$c.Name; box = $box; off = $c.IsOffscreen; on = $c.IsEnabled })
    if ($depth -ge 7) { return }
    $n = 0
    $k = $walker.GetFirstChild($e)
    while ($k -and $n -lt $MostChildren) { Walk $k $me ($depth + 1); $k = $walker.GetNextSibling($k); $n++ }
}
Walk ([Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Window)) -1 0
ConvertTo-Json @($out) -Depth 4 -Compress
