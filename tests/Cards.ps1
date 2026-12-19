param([string]$Executable="$PSScriptRoot\..\bin\ClipLeaf.exe")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if(!('ClipLeafDialog' -as [type])){
    Add-Type 'using System; using System.Runtime.InteropServices; public class ClipLeafDialog {
        [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr w,int id);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w,uint msg,IntPtr a,IntPtr b);
    }'
}
$ui=[Windows.Automation.AutomationElement]
$desc=[Windows.Automation.TreeScope]::Descendants
$dir=Join-Path (Split-Path -Parent (Resolve-Path $Executable).Path) ('ui-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory "$dir\bin","$dir\data" | Out-Null
Copy-Item -LiteralPath $Executable -Destination "$dir\bin\ClipLeaf.exe"
foreach($n in 1,2,3,4) {
    @{ Id="test$n"; Time="2026-12-15T10:00:0$n+08:00"; Tag="Test"; Color='#168374'; Text="Card $n"; Source=$(if($n -gt 2){"Group"}else{"Fixture"}) } |
        ConvertTo-Json | Set-Content "$dir\data\test$n.json" -Encoding UTF8
}
function Find-WindowByTitle([string]$title) {
    $scope=[Windows.Automation.TreeScope]::Children
    $processFilter=[Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty,$proc.Id)
    foreach($w in $ui::RootElement.FindAll($scope,$processFilter)) {
        if($w.Current.Name -eq $title){return $w}
    }
    if ($main -and $title -ne '摘页 · ClipLeaf'){
        return $main.FindFirst($desc,[Windows.Automation.PropertyCondition]::new($ui::NameProperty,$title))
    }
}
function Wait-WindowByTitle([string]$title) {
    for($i=0;$i -lt 30;$i++){
        $w=Find-WindowByTitle $title
        if($w){return $w}
        Start-Sleep -Milliseconds 80
    }
    throw "No window after click: $title"
}
function Invoke-CardAction($win,[string]$name,[int]$index=0) {
    if($win.Current.ClassName -eq '#32770'){
        $id=if($name -eq '确定'){1}else{2}
        $handle=[ClipLeafDialog]::GetDlgItem([IntPtr]$win.Current.NativeWindowHandle,$id)
        if(!$handle.ToInt64() -or ![ClipLeafDialog]::PostMessage($handle,0xF5,[IntPtr]::Zero,[IntPtr]::Zero)){throw 'Dialog click failed'}
        Start-Sleep -Milliseconds 320
        return
    }
    $filter=[Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[Windows.Automation.ControlType]::Button)
    $buttons=@($win.FindAll($desc,$filter) | Where-Object { $_.Current.Name -like "$name*" })
    if(!$buttons[$index]){throw "Missing button: $name"}
    $buttons[$index].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 230
}
$proc=Start-Process "$dir\bin\ClipLeaf.exe" -WindowStyle Hidden -PassThru
$main=$null
try {
    Start-Sleep -Milliseconds 1300
    $main=Wait-WindowByTitle '摘页 · ClipLeaf'
    Start-Sleep -Milliseconds 250
    $checkFilter=[Windows.Automation.PropertyCondition]::new($ui::NameProperty,'选择摘录')
    foreach($index in 0,1){
        $main.FindAll($desc,$checkFilter)[$index].GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
        Start-Sleep -Milliseconds 150
    }
    Invoke-CardAction $main '批量改标签'
    $editor=Wait-WindowByTitle '摘页 · 设置标签'
    $editFilter=[Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[Windows.Automation.ControlType]::Edit)
    $editor.FindFirst($desc,$editFilter).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Batch')
    Invoke-CardAction $editor '保存标签'
    foreach($n in 1,2,3,4){
        $expected=if($n -gt 2){'Batch'}else{'Test'}
        if((Get-Content "$dir\data\test$n.json" -Raw -Encoding UTF8 | ConvertFrom-Json).Tag -ne $expected){throw "Wrong batch target $n"}
    }
    Write-Output 'PASS checkbox selection and batch edit'
    $search=$main.FindFirst($desc,$editFilter).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    Invoke-CardAction $main '全选'
    $search.SetValue('Group')
    Start-Sleep -Milliseconds 200
    Invoke-CardAction $main '批量移除'
    Invoke-CardAction (Wait-WindowByTitle '移除摘录') '取消'
    if((Get-ChildItem "$dir\data" -File -Filter '*.json').Count -ne 4){throw 'Batch cancel failed'}
    Invoke-CardAction $main '取消选择'
    Invoke-CardAction $main '全选'
    $search.SetValue('')
    Start-Sleep -Milliseconds 200
    Invoke-CardAction $main '批量移除'
    Invoke-CardAction (Wait-WindowByTitle '移除摘录') '确定'
    foreach($n in 3,4){
        if(!(Test-Path "$dir\data\removed\test$n.json")){throw "Missing removed card $n"}
    }
    if((Get-ChildItem "$dir\data" -File -Filter '*.json').Count -ne 2){throw 'Wrong batch removal'}
    Write-Output 'PASS filtered select all, cancel and batch removal'
    Invoke-CardAction $main '移除' 1
    $dialog=Wait-WindowByTitle '移除摘录'
    Invoke-CardAction $dialog '取消'
    if(!(Test-Path "$dir\data\test1.json")){throw 'Cancel changed records'}
    Write-Output 'PASS cancel removal'
    Invoke-CardAction $main '移除' 1
    $dialog=Wait-WindowByTitle '移除摘录'
    Invoke-CardAction $dialog '确定'
    if(!(Test-Path "$dir\data\removed\test1.json") -or !(Test-Path "$dir\data\test2.json") -or (Test-Path "$dir\data\test1.json")){throw 'Wrong removal'}
    Write-Output 'PASS targeted removal'
    Invoke-CardAction $main '改标签'
    $editor=Wait-WindowByTitle '摘页 · 设置标签'
    $inputBox=$editor.FindFirst($desc,[Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[Windows.Automation.ControlType]::Edit))
    $inputBox.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Updated')
    Invoke-CardAction $editor '保存标签'
    if ((Get-Content "$dir\data\test2.json" -Raw -Encoding UTF8 | ConvertFrom-Json).Tag -ne 'Updated'){throw 'Retag failed'}
    Write-Output 'PASS edit remaining card'
    Invoke-CardAction $main '移除'
    Invoke-CardAction (Wait-WindowByTitle '移除摘录') '确定'
    if((Get-ChildItem "$dir\data" -File -Filter '*.json').Count -ne 0){throw 'Final card not removed'}
    if(!$main.FindFirst($desc,[Windows.Automation.PropertyCondition]::new($ui::NameProperty,'选中一句值得留下的话'))){throw 'Empty state missing'}
    Write-Output 'PASS last card and empty state'
} finally {
    if(!$proc.HasExited){$proc.Kill();$proc.WaitForExit()}
    $resolved=(Resolve-Path $dir).Path
    $parent=(Split-Path -Parent (Resolve-Path $Executable).Path)
    if((Split-Path -Parent $resolved) -eq $parent -and (Split-Path -Leaf $resolved) -match '^ui-[a-f0-9]{32}$'){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
