param([switch]$TestNormalExit, [switch]$TestSettings)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Home Assistant Windows Companion')
$window = $null
for ($attempt = 0; $attempt -lt 30 -and -not $window; $attempt++) {
    $window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $condition)
    if (-not $window) { Start-Sleep -Milliseconds 200 }
}
if (-not $window) { throw 'Native application window was not found.' }
$tabs = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)))
$expected = @('Overview','Sensors','Connections','Permissions','Commands','Assist','Diagnostics')
foreach ($name in $expected) {
    $tab = $tabs | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1
    if (-not $tab) { throw ('Missing native tab: ' + $name) }
    $selection = $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    if (-not $selection.Current.IsSelected) { throw ('Tab did not select: ' + $name) }
    if ($name -eq 'Connections') {
        foreach ($fieldName in @('TokenBox','MqttPasswordBox')) {
            $field = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $fieldName)))
            if (-not $field -or -not $field.Current.IsPassword) { throw 'A credential input is not protected as a password field.' }
        }
    }
    if ($name -eq 'Permissions' -and $TestSettings) {
        $toggle = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'NotificationsCheck')))
        $pattern = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $original = $pattern.Current.ToggleState
        $saveButton = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Save permissions')))
        foreach ($iteration in @(1,2)) {
            $pattern.Toggle()
            $saveButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Seconds 2
            $feedback = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Feedback')))
            if ($feedback.Current.Name -notlike 'Settings encrypted and saved*') { throw 'Native settings save did not complete successfully.' }
        }
        if ($pattern.Current.ToggleState -ne $original) { throw 'The notification permission did not return to its original state.' }
    }
}
$diagnosticsButton = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Refresh diagnostics')))
$diagnosticsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 600
$reportField = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'DiagnosticsBox')))
$report = $reportField.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
if (-not $report -or $report -eq 'The background service is unavailable.') { throw 'Native diagnostics could not contact the service.' }
if ($report -match 'Bearer|access_token|webhook|https?://|\b(?:\d{1,3}\.){3}\d{1,3}\b') { throw 'Diagnostics may contain private connection data.' }
if ($TestNormalExit) {
    $exitButton = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Exit desktop companion')))
    $exitButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
} else {
    ($tabs | Where-Object { $_.Current.Name -eq 'Overview' } | Select-Object -First 1).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}
Write-Output 'PASS: all native tabs selectable; password controls masked; service diagnostics available and sanitized.'
