$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Security
$workspace = Split-Path -Parent $PSScriptRoot
$secretDirectory = Join-Path $workspace '.local'
New-Item -ItemType Directory -Path $secretDirectory -Force | Out-Null
$acl = New-Object System.Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)
foreach ($sid in @([System.Security.Principal.WindowsIdentity]::GetCurrent().User, (New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')), (New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')))) {
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
    $acl.AddAccessRule($rule)
}
Set-Acl -LiteralPath $secretDirectory -AclObject $acl
$form = New-Object System.Windows.Forms.Form
$form.Text = 'Home Assistant Windows Companion - local setup'
$form.ClientSize = New-Object System.Drawing.Size(560, 235)
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$label = New-Object System.Windows.Forms.Label
$label.Text = "Create a long-lived access token in Home Assistant:`r`nProfile > Security > Long-lived access tokens.`r`nPaste it below. It is encrypted locally and never committed to Git."
$label.SetBounds(20, 15, 520, 75)
$form.Controls.Add($label)
$inputBox = New-Object System.Windows.Forms.TextBox
$inputBox.UseSystemPasswordChar = $true
$inputBox.SetBounds(20, 100, 520, 26)
$form.Controls.Add($inputBox)
$save = New-Object System.Windows.Forms.Button
$save.Text = 'Save locally'
$save.SetBounds(315, 165, 110, 32)
$save.Add_Click({
    if ([string]::IsNullOrWhiteSpace($inputBox.Text)) { return }
    $plainBytes = [System.Text.Encoding]::UTF8.GetBytes($inputBox.Text.Trim())
    $protectedBytes = [System.Security.Cryptography.ProtectedData]::Protect($plainBytes, $null, [System.Security.Cryptography.DataProtectionScope]::LocalMachine)
    [System.IO.File]::WriteAllBytes((Join-Path $secretDirectory 'ha-token.dpapi'), $protectedBytes)
    [Array]::Clear($plainBytes, 0, $plainBytes.Length)
    $inputBox.Clear()
    $form.DialogResult = 'OK'
    $form.Close()
})
$form.Controls.Add($save)
$cancel = New-Object System.Windows.Forms.Button
$cancel.Text = 'Skip for now'
$cancel.SetBounds(435, 165, 105, 32)
$cancel.DialogResult = 'Cancel'
$form.Controls.Add($cancel)
$form.AcceptButton = $save
$form.CancelButton = $cancel
[void]$form.ShowDialog()
$form.Dispose()
