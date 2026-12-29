using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

using ECommons.DalamudServices;
using ECommons.Reflection;

using CatTweaks.Helpers;

namespace CatTweaks.UI;

internal sealed partial class Menu {
    private const string repoURL = RepositoryClient.repoURL;
    private const string punishRepoURL = RepositoryClient.punishURL;

    private const string githubLogo = "https://github.githubassets.com/favicons/favicon-dark.png";
    private const string punishLogo = "https://puni.sh/favicon.png";
    private const string dalamudLogo = "https://dalamud.dev/img/favicon.ico";

    private RepositoryClient? _repoClient;
    private DateTime _repoCopied = DateTime.MinValue;
    private long _repoStateAt;
    private bool _hasBothRepos;
    private List<IExposedPlugin> _installedSnapshot = new();

    private RepositoryClient Repo => _repoClient ??= new RepositoryClient(_pluginInterface, _textureProvider);

    private static string FormatAuthorLabel(string? author) {
        if (string.IsNullOrWhiteSpace(author)) {
            return string.Empty;
        }

        var trimmed = author.Trim();
        return trimmed.Contains("by", StringComparison.OrdinalIgnoreCase) ? trimmed : $"by {trimmed}";
    }

    private void RefreshRepoState() {
        var now = Environment.TickCount64;

        if (_repoStateAt != 0 && now - _repoStateAt < 1000) {
            return;
        }

        _repoStateAt = now;
        _hasBothRepos = DalamudReflector.HasRepo(repoURL) && DalamudReflector.HasRepo(punishRepoURL);
        _installedSnapshot = _pluginInterface.InstalledPlugins.ToList();
    }

    private void DrawPluginLogo(RepositoryEntry entry, float size) {
        IDalamudTextureWrap? wrap = null;

        if (!string.IsNullOrWhiteSpace(entry.IconUrl)) {
            wrap = Repo.GetRepoIconWrap(entry.IconUrl);
            if (wrap == null && Repo.IsIconLoading(entry.IconUrl)) {
                DrawPlaceholderIcon(size);
                return;
            }
        }

        if (wrap == null && !string.IsNullOrWhiteSpace(entry.OfficialIconUrl)) {
            wrap = Repo.GetRepoIconWrap(entry.OfficialIconUrl);
            if (wrap == null && Repo.IsIconLoading(entry.OfficialIconUrl)) {
                DrawPlaceholderIcon(size);
                return;
            }
        }

        if (wrap == null && IsOfficialPluginEntry(entry)) {
            wrap = Repo.ResolveGitHubIconWrap(entry);
        }

        if (wrap != null) {
            ImGui.Image(wrap.Handle, new Vector2(size, size));
            return;
        }

        DrawPlaceholderIcon(size);
    }

    private void DrawPlaceholderIcon(float size) {
        var pos = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var rounding = ImGui.GetStyle().FrameRounding;

        drawList.AddRectFilled(pos, pos + new Vector2(size, size), ImGui.ColorConvertFloat4ToU32(new Vector4(0.16f, 0.11f, 0.25f, 0.85f)), rounding);
        drawList.AddRect(pos, pos + new Vector2(size, size), ImGui.GetColorU32(Theme.Muted), rounding);

        var glyph = FontAwesomeIcon.Question.ToIconString();
        var handle = Svc.PluginInterface.UiBuilder.IconFontHandle;
        var fontSize = MathF.Round(size * 0.42f);
        Vector2 glyphSize;

        using (handle.Push()) {
            glyphSize = ImGui.CalcTextSize(glyph) * (fontSize / Math.Max(1f, ImGui.GetFontSize()));
        }

        using (var lockedFont = handle.Lock()) {
            drawList.AddText(lockedFont.ImFont, fontSize, new Vector2(pos.X + (size - glyphSize.X) * 0.5f, pos.Y + (size - glyphSize.Y) * 0.5f), ImGui.GetColorU32(Theme.Muted), glyph);
        }

        ImGui.Dummy(new Vector2(size, size));
    }

    // "puni.sh/api/repository/veyn" and "love.puni.sh/ment.json" give "veyn" and "ment"
    private static string PunishName(string url) => url.TrimEnd('/').Split('/')[^1].Replace(".json", string.Empty);

