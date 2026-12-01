# LiveSplit.BO3Rounds

LiveSplit component for Call of Duty: Black Ops III Zombies round speedruns.

## Features
- Auto start at round 1
- Auto split on selected rounds (default every 5)
- Auto reset on fast restart / map restart
- Pauses and resumes with the in-game pause menu
- Creates Round 5, 10, 15 ... 255 splits automatically if none are loaded
- Shows the detected map in the category when the category contains "Round"
- Works with Steam Black Ops III and the ZWR BOIII client

## Requirements
LiveSplit 1.8.37 (or a build with the same LiveSplit.Core).

## Install
1. Copy `LiveSplit.BO3Rounds.dll` into `<LiveSplit>\Components\`.
2. Unblock it if Windows marked it as downloaded:
   `Unblock-File .\LiveSplit.BO3Rounds.dll`
3. Restart LiveSplit.
4. Edit Layout -> + -> Control -> **BO3 Round Splits**
5. Compare Against -> **Real Time**

## Settings
Edit Layout -> select the component -> Settings.

- Start / Split / Reset
- Category: Round speedrun
- Max round / Unlimited
- Every 5 / Every 10 / Every round / None
- Round grid for exact rounds
