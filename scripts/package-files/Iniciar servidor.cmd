@echo off
cd /d "%~dp0Server"
echo Abra http://127.0.0.1:5058 no navegador. Feche esta janela para parar o servidor.
PawnObserverServer.exe
pause
