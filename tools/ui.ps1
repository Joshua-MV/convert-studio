<#
.SYNOPSIS
  Drives Convert Studio through Windows UI Automation for UI testing (the same accessibility API screen readers use).

.EXAMPLE
  .\tools\ui.ps1 -Invoke "Convert"
  .\tools\ui.ps1 -Select "Queue"
  .\tools\ui.ps1 -List
#>
param(
    [string]$Invoke,
    [string]$Select,
    [string]$Toggle,
    [switch]$List,
    [int]$Index = 0,
    [string]$Process = "ConvertStudio"
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Get-Process -Name $Process -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)

function Find([string]$name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($all.Count -le $Index) { throw "Element '$name' not found (found $($all.Count))." }
    return $all[$Index]
}

if ($List) {
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) {
        $n = $e.Current.Name
        if ($n) { "{0,-22} {1}" -f $e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""), $n }
    }
    return
}

if ($Invoke) {
    # Only consider elements that are actually invokable (buttons, hyperlinks), so labels with the same text are skipped.
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Invoke)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $invokable = @($all | Where-Object { [bool]$_.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty) })
    if ($invokable.Count -le $Index) { throw "No invokable element '$Invoke' (found $($invokable.Count))." }
    $pattern = $invokable[$Index].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    "Invoked '$Invoke'"
}
if ($Select) {
    $e = Find $Select
    $pattern = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select(); "Selected '$Select'" }
    elseif ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke(); "Invoked '$Select'" }
    else { throw "'$Select' can't be selected." }
}
if ($Toggle) {
    $e = Find $Toggle
    $pattern = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) { $pattern.Toggle(); "Toggled '$Toggle'" }
    else { throw "'$Toggle' can't be toggled." }
}
