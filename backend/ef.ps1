# Runs `dotnet ef` in a Linux container, because Windows Smart App Control blocks the project's
# unsigned DLL that `dotnet ef` has to load on the host.
#
# Examples (from the repo root):
#   ./backend/ef.ps1 migrations add AddSomething --output-dir Data/Migrations
#   ./backend/ef.ps1 migrations remove
#   ./backend/ef.ps1 migrations list --no-connect
#
# It works on a copy of the backend (so Windows and Linux build files don't mix), then makes the repo's
# Data/Migrations folder match the copy (files EF removed are removed too). Migrations are applied by the
# API itself when it starts in Docker (Database:MigrateOnStartup in compose.yaml).
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $EfArguments)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

# Single-quoted: PowerShell doesn't touch it. The ef arguments arrive as "$@", one argv item each,
# so spaces and shell characters in them stay as they are.
$script = @'
set -e
mkdir /work && cp /repo/dotnet-tools.json /work/ && cp -r /repo/backend /work/
rm -rf /work/backend/*/bin /work/backend/*/obj
cd /work && dotnet tool restore > /dev/null
cd backend && dotnet restore TourGuide.Api > /dev/null
dotnet ef "$@" --project TourGuide.Api
rm -rf /repo/backend/TourGuide.Api/Data/Migrations
cp -r TourGuide.Api/Data/Migrations /repo/backend/TourGuide.Api/Data/Migrations
'@
# git may check this file out with Windows line endings; sh would read "set -e\r".
$script = $script -replace "`r", ''

# When the backend is running (`docker compose up`), join its network and use the real database:
# `migrations remove` and `migrations list` check which migrations are applied. Otherwise a dummy
# connection string is enough to build the DbContext (`migrations add` doesn't connect).
$network = @()
$connection = 'server=unused'
if (docker network ls --format '{{.Name}}' | Select-String -SimpleMatch -Quiet 'tour-guide-app_default') {
    $password = (Get-Content (Join-Path $repo '.env') | Where-Object { $_ -match '^MYSQL_PASSWORD=' }) -replace '^MYSQL_PASSWORD=', ''
    $network = @('--network', 'tour-guide-app_default')
    $connection = "server=mysql;port=3306;database=tourguide;user=tourguide;password=$password;Connect Timeout=5"
}

docker run --rm @network -v "${repo}:/repo" -v tourguide-nuget:/root/.nuget/packages `
    -e "ConnectionStrings__TourGuide=$connection" `
    mcr.microsoft.com/dotnet/sdk:10.0 sh -c $script ef-in-docker @EfArguments
