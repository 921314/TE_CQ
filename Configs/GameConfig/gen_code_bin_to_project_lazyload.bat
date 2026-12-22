@echo off
setlocal
set "WORKSPACE=%~dp0..\.."
set "LUBAN_DLL=%WORKSPACE%\Tools\Luban\Luban.dll"
if not "%~1"=="" set "LUBAN_DLL=%~f1"
if not exist "%LUBAN_DLL%" (
    echo Luban.dll missing. Pass the path to Luban.dll as the first argument.
    exit /b 1
)
cd /d "%~dp0" || exit /b 1
set CONF_ROOT=.
set "DATA_OUTPATH=%WORKSPACE%/UnityProject/Assets/AssetRaw/Configs/bytes/"
set "CODE_OUTPATH=%WORKSPACE%/UnityProject/Assets/GameScripts/HotFix/GameProto/GameConfig/"

dotnet "%LUBAN_DLL%" ^
    -t client ^
    -c cs-bin ^
    -d bin ^
    --validationFailAsError ^
    --conf %CONF_ROOT%\luban.conf ^
    --customTemplateDir %CONF_ROOT%\CustomTemplate\CustomTemplate_Client_LazyLoad ^
    -x code.lineEnding=crlf ^
    -x "outputCodeDir=%CODE_OUTPATH%" ^
    -x "outputDataDir=%DATA_OUTPATH%"
if errorlevel 1 exit /b 1
copy /y "%CONF_ROOT%\CustomTemplate\ConfigSystem.cs" "%WORKSPACE%\UnityProject\Assets\GameScripts\HotFix\GameProto\ConfigSystem.cs" || exit /b 1
copy /y "%CONF_ROOT%\CustomTemplate\ExternalTypeUtil.cs" "%WORKSPACE%\UnityProject\Assets\GameScripts\HotFix\GameProto\ExternalTypeUtil.cs" || exit /b 1
if not defined AI_MODE pause
exit /b 0

