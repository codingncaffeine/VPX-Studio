# Third-party notices

VPX Studio includes or is built from the following works, each under its own license. A release also carries the
license and notice files that these libraries ship themselves, in its `licenses` folder.

## .NET

The .NET runtime that a release carries is licensed under the MIT license by the .NET Foundation and contributors.
Its license and its own third-party notices are `licenses/dotnet-LICENSE.txt` and
`licenses/dotnet-THIRD-PARTY-NOTICES.txt`. https://github.com/dotnet/runtime

## Avalonia

The windows and controls are drawn with Avalonia (MIT). https://github.com/AvaloniaUI/Avalonia

Copyright 2013-2026 © The AvaloniaUI Project

On Windows, Avalonia draws through ANGLE (BSD 3-Clause, The ANGLE Project Authors); its license is
`licenses/ANGLE-LICENSE.txt` in the Windows release.

## Inter

The interface font is Inter, through the `Avalonia.Fonts.Inter` package, under the SIL Open Font License 1.1.
https://rsms.me/inter

## SkiaSharp and HarfBuzzSharp

Text is shaped with HarfBuzzSharp and drawn with SkiaSharp (both MIT). They contain Skia and HarfBuzz, whose notices
are `licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt` and `licenses/HarfBuzzSharp-THIRD-PARTY-NOTICES.txt`.
https://github.com/mono/SkiaSharp

## .NET Community Toolkit

The view models use the MVVM Toolkit (MIT). Its license is `licenses/CommunityToolkit-LICENSE.md`.
https://github.com/CommunityToolkit/dotnet

Copyright © .NET Foundation and Contributors

## SharpCompress

Downloads that come as RAR or 7z archives are opened with SharpCompress (MIT).
https://github.com/adamhathcock/sharpcompress

Copyright (c) 2014 Adam Hathcock

## MicroCom

Avalonia talks to the operating system through MicroCom.Runtime (MIT). https://github.com/kekekeks/MicroCom

Copyright 2021 © Nikita Tsukanov

## Tmds.DBus

On Linux, Avalonia talks to the desktop through Tmds.DBus.Protocol (MIT). https://github.com/tmds/Tmds.DBus

Copyright (c) Tom Deseyn

## The MIT license

The works above that are marked MIT are used under these terms:

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

## Visual Pinball and PinMAME plugin headers

The small plugin for Visual Pinball in `plugin/` is compiled with two header files from other projects, which are in the
source repository. `plugins/MsgPlugin.h` comes from Visual Pinball (GPL-3.0-or-later, the Visual Pinball authors),
https://github.com/vpinball/vpinball. `PinMAMEPlugin.h` comes from PinMAME (BSD 3-Clause, the PinMAME authors),
https://github.com/vpinball/pinmame, under these terms:

```
Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following
   disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
   disclaimer in the documentation and/or other materials provided with the distribution.
3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote
   products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## The table list

The table list and the pictures shown while browsing come from the Virtual Pinball Spreadsheet, fetched when the app
runs. Nothing from it is carried in a release. https://virtualpinballspreadsheet.github.io

## Pictures and videos for the wheel view

The wheel, playfield and backglass pictures come from the VPX Media Database and from ScreenScraper, and the videos come
from the VPX Media Database. The videos are played with the video libraries of the user's own Visual Pinball. The app
downloads them for the user's tables when it runs. None of them is carried in a release. https://github.com/superhac/vpinmediadb and
https://www.screenscraper.fr

## Facts about real machines

What a table's page says about a real machine comes from the Open Pinball Database, fetched when the app runs. Nothing
from it is carried in a release. https://opdb.org

## Corrected table scripts

The list of corrected scripts comes from the vpx-standalone-scripts project. A script is only downloaded when the user
asks for it, and none of them is carried in a release. https://github.com/jsm174/vpx-standalone-scripts

## Manuals

Manuals of real machines come from ScreenScraper and are only downloaded when the user asks for them. None of them is
carried in a release. https://www.screenscraper.fr
