using Majik.Core.Cards;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    // CR 613.2a: index copy effects by the permanent receiving the copiable values.
    // Keep registration order for copies with equal timestamps.
    private Dictionary<Permanent, List<DefinedEffect>>? _copiesByAnchor;
    private List<ContinuousEffect>? _effectsWithoutSnapshots;
    private int _otherCopyEffects;

    // Readers that group by layer can visit the global effects and then just
    // this permanent's snapshots. Keep the original enumeration when a copy
    // effect outside the index could need its registration-order tie broken.
    private bool GetNonSnapshotEffects(out List<ContinuousEffect> effects)
    {
        effects = _otherCopyEffects == 0 && _effectsWithoutSnapshots is not null
            ? _effectsWithoutSnapshots : _effects;
        return !ReferenceEquals(effects, _effects);
    }

    internal IReadOnlyList<ContinuousEffect> EffectsWithoutSnapshots
    {
        get
        {
            GetNonSnapshotEffects(out var effects);
            return effects;
        }
    }

    internal IReadOnlyList<DefinedEffect> CopyEffectsOn(Permanent permanent) =>
        _copiesByAnchor is not null && _copiesByAnchor.TryGetValue(permanent, out var copies)
            ? copies : Array.Empty<DefinedEffect>();

    // An effect never changes its layer or its anchor, and applies to its anchor alone, so it
    // leaves the index where it came in. What it copies is bound later in a simulated game.
    private static Permanent? SnapshotOn(ContinuousEffect effect) =>
        effect is DefinedEffect { Layer: Layer.Copy, Anchor: { } anchor } ? anchor : null;

    private void TrackCopyEffect(ContinuousEffect effect)
    {
        if (SnapshotOn(effect) is not { } anchor)
        {
            if (effect.Layer == Layer.Copy) _otherCopyEffects++;
            _effectsWithoutSnapshots?.Add(effect);
            return;
        }

        // The first snapshot has just been appended to the registry.
        _effectsWithoutSnapshots ??= _effects.GetRange(0, _effects.Count - 1);
        _copiesByAnchor ??= new(ReferenceEqualityComparer.Instance);
        if (!_copiesByAnchor.TryGetValue(anchor, out var copies))
        {
            copies = [];
            _copiesByAnchor.Add(anchor, copies);
        }
        copies.Add((DefinedEffect)effect);
    }

    private void UntrackCopyEffect(ContinuousEffect effect)
    {
        if (SnapshotOn(effect) is null) _effectsWithoutSnapshots?.Remove(effect);
        ForgetCopyEffect(effect);
    }

    private void UntrackCopyEffects(List<ContinuousEffect> dropped)
    {
        if (_effectsWithoutSnapshots is { } others && dropped.Count > 0)
        {
            var gone = new HashSet<ContinuousEffect>(dropped, ReferenceEqualityComparer.Instance);
            others.RemoveAll(gone.Contains);
        }
        foreach (var effect in dropped) ForgetCopyEffect(effect);
    }

    private void ForgetCopyEffect(ContinuousEffect effect)
    {
        if (SnapshotOn(effect) is not { } anchor)
        {
            if (effect.Layer == Layer.Copy) _otherCopyEffects--;
            return;
        }
        if (_copiesByAnchor is null || !_copiesByAnchor.TryGetValue(anchor, out var copies)) return;
        copies.Remove((DefinedEffect)effect);
        if (copies.Count == 0) _copiesByAnchor.Remove(anchor);
    }
}
