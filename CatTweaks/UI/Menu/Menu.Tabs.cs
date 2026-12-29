using System.Numerics;
using System;
using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace CatTweaks.UI;

internal sealed partial class Menu {
    private IFontHandle? _guideIconFont;

    private static void DrawCommands() {
        SectionHeader("Commands");

        Text("Every command below also works as /cat, /ct and /ctweaks.");
        ImGui.Spacing();

        if (!ImGui.BeginTable("##Commands", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg)) {
            return;
        }

        ImGui.TableSetupColumn("Command");
        ImGui.TableSetupColumn("Parameters");
        ImGui.TableSetupColumn("Desc");
        ImGui.TableHeadersRow();

        static void Row(string cmd, string param, string desc) {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(cmd);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(param);
            ImGui.TableNextColumn();
            ImGui.TextWrapped(desc);
        }

        Row("/cattweaks", "(none)", "Opens the settings window.");
        Row("/cattweaks", "on / start / enable", "Enables Cat Tweaks.");
        Row("/cattweaks", "off / stop / disable", "Disables Cat Tweaks.");
        Row("/cattweaks", "restock", "Makes Cat restock your FC actions now.");
        Row("/cattweaks", "user / userid / id", "Prints your anonymous User ID to chat so you can copy it and send it when reporting a bug.");

        ImGui.EndTable();
    }

