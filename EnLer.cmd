@echo off
title EnLer
node "%~dp0start.mjs" --open %*
if errorlevel 1 (
  pause
  exit /b 1
)
