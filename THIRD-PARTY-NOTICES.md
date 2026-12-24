# Third-party notices

Husnexa runs the following programs. They are separate programs, started by Husnexa; their
code is not part of Husnexa's own source.

---

## FFmpeg

The Husnexa installer and `Husnexa.exe` contain unmodified `ffmpeg.exe` and
`ffprobe.exe` from FFmpeg (https://ffmpeg.org), run as separate programs.

- Build: the "win64-gpl" build from BtbN/FFmpeg-Builds
  (https://github.com/BtbN/FFmpeg-Builds) — version {FFMPEG_VERSION}
- License: GNU General Public License v3 (this build includes GPL components)
  — full text in `LICENSE.GPLv3.txt`, installed next to this file
- Source code: FFmpeg commit `{FFMPEG_COMMIT}`, https://github.com/FFmpeg/FFmpeg ;
  the build scripts and library versions are in the BtbN/FFmpeg-Builds repository.

The FFmpeg binaries are not stored in this repository; `scripts/get-tools.ps1`
downloads them at build time, and `scripts/build.ps1` writes the exact version and commit
into the copy of this file that is installed with the app.

Husnexa's own source code is under the MIT License. The FFmpeg programs inside the installer
stay under the GPL, so whoever passes the installer on has to follow the GPL for them.

---

## MediaInfo

The Husnexa installer and `Husnexa.exe` contain the MediaInfo command-line tool
(https://mediaarea.net/MediaInfo), version 24.11, run as a separate program.

Copyright (c) 2002-2024 MediaArea.net SARL. All rights reserved.
Released under the BSD 2-Clause License:

> Redistribution and use in source and binary forms, with or without
> modification, are permitted provided that the following conditions are met:
>
> 1. Redistributions of source code must retain the above copyright notice,
>    this list of conditions and the following disclaimer.
> 2. Redistributions in binary form must reproduce the above copyright notice,
>    this list of conditions and the following disclaimer in the documentation
>    and/or other materials provided with the distribution.
>
> THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
> AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
> IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
> DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
> FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
> DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
> SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
> CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
> OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
> OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
