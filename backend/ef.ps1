# Runs `dotnet ef` in a Linux container, because Windows Smart App Control blocks the project's
# unsigned DLL that `dotnet ef` has to load on the host.
#
# Examples (from the repo root):
#   ./backend/ef.ps1 migrations add AddSomething --output-dir Data/Migrations
#   ./backend/ef.ps1 migrations list --no-connect
#
# It works on a copy of the backend (so Windows and Linux build files don't mix), then copies the
# Data/Migrations folder back. Migrations are applied by the API itself when it starts in Docker
# (Database:MigrateOnStartup in compose.yaml).
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $EfArguments)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$ef = ($EfArguments -join ' ')

$script = @"
set -e
mkdir /work && cp /repo/dotnet-tools.json /work/ && cp -r /repo/backend /work/
rm -rf /work/backend/*/bin /work/backend/*/obj
cd /work && dotnet tool restore > /dev/null
cd backend && dotnet restore TourGuide.Api > /dev/null
dotnet ef $ef --project TourGuide.Api
cp -r TourGuide.Api/Data/Migrations/. /repo/backend/TourGuide.Api/Data/Migrations/
"@

# git may check this file out with Windows line endings; sh would read "set -e\r".
$script = $script -replace "`r", ''

# The connection string is only needed to build the DbContext; `migrations add` doesn't connect.
docker run --rm -v "${repo}:/repo" -v tourguide-nuget:/root/.nuget/packages `
    -e ConnectionStrings__TourGuide=server=unused `
    mcr.microsoft.com/dotnet/sdk:10.0 sh -c $script
