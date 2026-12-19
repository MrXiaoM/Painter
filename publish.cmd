@echo off
setlocal
set "root=%~dp0"
set "modules=Painter Facial"

if not "%~2"=="" goto usage
set "targets="
if "%~1"=="" set "targets=%modules%"
for %%M in (%modules%) do if /i "%~1"=="%%M" set "targets=%%M"
if not defined targets goto usage

for %%M in (%targets%) do (
    call :publish %%M
    if errorlevel 1 exit /b 1
)
exit /b 0

:usage
echo Usage: publish.cmd [module] 1>&2
echo Modules: %modules% 1>&2
exit /b 2

:publish
set "dest=%root%out\%~1"
if "%~1"=="Facial" set "dest=%root%out\facial"
dotnet publish "%root%src\%~1.CLI\%~1.CLI.csproj" -c Release --self-contained false -p:UseAppHost=false -p:PublishSingleFile=false -o "%dest%"
if errorlevel 1 exit /b 1

for %%P in (%~1.CLI %~1.WPF) do (
    dotnet publish "%root%src\%%P\%%P.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%dest%"
    if errorlevel 1 exit /b 1
)
exit /b 0
