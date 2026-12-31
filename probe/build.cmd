@echo off
setlocal
if not defined PARTYNITE_VSDEVCMD (
    echo Visual Studio developer command path not configured.
    exit /b 1
)
call "%PARTYNITE_VSDEVCMD%" -arch=x64 -host_arch=x64
if errorlevel 1 exit /b 1
pushd "%~dp0"
if not exist "bin\Release\x64" mkdir "bin\Release\x64"
cl.exe /nologo /std:c++17 /EHsc /W4 /MT /O2 /DUNICODE /D_UNICODE InputProbe.cpp /Fo:"bin\Release\x64\InputProbe.obj" /Fe:"bin\Release\x64\PartyNite.InputProbe.exe" /link dinput8.lib dxguid.lib xinput.lib ole32.lib
set "BUILD_RESULT=%ERRORLEVEL%"
popd
exit /b %BUILD_RESULT%
