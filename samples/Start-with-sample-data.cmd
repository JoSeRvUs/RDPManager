@echo off
rem Starts RDPManager with the sample preset (about 1100 connections in 250 folders) in a separate data folder.
rem Your real library in "%AppData%\RDPManager\v2" is not touched. Delete "sample-data-working" to start over.
set "RDPMANAGER_DATA_DIR=%~dp0sample-data-working"
if not exist "%RDPMANAGER_DATA_DIR%\library.json" xcopy /e /i /y /q "%~dp0sample-data" "%RDPMANAGER_DATA_DIR%" >nul
start "" "%~dp0RDPManager.exe"
