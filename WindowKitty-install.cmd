@echo off
title WindowKitty
if exist "%~dp0src\Core.ps1" goto install
chcp 65001 >nul
echo Please extract the whole ZIP file first, then open WindowKitty-install in the new folder.
echo 请先解压整个 ZIP 文件，再打开解压后文件夹里的 WindowKitty-install。
echo 請先解壓縮整個 ZIP 檔案，再開啟資料夾中的 WindowKitty-install。
echo 先に ZIP ファイル全体を展開してから、フォルダー内の WindowKitty-install を開いてください。
pause
exit /b 1

:install
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\WindowKitty.ps1" -Install
pause
