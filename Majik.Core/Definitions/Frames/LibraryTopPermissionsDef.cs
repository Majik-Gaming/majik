using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 401.4, 401.5. A permanent grants a private look at, or public reveal of, its controller's library top.</summary>
public sealed record LibraryTopLookDef(bool Public = false) : FrameDef
{
    internal sealed class Permission(bool publicly) : FrameBuildContext.StaticAbility
    {
        internal bool Public { get; } = publicly;
    }

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new Permission(Public),
            new ZonePlayPermission
            {
                From = ZoneType.Library,
                TopVisibility = Public ? LibraryTopVisibility.Public : LibraryTopVisibility.Controller,
            });
}

public enum StandingZoneAction { PlayLand, Cast }

public enum StandingZoneCondition { Coven, AttachedToCreature, OpponentControlsMoreLands }

/// <summary>CR 305, 601.3, 611.3a, 712.9. An unlimited permission for the chosen face, from the controller's zone.</summary>
public sealed record StandingZonePlayDef(
    ZoneType From, StandingZoneAction Action, CardType? OfType = null, StandingZoneCondition? While = null) : FrameDef
{
    internal sealed class Permission(StandingZonePlayDef definition) : FrameBuildContext.StaticAbility
    {
        internal StandingZonePlayDef Definition { get; } = definition;
    }

    internal override void Materialize(FrameBuildContext context)
    {
        Func<ICard, bool> matches = OfType is { } type
            ? card => CurrentCharacteristics.HasType(card, type)
            : static _ => true;
        var permission = Action switch
        {
            StandingZoneAction.PlayLand => new ZonePlayPermission { From = From, Lands = matches },
            StandingZoneAction.Cast => new ZonePlayPermission { From = From, Spells = matches },
            _ => throw new ArgumentOutOfRangeException(nameof(Action)),
        };
        Func<Permanent, Player, bool>? condition = While switch
        {
            null => null,
            StandingZoneCondition.Coven => static (_, player) => Coven.Holds(player),
            StandingZoneCondition.AttachedToCreature => static (source, _) => source.AttachedTo?.IsEffectivelyCreature() == true,
            StandingZoneCondition.OpponentControlsMoreLands => static (_, player) => OpponentControlsMoreLands(player),
            _ => throw new ArgumentOutOfRangeException(nameof(While)),
        };
        context.WhileOnBattlefield(this, new Permission(this), permission, condition);
    }

    private static bool OpponentControlsMoreLands(Player player)
    {
        if (player.Game is not { } game) return false;
        var own = LandCount(player);
        return game.Players.Any(other => other.IsInGame && game.AreOpponents(player.Id, other.Id) && LandCount(other) > own);
    }

    private static int LandCount(Player player) => player.Zones.Battlefield.CardsView.Count(card =>
        ReferenceEquals(card.Controller, player) && CurrentCharacteristics.HasType(card, CardType.Land));
}

/// <summary>CR 601.3e, 601.2i. A creature cast under this power-qualified library permission gains haste.</summary>
public sealed record LibraryTopCreatureHasteDef : FrameDef
{
    public LibraryTopCreatureHasteDef(int minimumPower)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumPower);
        MinimumPower = minimumPower;
    }

    public int MinimumPower { get; }

    internal sealed class Permission(int minimumPower) : FrameBuildContext.StaticAbility
    {
        internal int MinimumPower { get; } = minimumPower;
    }

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new Permission(MinimumPower), new ZonePlayPermission
        {
            From = ZoneType.Library,
            CreaturePower = new CostSpellFilter.CreaturePower(new ObjectFilter.PowerCompared(MinimumPower, AtLeast: true)),
            GrantsCastHaste = true,
        });
}
