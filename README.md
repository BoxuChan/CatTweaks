# Cat Tweaks

The plugin has last been updated to function with **[Dalamud 15.0.0](https://github.com/goatcorp/Dalamud)** under FFXIV's **[7.58](https://na.finalfantasyxiv.com/lodestone/topics/detail/27a249e737d7b041332c7018949035b03d62c081)** Patch.

## _"Small tweaks, cozy vibes. Let Cat handle the little things."_

Pull up a chair, grab a warm drink and let Cat look after the little things for you!

Cat offers you a cozy bundle of small QoL tweaks that smooth out the bumpy bits of your day and make your general experience more to your liking, so you can spend less time fiddling around and more time enjoying the game.

Everything lives in one friendly menu: switch on what you like, leave the rest, and have fun!

## Custom Repository Link

You may find the full list of available plugins on the **[Hako | 箱](https://github.com/BoxuChan/Hako)** GitHub page.
```
https://raw.githubusercontent.com/BoxuChan/Hako/main/repo.json
```

Or you can also just use the [Puni.sh Repository](https://puni.sh/directory/boxu):
```
https://puni.sh/api/repository/boxu
```

## Commands

Every command works with any of these names: **/cattweaks**, **/cat**, **/ct** and **/ctweaks**.

- **/cattweaks**: Opens the settings window.
- **/cattweaks [on/start/enable]**: Enables Cat Tweaks.
- **/cattweaks [off/stop/disable]**: Disables Cat Tweaks.
- **/cattweaks restock**: Restocks your FC actions now. Needs Restock turned on and your list confirmed.
- **/cattweaks [userid/id/user]**: Prints your anonymous User ID to chat. Share this with @Boxu when reporting a bug.

## How to Use

- Import one of the above repositories into Dalamud Settings by going into **Experimental** > **Custom Plugin Repositories**.
- Look for **Cat Tweaks** in the Dalamud Plugin Installer.
- Install the plugin and give it a little while to load.
- Turn Cat Tweaks on with the round power button at the top left of the menu.
- Pick a tweak in the list on the left. The dot next to it shows its state: green is on, red is off, blue is still in development.
- Switch the tweak on inside its page, then adjust its settings.
- _(Optional)_ New here? Open the **Guide** at the bottom of the list for a step-by-step walkthrough.

Your settings are saved automatically.

## Tweaks

Every tweak has its own page in the menu and can be switched on or off independently:

| Tweak             | Description                                                                                                                         |
|-------------------|-------------------------------------------------------------------------------------------------------------------------------------|
| **Quick Login**   | One-click character buttons on the title screen. Pin your characters, group them your way and log in with a click.                  |
| **Auto Login**    | Logs a character in by itself when the game starts, and again after an automatic restart.                                           |
| **Auto Relaunch** | Restarts the game after a login error that a reconnect can't fix, with your launcher or Dalamud's `/xlrestart`.                     |
| **Ability Fix**   | Built for healers in low-level content. Puts the older version of a spell on your hotbar when a level sync locks the upgraded one.  |
| **FC Buffs**      | Shows the time left on your Free Company actions, and can reapply and restock them for you.                                         |
| **Light Manager** | _In development._ Change the lights of the world, your house and the sky, and save your favourite looks as presets.                 |

## Quick Login

- **Character Picker:** Open it from the title screen and press **Scan all Datacenters** to find every character on your account. Pin the ones you want a shortcut for. Characters can be grouped by data center, listed in one flat list, and sorted by server or by last login date.
- **Your Layout:** Show your pinned characters **by region**, as **one list**, or in **custom groups** such as "Raid" or "Alts". Groups can be renamed and reordered by dragging.
- **Dropdown Mode:** Show one dropdown instead of one button per character when a row has several.
- **Several Game Accounts:** Characters, pins and groups are kept separately for each game account, and Cat Tweaks switches between them by itself. Accounts are named after your XIVLauncher username, and you can view another account's list without switching to it.
- **Movable Overlay:** Drag the title screen overlay anywhere you like, Cat will remember where to put it.
- **Automatic Reconnect:** If a login fails, Cat Tweaks tries again for you. You choose how many attempts it makes and how long it waits between them.
- Hold **Shift** to cancel a login in progress.

## Auto Login

- Pick the character to log in. Until you pick one, your most recently logged-in character is used.
- It also logs you back in after AutoRelaunch restarts the game.
- Hold **Shift** while the game starts to skip it.

## Auto Relaunch

- When every reconnect attempt fails (usually an expired login session), the game is closed and your launcher is started again.
- Set your launcher and its arguments in the tweak's page, or use Dalamud's `/xlrestart`.
- Pair it with **AutoLogin** to be logged back in afterward.

## Ability Fix

- When a level sync locks an upgraded spell (like Cure II), the older version (Cure) takes its place in the same hotbar slot. Everything goes back when the sync ends.
- Works with locked hotbars, and can include controller cross hotbars.
- By default, only simple upgrades are fixed. You can turn on **Fix every locked ability** to include upgrades that add effects, like Medica II's regen.

## FC Buffs

- **Timers:** See the time left under each Free Company action icon in your status bar. The times come from your FC window, so open it once after logging in, or let Cat open it out of sight for you.
- **Reapply:** Pick up to two actions (depending on your FC rank), confirm them, and Cat turns them back on when they run out. Your rank needs permission to execute company actions.
- **Restock:** List the actions you want in stock and how low they can get. Cat travels to your GC and buys more from the Quartermaster with FC credits. Your rank needs permission to spend them. Tier III actions have to be crafted, so they can't be restocked.
- **Your Choice:** Let Cat restock on its own, wait for `/cattweaks restock`, or ask you with a pop-up that you can move.
- **Per-Character:** Your FC details and automation choices are remembered for each character.
- **Custom Colours:** Change the colour of the timer text and its glow if you rather have it be different.

## Requirements

Only restocking needs other plugins. The **Requirements** page in the menu helps you install them.

- **Lifestream** to travel to your Grand Company.
```
https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json
```

You also need **one** of these two to walk to the Quartermaster:

- **vnavmesh**
```
https://puni.sh/api/repository/veyn
```

- **Mapping the Realm**
```
https://love.puni.sh/ment.json
```

## Support

Found a bug? Type `/cattweaks user` in chat, then send your User ID to @Boxu together with a short description of the problem.

If you enjoy Cat Tweaks, you can support it on [Ko-fi](https://ko-fi.com/boxu_chan). Thank you!
