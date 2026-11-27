# Google Tasks Windows Applet

A tiny, standalone Windows desktop side-window wrapper for Google Tasks built with C# WinForms and Microsoft Edge WebView2.

## Features
- **Exact Google Tasks sidebar UI** (`tasks.google.com/embed/`), including **Starred**, list counts, due times, and recurring tasks.
- **Isolated profile** (`%LocalAppData%\GoogleTasksApplet\WebView2`) — signing in never touches Chrome or Edge sessions.
- **Dark Windows title bar** (`#202124`) with Per-Monitor DPI awareness and remembered window bounds (`%LocalAppData%\GoogleTasksApplet\settings.ini`).
- **Smart link routing** — Google Tasks & Google Sign-In stay inside the applet; external task links open in your default browser.
- **System tray & shortcuts** — Always on Top (`Ctrl+Shift+T`), Dock Left/Right, Minimize to Tray on Close, Reload (`F5` / `Ctrl+R`), Sign Out / Reset Session.

## Build
Requires Windows 10/11 (uses built-in `.NET Framework 4.x` `csc.exe` and the Edge WebView2 Runtime — no .NET SDK install required):

```cmd
build.cmd
```

This downloads `Microsoft.Web.WebView2` from NuGet on first run and outputs `bin\GoogleTasksApplet.exe`.
