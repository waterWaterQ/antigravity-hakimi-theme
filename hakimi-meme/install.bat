@echo off
chcp 65001 >nul
setlocal
set "SRC=%~dp0"
set "DST=%USERPROFILE%\.gemini\config\plugins\hakimi-meme"
echo Installing hakimi-meme plugin to %DST% ...
if not exist "%DST%" mkdir "%DST%"
robocopy "%SRC%." "%DST%" /E /XD data __pycache__ .git /XF install.bat Thumbs.db .DS_Store >nul
set "RC=%errorlevel%"
if %RC% geq 8 (
  echo [ERROR] Plugin copy failed. Robocopy exit code: %RC%.
  pause
  exit /b %RC%
)
echo Done! Please enable hakimi-meme in Antigravity Customizations.
pause
exit /b 0
