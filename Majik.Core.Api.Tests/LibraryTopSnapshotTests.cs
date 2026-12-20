using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class LibraryTopSnapshotTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OnlyStandingVisibilitySharesTheTopCard(int seats, bool publicly)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var owner = game.Players.Last();
        var source = (Permanent)game.Place(owner, publicly ? "Courser of Kruphix" : "Mystic Forge");
        var top = game.Place(owner, "Lightning Bolt", ZoneType.Library);
        var below = game.Place(owner, "Forest", ZoneType.Library);
        var newOwnerTop = game.Place(game.Alice, "Island", ZoneType.Library);

        using (HiddenZoneReveals.Show([top, below], ZoneType.Library, [game.Alice]))
        {
            Assert.True(SeatCardView.Of(game.Alice, below).MayKnowFace);
            foreach (var viewer in game.Players.Concat([game.Game.Spectator!, null]))
            {
                var library = Library(Snapshot(game, viewer), owner);
                Assert.Equal(2, library.Count);
                if (publicly || ReferenceEquals(viewer, owner)) Known(library[0], top, publicly);
                else Hidden(library[0]);
                Hidden(library[1]);
            }
        }

        Assert.False(LibraryTopPlayPermissions.MayCastTopCard(owner, top));
        game.AddMana(owner, "{R}");
        Assert.False(await game.CastAsync(owner, top));
        Known(Library(Snapshot(game, owner), owner)[0], top, publicly);

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        Hidden(Library(Snapshot(game, owner), owner)[0]);
        Known(Assert.Single(Library(Snapshot(game, game.Alice), game.Alice)), newOwnerTop, publicly);
        game.Leave(source, ZoneType.Graveyard);
        Hidden(Assert.Single(Library(Snapshot(game, game.Alice), game.Alice)));
    }

    [Fact]
    public void AnEmptyLibraryAndADepartedRecipientStayMasked()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Mystic Forge");
        var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Place(game.Bob, "Courser of Kruphix");
        Assert.Empty(Library(Snapshot(game, game.Bob), game.Bob));
        Known(Assert.Single(Library(Snapshot(game, game.Alice), game.Alice)), top, publicly: false);
        game.Carol.HasLost = true;
        Hidden(Assert.Single(Library(Snapshot(game, game.Carol), game.Alice)));
        var revealed = game.Place(game.Bob, "Darksteel Citadel", ZoneType.Library);
        Known(Assert.Single(Library(Snapshot(game, game.Carol), game.Bob)), revealed, publicly: true);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task ATopCardUncoveredByManaPaymentWaitsForTheActionToCommit(int seats, bool activate, bool publicly)
    {
        var actor = new Seat(Hand: ["Lightning Strike"],
            Battlefield: [publicly ? "Courser of Kruphix" : "Mystic Forge", "Mind Stone", "Mountain"],
            Library: Enumerable.Repeat("Forest", 12).ToArray(), Wastes: 0);
        var table = seats == 4 ? LiveTable.Create(actor, new Seat(), new Seat(), new Seat()) : LiveTable.Create(actor, new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var millSource = AddMillManaSource(table);
        var mountain = table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        var stone = table.In(table.Alice, ZoneType.Battlefield, "Mind Stone");
        var strike = table.In(table.Alice, ZoneType.Hand, "Lightning Strike");
        table.PreferTargets.Add(table.Bob.Id);
        var commanded = false;
        ICard? startingTop = null;
        ICard? uncovered = null;
        GameStateDto[]? paying = null;
        GameStateDto[]? afterMill = null;
        GameStateDto[]? committed = null;

        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone != ZoneType.Library || move.ToZone != ZoneType.Graveyard || move.Card != startingTop) return;
            uncovered = table.Alice.Zones.Library.CardsView[0];
            afterMill = Views();
        });
        facade.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (!activate && cast.Spell.Card == strike) committed = Views();
        });
        facade.EventBus.Subscribe<AbilityActivatedEvent>(_ =>
        {
            if (activate && afterMill is not null) committed ??= Views();
        });

        table.ManaAnswer = _ =>
        {
            paying = Views();
            return new ChooseManaCommand(activate ? [millSource.InstanceId] : [millSource.InstanceId, mountain.InstanceId]);
        };
        await table.RunAsync(prompt =>
        {
            if (commanded || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            if (activate)
            {
                var use = legal.ActivatableAbilities.Single(a => a.PermanentInstanceId == stone.InstanceId && a.Kind == "Activated");
                commanded = true;
                startingTop = table.Alice.Zones.Library.CardsView[0];
                return new ActivateAbilityCommand(stone.InstanceId, use.AbilityId);
            }
            commanded = true;
            startingTop = table.Alice.Zones.Library.CardsView[0];
            return LiveTable.Cast(strike);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(startingTop);
        Assert.NotNull(paying);
        Assert.NotNull(afterMill);
        Assert.NotNull(committed);
        Assert.NotNull(uncovered);
        Known(Library(paying[0], table.Alice)[0], startingTop, publicly);
        foreach (var view in afterMill) Hidden(Library(view, table.Alice)[0]);
        Known(Library(committed[0], table.Alice)[0], uncovered, publicly);
        foreach (var view in committed.Skip(1))
        {
            var top = Library(view, table.Alice)[0];
            if (publicly) Known(top, uncovered, publicly: true);
            else Hidden(top);
        }

        GameStateDto[] Views() => facade.Seats.Select(seat => facade.GetStateFor(seat.Id)!).Append(facade.GetState()).ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProposedLibrarySpellAppearsOnTheStackAndTheNextTopWaits(bool cancel)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Mystic Forge", "Wastes", "Wastes"],
            Library: Enumerable.Repeat("Mind Stone", 12).ToArray(), Wastes: 0), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        ICard? first = null;
        ICard? second = null;
        GameStateDto[]? payment = null;
        GameStateDto? afterProposal = null;
        var count = 0;
        table.ManaAnswer = _ =>
        {
            payment = [facade.GetStateFor(table.Alice.Id)!, facade.GetStateFor(table.Bob.Id)!, facade.GetState()];
            return cancel ? new CancelCastCommand() : null;
        };
        facade.EventBus.Subscribe<StackObjectAddedEvent>(_ => afterProposal ??= facade.GetStateFor(table.Alice.Id));
        facade.EventBus.Subscribe<CastReversedEvent>(_ => afterProposal ??= facade.GetStateFor(table.Alice.Id));
        await table.RunAsync(prompt =>
        {
            if (first is not null || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            var cards = table.Alice.Zones.Library.CardsView;
            count = cards.Count;
            first = cards[0];
            second = cards[1];
            Assert.Contains(first.InstanceId, legal.CastableCardIds);
            return new CastSpellCommand(first.InstanceId, [], null, null);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(payment);
        Assert.NotNull(afterProposal);
        Assert.NotNull(first);
        Assert.NotNull(second);
        foreach (var view in payment)
        {
            var proposed = Assert.Single(view.Stack);
            Assert.Equal(first.InstanceId, proposed.SourceCardId);
            Assert.Equal(first.InstanceId, proposed.Card!.InstanceId);
            var library = Library(view, table.Alice);
            Assert.Equal(count - 1, library.Count);
            Assert.All(library, Hidden);
        }
        Known(Library(afterProposal, table.Alice)[0], cancel ? first : second, publicly: false);
    }

    [Fact]
    public async Task AStandaloneManaActivationReleasesItsNewTopWhenManaIsProduced()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Courser of Kruphix"],
            Library: Enumerable.Repeat("Forest", 12).ToArray(), Wastes: 0), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var millSource = AddMillManaSource(table);
        ICard? before = null;
        ICard? after = null;
        GameStateDto? duringCost = null;
        GameStateDto? produced = null;
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card != before || move.FromZone != ZoneType.Library || move.ToZone != ZoneType.Graveyard) return;
            after = table.Alice.Zones.Library.CardsView[0];
            duringCost = facade.GetStateFor(table.Bob.Id);
        });
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(_ => produced ??= facade.GetStateFor(table.Bob.Id));
        await table.RunAsync(table.InMain(() =>
        {
            before = table.Alice.Zones.Library.CardsView[0];
            return new ActivateManaAbilityCommand(millSource.InstanceId, "C");
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(duringCost);
        Assert.NotNull(produced);
        Assert.NotNull(after);
        Hidden(Library(duringCost, table.Alice)[0]);
        Known(Library(produced, table.Alice)[0], after, publicly: true);
    }

    private static Permanent AddMillManaSource(LiveTable table)
    {
        var source = new Artifact("Milling mana source", "{0}");
        var owner = table.Alice;
        source.AddAbility(new ManaAbility(source, owner, ManaCost.Parse("{C}"),
            canActivateCheck: () => !source.IsTapped && owner.Zones.Library.Count != 0,
            additionalCostPayer: ManaAbilityCosts.Other("Mill a card", player => MillAction.Apply(player, 1))));
        table.PlaceBuilt(owner, source);
        return source;
    }

    private static IReadOnlyList<CardSnapshotDto> Library(GameStateDto state, Player owner) =>
        state.Players.Single(player => player.Id == owner.Id).Library.Cards;

    private static GameStateDto Snapshot(TestGame game, Player? viewer) =>
        StateSnapshotter.Snapshot(Guid.Empty, 1, null, game.Alice, game.Players, game.Services.Stack, viewer);

    private static void Known(CardSnapshotDto dto, ICard card, bool publicly)
    {
        Assert.Equal(card.InstanceId, dto.InstanceId);
        Assert.Equal(card.Name, dto.Name);
        Assert.Equal(publicly, dto.IsRevealed);
    }

    private static void Hidden(CardSnapshotDto dto)
    {
        Assert.Equal(Guid.Empty, dto.InstanceId);
        Assert.Equal("(hidden)", dto.Name);
        Assert.Empty(dto.Types);
        Assert.Empty(dto.Abilities);
        Assert.False(dto.IsRevealed);
    }
}
