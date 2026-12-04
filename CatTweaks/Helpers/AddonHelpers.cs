using ECommons;

using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CatTweaks.Helpers;

internal static unsafe class AddonHelpers {
    internal static bool TryGet(string name, out AtkUnitBase* addon) => GenericHelpers.TryGetAddonByName(name, out addon);

    internal static bool Ready(string name, out AtkUnitBase* addon) => TryGet(name, out addon) && addon->IsVisible && GenericHelpers.IsAddonReady(addon);

    internal static bool Visible(string name) => TryGet(name, out var addon) && addon->IsVisible;
}
