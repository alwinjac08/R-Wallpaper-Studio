# R – Wallpaper Studio · WinUI 3 app

Open **App/WallpaperStudio.exe**, or the workspace shortcut **Open WinUI 3 Prototype**. Keep the App folder together. Microsoft Edge WebView2 Runtime is required for the map.

## Working interactions

- Browse selects images or supported videos when carousel is disabled and updates the preview, path and file information. Videos play muted and loop on the desktop; previews and the Windows lock screen use a generated still frame. With carousel enabled, new selections and carousel entries are still images only. Existing video choices are displayed as stills until carousel is disabled.
- Match Default Wallpaper mirrors the default image into the lock-screen card. Unchecking restores the independent image.
- Wallpaper Carousel expands below the existing cards in the same scrollable page. Each clicked row selects its own image. Add Image, Select Folder, Remove and Set Active edit the wallpaper settings; Apply saves them.
- Saved Locations contains a draggable, zoomable OpenStreetMap map. Windows location access supplies the blue current-location pin. Click a place to drop a candidate pin, then click + to save it as a red pin. Click a saved red pin to switch + to Remove. Removal is saved immediately, including deletion of the last place. Duplicate locations are prevented.
- Saved places persist in `%LOCALAPPDATA%\RWallpaperStudio\saved-locations.json`. Map tiles require internet access. When location access is unavailable, saved places and manual map selection remain usable.

Apply validates image files, saves settings, starts the bundled WallpaperService.exe, and configures sign-in startup. Rotation offers 1, 5, 10, 15, and 30 minutes in a dropdown styled to match the app. The current value is checked and highlighted. The independent lock-screen choice is retained while Match Default is enabled. Windows lock-screen and video playback failures are shown in the settings footer and recorded in wallpaper-status.json.

Settings persist in `%LOCALAPPDATA%\RWallpaperStudio\config.json` with the previous configuration backed up as config.json.bak. First launch reads the current Windows desktop wallpaper without applying changes; existing saved settings are preserved. Release packages never include personal configuration. A legacy home coordinate is migrated only when there is no saved-locations file. An empty saved-locations list stays empty.

The background service uses every saved location and a 150-metre radius (including the boundary). A windowless location worker uses the same Windows Geolocator API as the map and refreshes approximately every 10 seconds. The service detects new fixes and saved-location/settings edits within one second; fixes older than 45 seconds or from an old worker are rejected. It continues operating after the settings window closes. It falls back to the default wallpaper outside all places or when location is unavailable. Carousel time is not reset by routine checks. Locking preserves location selection and location checks; carousel rotation and desktop video pause while locked or suspended. Match Home Screen uses the current location/carousel image for the lock screen inside saved areas. Outside saved areas, Match Default Wallpaper uses the default image; otherwise the independent lock image is retained. Without Match Home Screen, Match Default uses the default everywhere, or both off use the independent lock image. Ctrl+Alt+P overrides a matched location wallpaper with the default. The worker updates the lock image whenever the chosen source changes, independently of the settings window. Closing the window leaves the service running; use its tray menu to exit. The tray menu opens the WinUI app.

Apply replaces only the bundled service or the known legacy Documents/WallpaperTask service. Its per-user startup entry is updated, and the old WallpaperService scheduled task is updated without password prompts when permitted. Any task-update failure is reported instead of silently ignored.

## Design

The native WinUI layout preserves the Figma 1014 × 1110 artboard, Inter font, spacing and rounded shapes; clean installations use neutral placeholders until media is selected. A uniform Viewbox fits the display. Header and footer remain fixed while cards scroll. Saved Locations uses the updated Figma 980 × 271 card and 946 × 192 map region.

## Build and checks

Requires the .NET 10 SDK on Windows.

```powershell
dotnet restore .\WallpaperStudio.csproj --configfile .\NuGet.Config
dotnet publish .\WallpaperStudio.csproj -c Release --no-restore -o .\App
```

`--verify` runs interaction checks with isolated sample locations and no real location request or network map tiles, writes `Previews/Interaction-checks.txt`, captures previews and exits. `--capture` uses the same isolated verification flow. WebView2 has its own `Map-check.png` capture because native RenderTargetBitmap does not capture browser composition.

Source: MainWindow.cs (layout, browsing, carousel), MainWindow.Locations.cs (map and Windows location), StudioState.cs (state and saved places), MainWindow.Verification.cs (checks). Assets/Map contains the local map page and licensed Leaflet 1.9.4 library.

Current-location map behavior: an unsaved current location automatically offers Add. Saving it uses the saved red pin, removes the blue overlay, and hides Add. Clicking that red pin offers Remove; removal restores the blue pin and Add. Live position updates preserve a manually selected place. Matching uses the same one-metre tolerance as duplicate prevention.

