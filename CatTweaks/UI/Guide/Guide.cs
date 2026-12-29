using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace CatTweaks.UI;

internal static class Guide {
    internal readonly record struct Step(string Module, string Key, string Title, string Body);

        internal static readonly Step[] AllSteps = {
        new("*", "power", "Power Switch", "This turns all of Cat Tweaks on or off in one click. If something acts weird, try this first."),

        new("QuickLogin", "quicklogin.enable", "Turn It On", "Tick this to get character buttons on the title screen. Your character list keeps itself up to date either way, so there's nothing to maintain."),
        new("QuickLogin", "quicklogin.picker", "Find Your Characters", "Open the picker and, from the title screen, hit \"Scan All Datacenters\". Give it a minute, the progress shows right under the button. Then pin the characters you want buttons for and press Done. The scan also remembers which world each character is on right now, so characters that are visiting another world are handled for you."),
        new("QuickLogin", "quicklogin.layout", "How should it look?", "By region gives you one row per region. One list is a single list in your own order. Custom groups lets you make rows like \"Raid\" or \"Alts\" and fill them yourself. Tick the dropdown option if you'd rather have one dropdown than one button per character."),
        new("QuickLogin", "quicklogin.pinned", "Your Pinned Characters", "Everything you pinned ends up here. Drag the dots to change the order, or hold Shift and click the X to remove one."),
        new("QuickLogin", "quicklogin.position", "Move the Overlay", "Tick this to drag the overlay anywhere on the title screen. Its position is remembered, and the undo button next to it puts it back where it started."),
        new("QuickLogin", "quicklogin.reconnect", "Automatic Reconnect", "Open the Advanced section. If you get disconnected or hit a lobby error like 2002, Quick Login closes the error and logs your last character back in. Choose how many attempts it makes and how long it waits."),
        new("QuickLogin", "quicklogin.service", "Service Account", "If you have more than one service account, pick the one to use here. It gets chosen automatically whenever the game asks, so the login never stops on that question."),
        new("QuickLogin", "quicklogin.visit", "Visiting Another World", "If a character is visiting another world or datacenter, Cat now notices. It asks you what you wish to do instead: log in where the character is visiting, or send the character home first and then log in."),
        new("QuickLogin", "quicklogin.maintenance", "All Worlds Maintenance", "When every world is down for maintenance (error 1015), retrying is pointless. Tick this to close the game instead of trying to log in again and again."),
        new("QuickLogin", "", "You're All Set!", "Go back to the title screen and your buttons will be waiting above the menu. Changed your mind mid-login? Hold Shift to cancel."),

        new("AutoLogin", "autologin.enable", "Turn It On", "With this on, the game logs a character in for you every time it starts. Want to skip it once? Hold Shift while the game launches."),
        new("AutoLogin", "autologin.character", "Who gets logged in?", "Click a character in the list. If you don't pick anyone, it uses whoever you played last. The list comes from Quick Login, so scan there first if it's empty."),
        new("AutoLogin", "autologin.restart", "After a Relaunch", "If Auto Relaunch has to restart your game, this logs the same character back in afterwards. It works even when Quick Login is off. The launcher itself is set up under Auto Relaunch."),
        new("AutoLogin", "autologin.service", "Service Account", "If you have more than one service account, pick the one to use here. It gets chosen automatically when the game asks, so nothing stops the login."),
        new("AutoLogin", "autologin.visit", "Visiting Another World", "If a character is visiting another world or datacenter, Cat now notices. You get to pick what happens here as it asks you what you wanna do, log in where the character is visiting, or send the character home first and then log in. Your settings are never touched, it only remembers where your character is."),
        new("AutoLogin", "", "You're All Set!", "Next time the game starts, your character logs in on its own."),

        new("AutoRelaunch", "relaunch.enable", "Turn It On", "Sometimes the game can't reconnect because your login has expired. With this on, it closes the game and opens your launcher again so you're not stuck on the error."),
        new("AutoRelaunch", "relaunch.launcher", "Tell it where your launcher is", "Put in the path to your launcher and any launch arguments you use, then press \"Relaunch now\" to make sure it works. Once you're sure, you'll never need to touch this again."),
        new("AutoRelaunch", "", "You're All Set!", "If the game can't reconnect, your launcher opens by itself."),

        new("AbilityFix", "abilityfix.enable", "Turn It On", "In level-synced duties, some upgraded spells get locked (Cure II, Benefic II). With this on, the older version takes its place on your hotbar, so you can keep pressing the same button. When the sync ends, everything goes back."),
        new("AbilityFix", "abilityfix.cross", "Controller players", "Tick this if you use cross hotbars and want them fixed too. If you only use regular hotbars, you can leave it off."),
        new("AbilityFix", "abilityfix.mode", "Which abilities?", "Out of the box it only fixes the simple ones, like Cure II becoming Cure, which only heal more. Spells that add something, like Medica II's regen, are left alone so you don't lose the extra effect. Tick \"Fix every locked ability\" if you'd rather it fix everything."),
        new("AbilityFix", "abilityfix.list", "What got changed", "This lists every slot that's been fixed: the job, where it is on your hotbar, what was there, and what's there now. It's handy if you ever wonder why a button looks different."),
        new("AbilityFix", "", "You're All Set!", "Jump into a level-synced duty and the list fills up. When you leave, your hotbars go back to how they were."),

        new("FCBuffs", "fcbuffs.enable", "Turn It On", "Tick this and your Free Company actions get a countdown under their icon in the status bar. Nothing else about the game changes."),
        new("FCBuffs", "fcbuffs.list", "Your Active Actions", "Every FC action you have running is listed here with its icon, tier, what it does and the time left. It only shows while you're logged in if you're in a Free Company with actions, obviously."),
        new("FCBuffs", "fcbuffs.autoload", "Loading the Timers", "The game only shares these timers while your FC window is open. You can open it yourself once after logging in, or tick \"Automatically open the FC Menu\" and Cat does it for you: it opens the window off screen when a time is missing, reads it and closes it again. Leave it off if you'd rather open it yourself, the timers fill in whenever you do."),
        new("FCBuffs", "fcbuffs.reapply", "Reapplying Actions", "Tick this and click a slot to pick up to two actions, then press Confirm Actions. Cat only starts once you confirm. When an action runs out, Cat opens the FC window out of sight and turns it back on. If it can't (missing FC rank, credits or an action you haven't unlocked) you get a note in chat and Cat stops trying until you press Try Again."),
        new("FCBuffs", "fcbuffs.restock", "Restocking Actions", "Tick this to let Cat buy more actions for you. Press Add an Action and pick a tier and an action. Restock at is how few you want left before Cat goes shopping, and Buy to is how many you want to have after shopping. Press Confirm Actions when your list is ready, Cat only shops after that. Cat counts your stock from the FC window, travels to your GC, walks to the Quartermaster and pays with FC credits. The price shows green when you can afford it and red when you can't.\n\nYou'll need to have Lifestream & vnavmesh or Mapping the Realm installed to make it work, check the Requirements page."),
        new("FCBuffs", "fcbuffs.colors", "Make It Yours", "Prefer a colour other than the default one? Tick Custom Colours, drag the hue if you want it simple, or fine tune the text and glow if you rather it that way."),
        new("FCBuffs", "", "You're All Set!", "Look at your status bar: your FC actions now show their time left. If a time is missing, just open your FC window once.")
    };