    private void DrawInstalledSourceBadge(InstallSource source, string punishUrl = punishRepoURL, bool installed = true) {
        if (source == InstallSource.None) {
            return;
        }

        var (logoUrl, tip) = source switch {
            InstallSource.GitHub => (githubLogo, "Installed from GitHub Repository"),
            InstallSource.Punish => (punishLogo, $"{(installed ? "Installed" : "Available")} from Punish Repo ({PunishName(punishUrl)})"),
            _ => (dalamudLogo, "Installed from Dalamud Official / Developer Plugin")
        };

        var wrap = Repo.GetRepoIconWrap(logoUrl);
        if (wrap == null) {
            return;
        }

        var iconSize = ImGui.GetTextLineHeight();
        ImGui.Image(wrap.Handle, new Vector2(iconSize, iconSize));

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip(tip);
        }

        ImGui.SameLine(0f, 6f);
    }

    private static bool IsOfficialPluginEntry(RepositoryEntry entry) {
        return !string.IsNullOrWhiteSpace(entry.OfficialIconUrl) || (entry.OfficialDownloadCount.HasValue && entry.OfficialDownloadCount.Value > 0);
    }

    private static void DrawOutlinedWrench(Vector2 boxMin, Vector2 boxMax, Vector4 fillColour) {
        var glyph = FontAwesomeIcon.Wrench.ToIconString();
        var handle = Svc.PluginInterface.UiBuilder.IconFontHandle;
        const float stroke = 1.5f;

        Vector2[] offsets = [
            new(-stroke, -stroke), new(0f, -stroke), new(stroke, -stroke), new(-stroke, 0f), new(stroke, 0f), new(-stroke, stroke), new(0f, stroke), new(stroke, stroke)
        ];

        Vector2 glyphSize;

        using (handle.Push()) {
            glyphSize = ImGui.CalcTextSize(glyph);
        }

        var pos = new Vector2(boxMin.X + ((boxMax.X - boxMin.X) - glyphSize.X) * 0.5f - 0.5f, boxMin.Y + ((boxMax.Y - boxMin.Y) - glyphSize.Y) * 0.5f - 1.5f);
        var drawList = ImGui.GetWindowDrawList();
        var outline = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f));

        using var lockedFont = handle.Lock();

        foreach (var offset in offsets) {
            drawList.AddText(lockedFont.ImFont, ImGui.GetFontSize(), pos + offset, outline, glyph);
        }

        drawList.AddText(lockedFont.ImFont, ImGui.GetFontSize(), pos, ImGui.ColorConvertFloat4ToU32(fillColour), glyph);
    }

    private static void DrawCardSurface(ImDrawListPtr drawList, Vector2 min, Vector2 max, float? rounding = null) {
        drawList.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.12f, 0.08f, 0.19f, 1f)), rounding ?? ImGui.GetStyle().FrameRounding);
        drawList.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.30f, 0.65f, 0.35f)), rounding ?? ImGui.GetStyle().FrameRounding, ImDrawFlags.None, 1f);
    }

    private void DrawRepository() {
        RefreshRepoState();
        Repo.EnsureRepoLoaded();

        SectionHeader("Repository");
        Text("Below is a list of all of the plugins I work on (that are public). This way, you may just have a look at any plugin I own in a few clicks, or directly install them without having to deal with Dalamud's Installer.");
        Text("The list is automatically synced from both GitHub and Punish so you're always up-to-date with the latest version of my plugins; add the repositories once, then install from here or the Plugin Installer.");
        Gap();

        var style = ImGui.GetStyle();
        var scrollbarPad = ImGui.GetScrollMaxY() > 0f ? style.ScrollbarSize + 4f : 0f;
        var availableWidth = Math.Max(180f, ImGui.GetContentRegionAvail().X - scrollbarPad);
        var pad = new Vector2(14f, 12f);
        var drawList = ImGui.GetWindowDrawList();

        var lineHeight = ImGui.GetTextLineHeight();
        var bannerText = "Dalamud Settings > Experimental > Custom Plugin Repositories: paste the URL, press + and save. After that, every plugin below shows up in the Plugin Installer.";
        var bannerWrapW = Math.Max(120f, availableWidth - pad.X * 2f);
        var bannerTextH = ImGui.CalcTextSize(bannerText, false, bannerWrapW).Y;
        var bannerH = pad.Y * 2f + lineHeight + bannerTextH + Widgets.ButtonHeight + style.ItemSpacing.Y * 4f;

        var bannerTopLeft = ImGui.GetCursorScreenPos();
        var bannerBottomRight = new Vector2(bannerTopLeft.X + availableWidth, bannerTopLeft.Y + bannerH);

        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(bannerTopLeft + pad);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + bannerWrapW);

        ImGui.TextColored(Theme.Accent, "Add the Repositories");
        ImGui.Spacing();
        ImGui.TextWrapped(bannerText);
        ImGui.Spacing();

        var quarter = (bannerWrapW - style.ItemSpacing.X * 3f) / 4f;
        var size = new Vector2(quarter, Widgets.ButtonHeight);
        var addedRepos = (DateTime.UtcNow - _repoCopied).TotalSeconds < 2.5;
        var hasBothRepos = _hasBothRepos;
        var showAdded = hasBothRepos || addedRepos;

        ImGui.BeginDisabled(hasBothRepos);
        if (Widgets.IconButton("repocopy", showAdded ? FontAwesomeIcon.Check : FontAwesomeIcon.PlusCircle, showAdded ? "Added" : "Add Repos", size, Theme.Primary)) {
            if (!DalamudReflector.HasRepo(repoURL)) {
                DalamudReflector.AddRepo(repoURL, enabled: true);
            }

            if (!DalamudReflector.HasRepo(punishRepoURL)) {
                DalamudReflector.AddRepo(punishRepoURL, enabled: true);
            }

            DalamudReflector.SaveDalamudConfig();
            DalamudReflector.ReloadPluginMasters();

            ImGui.SetClipboardText(repoURL);
            _repoCopied = DateTime.UtcNow;
            _repoStateAt = 0;
        }

        ImGui.EndDisabled();

        ImGui.SameLine();

        if (Widgets.IconButton("reposettings", FontAwesomeIcon.Cog, "Settings", size, Theme.Primary)) {
            Repo.ToggleSettings();
        }

        ImGui.SameLine();

        if (Widgets.IconButton("repoinstaller", FontAwesomeIcon.PuzzlePiece, "Installer", size, Theme.Primary)) {
            Repo.ToggleInstaller(null);
        }

        ImGui.SameLine();

        bool fetching;
        lock (Repo.SyncRoot) {
            fetching = Repo.IsFetching;
        }

        using (ImRaii.Disabled(fetching)) {
            if (Widgets.IconButton("reporefresh", FontAwesomeIcon.Sync, fetching ? "Syncing..." : "Refresh", size, Theme.Dark)) {
                Repo.EnsureRepoLoaded(force: true);
            }
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        drawList.ChannelsSetCurrent(0);
        DrawCardSurface(drawList, bannerTopLeft, bannerBottomRight);
        drawList.ChannelsMerge();

        ImGui.SetCursorScreenPos(bannerTopLeft with { Y = bannerBottomRight.Y + style.ItemSpacing.Y * 2f });
        ImGui.Dummy(new Vector2(availableWidth, 1f));

        List<RepositoryEntry> entries;
        bool isFetching;
        string? error;
        lock (Repo.SyncRoot) {
            entries = Repo.Entries.ToList();
            isFetching = Repo.IsFetching;
            error = Repo.ErrorMessage;
        }

        if (isFetching && entries.Count == 0) {
            ImGui.TextColored(Theme.Muted, "Loading repository manifest...");
            return;
        }

        if (entries.Count == 0 && !string.IsNullOrEmpty(error)) {
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Couldn't load repo.json: {error}");
            return;
        }

        const float logoSize = 72f;
        const float logoLeftPad = 6f;
        const float sepGap = 18f;
        var cardInnerW = Math.Max(160f, availableWidth - pad.X * 2f);
        var textColW = Math.Max(120f, cardInnerW - logoLeftPad - logoSize - sepGap * 2f - 1f);

        for (var i = 0; i < entries.Count; i++) {
            var repoEntry = entries[i];
            var blurb = !string.IsNullOrWhiteSpace(repoEntry.Punchline) ? repoEntry.Punchline! : (repoEntry.Description ?? string.Empty);
            var version = repoEntry.AssemblyVersion ?? string.Empty;
            var authorLabel = FormatAuthorLabel(repoEntry.Author);
            var matchKey = RepositoryClient.GetPluginMatch(repoEntry);
            var isInstalling = Repo.Installing.Contains(matchKey);

            var matchingInstalled = _installedSnapshot.Where(installed => string.Equals(installed.InternalName, repoEntry.InternalName, StringComparison.OrdinalIgnoreCase)).ToList();

            var repoSource = RepositoryClient.GetInstalledRepoSource(repoEntry, matchingInstalled);
            var hasEnabledDevPlugin = matchingInstalled.Any(installed => RepositoryClient.IsDevPlugin(installed) && installed.IsLoaded);
            var installedPlugin = matchingInstalled.FirstOrDefault(installed => !RepositoryClient.IsDevPlugin(installed));
            var isAnyInstalled = matchingInstalled.Count > 0;
            var isAnyEnabled = matchingInstalled.Any(installed => installed.IsLoaded);

            using var id = ImRaii.PushId(repoEntry.InternalName.Length > 0 ? repoEntry.InternalName : repoEntry.Name + i);

            var cardTopLeft = ImGui.GetCursorScreenPos();
            var contentStart = new Vector2(cardTopLeft.X + pad.X, cardTopLeft.Y + pad.Y);
            var logoStartX = contentStart.X + logoLeftPad;
            var sepX = logoStartX + logoSize + sepGap;
            var rightStart = new Vector2(sepX + sepGap, contentStart.Y);

            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);

            ImGui.SetCursorScreenPos(rightStart);
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + textColW);

            var installedFrom = matchingInstalled.OrderByDescending(installed => installed.IsLoaded).Select(installed => RepositoryClient.GetInstalledFromURL(installed)).FirstOrDefault();
            DrawInstalledSourceBadge(repoSource, installedFrom ?? punishRepoURL, isAnyInstalled);

            var exposed = matchingInstalled.FirstOrDefault(installed => installed.IsLoaded);
            var hasAnyUi = exposed != null && (exposed.HasConfigUi || exposed.HasMainUi);

            if (hasAnyUi) {
                var shiftHeld = ImGui.GetIO().KeyShift;
                ImGui.TextColored(Theme.Accent, repoEntry.Name);

                if (ImGui.IsItemHovered()) {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    var hint = shiftHeld ? (exposed!.HasMainUi ? "Click to open Main Window" : "Click to open Settings") : (exposed!.HasConfigUi ? "Click to open Settings (Hold Shift for Main Window)" : "Click to open Main Window");
                    ImGui.SetTooltip(hint);
                }

                if (ImGui.IsItemClicked()) {
                    if (!RepositoryClient.TryOpenExposedPluginUI(exposed!, useMainUI: shiftHeld)) {
                        Svc.Commands.ProcessCommand("/xlplugins");
                    }
                }
            } else {
                ImGui.TextUnformatted(repoEntry.Name);
            }

            if (version.Length > 0) {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, $"v{version}");
            }

            var repoDownloads = repoEntry.DownloadCount ?? 0;
            var punishDownloads = repoEntry.PunishDownloadCount ?? 0;
            var officialDownloads = repoEntry.OfficialDownloadCount ?? 0;
            var totalDl = repoDownloads + punishDownloads + officialDownloads;

            if (totalDl > 0) {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, "•");
                ImGui.SameLine();

                using (Svc.PluginInterface.UiBuilder.IconFontHandle.Push()) {
                    ImGui.TextColored(Theme.Accent, FontAwesomeIcon.Download.ToIconString());
                }

                ImGui.SameLine(0f, 4f);
                ImGui.TextColored(Theme.Muted, $"{totalDl:N0}");

                if (ImGui.IsItemHovered()) {
                    using var dlTooltip = ImRaii.Tooltip();

                    if (repoEntry.DownloadCount.HasValue) {
                        ImGui.TextUnformatted($"Repository: {repoDownloads:N0}");
                    }

                    if (repoEntry.PunishDownloadCount.HasValue) {
                        ImGui.TextUnformatted($"Punish Repo ({PunishName(punishRepoURL)}): {punishDownloads:N0}");
                    }

                    if (repoEntry.OfficialDownloadCount.HasValue) {
                        ImGui.TextUnformatted($"Dalamud: {officialDownloads:N0}");
                    }
                }
            }

            if (authorLabel.Length > 0) {
                ImGui.TextColored(Theme.Muted, authorLabel);
            }

            ImGui.Spacing();
            ImGui.TextWrapped(blurb);
            ImGui.Spacing();

            var devSlotSize = new Vector2(Widgets.ButtonHeight, Widgets.ButtonHeight);
            var devIconReserveW = hasEnabledDevPlugin ? devSlotSize.X + style.ItemSpacing.X : 0f;
            var usableButtonRowW = Math.Max(80f, textColW - devIconReserveW);
            var half = (usableButtonRowW - style.ItemSpacing.X) * 0.5f;
            var buttonSize = new Vector2(Math.Min(half, 190f), Widgets.ButtonHeight);

            if (isAnyEnabled || installedPlugin != null || isAnyInstalled) {
                var shiftHeld = ImGui.GetIO().KeyShift;
                var installedButtonText = isAnyEnabled ? "Installed" : "Disabled";
                var buttonColor = isAnyEnabled ? Theme.Dark : new Vector4(0.25f, 0.25f, 0.28f, 1f);

                if (Widgets.IconButton("installed", isAnyEnabled ? FontAwesomeIcon.Check : FontAwesomeIcon.Ban, installedButtonText, buttonSize, buttonColor)) {
                    if (exposed != null && (exposed.HasConfigUi || exposed.HasMainUi)) {
                        RepositoryClient.TryOpenExposedPluginUI(exposed, useMainUI: shiftHeld);
                    } else {
                        Repo.ToggleInstaller(repoEntry.Name);
                    }
                }

                if (ImGui.IsItemHovered()) {
                    if (exposed != null && (exposed.HasConfigUi || exposed.HasMainUi)) {
                        var hint = shiftHeld ? (exposed.HasMainUi ? "Click to open Main Window" : "Click to open Settings") : (exposed.HasConfigUi ? "Click to open Settings (Hold Shift for Main Window)" : "Click to open Main Window");
                        ImGui.SetTooltip(hint);
                    } else {
                        ImGui.SetTooltip(isAnyEnabled ? "Plugin is installed and loaded." : "Plugin is installed but disabled.");
                    }
                }
            } else {
                using (ImRaii.Disabled(isInstalling)) {
                    if (Widgets.IconButton("install", FontAwesomeIcon.Download, isInstalling ? "Installing..." : "Install", buttonSize, Theme.Primary)) {
                        if (ImGui.GetIO().KeyShift) {
                            _ = Repo.InstallPluginWithFallback(repoEntry);
                        } else {
                            Repo.ToggleInstaller(repoEntry.Name);
                        }
                    }
                }

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip("Opens the Plugin Installer. Hold Shift to install directly.");
                }
            }

            ImGui.SameLine();

            using (ImRaii.Disabled(string.IsNullOrWhiteSpace(repoEntry.RepoUrl))) {
                if (Widgets.IconButton("github", FontAwesomeIcon.ExternalLinkAlt, "GitHub", buttonSize, Theme.Dark)) {
                    OpenUrl(repoEntry.RepoUrl!);
                }
            }

            if (hasEnabledDevPlugin) {
                ImGui.SameLine();
                var wrenchMin = ImGui.GetCursorScreenPos();
                ImGui.Dummy(devSlotSize);
                DrawOutlinedWrench(wrenchMin, wrenchMin + devSlotSize, new Vector4(0.75f, 0.45f, 1f, 1f));

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip("Developer plugin version is enabled.");
                }
            }

            ImGui.PopTextWrapPos();
            ImGui.EndGroup();

            var rightBottom = ImGui.GetItemRectMax().Y;
            var contentH = Math.Max(logoSize, rightBottom - contentStart.Y) + 4f;
            var cardBottom = contentStart.Y + contentH + pad.Y;

            ImGui.SetCursorScreenPos(new Vector2(logoStartX, contentStart.Y + (contentH - logoSize) * 0.5f));
            DrawPluginLogo(repoEntry, logoSize);

            drawList.ChannelsSetCurrent(0);
            DrawCardSurface(drawList, cardTopLeft, new Vector2(cardTopLeft.X + availableWidth, cardBottom));

            drawList.AddLine(
                new Vector2(sepX, contentStart.Y + 2f),
                new Vector2(sepX, contentStart.Y + contentH - 2f),
                ImGui.GetColorU32(ImGuiCol.Border),
                1f
            );

            drawList.ChannelsMerge();

            ImGui.SetCursorScreenPos(cardTopLeft with { Y = cardBottom + style.ItemSpacing.Y });
            ImGui.Dummy(new Vector2(availableWidth, 1f));
        }
    }
}
