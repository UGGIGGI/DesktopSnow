# Desktop Snow

![The winter landscape in the settings window](docs/banner.png)

Desktop Snow makes it snow on your Windows desktop. The snow settles on top of your windows and the taskbar, and you can brush it off with the mouse or roll it into snowballs and throw them.

## Features

- **Snowfall:** The snow hides on a monitor while a window there is maximized or full screen, and comes back when you make the window smaller.
- **Settling:** Snow slowly builds up on window tops and above the taskbar. When you move a window, its snow moves with it.
- **Brush and roll:** Touch the snow with the mouse to clear it, or roll it into a snowball.
- **Snowballs:** Grab, move and throw them. They break when they fall from higher than the height you set, or when they hit another window or the edge of the screen.
- **Stays out of the way:** Clicks go straight through to the window below, except when the mouse is over snow or a snowball.
- **Languages:** English, 한국어, 日本語, Français, 简体中文, Русский

## Download and run

1. Download `DesktopSnow.exe` from the [latest release](https://github.com/UGGIGGI/DesktopSnow/releases/latest).
2. Put it anywhere you like.
3. Run it. There is nothing to install.

You need 64-bit Windows. Developed and tested on Windows 11. The exe is not code-signed, so Windows may show a warning the first time you run it.

The snow starts and the settings window opens. The snow keeps falling after you close the settings window.

| To do this | Do this |
|---|---|
| Open the settings again | Click the snowball icon in the notification area, or run the exe again |
| Stop the program | Choose **Stop snow** in the settings window, or **Exit** in the tray menu |
| Start without the settings window | Run `DesktopSnow.exe --background` |

### Remove it

Turn off **Start with Windows**, stop the program, then delete the exe and the `%APPDATA%\DesktopSnow` folder.

### Build it yourself

Run `build.cmd` to create `DesktopSnow.exe`. It uses the .NET Framework 4 compiler that comes with Windows, so there is no SDK or library to install.

## Settings

Changes apply immediately and are saved to `%APPDATA%\DesktopSnow\DesktopSnow.ini`, so no settings file appears next to the exe. A `DesktopSnow.ini` left next to the exe by an earlier copy is moved there automatically.

| Setting | Range | Default | Key in the ini file |
|---|---|---|---|
| Amount of snow (per 1920×1080 of screen) | 10–600 flakes | 125 flakes | `amount` |
| Falling speed | 20–300% | 100% | `speed` |
| Maximum snow depth | 0–100 px | 18 px | `height` |
| Drop height that breaks a snowball | 50–1500 px | 300 px | `breakDrop` |
| Windows to keep free of snow | Any running program | None | `exclude` (one line per program) |
| Language | `en` `ko` `ja` `fr` `zh` `ru` | `en` | `lang` |

To change the language, use the globe button at the top right of the settings window.

The tray menu also has a 30 fps power saver, an option to ignore maximized windows in the background, start with Windows, clear all settled snow, and pause.

## Performance

Measured on one development PC with one monitor at 60 fps. Your numbers will differ.

| State | CPU (of one core) | GPU | Memory |
|---|---|---|---|
| Default settings | about 1.5% | about 17% | 34 MB |
| Everything at maximum | about 3% | about 26% | 35 MB |
| Hidden behind a maximized window | close to 0% | about 0.3% | – |

- All the snow is drawn in a single instanced draw call with Direct3D 11 and DirectComposition, and only the parts that changed are erased.
- There is no global mouse hook. A small invisible window sits under the cursor only while it is over snow or a snowball.
- The settings window is a separate process, so closing it frees all the memory it used.

## Source files

| File | Contents |
|---|---|
| `src/Program.cs` | Startup, main loop, window tracking, tray menu |
| `src/World.cs` | Simulation of flakes, settled snow and snowballs |
| `src/Gpu.cs` | Direct3D 11 / DirectComposition renderer and shaders |
| `src/Settings.cs` | Reading and saving the ini file, start with Windows, finding which program owns a window |
| `src/SettingsWindow.cs` | The settings window |
| `src/SettingsControls.cs` | Its winter landscape, sliders, list and other controls |
| `src/Lang.cs` | All texts in every language |
| `src/Native.cs` | Windows API declarations |

To add a language, append one entry to `Codes`, `Names` and `Fonts` in `src/Lang.cs`, and one to the end of every row of text.

The landscape in the settings window is drawn in code, without image files.