The Location Based Wallpaper Browse button is disabled while Wallpaper Carousel is enabled; use Add Image or Select Folder in the carousel. Disabling carousel restores Browse.

## Tray controls and keyboard shortcut

Press **Ctrl+Alt+P** anywhere to hide location-based wallpaper and show the normal/default wallpaper. Press it again to restore automatic location behavior. This override is saved across restarts; normal mode pauses carousel rotation and location requests; the shared windowless worker remains to manage desktop and lock-screen output. If another app owns the shortcut, a notification explains that the tray menu is still available.

Left-click the tray icon to open or focus Settings. Right-click it for Hide/Show location-based wallpaper, Turn off/on carousel, Previous carousel wallpaper, Next carousel wallpaper, location refresh, and Exit Wallpaper Service. Previous/next wrap through the configured image list and are available only while carousel is enabled at a saved location and normal-wallpaper mode is off. Automatic rotation retains its random selection behavior.

Apply saves settings and keeps the settings window open. The confirmation uses the app palette, Inter type, and 14-pixel rounded corners; Done dismisses only the dialog. Check Don't show again to persist suppression in ui-preferences.json. Successful applies then show a brief footer status instead; warnings and errors remain visible. Close (or the title-bar close control) closes the settings window. Close also disposes its map/browser and stops its UI refresh timers. Only the tray engine and its shared location/media worker remain; a video surface exists only during active desktop video playback. Some background resource use is necessary for global hotkeys and automatic wallpaper changes. Exit Wallpaper Service stops both components and removes its tray icon; sign-in startup remains configured. Windows controls whether the tray icon appears in the overflow area or directly on the taskbar.

## Windows startup limitation

The app starts at user sign-in. Before the first sign-in after a full shutdown, Windows uses its previously saved lock-screen image; this per-user app cannot fetch a fresh location or run on the secure pre-login screen. After sign-in it continues checking location while locked. Windows location permission and availability still apply; an unavailable or stale position falls back to the default desktop and the outside-location lock-screen choice. Windows supports still lock-screen images, not video playback.

The two lock-screen checkboxes follow the updated Figma Home frame 10:578, at their original spacing, above the path field. Settings use a single-instance activation event so one tray click opens/restores the existing settings window, without mistaking the media worker for Settings.

Video rendering uses the Windows media decoder and Explorer wallpaper surface. Codec support depends on Windows; unreadable videos are rejected when selected. If Explorer cannot host video, the poster remains and an error is shown. MediaVerification.cs / --verify-media generates a six-second sample, verifies poster generation, actual playback progression and looping, then removes the temporary player without changing settings.


## Network fallback and carousel selection

Windows connectivity changes are monitored independently of GPS. When Windows reports no internet connectivity (including disconnected or limited networks), the desktop switches to Default Wallpaper and the lock screen switches to its independent default or the matched Default Wallpaper. Carousel rotation stops. A fresh network report from the current worker is required; a cached location cannot keep personal wallpapers active offline. Reconnection resumes the normal location rules. Network state is stored in network-status.json and fails closed when missing or stale.

Clicking blank space inside the carousel list box clears selection; clicking rows, action buttons, scrollbars or outside the box does not clear it. With no selection, Remove and Set Active are disabled with #49454F text at full opacity. With a selection they use #A6083F and #082FA6 respectively. Add Image and Select Folder always use #082FA6.

Set Active is immediate: it persists only the chosen carousel image (adding it to the saved carousel if needed), enables carousel, and sends a unique selection token to the service. It does not apply unrelated drafts or close Settings. It resets the rotation interval, including when reselecting the originally configured image after rotation moved elsewhere. Network, saved-location and manual-hide rules remain authoritative; the chosen image is retained until location mode is available.

BackendTransitionChecks.exe exercises actual service transitions with isolated sample files: connected, network lost with a fresh cached location, reconnected, immediate selection, and repeated selection. It does not disconnect the laptop or modify real wallpaper settings.

## Drag to reorder

Hover over a carousel row to reveal the original Figma drag-handle SVG at the right (24 × 24). Press and drag that handle: the row follows the pointer and adjacent rows move into the available position. Dragging near the list's top/bottom scrolls longer lists. Release commits the draft order; Escape, capture cancellation or collapsing the carousel restores the pre-drag order. Apply persists the new list order. Dragging does not select a different wallpaper or change the active image. A keyboard-focused handle also appears and supports Up/Down reordering. Background wallpaper refreshes do not rebuild the captured row mid-drag.

