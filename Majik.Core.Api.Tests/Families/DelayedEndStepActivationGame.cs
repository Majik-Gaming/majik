using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays a temporary bonus or a shield whose companion instruction acts at the next end step (CR 603.7).</summary>
internal sealed record DelayedEndStepActivationGame(PermanentRiderObservation? Bonus,
    DelayedEndStepActivationGame.EndStepDeparture Departure)
{
    internal enum EndStepDeparture { Destroy, Sacrifice, Return }
    internal ZoneType Destination => Departure == EndStepDeparture.Return ? ZoneType.Hand : ZoneType.Graveyard;

    private const string End = " at the beginning of the next end step";
    private const string Shield = "Prevent the next 1 damage that would be dealt to any target this turn";

    internal static DelayedEndStepActivationGame? Read(string words)
    {
        if (words.TrimEnd('.').Split(". ", StringSplitOptions.None) is not [var first, var action]
            || !action.EndsWith(End, StringComparison.Ordinal)) return null;
        EndStepDeparture? departure = action[..^End.Length] switch
        {
            "Destroy it" or "Destroy this creature" or "Destroy that creature" => EndStepDeparture.Destroy,
            "Sacrifice it" or "Sacrifice this creature" or "Sacrifice that creature" => EndStepDeparture.Sacrifice,
            "Return this artifact to its owner's hand" or "Return it to its owner's hand" => EndStepDeparture.Return,
            _ => null,
        };
        if (departure is not { } verb) return null;
        if (first == Shield && verb == EndStepDeparture.Return) return new(null, verb);
        return PermanentRiderObservation.ReadChanges(first) is { } bonus ? new(bonus, verb) : null;
    }

    internal async Task Play(TestGame game, Player you, Permanent source, ActivatedAbility ability, string line,
        bool nextTurn = false, bool repeat = false, bool sourceLeaves = false, bool control = false, bool blink = false,
        bool indestructible = false, bool regenerate = false)
    {
        var foe = game.Players.Last(player => player != you);
        using var scope = game.Game.EnterScope();
        game.SetTurn(you, turn: 2);
        var costEnd = line.IndexOf(": ", StringComparison.Ordinal) + 2;
        var timing = line.IndexOf(". Activate ", StringComparison.Ordinal);

        if (nextTurn) await game.BeginStepAsync(StepStateType.End);
        var costLine = line[..costEnd] + "You gain 1 life" + (timing < 0 ? "." : line[timing..]);
        var payment = new SimpleActivationGame(game, you, source, costLine);
        payment.Arrange();

        var recipient = source;
        if (Bonus is { Aims: true } change)
        {
            var name = change.Subject.Contains("Goblin", StringComparison.OrdinalIgnoreCase) ? "Goblin Piker" : "Grizzly Bears";
            game.Place(foe, name);
            recipient = (Permanent)game.Place(you, name);
        }
        object? target = Bonus?.Aims == true ? recipient : Bonus is null ? you : null;
        var watch = Bonus?.Watch(recipient);
        var ends = Bonus?.WatchEnd(game, recipient);
        var moves = game.Record<CardMovedEvent>();
        Assert.True(await payment.ActivateAsync(ability, target));
        payment.CheckPaid();
        if (Bonus?.Aims == true)
        {
            Assert.Contains(recipient, game.Script(you).TargetRequestsSeen.SelectMany(request => request.LegalCandidates));
            Assert.DoesNotContain(game.Script(you).TargetRequestsSeen.SelectMany(r => r.LegalCandidates),
                candidate => candidate is Permanent permanent && permanent.Controller != you);
        }

        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.True(recipient.IsPresentOnBattlefield);
        watch?.Invoke();
        var delay = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.True(delay.About.Names(recipient));
        Assert.Same(you, delay.Controller);
        if (Bonus is null)
        {
            var dealer = game.Place(foe, "Grizzly Bears");
            Assert.Equal(1, DamageFunnel.Deal(you, 2, dealer));
            Assert.Equal(1, DamageFunnel.Deal(you, 1, dealer));
        }

        if (repeat)
        {
            if (source.IsTapped) source.Untap();
            var second = new SimpleActivationGame(game, you, source, costLine);
            second.Arrange();
            Assert.True(await second.ActivateAsync(ability, target));
            await game.ResolveAsync();
            Assert.Equal(2, game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Count());
        }
        var owner = recipient.Owner;
        if (control) recipient.ChangeController(foe);
        if (blink)
        {
            var before = recipient.Ref;
            game.Leave(recipient, ZoneType.Exile);
            game.Enter(recipient.Owner!, recipient);
            Assert.NotEqual(before, recipient.Ref);
        }
        if (indestructible)
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(recipient, "Indestructible"));
        if (regenerate) game.Services.Replacements.Register(new RegenerationShieldEffect(recipient));
        if (nextTurn)
        {
            await game.BeginStepAsync(StepStateType.Cleanup);
            ends?.Invoke();
            Assert.True(recipient.IsPresentOnBattlefield);
            game.SetTurn(foe, turn: 3);
        }
        else
        {
            await game.BeginStepAsync(StepStateType.EndOfCombat);
            Assert.True(recipient.IsPresentOnBattlefield);
        }
        await game.BeginStepAsync(StepStateType.End);
        var survives = blink || indestructible || regenerate || control && Departure == EndStepDeparture.Sacrifice;
        Assert.Equal(survives ? ZoneType.Battlefield : Destination, recipient.Zone);
        Assert.Equal(survives ? 0 : 1, moves.Count(move => move.Card == recipient && move.ToZone == Destination));
        if (regenerate) Assert.True(recipient.IsTapped);
        if (!survives && Destination == ZoneType.Hand)
            Assert.Contains(recipient, owner!.Zones.Hand.CardsView);
        Assert.DoesNotContain(delay, game.Services.Triggers.WaitingOrDelayed);
    }
}
