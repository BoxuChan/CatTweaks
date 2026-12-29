using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using ECommons.DalamudServices;
using ECommons.Reflection;

using CatTweaks.Helpers;

namespace CatTweaks.UI;

internal sealed partial class Menu {
    private sealed record Requirement(string Repo, (string Tweak, string Use)[] UsedBy, RepositoryEntry Fallback);

    private static readonly Requirement[] Requirements = [
        new("https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json",
            [("FCBuffs", "Takes you to your Grand Company when your actions need restocking.")],
            new RepositoryEntry { Name = "Lifestream", InternalName = "Lifestream", Author = "NightmareXIV", RepoUrl = "https://github.com/NightmareXIV/Lifestream" }),
        new("https://puni.sh/api/repository/veyn",
            [("FCBuffs", "Walks you up to the Quartermaster so Cat can buy your actions.")],
            new RepositoryEntry { Name = "vnavmesh", InternalName = "vnavmesh", Author = "veyn", RepoUrl = "https://github.com/awgil/ffxiv_navmesh" }),
        new("https://love.puni.sh/ment.json",
            [("FCBuffs", "Does the same walk to the Quartermaster as vnavmesh, so you only need one of the two.")],
            new RepositoryEntry { Name = "Mapping the Realm", InternalName = "MappingTheRealm" })
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Dictionary<string, RepositoryEntry> _requirementEntries = new();
    private readonly Dictionary<string, bool> _requirementRepos = new();
    private long _requirementsAt;
    private bool _requirementsFetched;

    private void FetchRequirements() {
        if (_requirementsFetched) {
            return;
        }

        _requirementsFetched = true;

        var options = new JsonSerializerOptions {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            Converters = { new RepositoryClient.LenientBoolConverter() }
        };

        foreach (var requirement in Requirements) {
            _ = Task.Run(async () => {
                try {
                    var json = await Http.GetStringAsync(requirement.Repo).ConfigureAwait(false);
                    var found = JsonSerializer.Deserialize<List<RepositoryEntry>>(json, options)?.FirstOrDefault(entry => entry.InternalName == requirement.Fallback.InternalName);

                    if (found != null) {
                        lock (_requirementEntries) {
                            _requirementEntries[found.InternalName] = found;
                        }
                    }
                } catch (Exception e) {
                    Svc.Log.Debug(e, $"[Cat Tweaks] Requirements: Couldn't read {requirement.Repo}.");
                }
            });
        }
    }

    private void DrawRequirements() {
        FetchRequirements();
        RefreshRepoState();

        if (Environment.TickCount64 - _requirementsAt > 1000) {
            _requirementsAt = Environment.TickCount64;
            _requirementRepos.Clear();
        }

        SectionHeader("Requirements");
        Text("A few features in Cat Tweaks need to borrow some help from other plugins. You only need to enable the ones that match what you use.");
        Gap();

        var style = ImGui.GetStyle();
        var scrollbarPad = ImGui.GetScrollMaxY() > 0f ? style.ScrollbarSize + 4f : 0f;
        var availableWidth = Math.Max(180f, ImGui.GetContentRegionAvail().X - scrollbarPad);
        var pad = new Vector2(14f, 12f);
        var drawList = ImGui.GetWindowDrawList();

        const float logoSize = 56f;
        const float logoLeftPad = 6f;
        const float sepGap = 16f;
        var textColW = Math.Max(120f, availableWidth - pad.X * 2f - logoLeftPad - logoSize - sepGap * 2f - 1f);

        foreach (var requirement in Requirements) {
            RepositoryEntry entry;

            lock (_requirementEntries) {
                entry = _requirementEntries.GetValueOrDefault(requirement.Fallback.InternalName, requirement.Fallback);
            }

            if (!_requirementRepos.TryGetValue(requirement.Repo, out var added)) {
                _requirementRepos[requirement.Repo] = added = DalamudReflector.HasRepo(requirement.Repo);
            }

            var matching = _installedSnapshot.Where(installed => installed.InternalName == entry.InternalName).ToList();
            var exposed = matching.FirstOrDefault(installed => installed.IsLoaded);
            var installedPlugin = exposed ?? matching.FirstOrDefault();

            using var id = ImRaii.PushId(entry.InternalName);

            var cardTopLeft = ImGui.GetCursorScreenPos();
            var contentStart = cardTopLeft + pad;
            var logoStartX = contentStart.X + logoLeftPad;
            var sepX = logoStartX + logoSize + sepGap;

            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);

            ImGui.SetCursorScreenPos(new Vector2(sepX + sepGap, contentStart.Y));
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + textColW);

            var source = installedPlugin != null ? RepositoryClient.GetInstalledRepoSource(entry, matching) : requirement.Repo.Contains("puni.sh", StringComparison.OrdinalIgnoreCase) ? InstallSource.Punish : InstallSource.GitHub;
            var installedFrom = installedPlugin != null ? RepositoryClient.GetInstalledFromURL(installedPlugin) : null;

            DrawInstalledSourceBadge(source, installedFrom ?? requirement.Repo, installedPlugin != null);
            ImGui.TextUnformatted(requirement.Fallback.Name);

            var version = installedPlugin?.Version.ToString() ?? entry.AssemblyVersion;

            if (!string.IsNullOrEmpty(version)) {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, $"v{version}");
            }

