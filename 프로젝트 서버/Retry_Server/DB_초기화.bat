@echo off
setlocal
rem RetryDB 초기화: DB를 통째로 지우고 처음부터 다시 만든다 (계정·전적·보관함 전부 삭제).
rem 로비·세션 서버는 끄고 실행할 것.
set "BIN=%~dp0"
if not exist "%BIN%Retry_Server.exe" set "BIN=%~dp0x64\Release\"
if not exist "%BIN%Retry_Server.exe" (
  echo 서버 실행 파일이 없음. 서버_빌드.bat 먼저 실행
  pause
  exit /b 1
)
echo RetryDB의 계정·전적·보관함이 전부 지워집니다. 서버는 꺼 두세요.
choice /c YN /m "계속할까요"
if errorlevel 2 exit /b 0
"%BIN%Retry_Server.exe" --db-reset
if errorlevel 1 (
  echo 실패: SQL Server가 켜져 있는지, db.ini 의 server 이름이 맞는지 확인
  pause
  exit /b 1
)
echo 완료: 빈 RetryDB 준비됨
pause
