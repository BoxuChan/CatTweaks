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
        new("QuickLogin", "quicklogin.picker", "Find Your Characters", "Open the picker and, from the title screen, hit \"Scan All Datacenters\". Give it a minute, the progress shows right under the button. Then pin the characters you want buttons for and press Done."),
        new("QuickLogin", "quicklogin.layout", "How should it look?", "By region gives you one row per region. One list is a single list in your own order. Custom groups lets you make rows like \"Raid\" or \"Alts\" and fill them yourself."),
        new("QuickLogin", "quicklogin.pinned", "Your Pinned Characters", "Everything you pinned ends up here. Drag the dots to change the order, or hold Shift and click the X to remove one."),
        new("QuickLogin", "", "You're All Set!", "Go back to the title screen and your buttons will be waiting above the menu. Changed your mind mid-login? Hold Shift to cancel."),

        new("AutoLogin", "autologin.enable", "Turn It On", "With this on, the game logs a character in for you every time it starts. Want to skip it once? Hold Shift while the game launches."),
        new("AutoLogin", "autologin.character", "Who gets logged in?", "Click a character in the list. If you don't pick anyone, it uses whoever you played last. The list comes from Quick Login, so scan there first if it's empty."),
        new("AutoLogin", "autologin.restart", "After a Relaunch", "If Auto Relaunch has to restart your game, this logs the same character back in afterwards. It works even when Quick Login is off. The launcher itself is set up under Auto Relaunch."),
        new("AutoLogin", "", "You're All Set!", "Next time the game starts, your character logs in on its own."),

        new("AutoRelaunch", "relaunch.enable", "Turn It On", "Sometimes the game can't reconnect because your login has expired. With this on, it closes the game and opens your launcher again so you're not stuck on the error."),
        new("AutoRelaunch", "relaunch.launcher", "Tell it where your launcher is", "Put in the path to your launcher and any launch arguments you use, then press \"Relaunch now\" to make sure it works. Once you're sure, you'll never need to touch this again."),
        new("AutoRelaunch", "", "You're All Set!", "If the game can't reconnect, your launcher opens by itself."),

        new("AbilityFix", "abilityfix.enable", "Turn It On", "In level-synced duties, some upgraded spells get locked (Cure II, Benefic II). With this on, the older version takes its place on your hotbar, so you can keep pressing the same button. When the sync ends, everything goes back."),
        new("AbilityFix", "abilityfix.cross", "Controller players", "Tick this if you use cross hotbars and want them fixed too. If you only use regular hotbars, you can leave it off."),
        new("AbilityFix", "abilityfix.mode", "Which abilities?", "Out of the box it only fixes the simple ones, like Cure II becoming Cure, which only heal more. Spells that add something, like Medica II's regen, are left alone so you don't lose the extra effect. Tick \"Fix every locked ability\" if you'd rather it fix everything."),
        new("AbilityFix", "abilityfix.list", "What got changed", "This lists every slot that's been fixed: the job, where it is on your hotbar, what was there, and what's there now. It's handy if you ever wonder why a button looks different."),
        new("AbilityFix", "", "You're All Set!", "Jump into a level-synced duty and the list fills up. When you leave, your hotbars go back to how they were.")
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