            ImGui.Spacing();
            ImGui.TextColored(Theme.Muted, "Used by:");

            foreach (var (tweakId, use) in requirement.UsedBy) {
                var tweak = _tweaks.First(other => other.Id == tweakId);

                ImGui.SameLine();
                ImGui.TextColored(tweak.Enabled ? Theme.Good : new Vector4(0.90f, 0.40f, 0.45f, 1f), tweak.Name);

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip(use);
                }
            }

            ImGui.Spacing();

            var buttonSize = new Vector2(Math.Min((textColW - style.ItemSpacing.X) * 0.5f, 160f), Widgets.ButtonHeight * 0.85f);

            if (installedPlugin != null) {
                var enabled = exposed != null;

                if (Widgets.IconButton("installed", enabled ? FontAwesomeIcon.Check : FontAwesomeIcon.Ban, enabled ? "Installed" : "Disabled", buttonSize, Theme.Dark)) {
                    if (!enabled || !RepositoryClient.TryOpenExposedPluginUI(exposed!, useMainUI: false)) {
                        Repo.ToggleInstaller(entry.Name);
                    }
                }

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip(enabled ? "Plugin is installed and loaded. Click to open it." : "Plugin is installed but disabled. Click to find it in the Plugin Installer.");
                }
            } else {
                if (Widgets.IconButton("install", FontAwesomeIcon.Download, "Install", buttonSize, Theme.Primary)) {
                    if (!added) {
                        DalamudReflector.AddRepo(requirement.Repo, enabled: true);
                        DalamudReflector.SaveDalamudConfig();
                        DalamudReflector.ReloadPluginMasters();
                        _requirementsAt = 0;
                    }

                    Repo.ToggleInstaller(entry.Name);
                }

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip(added ? "Opens the Plugin Installer." : "Adds its repository to Dalamud, then opens the Plugin Installer.");
                }
            }

            ImGui.SameLine();

            var github = string.IsNullOrWhiteSpace(entry.RepoUrl) ? requirement.Fallback.RepoUrl : entry.RepoUrl;

            using (ImRaii.Disabled(string.IsNullOrWhiteSpace(github))) {
                if (Widgets.IconButton("github", FontAwesomeIcon.ExternalLinkAlt, "GitHub", buttonSize, Theme.Dark)) {
                    OpenUrl(github!);
                }
            }

            ImGui.PopTextWrapPos();
            ImGui.EndGroup();

            var contentH = Math.Max(logoSize, ImGui.GetItemRectMax().Y - contentStart.Y) + 4f;
            var cardBottom = contentStart.Y + contentH + pad.Y;

            ImGui.SetCursorScreenPos(new Vector2(logoStartX, contentStart.Y + (contentH - logoSize) * 0.5f));
            DrawPluginLogo(entry, logoSize);

            drawList.ChannelsSetCurrent(0);
            DrawCardSurface(drawList, cardTopLeft, new Vector2(cardTopLeft.X + availableWidth, cardBottom));
            drawList.AddLine(new Vector2(sepX, contentStart.Y + 2f), new Vector2(sepX, contentStart.Y + contentH - 2f), ImGui.GetColorU32(ImGuiCol.Border), 1f);
            drawList.ChannelsMerge();

            ImGui.SetCursorScreenPos(cardTopLeft with { Y = cardBottom + style.ItemSpacing.Y });
            ImGui.Dummy(new Vector2(availableWidth, 1f));
        }
    }
}
