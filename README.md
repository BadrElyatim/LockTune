# LockTune

A small Windows app that sets up Deadlock the way you like it: hero colours, stretched view, KovaaK's settings and more FPS.

![Max FPS page](docs/fps.png)

## Install

1. Download **LockTune.exe** from the [latest release](../../releases/latest). There is nothing to install, just open it.
2. If Windows says it needs **.NET 8 Desktop Runtime**, follow the link it shows, or get it from [Microsoft](https://dotnet.microsoft.com/download/dotnet/8.0) (Desktop Runtime, x64).
3. The app isn't signed, so Windows may warn about an unknown publisher. If you trust it, choose **More info**, then **Run anyway**. You can also read the code here and build it yourself.

Close Deadlock before you apply anything, then start the game again.

## What it does

- **Colour:** paints every hero in one flat colour, with a different colour for single heroes if you want. The **KovaaK's** look makes it one solid colour without shadows.
- **KovaaK's import:** brings over your sensitivity, crosshair and hit sounds.
- **Stretched view:** makes the world wider and keeps the HUD at its normal shape. Keep LockTune open while you play: it changes your screen resolution when Deadlock starts and puts it back when it closes.
- **Max FPS:** turns on lighter game settings. You choose which ones.

The KovaaK's, stretched view and Max FPS pages each have an **Undo** button.
To remove the hero colours, press **Back to normal** on the Colour page.

![Colour page](docs/colour.png)
![Stretched view page](docs/stretched.png)

## How much FPS?

Measured on one PC (Ryzen 5 7600X, RTX 4070 SUPER, 1440x1080) with the same replay each time:

| Test | Before | After |
|---|---|---|
| Normal speed, start of the match | 282 | 339 |
| Stress test, later in the match | 185 | 196 |

"Before" was already a tuned config with a 307 FPS cap, and much of the first gain comes from removing that cap. Your numbers will be different.

## Good to know

- LockTune adds its own `pakNN_dir.vpk` files to Deadlock's `addons` folder and changes values in `gameinfo.gi` and your Deadlock settings files. It doesn't touch the running game.
- Mods in a lower numbered pak load first, so another mod can hide some of LockTune's changes. The app tells you when that happens.
- After a Deadlock update, open LockTune once before you play.
- Use mods at your own risk.

## Build it yourself

With the .NET 8 SDK:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

LockTune is a fan project. It isn't made or approved by Valve or KovaaK's.
