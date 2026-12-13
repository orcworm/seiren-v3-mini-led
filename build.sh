#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe \
  /nologo /target:winexe /optimize+ /platform:anycpu \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll \
  /out:SeirenV3MiniLedSetup.exe \
  SeirenV3MiniLed.cs </dev/null
ls -lh SeirenV3MiniLedSetup.exe
