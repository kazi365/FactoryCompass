@echo off
chcp 65001 >nul
title FactoryCompass
cd /d "%~dp0..\.."
python -u test\flow\flow.py %*
if errorlevel 1 pause
