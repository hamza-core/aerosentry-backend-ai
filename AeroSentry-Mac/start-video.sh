#!/bin/bash
# The video server (MediaMTX). Start the backend FIRST: it writes the server's camera list (video-server/mediamtx.yml).
cd "$(dirname "$0")/video-server" || exit 1
if ! grep -q "^rtspAddress: 127.0.0.1" mediamtx.yml 2>/dev/null; then echo "Start the backend first: mediamtx.yml is not ready yet."; exit 1; fi
exec ./mediamtx mediamtx.yml
