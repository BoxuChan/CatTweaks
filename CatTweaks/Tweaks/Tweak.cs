using System;

using Dalamud.Interface;

namespace CatTweaks.Tweaks;

internal abstract class Tweak : IDisposable {
    protected readonly Config Config;
    private readonly Action _save;

    protected Tweak(Config config, Action save) {
        Config = config;
        _save = save;
    }

    internal abstract string Id { get; }
    internal abstract string Name { get; }
    internal abstract FontAwesomeIcon Icon { get; }
    internal abstract bool Enabled { get; set; }
    internal virtual bool WorkInProgress => false;
    internal bool Active => Config.IsEnabled && Enabled;

    internal abstract void DrawSettings();
    protected void Save() => _save();
    public virtual void Dispose() { }
}
