@echo off
setlocal
rem 세션 서버 → 로비 서버 순서로 띄운다.
rem DB가 없어도 돌아간다 (로그인 검증·전적만 빠지고, 상점·보관함은 사용자 폴더 AppData\Local\Retry\Economy 에 저장).
set "BIN=%~dp0"
if not exist "%BIN%Retry_Server.exe" set "BIN=%~dp0x64\Release\"
if not exist "%BIN%Retry_Server.exe" (
  echo 실행 파일이 없음. 서버_빌드.bat 먼저 실행
  pause
  exit /b 1
)
start "Session_Manager" /d "%BIN%" "%BIN%Session_Manager.exe"
timeout /t 1 /nobreak >nul
start "Retry_Server" /d "%BIN%" "%BIN%Retry_Server.exe"
