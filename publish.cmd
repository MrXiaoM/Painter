@echo off
setlocal
set "root=%~dp0"

dotnet publish "%root%src\Painter.CLI\Painter.CLI.csproj" -c Release --self-contained false -p:UseAppHost=false -p:PublishSingleFile=false -o "%root%out"
if errorlevel 1 exit /b 1

for %%P in (Painter.CLI Painter.WPF) do (
    dotnet publish "%root%src\%%P\%%P.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%root%out"
    if errorlevel 1 exit /b 1
)
exit /b 0
