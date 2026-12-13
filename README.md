# Control Pad

Open-source Windows Precision Touchpad utility that turns the left and right edges of your laptop touchpad into smooth **Brightness** and **Volume** sliders, plus a **Top-Right Corner Hold** (`240ms`) shortcut for Windows Clipboard History (`Win + V`).

## Features

- **Edge Brightness & Volume Sliders:** Slide one finger vertically along the left edge for display brightness (via WMI) and the right edge for system audio volume (via Windows Core Audio COM).
- **Diagonal-Safe Corridor Detection:** Requires strict vertical motion (`dy >= 2.2 × dx`) within the outer edge corridor so diagonal corner-to-center pointer sweeps never trigger sliders.
- **On-Demand Cursor Freeze:** Attaches `WH_MOUSE_LL` only while an edge slide is locked and detaches immediately on lift.
- **Native Clipboard History Trigger:** Rest one finger in the top-right (or top-left) corner for `240ms` to open Windows Clipboard History (`Win + V`) without sending a click.
- **Zero-Taskbar Tray UI:** Apple-inspired dark settings & calibration window (`ShowInTaskbar = false`) plus a custom dark system-tray popover on right-click.
- **Low Resource Footprint:** `0%` idle CPU (no background polling timers) and ~`9.8 MB` working set in tray mode.

## Project Structure

- `app/` — `.NET 10` (`net10.0-windows`) WinForms tray application (`TouchpadEdgeControl.csproj`).
- `website/` — React + Vite landing page with an interactive touchpad workbench and settings preview.

## Build & Run

### Windows App

Requirements: Windows 10/11 laptop with a Precision Touchpad and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
cd app
dotnet publish TouchpadEdgeControl.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish
.\publish\TouchpadEdgeControl.exe --show
```

### Website (React + Vite)

```powershell
cd website
npm install
npm run dev
```

## License

[MIT](LICENSE)
