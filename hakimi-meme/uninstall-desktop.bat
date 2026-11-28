@echo off
chcp 65001 >nul
setlocal
set "PYTHON_MANAGER_AUTOMATIC_INSTALL=false"
set "PYLAUNCHER_ALLOW_INSTALL="
set "PYLAUNCHER_ALWAYS_INSTALL="
python -c "import sys; sys.exit(sys.version_info < (3, 10))" >nul 2>&1
if not errorlevel 1 (
  set "PY=python"
) else (
  py -3 -c "import sys; sys.exit(sys.version_info < (3, 10))" >nul 2>&1
  if not errorlevel 1 (
    set "PY=py -3"
  ) else (
    echo [ERROR] Python 3.10+ not found. Please install Python 3.10+ from Microsoft Store or python.org.
    pause
    exit /b 1
  )
)
if "%~1"=="" (
  %PY% -u "%~dp0scripts\desktop_css.py" uninstall
) else (
  %PY% -u "%~dp0scripts\desktop_css.py" uninstall "%~1"
)
set "RC=%errorlevel%"
echo.
pause
exit /b %RC%
