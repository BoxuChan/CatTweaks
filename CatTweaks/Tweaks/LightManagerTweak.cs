using System;
using System.Numerics;
using System.Reflection;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;

using ECommons.DalamudServices;

using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed class LightManagerTweak : Tweak {
    private static readonly (string Title, string Resource)[] Shots = [
        ("World Lights", "LightManager1.png"),
        ("Housing Lights", "LightManager3.png"),
        ("World Environment", "LightManager2.png")
    ];

    private readonly ISharedImmediateTexture?[] _textures = new ISharedImmediateTexture?[Shots.Length];
    private readonly bool[] _failed = new bool[Shots.Length];

    internal LightManagerTweak(Config config, Action save) : base(config, save) { }

    internal override string Id => "LightManager";
    internal override string Name => "Light Manager";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.Lightbulb;
    internal override bool WorkInProgress => true;

    internal override bool Enabled {
        get => false;
        set { }
    }

    internal override void DrawSettings() {
        Menu.SectionHeader("Light Manager");
        Menu.Text("Work in Progress. This tweak is not available yet.");
        ImGui.Spacing();
        Menu.Text("Generally speaking to make it simple without going into deep detail, this is a big menu that was in its own plugin (something else I'm working on) along with various QoL for vampire OCs (which was more of a personal project).");
        Menu.Text("That module allows you to change any kind of existing light within the world to a different colour, brightness etc, without going through GPose or any kind of menu, it's native to the live game.\n\nYou also will have settings for within housing, to change how props emit light, which colour etc, then as a bigger overhaul to something like Weatherman, change the sky, the light emitted, the colours, the particles and more!");
        Menu.Gap();

        var enabled = false;

        ImGui.BeginDisabled();
        Menu.FeatureCheckbox("##LightManagerEnabled", "Enable Light Manager", "Coming soon (whenever I manage to fix the issues I am encountering with it really). This tweak is still being built, so it can't be turned on yet.", ref enabled);
        ImGui.EndDisabled();

        Menu.Heading("Previews");
        DrawPreview();
    }

    private void DrawPreview() {
        ImGui.PushStyleColor(ImGuiCol.Tab, Theme.Dark);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, Theme.PrimaryHover);
        ImGui.PushStyleColor(ImGuiCol.TabActive, Theme.Primary);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 6f);

        if (ImGui.BeginTabBar("##LightManagerPreview")) {
            for (var i = 0; i < Shots.Length; i++) {
                if (!ImGui.BeginTabItem(Shots[i].Title)) {
                    continue;
                }

                ImGui.Spacing();
                DrawShot(i);
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        ImGui.PopStyleVar();
        ImGui.PopStyleColor(3);
    }

    private ISharedImmediateTexture? GetTexture(int index) {
        if (_textures[index] != null || _failed[index]) {
            return _textures[index];
        }

        try {
            _textures[index] = Svc.Texture.GetFromManifestResource(Assembly.GetExecutingAssembly(), Shots[index].Resource);
        }
        catch (Exception e) {
            _failed[index] = true;
            Svc.Log.Warning($"[Cat Tweaks] Light Manager: Couldn't load {Shots[index].Resource}: {e.Message}");
        }

        return _textures[index];
    }

    private void DrawShot(int index) {
        var texture = GetTexture(index);

        if (texture != null) {
            if (texture.TryGetWrap(out var wrap, out var error) && wrap != null) {
                var width = Math.Min(ImGui.GetContentRegionAvail().X - 24f, wrap.Width);
                ImGui.Image(wrap.Handle, new Vector2(width, width * wrap.Height / wrap.Width));

                return;
            }

            if (error != null) {
                if (!_failed[index]) {
                    _failed[index] = true;
                    Svc.Log.Warning($"[Cat Tweaks] Light Manager: Couldn't load {Shots[index].Resource}: {error.Message}");
                }

                ImGui.TextColored(Theme.Warn, "Preview images not available.");
                return;
            }
        }

        ImGui.TextColored(Theme.Muted, _failed[index] ? "Preview images not available." : "Loading preview...");
    }
}
