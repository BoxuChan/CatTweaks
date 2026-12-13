using System;

using ECommons.DalamudServices;

namespace CatTweaks.Helpers;

internal sealed class AdaptiveWait {
    private readonly double _minMs;
    private readonly double _maxMs;
    private readonly Action<double>? _persist;
    private double _currentMs;
    private double _savedMs;

    internal AdaptiveWait(double minMs, double maxMs, double savedMs = 0, Action<double>? persist = null) {
        _minMs = minMs;
        _maxMs = maxMs;
        _persist = persist;
        _currentMs = savedMs >= minMs && savedMs <= maxMs ? savedMs : maxMs;
        _savedMs = _currentMs;
    }

    internal double Ms {
        get {
            var frameScale = Math.Max(1.0, Svc.Framework.UpdateDelta.TotalMilliseconds / 20.0);
            return Math.Clamp(_currentMs * frameScale, _minMs, _maxMs * 2);
        }
    }

    internal void Succeeded(double tookMs) {
        var target = Math.Clamp(tookMs * 2 + 300, _minMs, _maxMs);
        _currentMs = _currentMs * 0.5 + target * 0.5;
        Persist();
    }

    internal void Failed() {
        _currentMs = Math.Min(_maxMs, _currentMs * 1.5);
        Persist();
    }

    private void Persist() {
        if (_persist != null && Math.Abs(_currentMs - _savedMs) >= 150) {
            _savedMs = _currentMs;
            _persist(_currentMs);
        }
    }
}