    private void DrawAbout() {
        SectionHeader("Cat Tweaks");
        Text("Pull up a chair, grab a warm drink and let Cat look after the little things for you!\n\nCat offers you a cozy bundle of small QoL tweaks that smooth out the bumpy bits of your day and make your general experience more to your liking, so you can spend less time fiddling around and more time enjoying the game.\n\nEverything lives in one friendly menu: switch on what you like, leave the rest, and have fun!");

        Heading("Getting Started");
        AboutStep("1  •", "Turn Cat Tweaks on with the power button at the top left.");
        AboutStep("2  •", "Pick a tweak on the left. The dot next to it shows its state: green is on, red is off and blue is still in development.");
        AboutStep("3  •", "Switch the tweak on inside its page, then adjust its settings.");
        AboutStep("4  •", "New here? Open the Guide at the bottom of the list for a step by step walkthrough.");

        Heading("Tweaks");

        foreach (var tweak in _tweaks) {
            ImGui.Spacing();

            using (_pluginInterface.UiBuilder.IconFontHandle.Push()) {
                ImGui.TextColored(TweakColour(tweak), GuideIcon(tweak).ToIconString());
            }

            ImGui.SameLine(0f, 12f);
            ImGui.BeginGroup();
            ImGui.TextUnformatted(tweak.Name);

            if (tweak.WorkInProgress) {
                ImGui.SameLine(0f, 8f);
                ImGui.TextColored(new Vector4(0.30f, 0.42f, 0.65f, 1f), "(Currently in Development)");
            }

            ImGui.TextColored(Theme.Muted, AboutDesc(tweak.Id));
            ImGui.EndGroup();
        }

        Heading("Good to Know");
        AboutBullet("Hold Shift to cancel a Quick Login in progress, or to skip Auto Login while the game starts.");
        AboutBullet("The Commands page lists everything you can type in chat.");
        AboutBullet("Your settings are saved automatically even throughout crashes and reboots.");
        AboutBullet("Quick Login keeps a separate character list for each of your game accounts and switches between them for you.");
        AboutBullet("The star in the title bar hides the corner badge, and the heart opens Ko-fi.");

        Heading("Help and Support");
        Text("Found a bug? Type /cattweaks user in chat to print your anonymous User ID, then send it to @Boxu on Discord with a short description of the problem.");
        ImGui.Spacing();

        const float buttonWidth = 190f;
        const float buttonGap = 12f;
        var size = new Vector2(buttonWidth, Widgets.ButtonHeight);

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (ImGui.GetContentRegionAvail().X - (buttonWidth * 2f + buttonGap)) * 0.5f));

        if (Widgets.IconButton("aboutKofi", FontAwesomeIcon.Heart, "Support on Ko-fi", size, Theme.Primary)) {
            OpenUrl("https://ko-fi.com/boxu_chan");
        }

        ImGui.SameLine(0f, buttonGap);

        if (Widgets.IconButton("aboutGithub", FontAwesomeIcon.ExternalLinkAlt, "GitHub", size, Theme.Dark)) {
            OpenUrl("https://github.com/BoxuChan/");
        }
    }

    private static void AboutStep(string number, string text) {
        ImGui.TextColored(Theme.Accent, number);
        ImGui.SameLine(0f, 10f);
        ImGui.TextWrapped(text);
    }

    private static void AboutBullet(string text) {
        ImGui.Bullet();
        ImGui.SameLine();
        ImGui.TextWrapped(text);
    }

    private static string AboutDesc(string id) => id switch {
        "QuickLogin" => "One-click character buttons on the title screen. Pin your characters, group them your way and log in with a click.",
        "AutoLogin" => "Logs a character in by itself when the game starts, and again after an automatic restart.",
        "AutoRelaunch" => "Restarts the game after a login error, with your launcher or with Dalamud's /xlrestart.",
        "AbilityFix" => "Fixes your hotbar and abilities during level synced content.",
        "FCBuffs" => "Shows how long your Free Company actions have left, and can turn them back on and restock them for you.",
        "LightManager" => "Change the lights of the world, player housing and various environment settings, and save your favourite looks as presets.",
        _ => string.Empty
    };

    private void DrawGuide() {
        SectionHeader("Guide");
        ImGui.TextWrapped("Pick a module and Cat Tweaks will walk you through it, one step at a time.");
        Gap();

        var modules = _tweaks.Where(tweak => Guide.HasGuide(tweak.Id)).ToList();

        const float gap = 14f;
        var avail = ImGui.GetContentRegionAvail().X;
        var buttonWidth = Math.Min(250f, (avail - gap - 8f) * 0.5f);
        var size = new Vector2(buttonWidth, ImGui.GetFrameHeight() * 4.8f);
        var startX = ImGui.GetCursorPosX();

        for (var i = 0; i < modules.Count; i += 2) {
            var count = Math.Min(2, modules.Count - i);
            var rowWidth = count * buttonWidth + (count - 1) * gap;

            ImGui.SetCursorPosX(startX + (avail - rowWidth) * 0.5f);

            for (var k = 0; k < count; k++) {
                if (k > 0) {
                    ImGui.SameLine(0f, gap);
                }

                if (GuideButton(modules[i + k], size)) {
                    Guide.Start(modules[i + k].Id);
                }
            }

            ImGui.Dummy(new Vector2(0f, gap * 0.5f));
        }
    }

    private bool GuideButton(Tweaks.Tweak tweak, Vector2 size) {
        var pos = ImGui.GetCursorScreenPos();

        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 12f);
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.Dark);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.PrimaryHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.Primary);
        var clicked = ImGui.Button($"##guide_{tweak.Id}", size);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();

        _guideIconFont ??= _pluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(fontArgs => fontArgs.OnPreBuild(toolkit => toolkit.AddFontAwesomeIconFont(new SafeFontConfig { SizePx = 32f })));

        var list = ImGui.GetWindowDrawList();
        var icon = GuideIcon(tweak).ToIconString();
        var desc = GuideDesc(tweak.Id);
        var lineHeight = ImGui.GetTextLineHeight();

        var iconSize = Vector2.Zero;

        if (_guideIconFont.Available) {
            using (_guideIconFont.Push()) {
                iconSize = ImGui.CalcTextSize(icon);
            }
        }

        const float iconGap = 10f;
        const float nameGap = 10f;
        const float descGap = 3f;

        var total = iconSize.Y + iconGap + 1f + nameGap + lineHeight + (desc.Length > 0 ? descGap + lineHeight : 0f);
        var y = MathF.Round(pos.Y + (size.Y - total) * 0.5f);
        var centerX = MathF.Round(pos.X + size.X * 0.5f);

        if (iconSize.Y > 0f) {
            using (_guideIconFont.Push()) {
                list.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(MathF.Round(centerX - iconSize.X * 0.5f), y), ImGui.ColorConvertFloat4ToU32(Theme.Accent), icon);
            }
        }

        y += iconSize.Y + iconGap;

        var lineColour = Theme.Accent with { W = 0.35f };
        list.AddLine(new Vector2(centerX - 36f, y + 0.5f), new Vector2(centerX + 36f, y + 0.5f), ImGui.ColorConvertFloat4ToU32(lineColour), 1f);
        y += 1f + nameGap;

        var name = tweak.Name;
        list.AddText(new Vector2(MathF.Round(centerX - ImGui.CalcTextSize(name).X * 0.5f), MathF.Round(y)), ImGui.GetColorU32(ImGuiCol.Text), name);
        y += lineHeight + descGap;

        if (desc.Length > 0) {
            list.AddText(new Vector2(MathF.Round(centerX - ImGui.CalcTextSize(desc).X * 0.5f), MathF.Round(y)), ImGui.ColorConvertFloat4ToU32(Theme.Muted), desc);
        }

        return clicked;
    }

    private static string GuideDesc(string id) => id switch {
        "QuickLogin" => "Title Screen Buttons",
        "AutoLogin" => "Log In After Game Start",
        "AutoRelaunch" => "Recover From Login Errors",
        "AbilityFix" => "Level Sync Hotbar Fixes",
        "FCBuffs" => "Free Company Buff Timers",
        _ => string.Empty
    };

    private static FontAwesomeIcon GuideIcon(Tweaks.Tweak tweak) => tweak.Id switch {
        "QuickLogin" => FontAwesomeIcon.Users,
        "AutoLogin" => FontAwesomeIcon.Rocket,
        "AutoRelaunch" => FontAwesomeIcon.Sync,
        "AbilityFix" => FontAwesomeIcon.FirstAid,
        _ => tweak.Icon
    };
}
