using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 614.1d and 614.12. A static ability of a permanent already on the battlefield
/// gives each qualifying entrant a fixed number of additional +1/+1 counters.</summary>
public sealed record StaticAdditionalEntryCountersDef(ObjectFilter Recipients, int Count) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Count, 1);
        if (!Supports(Recipients)) throw new NotSupportedException("Unsupported entry counter recipient.");
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new AdditionalEntryCounters((Permanent)context.Card, ability, Recipients, Count));
    }

    internal static bool Supports(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.IsAToken or ObjectFilter.NotTheSource or ObjectFilter.ControlledByYou => true,
        ObjectFilter.And(var left, var right) => Supports(left) && Supports(right),
        ObjectFilter.Or(var left, var right) => Supports(left) && Supports(right),
        ObjectFilter.Not { A: ObjectFilter.HasCardSubtype or ObjectFilter.IsAToken } => true,
        _ => false,
    };

    private sealed class AdditionalEntryCounters(Permanent source, IAbility ability, ObjectFilter recipients, int count)
        : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => false;
        public object Tag => this;

        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.ToZone == ZoneType.Battlefield && intent.FromZone != ZoneType.Battlefield
            && source.IsPresentOnBattlefield && source.Controller is { } you && intent.Card is Permanent entrant
            && Matches(recipients, intent, entrant, you) && source.HasAttachedAbility(ability);

        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent with { PlusOneCountersOnEnter = intent.PlusOneCountersOnEnter + count };

        private bool Matches(ObjectFilter filter, ZoneMoveIntent entry, Permanent entrant, Player you) => filter switch
        {
            ObjectFilter.AnyObject => true,
            ObjectFilter.HasCardType type => entry.EntersWithType(type.Type),
            ObjectFilter.HasCardSubtype type => entry.EntersWithSubtype(type.Subtype),
            ObjectFilter.HasCardSupertype type => entry.EntersWithSupertype(type.Supertype),
            ObjectFilter.IsHistoricObject => HistoricCharacteristics.AsItEnters(entry),
            ObjectFilter.IsAToken => entrant.IsToken,
            ObjectFilter.NotTheSource => !ReferenceEquals(entrant, source),
            ObjectFilter.ControlledByYou => ReferenceEquals(EntryCounters.EnteringController(entry, entrant), you),
            ObjectFilter.And(var left, var right) => Matches(left, entry, entrant, you) && Matches(right, entry, entrant, you),
            ObjectFilter.Or(var left, var right) => Matches(left, entry, entrant, you) || Matches(right, entry, entrant, you),
            ObjectFilter.Not(var term) => !Matches(term, entry, entrant, you),
            // Refused as the ability is made (Supports), so that no game meets a kind this can't read.
            _ => throw new NotSupportedException($"An entering permanent is not described by {filter}."),
        };
    }
}
