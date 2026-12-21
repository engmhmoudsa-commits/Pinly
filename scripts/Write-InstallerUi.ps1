# Full-UI shell launches use these dialogs. Silent deployment stays in InstallExecuteSequence.
Add-Row TextStyle 'TextStyle,FaceName,Size,StyleBits' @('Body','Segoe UI',9,0)
Add-Row TextStyle 'TextStyle,FaceName,Size,StyleBits' @('Heading','Segoe UI',13,1)

function Add-SetupText($dialog, $name, $text, [int]$y, [int]$height) {
    Add-Row Control 'Dialog_,Control,Type,X,Y,Width,Height,Attributes,Text' @(
        $dialog,$name,'Text',16,$y,251,$height,3,$text)
}

function Add-SetupButton($dialog, $name, $text, [int]$x, $next, $result) {
    Add-Row Control 'Dialog_,Control,Type,X,Y,Width,Height,Attributes,Text,Control_Next' @(
        $dialog,$name,'PushButton',$x,95,65,17,3,$text,$next)
    Add-Row ControlEvent 'Dialog_,Control_,Event,Argument,Condition,Ordering' @(
        $dialog,$name,'EndDialog',$result,'1',2)
}

function Add-SetupDialog($name, $heading, $description, $button, $label, [switch]$Confirm) {
    $cancel = if ($Confirm) { 'Cancel' } else { $button }
    Add-Row Dialog 'Dialog,HCentering,VCentering,Width,Height,Attributes,Title,Control_First,Control_Default,Control_Cancel' @(
        $name,50,50,285,125,3,'Pinly Setup',$button,$button,$cancel)
    Add-SetupText $name 'Heading' ('{\Heading}' + $heading) 14 19
    $detailsHeight = if ($name -eq 'PinlyFinish') { 22 } else { 45 }
    Add-SetupText $name 'Details' $description 39 $detailsHeight
    if ($Confirm) {
        Add-SetupButton $name $button $label 134 'Cancel' 'Return'
        Add-SetupButton $name 'Cancel' 'Cancel' 205 $button 'Exit'
    } else {
        $next = if ($name -eq 'PinlyFinish') { 'Launch' } else { $button }
        Add-SetupButton $name $button $label 205 $next 'Return'
    }
}

Add-SetupDialog 'PinlyWelcome' 'Install or update Pinly' 'Set up [ProductName] for this Windows account. If Pinly is already installed, your settings and sign-in startup are kept.' 'Install' 'Install' -Confirm
Add-SetupDialog 'PinlyFinish' 'Setup complete' 'Windows Installer completed the requested Pinly operation.' 'Finish' 'Finish'
Add-Row CheckBox 'Property,Value' @('PINLYLAUNCH','1')
Add-Row Control 'Dialog_,Control,Type,X,Y,Width,Height,Attributes,Property,Text,Control_Next' @(
    'PinlyFinish','Launch','CheckBox',16,65,190,14,3,'PINLYLAUNCH','Launch Pinly','Finish')
Add-Row ControlCondition 'Dialog_,Control_,Action,Condition' @('PinlyFinish','Launch','Hide','PINLYREMOVAL')
Add-Row ControlEvent 'Dialog_,Control_,Event,Argument,Condition,Ordering' @(
    'PinlyFinish','Finish','MsiLaunchApp','[#PinlyExe] --setup-launch','PINLYLAUNCH = "1" AND NOT PINLYREMOVAL',1)
Add-SetupDialog 'PinlyError' 'Setup could not complete' 'Windows Installer stopped the requested Pinly operation. See the Windows Installer log or Event Viewer for details.' 'Close' 'Close'

Add-Row Dialog 'Dialog,HCentering,VCentering,Width,Height,Attributes,Title' @('PinlyProgress',50,50,285,125,1,'Pinly Setup')
Add-SetupText 'PinlyProgress' 'Heading' '{\Heading}Working on Pinly' 14 19
Add-SetupText 'PinlyProgress' 'Details' 'Please wait while Windows Installer completes the requested operation.' 39 24
Add-Row Control 'Dialog_,Control,Type,X,Y,Width,Height,Attributes' @('PinlyProgress','Progress','ProgressBar',16,72,251,10,3)
Add-Row EventMapping 'Dialog_,Control_,Event,Attribute' @('PinlyProgress','Progress','SetProgress','Progress')

# Run prerequisites on both sides of ExecuteAction. Transfer the searched build as
# a secure public property when full UI hands off to the installer service.
$uiPrerequisites = [ordered]@{
    FindRelatedProducts=25; AppSearch=50; LaunchConditions=100
    CostInitialize=800; FileCost=900; CostFinalize=1000
}
foreach ($action in $uiPrerequisites.Keys) {
    Add-Row InstallUISequence 'Action,Sequence' @($action,$uiPrerequisites[$action])
}
# Capture the top-level intent before RemoveExistingProducts can propagate REMOVE=ALL.
Add-Row CustomAction 'Action,Type,Source,Target' @('SetPinlyRemoval',51,'PINLYREMOVAL','1')
Add-Row InstallUISequence 'Action,Condition,Sequence' @('SetPinlyRemoval','REMOVE="ALL"',1220)
Add-Row InstallUISequence 'Action,Condition,Sequence' @('PinlyWelcome','NOT REMOVE',1230)
Add-Row InstallUISequence 'Action,Sequence' @('PinlyProgress',1280)
Add-Row InstallUISequence 'Action,Sequence' @('ExecuteAction',1300)
Add-Row InstallUISequence 'Action,Sequence' @('PinlyFinish',-1)
Add-Row InstallUISequence 'Action,Sequence' @('PinlyError',-3)
