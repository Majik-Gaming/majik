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

    internal IReadOnlyList<DefinedEffect> CopyEffectsOn(Permanent permanent) =>
        _copiesByAnchor is not null && _copiesByAnchor.TryGetValue(permanent, out var copies)
            ? copies : Array.Empty<DefinedEffect>();

    private void TrackCopyEffect(ContinuousEffect effect)
    {
        if (effect is not DefinedEffect { Layer: Layer.Copy, Anchor: { } anchor } copy)
        {
            if (effect.Layer == Layer.Copy) _otherCopyEffects++;
            _effectsWithoutSnapshots?.Add(effect);
            return;
        }

        if (copy.Copy is null)
        {
            _otherCopyEffects++;
            _effectsWithoutSnapshots?.Add(effect);
        }
        else
        {
            // The first snapshot has just been appended to the registry.
            _effectsWithoutSnapshots ??= _effects.GetRange(0, _effects.Count - 1);
        }

        _copiesByAnchor ??= new(ReferenceEqualityComparer.Instance);
        if (!_copiesByAnchor.TryGetValue(anchor, out var copies))
        {
            copies = [];
            _copiesByAnchor.Add(anchor, copies);
        }
        copies.Add(copy);
    }

    private void UntrackCopyEffect(ContinuousEffect effect)
    {
        if (effect is not DefinedEffect { Layer: Layer.Copy, Anchor: not null, Copy: not null })
        {
            if (effect.Layer == Layer.Copy) _otherCopyEffects--;
            _effectsWithoutSnapshots?.Remove(effect);
        }

        if (effect is not DefinedEffect { Layer: Layer.Copy, Anchor: { } anchor } copy
            || _copiesByAnchor is null || !_copiesByAnchor.TryGetValue(anchor, out var copies)) return;
        copies.Remove(copy);
        if (copies.Count == 0) _copiesByAnchor.Remove(anchor);
    }
}
