param([string]$Action = "list", [string]$Id = "", [string]$Value = "", [string]$Name = "", [string]$Type = "")
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$proc = Get-Process Screeny -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::RootElement
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
if (-not $win) { Write-Error "Screeny window not found"; exit 1 }
function Find-El {
  $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($el in $all) {
    $c = $el.Current
    if ($Type -and $c.ControlType.ProgrammaticName -notmatch $Type) { continue }
    if ($Id -and $c.AutomationId -eq $Id) { return $el }
    if ($Name -and $c.Name -eq $Name) { return $el }
  }
  return $null
}
if ($Action -eq 'list') {
  $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($el in $all) {
    $c = $el.Current
    if ($c.ControlType.ProgrammaticName -match 'Button|RadioButton|CheckBox|TabItem|Edit|Slider|Text') {
      $val = ''
      try { $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); $val = $vp.Current.Value } catch {}
      "$($c.ControlType.ProgrammaticName) | name='$($c.Name)' | id='$($c.AutomationId)' | enabled=$($c.IsEnabled) | value='$val'"
    }
  }
  exit 0
}
$el = Find-El
if (-not $el) { Write-Error "Element not found (Id=$Id Name=$Name)"; exit 2 }
if ($Action -eq 'select') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select(); "selected $($el.Current.Name) $($el.Current.AutomationId)" }
  elseif ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); "invoked $($el.Current.Name) $($el.Current.AutomationId)" }
  else { Write-Error "No select/invoke pattern"; exit 3 }
} elseif ($Action -eq 'invoke') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); "invoked $($el.Current.Name) $($el.Current.AutomationId)" }
  elseif ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle(); "toggled $($el.Current.Name) $($el.Current.AutomationId)" }
  else { Write-Error "No invoke/toggle pattern"; exit 3 }
} elseif ($Action -eq 'toggle') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle(); "toggled $($el.Current.Name) $($el.Current.AutomationId)" }
  else { Write-Error "No toggle pattern"; exit 3 }
} elseif ($Action -eq 'setvalue') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { $p.SetValue($Value); "set $($el.Current.AutomationId) = $Value" }
  else { Write-Error "No value pattern"; exit 3 }
} elseif ($Action -eq 'range') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$p)) { $p.SetValue([double]$Value); "range $($el.Current.AutomationId) = $Value" }
  else { Write-Error "No range pattern"; exit 3 }
} elseif ($Action -eq 'getvalue') {
  $p = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { $p.Current.Value }
  else { Write-Error "No value pattern"; exit 3 }
}

