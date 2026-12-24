@echo off
chcp 65001 >nul
title TaskDock Kurulum ve Baslatma
cd /d "%~dp0"

echo TaskDock derleniyor...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if %errorlevel% neq 0 (
    echo.
    echo Derleme sirasinda bir hata olustu.
    pause
    exit /b 1
)

echo TaskDock baslatiliyor...
start "" "%~dp0TaskDock.exe"
exit /b 0
