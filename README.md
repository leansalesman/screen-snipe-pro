# <img src="icon.png" width="36" alt=""> Screen Snipe Pro

A small, fast screenshot tool for Windows. Press one key, click what you want, and it's already on your clipboard.

It's a single .exe of about 50 KB that waits in the system tray. There's nothing to install and no account, and it never goes online.

**[Download the latest version](https://github.com/leansalesman/screen-snipe-pro/releases/latest)**

![An area selected on screen, with a red marker line and the toolbar below it](docs/snip.png)

## What it does

- **Smart snap.** Point at a card, paragraph, banner or window and it highlights just that part. Click to take it.
- **Copies automatically.** The shot is on your clipboard as soon as you pick an area, ready to paste into an email or chat. A small "Copied" message confirms it when you close the snipper.
- **Red marker.** Draw on the shot before you paste or save it. The marked version is copied too.
- **One-click PNG.** Saves straight to Downloads (or Pictures) with no file dialog.
- **Whole screen in one press.** Copies and saves the screen you're working on.
- **Works across monitors**, including ones with different scaling.

## Keys

| Key | What it does |
| --- | --- |
| **PrtScn** | Snip an area |
| **Ctrl + PrtScn** | Copy and save the whole screen |

You can change both in Settings. Clicking the tray icon also starts a snip.

**While choosing an area**

| Do this | To |
| --- | --- |
| Click | Take the highlighted section |
| Drag | Draw your own box |
| Hold Shift | Highlight the whole window |
| Scroll | Go bigger or smaller: section, window, full screen |
| Esc or right-click | Cancel |

**After choosing**

| Do this | To |
| --- | --- |
| Drag an edge, or the middle | Resize or move |
| Arrow keys | Nudge (with Shift, resize) |
| M | Turn the red marker on or off |
| Shift while drawing | Draw a straight line |
| Scroll while the marker is on | Change its thickness |
| Ctrl + Z | Undo a mark |
| S | Save as PNG |
| Right-click, Enter or Esc | Finish and close |

## Settings

![Settings window with hotkeys, what happens after a snip, save location and start with Windows](docs/settings.png)

Settings open the first time you run it, and from the tray icon after that. Set **After a snip** to **Just copy** to skip the toolbar entirely.

Settings are kept in a small `.ini` file next to the .exe, so keep the two together if you move them.

## Good to know

- **Windows may warn you** the first time you run it, because the .exe isn't signed. You can build it yourself instead (see below).
- **PrtScn** normally opens Snipping Tool on Windows 11. Screen Snipe Pro catches that one key while it's running and ignores all others. Quit it and Snipping Tool gets the key back.
- **Smart snap looks at the picture**, not the page's code, so it works in any browser or app. It's weaker where there's no clear gap or edge, such as over photos.
- It needs Windows 10 or 11. It has only been tested on Windows 11.

## Build it yourself

Windows already includes the compiler. Download the source and run:

```
build.cmd
```

`test.cmd` runs the checks.

| File | What's in it |
| --- | --- |
| `src/Program.cs` | Tray icon, hotkeys, saving and copying |
| `src/Overlay.cs` | Picking, adjusting and marking an area |
| `src/Sections.cs` | Smart snap: finds sections in the picture |
| `src/PrintKey.cs` | Catches PrtScn |
| `src/Settings.cs` | Settings and their window |
| `src/Native.cs` | Windows calls |