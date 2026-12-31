@echo off
chcp 65001 >nul
setlocal
set "SETUP=%~dp0ChineseChess-win-Setup.exe"
set "DEFAULT_DIR=D:\documents\ChineseChess"
if not exist "%SETUP%" (
    echo 未在当前目录找到 ChineseChess-win-Setup.exe，请将本脚本与安装包放在同一文件夹后再运行。
    pause
    exit /b 1
)
echo ============================================
echo   中国象棋 - 自定义安装目录向导
echo ============================================
echo.
echo 默认安装目录：%DEFAULT_DIR%
set /p "TARGET_DIR=直接按回车使用默认目录，或输入新路径后回车： "
if "%TARGET_DIR%"=="" set "TARGET_DIR=%DEFAULT_DIR%"
echo.
echo 正在安装到：%TARGET_DIR%
"%SETUP%" --installto "%TARGET_DIR%"
if errorlevel 1 (
    echo 安装未能完成，请检查目录权限或稍后重试。
    pause
    exit /b 1
)
echo 安装命令已执行完成。
endlocal