    internal static (Vector2 Min, Vector2 Max) Bounds;

    private static readonly Dictionary<string, (Vector2 Min, Vector2 Max, int Frame)> Marks = new();
    private static bool _needsScroll;

    internal static Step[] Steps { get; private set; } = [];
    internal static bool Active { get; private set; }
    internal static int Index { get; private set; }
    internal static string? PageToSelect { get; set; }
    internal static Step Current => Steps[Math.Clamp(Index, 0, Steps.Length - 1)];

    internal static bool HasGuide(string module) => AllSteps.Any(step => step.Module == module);

    internal static void Start(string module) {
        Steps = AllSteps.Where(step => step.Module == module || step.Module == "*").ToArray();

        if (Steps.Length == 0) {
            return;
        }

        Index = 0;
        Active = true;
        _needsScroll = true;
        PageToSelect = module;
    }

    internal static void Stop() => Active = false;

    internal static void Next() {
        if (++Index >= Steps.Length) {
            Index = Steps.Length - 1;
            Stop();
        } else {
            _needsScroll = true;
        }
    }

    internal static void Back() {
        if (Index > 0) {
            Index--;
            _needsScroll = true;
        }
    }

    internal static void Mark(string key) => Set(key, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());

    internal static void MarkSince(string key, Vector2 start, float width, float? height = null) {
        var endY = height.HasValue ? start.Y + height.Value : ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y;

        Set(key, start, new Vector2(start.X + width, endY));
    }

    private static void Set(string key, Vector2 min, Vector2 max) {
        Marks[key] = (min, max, ImGui.GetFrameCount());

        if (Active && _needsScroll && Current.Key == key) {
            ImGui.SetScrollHereY(0.35f);
            _needsScroll = false;
        }
    }

    internal static bool TryGetTarget(out Vector2 min, out Vector2 max) {
        min = max = default;

        if (!Active || !Marks.TryGetValue(Current.Key, out var mark) || mark.Frame < ImGui.GetFrameCount() - 2) {
            return false;
        }

        min = mark.Min;
        max = mark.Max;
        return true;
    }
}
