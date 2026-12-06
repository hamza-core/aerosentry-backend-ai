#!/bin/bash
# The ASP.NET backend, port 5078. The first start also creates the database tables. Runs in this window; Ctrl+C stops it.
cd "$(dirname "$0")/backend/AeroSentry.Api" && exec dotnet run
