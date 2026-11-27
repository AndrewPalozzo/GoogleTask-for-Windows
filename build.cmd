@echo off
setlocal
set ROOT=%~dp0
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set BIN=%ROOT%bin
set DEPS=%ROOT%deps
set WV2_VER=1.0.4370.26

if not exist "%BIN%" mkdir "%BIN%"

if not exist "%BIN%\WebView2Loader.dll" (
    echo Fetching Microsoft.Web.WebView2 %WV2_VER% from NuGet...
    if not exist "%DEPS%" mkdir "%DEPS%"
    powershell -NoProfile -Command ^
      "$zip='%DEPS%\webview2.zip'; " ^
      "Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/%WV2_VER%/microsoft.web.webview2.%WV2_VER%.nupkg' -OutFile $zip; " ^
      "Expand-Archive -Path $zip -DestinationPath '%DEPS%\pkg' -Force"
    if errorlevel 1 exit /b 1
    copy /Y "%DEPS%\pkg\lib\net462\Microsoft.Web.WebView2.Core.dll" "%BIN%\" >nul
    copy /Y "%DEPS%\pkg\lib\net462\Microsoft.Web.WebView2.WinForms.dll" "%BIN%\" >nul
    copy /Y "%DEPS%\pkg\runtimes\win-x64\native\WebView2Loader.dll" "%BIN%\" >nul
)

"%CSC%" -nologo -target:winexe -platform:x64 -optimize+ ^
  -win32icon:"%ROOT%tasks.ico" ^
  -win32manifest:"%ROOT%app.manifest" ^
  -out:"%BIN%\GoogleTasksApplet.exe" ^
  -reference:"%BIN%\Microsoft.Web.WebView2.Core.dll" ^
  -reference:"%BIN%\Microsoft.Web.WebView2.WinForms.dll" ^
  -reference:System.dll ^
  -reference:System.Drawing.dll ^
  -reference:System.Windows.Forms.dll ^
  "%ROOT%Program.cs"

if errorlevel 1 exit /b 1
echo Build succeeded: %BIN%\GoogleTasksApplet.exe
