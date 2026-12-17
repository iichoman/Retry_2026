@echo off
setlocal
rem RetryDB 준비: 없으면 만들고, 빠진 표·프로시저를 채운다 (데이터는 그대로).
rem 서버를 켜기만 해도 같은 일을 자동으로 한다. SQL Server 이름은 실행 파일 옆 db.ini 의 [db] server=
set "BIN=%~dp0"
if not exist "%BIN%Retry_Server.exe" set "BIN=%~dp0x64\Release\"
if not exist "%BIN%Retry_Server.exe" (
  echo 서버 실행 파일이 없음. 서버_빌드.bat 먼저 실행
  pause
  exit /b 1
)
"%BIN%Retry_Server.exe" --db-init
if errorlevel 1 (
  echo 실패: SQL Server가 켜져 있는지, db.ini 의 server 이름이 맞는지 확인
  pause
  exit /b 1
)
echo 완료
pause
