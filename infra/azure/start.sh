#!/usr/bin/env sh
set -eu

cd /home/site/wwwroot
dotnet SignalDesk.Api.dll --initialize-database
exec dotnet SignalDesk.Api.dll
