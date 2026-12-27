# A window for h_self.py. With -Faults it has four planted mistakes; without, it is in order. It proves that the layout checks really find something.
param([switch]$Faults)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$f = New-Object Windows.Forms.Form
$f.Text = if ($Faults) { "Harness faulty" } else { "Harness good" }
$f.StartPosition = "CenterScreen"
$f.ClientSize = New-Object Drawing.Size(420, 220)
$f.Font = New-Object Drawing.Font("Segoe UI", 9)
function Add($type, $text, $x, $y, $w, $h) {
    $c = New-Object "Windows.Forms.$type"
    $c.Text = $text; $c.SetBounds($x, $y, $w, $h)
    $f.Controls.Add($c)
}
if ($Faults) {
    Add Button "Prvi gumb" 10 10 100 28
    Add Button "Drugi gumb" 90 20 100 28                      # over the first one
    Add Button "Besedilo, ki je predolgo za ta gumb" 10 70 80 28   # text too long
    Add Label "To besedilo je veliko daljše od prostora, ki ga ima na voljo v tem oknu." 10 110 120 18   # text cut off
    Add Button "Zunaj" 390 150 100 28                         # half outside the window
} else {
    Add Button "Prvi gumb" 10 10 100 28
    Add Button "Drugi gumb" 120 10 100 28
    Add Label "Kratko besedilo" 10 60 200 20
    Add TextBox "nekaj" 10 90 200 24
}
[Windows.Forms.Application]::Run($f)
