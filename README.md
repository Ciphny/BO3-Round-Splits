# BO3 Round Splits

LiveSplit component for Black Ops III zombies round runs.

It reads the round counter out of the game and handles the timer:

- starts on round 1
- splits on the rounds you pick (every 5 by default)
- resets when you restart
- pauses when you open the pause menu
- puts the map name in the category if the category has "Round" in it

You don't need a splits file. If the run is empty it adds Round 5, 10, 15 ... 255
on its own.

Works on Steam and the BOIII client.

## Install

1. Download the DLL from Releases.
2. Put it in `LiveSplit\Components`.
3. Unblock it if Windows asks.
4. Restart LiveSplit.
5. Edit Layout -> + -> Control -> BO3 Round Splits.
6. Compare Against -> Real Time.

Needs LiveSplit 1.8.37.

## Settings

Start / split / reset toggles, max round, every 5 / every 10 / every round / none,
and a grid if you want to pick specific rounds.

## Building

Compile `LiveSplit.BO3Rounds.cs` against your LiveSplit DLLs:

```
csc /target:library /out:LiveSplit.BO3Rounds.dll ^
    /reference:LiveSplit.Core.dll /reference:UpdateManager.dll /reference:LiveSplit.View.dll ^
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll ^
    LiveSplit.BO3Rounds.cs
```

## Credits

- Round / level-time offsets come from oJumpy's T7 zombies autosplitter:
  https://github.com/oJumpy/BOIII-T7-Zombies-AutoTimers
- The component / Activate approach was inspired by Huth's T6ZM component for BO2:
  https://github.com/HuthTV/T6-ZM-LiveSplit-Autosplitter