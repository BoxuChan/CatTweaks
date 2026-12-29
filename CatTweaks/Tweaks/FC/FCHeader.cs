using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

using ECommons.DalamudServices;

using FFXIVClientStructs.FFXIV.Client.UI.Info;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class FCBuffsTweak {
    private string _nameFC = "";
    private readonly HashSet<ulong> _crest = new();
    private long _standingCheck;
    private static List<(string Name, byte Id)>? _standingNames;
    private string _tagFC = "";
    private long _nameCheck;

    private static string GetWindowName(string tag) {
        if (tag.Length == 0 || !AddonHelpers.Ready("FreeCompany", out var window)) {
            return "";
        }

        var texts = new List<(string Text, float X, float Y)>();
        CollectTexts(&window->UldManager, texts, 0);

        var marker = texts.FirstOrDefault(node => node.Text.Contains(tag) && node.Text.Length <= tag.Length + 6);
        if (marker.Text == null) {
            return "";
        }

        var split = marker.Text.IndexOf('\u00AB');
        if (split > 0) {
            return marker.Text[..split].Trim();
        }

        return texts.Where(node => node.X < marker.X && Math.Abs(node.Y - marker.Y) <= 14f && node.Text.Length <= 20).OrderByDescending(node => node.X).FirstOrDefault().Text ?? "";
    }

    private void TrackCrest() {
        var proxy = InfoProxyFreeCompany.Instance();

        if (_charId == 0 || proxy == null || proxy->Id == 0 || !_crest.Add(_charId)) {
            return;
        }

        var page = $"https://na.finalfantasyxiv.com/lodestone/freecompany/{proxy->Id}/";
        var folder = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "fcbuffs");
        var charId = _charId;

        Task.Run(() => {
            try {
                using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                web.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 CatTweaks");

                var html = web.GetStringAsync(page).Result;
                var emblem = Regex.Match(html, "entry__freecompany__crest__image.*?</div>", RegexOptions.Singleline).Value;
                var layers = Regex.Matches(emblem, "<img[^>]+src=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToList();

                var width = 0;
                var height = 0;
                byte[] picture = [];

                foreach (var url in layers) {
                    using var wrap = Svc.Texture.CreateFromImageAsync(web.GetByteArrayAsync(url).Result).Result;
                    var (spec, pixels) = Svc.TextureReadback.GetRawImageAsync(wrap, new TextureModificationArgs { DxgiFormat = 28 }, true).Result;

                    if (picture.Length == 0) {
                        width = spec.Width;
                        height = spec.Height;
                        picture = new byte[width * height * 4];
                    }

                    for (var i = 0; i < width * height; i++) {
                        var from = i / width * spec.Pitch + i % width * 4;
                        var to = i * 4;
                        var alpha = pixels[from + 3] / 255f;
                        var under = picture[to + 3] / 255f * (1f - alpha);
                        var total = alpha + under;

                        for (var colour = 0; colour < 3 && total > 0f; colour++) {
                            picture[to + colour] = (byte) ((pixels[from + colour] * alpha + picture[to + colour] * under) / total);
                        }

                        picture[to + 3] = (byte) (total * 255f);
                    }

                    if (!new Uri(url).Segments[^1].StartsWith('F')) {
                        continue;
                    }

                    var outside = new Stack<int>(Enumerable.Range(0, width * height).Where(i => i < width || i >= width * (height - 1) || i % width == 0 || i % width == width - 1));
                    var seen = new HashSet<int>();

                    while (outside.TryPop(out var spot)) {
                        if (spot < 0 || spot >= width * height || !seen.Add(spot)) {
                            continue;
                        }

                        var at = spot / width * spec.Pitch + spot % width * 4;
                        var grey = pixels[at + 3] < 128 ? (byte) 64 : pixels[at];

                        if (grey > 80) {
                            continue;
                        }

                        Array.Clear(picture, spot * 4, 3);
                        picture[spot * 4 + 3] = (byte) Math.Clamp((64 - grey) * 4, 0, 255);

                        if (grey <= 8) {
                            continue;
                        }

                        outside.Push(spot - width);
                        outside.Push(spot + width);

                        if (spot % width > 0) {
                            outside.Push(spot - 1);
                        }

                        if (spot % width < width - 1) {
                            outside.Push(spot + 1);
                        }
                    }
                }

                if (picture.Length == 0) {
                    return;
                }

                var png = Svc.TextureReadback.GetSupportedImageEncoderInfos().First(info => info.Extensions.Any(type => type.EndsWith("png", StringComparison.OrdinalIgnoreCase))).ContainerGuid;

                Directory.CreateDirectory(folder);
                Svc.TextureReadback.SaveToFileAsync(Svc.Texture.CreateFromRaw(RawImageSpecification.Rgba32(width, height), picture), png, Path.Combine(folder, $"emblem_{charId}.png")).Wait();
            } catch (Exception e) {
                Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't get the FC emblem from the Lodestone.");
            }
        });
    }

    private byte ReadStanding() {
        _standingNames ??= Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCReputation>()!.Where(row => row.RowId > 0 && row.Name.ExtractText().Length > 0).Select(row => (Name: CleanText(row.Name.ExtractText()), Id: (byte) row.RowId)).OrderByDescending(entry => entry.Name.Length).ToList();
        foreach (var name in TabAddons.Prepend("FreeCompany")) {
            if (!AddonHelpers.Ready(name, out var window)) {
                continue;
            }

            var texts = new List<(string Text, float X, float Y)>();
            CollectTexts(&window->UldManager, texts, 0);

            foreach (var node in texts.Where(node => node.Text.Length <= 48)) {
                foreach (var (standing, id) in _standingNames) {
                    if (Regex.IsMatch(node.Text, $@"(?<!\w){Regex.Escape(standing)}(?!\w)", RegexOptions.IgnoreCase)) {
                        return id;
                    }
                }
            }
        }

        return 0;
    }

    private void TrackStanding() {
        var tick = Environment.TickCount64;
        if (_charId == 0 || tick - _standingCheck < (_standing == 0 ? 0 : 10000)) {
            return;
        }

        _standingCheck = tick;
        var standing = ReadStanding();

        if (standing != 0 && standing != _standing) {
            _standing = standing;
            Stored(true);
        }
    }

    private void TrackName() {
        TrackCrest();
        TrackStanding();

        var tick = Environment.TickCount64;
        var proxy = InfoProxyFreeCompany.Instance();
        var player = Svc.Objects.LocalPlayer;

        if (tick - _nameCheck < 1000 || proxy == null || proxy->Id == 0 || player == null) {
            return;
        }

        _nameCheck = tick;
        var tag = player.CompanyTag.TextValue;
        var name = proxy->NameString;

        if (string.IsNullOrEmpty(name)) {
            name = GetWindowName(tag);
        }

        if (!string.IsNullOrEmpty(name) && (name != _nameFC || tag != _tagFC)) {
            _nameFC = name;
            _tagFC = tag;
            Stored(true);
        }
    }

    private void DrawHeader() {
        if (_nameFC.Length == 0) {
            ImGui.TextColored(Theme.Muted, "Your Free Company shows up here once Cat has seen it. Log in on a character that's in one.");
            return;
        }

        var details = new List<string>();

        if (_rank > 0) {
            details.Add($"Rank {_rank}");
        }

        if (_credits > 0) {
            details.Add($"{_credits:N0} credits");
        }

        var padding = 10f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var folder = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "fcbuffs");

        var textHeight = ImGui.GetTextLineHeightWithSpacing() + ImGui.GetTextLineHeight();
        var height = textHeight + padding * 2f;

        var emblem = Path.Combine(folder, $"emblem_{_charId}.png");
        var hasEmblem = File.Exists(emblem);
        var textStart = padding + (hasEmblem ? textHeight + padding * 2f + 1f : 0f);

        var title = _tagFC.Length > 0 ? $"{_nameFC}  \u00AB{_tagFC}\u00BB" : _nameFC;
        var company = _grandCompany is >= 1 and <= 3 ? GrandCompanies[_grandCompany] : string.Empty;

        if (company.Length > 0 && _standing != 0 && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCReputation>()!.GetRowOrDefault(_standing) is { } reputation) {
            company += $" ({CleanText(reputation.Name.ExtractText())})";
        }
        var line = string.Join("   \u2022   ", details);

        if (company.Length > 0 && line.Length > 0) {
            line += "   \u2022   ";
        }

        var lineWidth = ImGui.CalcTextSize(line).X + (company.Length > 0 ? ImGui.CalcTextSize(company).X : 0f);
        var width = MathF.Min(textStart + MathF.Max(ImGui.CalcTextSize(title).X, lineWidth) + padding, ImGui.GetContentRegionAvail().X);

        start.X += MathF.Max(0f, (ImGui.GetContentRegionAvail().X - width) / 2f);

        draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.05f)), 6f);

        if (hasEmblem) {
            var corner = start + new Vector2(padding, padding);

            if (Svc.Texture.GetFromFile(emblem).GetWrapOrDefault() is { } picture) {
                draw.AddImage(picture.Handle, corner, corner + new Vector2(textHeight));
            }

            var lineX = corner.X + textHeight + padding;
            draw.AddLine(new Vector2(lineX, start.Y + padding), new Vector2(lineX, start.Y + height - padding), ImGui.GetColorU32(ImGuiCol.Border), 1f);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(textStart, padding));
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Accent, title);

        if (line.Length > 0) {
            ImGui.TextColored(Theme.Muted, line);
        }

        if (company.Length > 0) {
            if (line.Length > 0) {
                ImGui.SameLine(0f, 0f);
            }

            ImGui.TextColored(Theme.Muted, company);
        }

        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
    }
}
