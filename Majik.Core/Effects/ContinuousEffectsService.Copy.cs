using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    // CR 613.2a: index copy effects by the permanent receiving the copiable values.
    // Keep registration order for copies with equal timestamps.
    private Dictionary<Permanent, List<DefinedEffect>>? _copiesByAnchor;
    private List<ContinuousEffect>? _effectsWithoutSnapshots;
    private int _otherCopyEffects;
    private HashSet<DefinedEffect>? _nonlocalSnapshots;
    private Dictionary<DefinedEffect, RuleKeyword>? _snapshotKeywords;

    // CR 613.2a, 613.1f. The indexed token snapshots and intrinsic markers cover
    // copiable text. Effects that might supply a keyword use the normal layer read.
    internal bool MayHaveRuleKeyword(IReadOnlyList<Player> players, RuleKeyword keywords)
    {
        for (var i = 0; i < players.Count; i++)
            if (players[i].Zones.Battlefield is not Zones.Zone battlefield || battlefield.MaySupplyRuleKeyword(keywords))
                return true;

        if (_otherCopyEffects > 0) return true;
        if (_snapshotKeywords is { } copied)
            foreach (var (effect, possible) in copied)
                if ((possible & keywords) != 0 && effect.Anchor is { IsPresentOnBattlefield: true }) return true;

        GetNonSnapshotEffects(out var effects);
        foreach (var effect in effects)
        {
            if (!effect.ChangesCharacteristics) continue;
            if (effect is not IDefinedEffect defined)
            {
                if (effect.Layer == Layer.Abilities || effect.GrantsAbilitiesBeforeItsLayer) return true;
                continue;
            }
            foreach (var part in defined.Def.Parts)
            {
                if ((part.Changes & CharacteristicSet.Abilities) == 0) continue;
                if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                {
                    foreach (var ability in grant.Added)
                        if (ability is AbilityDef.Static || (RuleKeywords.Of(ability.NameAsKeyword) & keywords) != 0)
                            return true;
                }
                else if (part is not LayerPart.Abilities) return true;
            }
        }
        return false;
    }

    // A copy with its own static abilities can influence a different entrant (CR 614.12).
    internal IReadOnlyCollection<DefinedEffect> NonlocalSnapshots =>
        _nonlocalSnapshots is { } snapshots ? snapshots : Array.Empty<DefinedEffect>();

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

    // CR 613.2a, 707.2. With no competing layer writers, the immutable snapshot
    // already supplies a one-face token's type line and printed P/T.
    private CopySpec? IndependentTokenSnapshot(Permanent permanent, Layer through)
    {
        if (_otherCopyEffects != 0 || !permanent.IsPresentOnBattlefield || permanent.IsFaceDown
            || CopyEffectsOn(permanent) is not [var effect]
            || effect.Copy is not { IsLocalTokenSnapshot: true, Values.Spec: { } spec }
            || !effect.IsLive()) return null;

        EffectWalks++;
        foreach (var other in _effectsWithoutSnapshots!)
            if (other.ChangesCharacteristics && (other.Layer <= through || other.GrantsAbilitiesBeforeItsLayer)
                && CanWriteCharacteristicsOf(other, permanent))
                return null;
        return spec.Values.Is(CardType.Creature) || spec.Values.Is(CardType.Kindred) ? spec : null;
    }

    // CR 611.2c, 611.3a. These effects can only change their bound object or
    // their own source. Copy snapshots can also supply new static abilities.
    internal static bool CanWriteCharacteristicsOf(ContinuousEffect effect, Permanent recipient)
    {
        if (effect is DefinedEffect { Anchor: { } anchor, Copy: null })
            return ReferenceEquals(anchor, recipient);
        if (effect is DefinedStaticEffect { Def.Affects: Targeting.SourceSelector, StaticAbilityOf: { } source })
            return ReferenceEquals(source, recipient);
        return true;
    }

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
        var snapshot = (DefinedEffect)effect;
        copies.Add(snapshot);
        RefreshCopyContents(snapshot);
    }

    private void RefreshCopyContents(DefinedEffect snapshot)
    {
        if (snapshot.Copy is { IsLocalTokenSnapshot: true }) _nonlocalSnapshots?.Remove(snapshot);
        else (_nonlocalSnapshots ??= new(ReferenceEqualityComparer.Instance)).Add(snapshot);

        // During a game copy the behaviour can be bound after registration.
        // If its values are not available yet, keep the lookup conservative.
        var keywords = snapshot.Copy is { Values: { } values } gifts
            ? SnapshotKeywords(values) | (gifts.OtherFace is { } other ? SnapshotKeywords(other.Values) : RuleKeyword.None)
            : RuleKeyword.Daybound | RuleKeyword.Nightbound | RuleKeyword.StartEngines;
        if (keywords == RuleKeyword.None) _snapshotKeywords?.Remove(snapshot);
        else (_snapshotKeywords ??= new(ReferenceEqualityComparer.Instance))[snapshot] = keywords;
    }

    private static RuleKeyword SnapshotKeywords(CopyEffects.Snapshot snapshot)
    {
        var keywords = RuleKeyword.None;
        foreach (var ability in snapshot.Spec.Values.Abilities)
            keywords |= RuleKeywords.Of(ability.Def.NameAsKeyword);
        foreach (var keyword in snapshot.Spec.ExceptionKeywords)
            keywords |= RuleKeywords.Of(keyword);
        return keywords;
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
        var snapshot = (DefinedEffect)effect;
        _nonlocalSnapshots?.Remove(snapshot);
        _snapshotKeywords?.Remove(snapshot);
        copies.Remove(snapshot);
        if (copies.Count == 0) _copiesByAnchor.Remove(anchor);
    }
}
