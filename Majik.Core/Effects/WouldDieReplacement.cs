using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

internal enum DeathObject { Any, Self, Other }
internal enum DeathPlayer { Any, YourControl, OpponentControl, YourOwnership, OpponentOwnership }

internal sealed record DeathSubject(DeathObject Object, CardType? Type, bool Nontoken, DeathPlayer Player)
{
    internal bool Matches(ICard card, Permanent source)
    {
        if (Object == DeathObject.Self && !ReferenceEquals(card, source)
            || Object == DeathObject.Other && ReferenceEquals(card, source)
            || Nontoken && card is Permanent { IsToken: true }
            || Type is { } type && !CurrentTypes.HasType(card, type)) return false;

        return Player switch
        {
            DeathPlayer.YourControl => ReferenceEquals(card.Controller, source.Controller),
            DeathPlayer.OpponentControl => card.Controller is { HasLost: false } controller
                && !ReferenceEquals(controller, source.Controller),
            DeathPlayer.YourOwnership => ReferenceEquals(card.Owner, source.Controller),
            DeathPlayer.OpponentOwnership => card.Owner is { HasLost: false } owner
                && !ReferenceEquals(owner, source.Controller),
            _ => true,
        };
    }
}

internal sealed record DeathTokenRider(TokenFactory.TokenSpec Token, string Description);

internal sealed record WouldDieClause(DeathSubject Subject, ZoneType ActiveZone, ZoneType Destination,
    DeathTokenRider? Rider);

/// <summary>CR 614.1a, 614.6, 700.4. A static replacement for a proposed death.</summary>
internal sealed class WouldDieReplacement(Permanent source, WouldDieClause clause, ZoneService? zones)
    : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    public ICard Source => source;
    public string SourceName => source.Name;
    public bool OneShot => false;
    public object Tag => this;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        intent.FromZone == ZoneType.Battlefield && intent.ToZone == ZoneType.Graveyard
        && source.Zone == clause.ActiveZone && source.Controller is { HasLost: false }
        && clause.Subject.Matches(intent.Card, source);

    public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        intent with { ToZone = clause.Destination };

    public string? Instead(ZoneMoveIntent intent) =>
        clause.Rider is { } rider ? $"{source.Controller?.Name} creates {rider.Description}" : null;

    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (clause.Rider is { } rider && source.Controller is { } controller)
        {
            var moveService = zones ?? ZoneServiceRegistry.Get(controller)
                ?? throw new InvalidOperationException("A death replacement needs the proposing zone service.");
            moveService.ContributeNewObjects(TokenFactory.PrepareNewEntries(rider.Token, controller));
        }
        return Preview(intent, history);
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        // The move scope prepares these entries with the departures (CR 614.6).
        if (clause.Rider is { } rider && source.Controller is { } controller)
            await TokenFactory.CreateOnBattlefieldAsync(rider.Token, controller, ctx).ConfigureAwait(false);
        return Preview(intent, history);
    }

    internal static void Bind(Permanent source, WouldDieClause clause, ReplacementBus bus, ZoneService? zones)
    {
        var face = source.UpFaceOrdinal;
        foreach (var entry in source.BattlefieldRegistrationsMade)
            if (entry.FaceOrdinal == face && entry.Register.Target is Registration registered && registered.Clause == clause)
                return;

        var registration = new Registration(source, clause, bus, zones);
        source.AddBattlefieldRegistration(registration.Register, faceOrdinal: face, rebindAfterEffects: true);
    }

    private sealed class Registration(Permanent source, WouldDieClause clause, ReplacementBus bus, ZoneService? zones)
    {
        private readonly WouldDieReplacement _effect = new(source, clause, zones);
        internal WouldDieClause Clause { get; } = clause;

        internal Action Register()
        {
            bus.RegisterAny(_effect, source);
            return Unregister;
        }

        private void Unregister() => bus.UnregisterAny(_effect);
    }
}
