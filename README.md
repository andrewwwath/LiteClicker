# LiteClicker

A lightweight, dark-themed autoclicker for Windows. One small `.exe`, with no installer and no dependencies.

![LiteClicker](LiteClicker-screenshot.png)

## Features

- **Interval:** hours / minutes / seconds / milliseconds, up to about 1000 clicks per second, with precise timing.
- **Random offset:** varies each delay by ±ms so clicks look more human.
- **Actions:** left, right or middle click, Mouse 4 / Mouse 5, or any keyboard key.
- **Single or double click**, with an adjustable hold time.
- **Repeat:** until stopped, or a set number of times.
- **Position:** current cursor or a fixed spot (with a 3 second "Pick" countdown).
- **Global hotkey:** any key or a mouse side button, in toggle or hold-to-click mode. It works while fullscreen games are focused.
- **Always on top**, and settings are saved automatically to `LiteClicker.ini` next to the exe.

## Game compatibility

Clicks are sent with the Windows `SendInput` API, the same path as real hardware input, so they reach DirectX, OpenGL and Vulkan games, both fullscreen and windowed. Keyboard presses are sent as hardware scancodes, the way games that use DirectInput or raw input read keys.

- If a game runs **as administrator**, run LiteClicker as administrator too.
- If a game misses clicks, raise **Hold** to 30–50 ms.
- Online games with anti-cheat may block or ban auto-clickers. Use it responsibly.

## Download

Grab `LiteClicker.exe` from the [Releases](../../releases) page.

## Build from source

LiteClicker uses only the C# compiler that ships with Windows (.NET Framework 4.x):

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /codepage:65001 /target:winexe /optimize+ /win32icon:LiteClicker.ico "/resource:LiteClicker-icon.png,logo.png" /out:LiteClicker.exe LiteClicker.cs
```
