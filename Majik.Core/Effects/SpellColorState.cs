using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Spells;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.ValueObjects;

namespace Majik.Core.Effects;

/// <summary>Changes to one stack occurrence (CR 105.3, 613.1e, 707.2). A permanent spell carries those
/// effects into the permanent it becomes (CR 400.7a, 608.3f).</summary>
internal sealed record SpellColorState(
    ImmutableArray<SpellColorState.Change> Changes, ImmutableHashSet<ManaColor> Colors, ICardObservation? Observation)
    : ICardObservation
{
    internal sealed record Change(LayerPart.Color Part, DurationDef Duration, Timestamp Timestamp);

    internal static SpellColorState Apply(Spell spell, LayerPart.Color part, DurationDef duration)
    {
        var existing = spell.ColorState;
        var change = new Change(part, duration, TimestampAuthority.Current.ForAnEffect());
        var colors = part.Change switch
        {
            ColorChange.SetColors set => set.Colors,
            ColorChange.AddColors add => (existing?.Colors ?? CardColors.GetColors(spell.Card).ToImmutableHashSet()).Union(add.Colors),
            _ => throw new InvalidOperationException("Unsupported color change."),
        };
        return new((existing?.Changes ?? []).Add(change), colors, spell.CopyObservation);
    }

    internal static Action<Permanent, ObjectRef>? OnEntry(ISpell spell, Action<Permanent, ObjectRef>? prior) =>
        spell is Spell { ColorState: { } state } ? state.EntryStamp(prior) : prior;

    private Action<Permanent, ObjectRef> EntryStamp(Action<Permanent, ObjectRef>? prior) =>
        (entrant, reference) =>
        {
            if (entrant.ActiveEffects is { } effects)
            {
                using var together = effects.ChangeTogether();
                foreach (var change in Changes)
                {
                    var effect = ColorEffects.BecomesColors(entrant, change.Part, change.Duration);
                    effect.PreserveCreationTime(change.Timestamp);
                    effects.Register(effect);
                }
            }
            prior?.Invoke(entrant, reference);
        };
}
