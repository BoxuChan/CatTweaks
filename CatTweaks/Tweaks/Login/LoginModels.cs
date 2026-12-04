using System;
using System.Collections.Generic;

using Newtonsoft.Json;

using CatTweaks.Helpers;

namespace CatTweaks.Tweaks.Login;

public enum LoginLayout { ByRegion = 0, CustomOrder, CustomGroups }

public sealed class CharGroup {
    public string Name { get; set; } = "New Group";
    public List<CharRef> Members { get; set; } = new();
}

public sealed class CharRef {
    public ulong ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public ushort HomeWorld { get; set; }
    public DateTime? LastLogin { get; set; }

    public string Key => ContentId != 0 ? $"cid{ContentId:X}" : $"{Name}@{HomeWorld}";

    public bool Same(CharRef other) => ContentId != 0 && other.ContentId != 0 ? ContentId == other.ContentId : Name == other.Name && HomeWorld == other.HomeWorld;
    public string Label => $"{Name}@{WorldInfo.GetWorldName(HomeWorld)}";
}
