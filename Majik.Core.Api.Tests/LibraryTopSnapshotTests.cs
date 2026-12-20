using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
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

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ALibrarySpellIsOutsideTheLibraryDuringPayment(int seats, bool publicly)
    {
        var actor = new Seat(Battlefield: publicly ? ["Mystic Forge", "Courser of Kruphix", "Wastes"] : ["Mystic Forge", "Wastes"],
            Library: Enumerable.Repeat("Mind Stone", 12).ToArray(), Wastes: 0);
        var table = seats == 4 ? LiveTable.Create(actor, new Seat(), new Seat(), new Seat()) : LiveTable.Create(actor, new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var millSource = AddMillManaSource(table);
        var wastes = table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        Card[]? original = null;
        ObjectRef originalSpell = default;
        ObjectRef spellAtCommit = default;
        ICard[]? atPrompt = null;
        GameStateDto[]? atMana = null;
        GameStateDto[]? committed = null;
        ICard[]? afterMana = null;
        ICard[]? milled = null;
        var moves = new List<(ZoneType From, ZoneType To)>();
        var announcementsWhilePaying = -1;

        table.ManaAnswer = _ =>
        {
            atPrompt = table.Alice.Zones.Library.CardsView.ToArray();
            return new ChooseManaCommand([millSource.InstanceId, wastes.InstanceId]);
        };
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == original?[0]) moves.Add((move.FromZone, move.ToZone));
        });
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(mana =>
        {
            if (!ReferenceEquals(mana.Source, millSource)) return;
            var proposed = original![0];
            // Neither an old library operand nor a raw zone add can move the proposed spell.
            facade.Zones.MoveCard(proposed, ZoneType.Library, ZoneType.Exile);
            table.Alice.Zones.Library.AddCard(proposed);
            afterMana = table.Alice.Zones.Library.CardsView.ToArray();
            milled = table.Alice.Zones.Graveyard.CardsView.ToArray();
            atMana = Views();
            announcementsWhilePaying = moves.Count;
        });
        facade.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card != original?[0]) return;
            spellAtCommit = original[0].Ref;
            committed = Views();
        });
        await table.RunAsync(table.InMain(() =>
        {
            original = table.Alice.Zones.Library.CardsView.Cast<Card>().ToArray();
            originalSpell = original[0].Ref;
            return LiveTable.Cast(original[0]);
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(atPrompt);
        Assert.NotNull(afterMana);
        Assert.NotNull(atMana);
        Assert.NotNull(committed);
        Assert.NotNull(milled);
        Assert.Equal(original.Skip(1), atPrompt);
        Assert.Same(original[1], Assert.Single(milled));
        Assert.Equal(original.Skip(2), afterMana);
        Assert.Equal(0, announcementsWhilePaying);
        Assert.Equal([(ZoneType.Library, ZoneType.Stack), (ZoneType.Stack, ZoneType.Battlefield)], moves);
        Assert.Equal(originalSpell.CardId, spellAtCommit.CardId);
        Assert.Equal(originalSpell.Incarnation + 1, spellAtCommit.Incarnation);
        for (var index = 0; index < atMana.Length; index++)
        {
            var paying = atMana[index];
            var cast = committed[index];
            Assert.Equal(Assert.Single(paying.Stack).Id, Assert.Single(cast.Stack).Id);
            Assert.Equal(original[0].InstanceId, Assert.Single(paying.Stack).Card!.InstanceId);
            var library = Library(paying, table.Alice);
            Assert.Equal(original.Length - 2, library.Count);
            Assert.All(library, Hidden);
            var newTop = Library(cast, table.Alice)[0];
            if (publicly || index == 0) Known(newTop, original[2], publicly);
            else Hidden(newTop);
        }

        GameStateDto[] Views() => facade.Seats.Select(seat => facade.GetStateFor(seat.Id)!).Append(facade.GetState()).ToArray();
    }

    [Fact]
    public async Task AnUnfinishedLibrarySpellLeavesWithItsOwner()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Mystic Forge", "Wastes", "Wastes"],
            Library: Enumerable.Repeat("Mind Stone", 12).ToArray(), Wastes: 0), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        Card? spell = null;
        Task? departure = null;
        var spellEvents = 0;
        facade.EventBus.Subscribe<SpellCastEvent>(_ => spellEvents++);
        table.CancelPrompt = prompt =>
        {
            if (spell is null || prompt.PlayerId != table.Alice.Id || prompt.ManaPayment is null || departure is not null)
                return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() =>
        {
            spell = (Card)table.Alice.Zones.Library.CardsView[0];
            return LiveTable.Cast(spell);
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.NotNull(spell);
        Assert.True(spell.HasLeftTheGame);
        Assert.Equal(ZoneType.None, spell.Zone);
        Assert.Empty(table.Alice.Zones.Library.CardsView);
        Assert.Empty(facade.GetState().Stack);
        Assert.Equal(0, spellEvents);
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

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task ANewTopWaitsForPaidFaceChangesIncludingACancelledAttempt(int seats, bool unlock, bool publicly)
    {
        const string room = "Bottomless Pool // Locker Room";
        var grant = publicly ? "Courser of Kruphix" : "Mystic Forge";
        var actor = new Seat(Battlefield: unlock ? [grant, room, "Island", "Island", "Island", "Island"] : [grant, "Forest"],
            Library: ["Grizzly Bears", .. Enumerable.Repeat("Mountain", 12)], Wastes: 0);
        var table = seats == 4 ? LiveTable.Create(actor, new Seat(), new Seat(), new Seat()) : LiveTable.Create(actor, new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var permanent = unlock
            ? table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.PrintedDefinition?.Name == room)
            : TurnFaceUpActionTests.Manifest(table, "Grizzly Bears");
        var lands = table.Alice.Zones.Battlefield.CardsView.Where(card => card.Name == (unlock ? "Island" : "Forest"));
        var millSource = AddMillManaSource(table);
        var manaIds = lands.Select(card => card.InstanceId).Prepend(millSource.InstanceId).ToArray();
        ICard? startingTop = null;
        ICard? uncovered = null;
        GameStateDto[]? afterCancel = null;
        GameStateDto[]? duringCost = null;
        GameStateDto[]? afterMana = null;
        GameStateDto[]? completed = null;
        var attempts = 0;
        var cancelled = false;
        var stillPendingAfterMana = false;
        var completions = 0;
        var stackAdds = 0;

        table.CancelAt = prompt =>
        {
            if (attempts != 1 || cancelled || prompt.ManaPayment is null) return false;
            return cancelled = true;
        };
        table.ManaAnswer = _ => new ChooseManaCommand(manaIds);
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card != startingTop || move.FromZone != ZoneType.Library || move.ToZone != ZoneType.Graveyard) return;
            uncovered = table.Alice.Zones.Library.CardsView[0];
            duringCost = Views();
        });
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(mana =>
        {
            if (!ReferenceEquals(mana.Source, millSource)) return;
            stillPendingAfterMana = unlock ? !permanent.IsDoorUnlocked(1) : permanent.IsFaceDown;
            afterMana = Views();
        });
        facade.EventBus.Subscribe<RoomDoorUnlocked>(door =>
        {
            if (door.Room != permanent || door.Ordinal != 1) return;
            completions++;
            completed = Views();
        });
        facade.EventBus.Subscribe<PermanentTurnedFaceUp>(turned =>
        {
            if (permanent is not ManifestedCreature hidden || turned.Permanent != hidden.UnderlyingCard) return;
            completions++;
            completed = Views();
        });
        facade.EventBus.Subscribe<StackObjectAddedEvent>(_ => stackAdds++);

        await table.RunAsync(prompt =>
        {
            if (attempts == 2 || !table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            if (attempts == 0) startingTop = table.Alice.Zones.Library.CardsView[0];
            else afterCancel = Views();
            attempts++;
            if (!unlock) return table.TurnFaceUp(permanent);
            var option = legal.UnlockDoorOptions!.Single(door => door.PermanentInstanceId == permanent.InstanceId && door.DoorOrdinal == 1);
            return new UnlockDoorCommand(permanent.InstanceId, option.Id);
        });

        Assert.Empty(table.Problems);
        Assert.True(cancelled);
        Assert.True(stillPendingAfterMana);
        Assert.Equal(2, attempts);
        Assert.Equal(1, completions);
        Assert.Equal(0, stackAdds);
        Assert.NotNull(startingTop);
        Assert.NotNull(uncovered);
        Assert.NotNull(afterCancel);
        Assert.NotNull(duringCost);
        Assert.NotNull(afterMana);
        Assert.NotNull(completed);
        Assert.All(duringCost, view => Hidden(Library(view, table.Alice)[0]));
        Assert.All(afterMana, view => Hidden(Library(view, table.Alice)[0]));
        CheckRecipients(afterCancel, startingTop);
        CheckRecipients(completed, uncovered);

        GameStateDto[] Views() => facade.Seats.Select(seat => facade.GetStateFor(seat.Id)!).Append(facade.GetState()).ToArray();

        void CheckRecipients(GameStateDto[] views, ICard top)
        {
            Assert.Equal(seats + 1, views.Length);
            for (var index = 0; index < views.Length; index++)
            {
                var shown = Library(views[index], table.Alice)[0];
                if (publicly || index == 0) Known(shown, top, publicly);
                else Hidden(shown);
            }
        }
    }

    [Fact]
    public async Task ANewTopWaitsForSuspendingACard()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Living End"], Battlefield: ["Courser of Kruphix", "Swamp", "Swamp", "Wastes"],
            Library: Enumerable.Repeat("Forest", 12).ToArray(), Wastes: 0), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, "Living End");
        var millSource = AddMillManaSource(table);
        var lands = table.Alice.Zones.Battlefield.CardsView.Where(card => card.Name is "Swamp" or "Wastes");
        var ids = lands.Select(card => card.InstanceId).Prepend(millSource.InstanceId).ToArray();
        GameStateDto? afterMana = null;
        GameStateDto? afterMove = null;
        GameStateDto? afterSuspend = null;
        ICard? newTop = null;
        var proposed = false;

        table.ManaAnswer = _ => new ChooseManaCommand(ids);
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(mana =>
        {
            if (!ReferenceEquals(mana.Source, millSource)) return;
            newTop = table.Alice.Zones.Library.CardsView[0];
            afterMana = facade.GetState();
        });
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == spell && move.ToZone == ZoneType.Exile) afterMove = facade.GetState();
        });
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } legal) return null;
            if (proposed)
            {
                afterSuspend ??= facade.GetState();
                return null;
            }
            proposed = true;
            var offer = legal.CastOptions!.Single(option => option.CardInstanceId == spell.InstanceId && option.Kind == "Suspend");
            return new CastSpellCommand(spell.InstanceId, [], null, null, offer.Id);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(afterMana);
        Assert.NotNull(afterMove);
        Assert.NotNull(afterSuspend);
        Assert.NotNull(newTop);
        Hidden(Library(afterMana, table.Alice)[0]);
        Hidden(Library(afterMove, table.Alice)[0]);
        Known(Library(afterSuspend, table.Alice)[0], newTop, publicly: true);
        Assert.Equal(3, spell.SuspendTimeCounters);
        Assert.Empty(afterSuspend.Stack);
    }

    [Fact]
    public async Task ANewTopWaitsForMovingACompanionToHand()
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.SetTurn(player);
        game.Place(player, "Courser of Kruphix");
        var initial = game.Place(player, "Forest", ZoneType.Library);
        var next = game.Place(player, "Mountain", ZoneType.Library);
        var companion = game.Place(player, "Lurrus of the Dream-Den", ZoneType.Sideboard);
        var source = game.Place(player, BuildMillManaSource(player));
        game.AddMana(player, "{C}{C}");
        GameStateDto? afterMana = null;
        GameStateDto? afterMove = null;
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(mana =>
        {
            if (ReferenceEquals(mana.Source, source)) afterMana = Snapshot(game, game.Bob);
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == companion && move.ToZone == ZoneType.Hand) afterMove = Snapshot(game, game.Bob);
        });

        var flow = new SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus);
        await flow.CastCompanionAsync(player, companion, game.Context(player));

        Assert.NotNull(afterMana);
        Assert.NotNull(afterMove);
        Hidden(Assert.Single(Library(afterMana, player)));
        Hidden(Assert.Single(Library(afterMove, player)));
        Known(Assert.Single(Library(Snapshot(game, game.Bob), player)), next, publicly: true);
        Assert.Equal(ZoneType.Graveyard, initial.Zone);
        Assert.Equal(ZoneType.Hand, companion.Zone);
        Assert.True(player.CompanionUsedThisGame);
    }

    internal static Permanent AddMillManaSource(LiveTable table)
    {
        var source = BuildMillManaSource(table.Alice);
        table.PlaceBuilt(table.Alice, source);
        return source;
    }

    private static Permanent BuildMillManaSource(Player owner)
    {
        var source = new Artifact("Milling mana source", "{0}");
        source.AddAbility(new ManaAbility(source, owner, ManaCost.Parse("{C}"),
            canActivateCheck: () => !source.IsTapped && owner.Zones.Library.Count != 0,
            additionalCostPayer: ManaAbilityCosts.Other("Mill a card", player => MillAction.Apply(player, 1))));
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
