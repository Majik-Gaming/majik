using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may have this enter as a copy of …" (CR 614.12, 707.2, 707.5, 707.9) in real games.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(EntersAsCopyFamily.FamilyName)]
public sealed class EntersAsCopyInAGameTests
{
    private const string Voq = "Voq, Torchbearer";
    private const int ChosenX = 2;
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new EntersAsCopyInAGameTests().EveryClaimIsOfferedWhatItsLineNamesAndEntersAsTheChosenOne(name, 2));

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<EntersAsCopyFamily>().Cards();

    public static TheoryData<string, int> CardsBySeats()
    {
        var rows = new TheoryData<string, int>();
        foreach (var name in FamilyRegistry.Reader<EntersAsCopyFamily>().PlayedCards())
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }

        return rows;
    }

    [Fact]
    public void TheReleasedCopiersBuildFromTheirEmbeddedPrintings()
    {
        const string cohort = "Majik.Core.Api.Tests/Definitions/released-cards/enters-as-a-copy-exceptions.tsv";
        var rows = Ratchet.Rows(Ratchet.Working.Read(cohort))
            .Select(columns => Assert.IsType<CardEntity>(EmbeddedCardRepository.Shared.GetByName(columns[0]))).ToArray();
        rows.Should().HaveCount(14);
        NamedDeckBuild.Visit(rows, (row, _, built, _) =>
        {
            built.Name.Should().Be(row.Name);
            Assert.True(CardImplementation.IsPlayable(built, out var refusal), refusal);
        });
    }

    // ── Every claim: offered what its line names, enters as the chosen one with its exceptions ──────

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CardsBySeats))]
    public async Task EveryClaimIsOfferedWhatItsLineNamesAndEntersAsTheChosenOne(string name, int seats)
    {
        using var game = NodePilot.Table.New(atLeast: seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var frame = FrameOf(name);
        var opponent = game.Game.PlayersAsSetUp[^1];
        var mana = (row.ManaCost ?? "").Replace("{U/P}", "U").Replace("{", "").Replace("}", "");
        var paid = frame.AtMostManaSpent ? ManaCost.Parse(mana.Replace("X", "", StringComparison.Ordinal)).TotalValue + ChosenX : 0;
        List<ICard> board = [];
        foreach (var player in new[] { game.Alice, opponent })
        {
            board.Add(game.Place(player, "Grizzly Bears"));
            board.Add(game.Place(player, "Mind Stone"));
            board.Add(game.Place(player, "Phyrexian Arena"));
            board.Add(game.Place(player, "Mountain"));
            board.Add(game.Place(player, "Bonesplitter"));
            board.Add(game.Place(player, "Goblin Piker"));
            board.Add(game.Place(player, "Hill Giant"));
            board.Add(game.Place(player, "Llanowar Elves", ZoneType.Graveyard));
            board.Add(game.Place(player, "Forest", ZoneType.Graveyard));
            if (frame.Filter is ObjectFilter.GraveyardArrival)
            {
                var recent = game.Place(player, "Hill Giant");
                ScenarioKit.Leave(game, recent);
                board.Add(recent);
            }
            board.Add(game.Place(player, "Kazandu Blademaster"));
        }

        game.SetTurn(game.Alice);
        ICard? recentEntry = null;
        if (frame.Filter is ObjectFilter.EnteredThisTurn)
        {
            recentEntry = await game.EnterAsync(opponent, "Hill Giant");
            board.Add(recentEntry);
        }
        if (frame.RequiresAttack)
            game.Game.BeginCombat(game.Alice).DeclareAttackers([new((Permanent)board[0], opponent)]);
        if (frame.CopyDonorCounters)
        {
            var bears = (Permanent)board[0];
            bears.Counters.Add(CounterType.PlusOnePlusOne, 2);
            bears.Counters.Add(CounterType.Shield, 1);
        }

        var expected = board.Where(card => card.Zone == frame.Zone
            && (frame.From == CopyFrom.Anyone || frame.From == CopyFrom.You == ReferenceEquals(Holder(card), game.Alice))
            && frame.AnyOf.Any(kind => kind.Matches(card))
            && (!frame.AtMostManaSpent || CurrentCharacteristics.ManaValue(card) <= paid)
            && (frame.Filter is null || (recentEntry is null ? card.Name == "Hill Giant" : ReferenceEquals(card, recentEntry)))).ToList();
        expected.Should().NotBeEmpty("the table holds something every claim names");
        var offers = new List<IReadOnlyList<ICard>>();
        ICard? chosen = null;
        game.Script(game.Alice).OtherOptionalAnswer = static () => false;
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            offers.Add(cards);
            // The counted-size case copies Grizzly Bears, whose printed 2/2 differs from the one land counted.
            return chosen = frame.Except?.CountedSize is not null || frame.CopyDonorCounters
                ? cards.First(card => card.Name == "Grizzly Bears") : cards[^1];
        });
        var targeting = game.Record<TargetsChosenEvent>();

        var entered = await EnterTheCard(game, row, mana);

        offers.Should().ContainSingle().Which.Should().BeEquivalentTo(expected);
        targeting.Should().BeEmpty("a copy choice has no target (CR 115.10a)");
        entered.Zone.Should().Be(ZoneType.Battlefield);
        var actual = game.Services.Effects.Compute(entered);
        var source = (Card)chosen!;
        actual.Name.Should().Be(frame.Except?.Name ?? source.Name);
        if (frame.Except is { SetTypes.Count: > 0 } set)
        {
            actual.Types.Should().BeEquivalentTo(set.SetTypes);
            actual.Subtypes.Should().NotContain(subtype => CreatureTypes.IsCreatureType(subtype));
        }
        else
        {
            actual.Types.Should().Contain(Enum.GetValues<CardType>().Where(source.HasType));
            foreach (var subtype in Enum.GetValues<CardSubtype>().Where(source.HasSubtype)) actual.Subtypes.Should().Contain(subtype);
        }
        if (frame.Except is { } exceptions)
        {
            foreach (var supertype in exceptions.AddSupertypes) actual.Supertypes.Should().Contain(supertype);
            foreach (var supertype in exceptions.RemoveSupertypes) actual.Supertypes.Should().NotContain(supertype);
            foreach (var type in exceptions.AddTypes) actual.Types.Should().Contain(type);
            foreach (var subtype in exceptions.AddSubtypes) actual.Subtypes.Should().Contain(subtype);
            foreach (var keyword in exceptions.AddKeywords) entered.HasEffectiveKeyword(keyword).Should().BeTrue(keyword);
            CopyEffects.RebindablePrintedAbilities(entered).Count.Should().BeGreaterThanOrEqualTo(exceptions.AddAbilities.Count);
        }
        if (frame.EntryCounters.Count > 0 || frame.PlusOneCounterIfCreature)
            entered.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(frame.EntryCounters.Count > 0 ? ChosenX : 1);
        if (frame.CounterIfOwnDonor is { } counter)
            entered.Counters.Count(counter).Should().Be(ReferenceEquals(source.Controller, game.Alice) ? 1 : 0);
        if (frame.CopyDonorCounters)
        {
            entered.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
            entered.Counters.Count(CounterType.Shield).Should().Be(1);
        }
        if (frame.Except?.PowerToughness is var (power, toughness))
            (entered.GetEffectivePower(), entered.GetEffectiveToughness()).Should().Be((power, toughness));
        if (frame.Except?.CountedSize is not null)
            (entered.GetEffectivePower(), entered.GetEffectiveToughness()).Should().Be((1, 1),
                "the only land the entrant's controller has is Mountain");
        entered.IsTapped.Should().Be(frame.EntersTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EveryClaimedCardIsAdmittedInCommander(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        var names = FamilyRegistry.Reader<EntersAsCopyFamily>().PlayedCards().ToArray();
        CardPlayability.RefusedIn(names, repository, seats).Should().BeEmpty();
    }

    /// <summary>CR 707.2, 707.5 — the copy ability is a copiable value: a token that is a copy of a Clone which copied nothing
    /// enters with it and asks.</summary>
    [Fact]
    public async Task ATokenCopyOfACloneThatCopiedNothingIsAskedAsItEnters()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Glorious Anthem");
        var clone = await CastAndResolve(game, game.Alice, "Clone", "3U");
        game.Services.Effects.Compute(clone).Name.Should().Be("Clone");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var asked = 0;
        game.Script(game.Alice).QueueFromPile(_ => { asked++; return bear; });

        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", clone);
        await game.ResolveAsync();

        asked.Should().Be(1);
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken).Subject;
        game.Services.Effects.Compute(token).Name.Should().Be("Grizzly Bears");
    }

    // ── Nothing chosen, or nothing to choose ───────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DecliningOrHavingNothingLeavesTheCardAsPrinted(bool hasCandidate)
    {
        using var game = new TestGame();
        if (hasCandidate) game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => null);

        var clone = await CastAndResolve(game, game.Alice, "Clone", "3U");

        clone.Zone.Should().Be(ZoneType.Graveyard, "a 0/0 dies (CR 704.5f)");
    }

    [Fact]
    public async Task VoqThatCopiesNothingIsItsOwnCardWithMenace()
    {
        using var game = new TestGame();
        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");

        voq.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(voq).Name.Should().Be(Voq);
        (voq.GetEffectivePower(), voq.GetEffectiveToughness()).Should().Be((4, 3));
        voq.HasEffectiveKeyword("Menace").Should().BeTrue();
    }

    // ── The copied card's own enters and counters ──────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyHasTheCopiedEntryTriggerAndEntersWithItsCounters(int seats)
    {
        using var game = Table(seats, deck: ["Forest", "Island"]);
        var other = game.Game.PlayersAsSetUp[seats - 1];
        var companion = game.Place(other, "Spirited Companion");
        game.Script(game.Alice).QueueFromPile(_ => companion);
        var draws = game.Record<CardDrawnEvent>();

        var clone = await CastAndResolve(game, game.Alice, "Clone", "3U");

        game.Services.Effects.Compute(clone).Name.Should().Be("Spirited Companion");
        draws.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);

        var servant = game.Place(other, "Servant of the Scale", ZoneType.Hand);
        game.Enter(other, "Grizzly Bears");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(servant, ZoneType.Hand, ZoneType.Battlefield, other);
        game.Script(game.Alice).QueueFromPile(_ => servant);
        var second = await CastAndResolve(game, game.Alice, "Clone", "3U");

        second.Zone.Should().Be(ZoneType.Battlefield);
        second.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "it enters with the copied card's counter");
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((1, 1));
    }

    [Fact]
    public async Task OnlyCopiableValuesAreCopied()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            source.Tap();
            ((Permanent)game.Place(game.Bob, "Holy Strength")).AttachTo(source);
            source.Counters.Add(CounterType.PlusOnePlusOne, 2);
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 5, 5, untilEndOfTurn: true));
        }
        game.Script(game.Alice).QueueFromPile(_ => source);

        var clone = await CastAndResolve(game, game.Alice, "Clone", "3U");

        (clone.GetEffectivePower(), clone.GetEffectiveToughness()).Should().Be((2, 2));
        clone.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        clone.IsTapped.Should().BeFalse();
        clone.Attachments.Should().BeEmpty("an Aura is not a copiable value (CR 707.2)");
    }

    // ── Copies of copies and the exceptions among the copiable values ──────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAVoqThatCopiedABearIsABearThatIsAlsoASpyWithMenace(int seats)
    {
        using var game = Table(seats);
        var other = game.Game.PlayersAsSetUp[seats - 1];
        var bear = game.Place(other, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, bear)));
        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");
        AssertVoqCopy(game, voq, "Grizzly Bears");

        game.Script(other).QueueFromPile(_ => voq);
        var clone = await CastAndResolve(game, other, "Clone", "3U");
        AssertVoqCopy(game, clone, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(_ => clone);
        var third = await CastAndResolve(game, game.Alice, "Clone", "3U");
        AssertVoqCopy(game, third, "Grizzly Bears");
    }

    // ── Voq: its own card in the graveyard ─────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VoqReturnedFromAGraveyardMayChooseItsOwnCardOrAnyOther(int seats)
    {
        using var game = Table(seats);
        var other = game.Game.PlayersAsSetUp[seats - 1];
        var voq = (Permanent)game.Place(game.Alice, Voq, ZoneType.Graveyard);
        var bear = game.Place(other, "Grizzly Bears", ZoneType.Graveyard);
        var offers = new List<IReadOnlyList<ICard>>();
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            offers.Add(cards);
            return voq;
        });

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(voq, ZoneType.Graveyard, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null), game.Alice);

        offers.Should().ContainSingle().Which.Should().BeEquivalentTo([voq, bear]);
        AssertVoqCopy(game, voq, Voq);
        game.CheckStateBasedActions();
        voq.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task VoqChoosesAsItEntersSoACardGoneInResponseIsNotOffered()
    {
        using var game = new TestGame();
        var gone = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var stays = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var card = await ScenarioKit.Cast(game, game.Alice, Voq, "3B");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(gone, ZoneType.Graveyard, ZoneType.Exile);
        var late = game.Place(game.Bob, "Llanowar Elves", ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            cards.Should().BeEquivalentTo([stays, late]);
            return late;
        });

        await game.ResolveAsync();

        AssertVoqCopy(game, (Permanent)card, "Llanowar Elves");
    }

    // ── Legendary, two faces, adventure ───────────────────────────────────────────────

    [Fact]
    public async Task ACopiedLegendIsStillLegendaryAndTheLegendRuleUsesTheCopiedName()
    {
        using var game = new TestGame();
        var thalia = game.Place(game.Alice, "Thalia, Guardian of Thraben", ZoneType.Graveyard);
        var already = game.Place(game.Alice, "Thalia, Guardian of Thraben");
        game.Script(game.Alice).QueueFromPile(_ => thalia);
        game.Script(game.Alice).QueueFromBattlefield(already);

        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");

        voq.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        voq.Zone.Should().Be(ZoneType.Graveyard, "a second Thalia (CR 704.5j)");
        already.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Delver of Secrets // Insectile Aberration", "Delver of Secrets", 1, 1)]
    [InlineData("Bonecrusher Giant // Stomp", "Bonecrusher Giant", 4, 3)]
    public async Task VoqCopiesTheFrontFaceOfATwoFacedOrAdventureCard(string card, string copied, int power, int toughness)
    {
        using var game = new TestGame();
        var source = game.Place(game.Bob, card, ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(_ => source);

        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");

        AssertVoqCopy(game, voq, copied);
        (voq.GetEffectivePower(), voq.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    // ── Asked on every entry, by the controller ────────────────────────────────────────

    [Fact]
    public async Task ACardPutOntoTheBattlefieldAsksAndOneThatLeftAndReturnedAsksAgain()
    {
        using var game = new TestGame();
        var source = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        game.Services.Effects.Compute(clone).Name.Should().Be("Hill Giant");
        var named = clone.Ref;

        game.Leave(clone, ZoneType.Exile);
        clone.Name.Should().Be("Clone");
        game.Script(game.Alice).QueueFromPile(_ => null);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(clone, ZoneType.Exile, ZoneType.Battlefield,
                ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null), game.Alice);

        clone.Ref.Should().NotBe(named);
        game.Services.Effects.Compute(clone).Name.Should().Be("Clone");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePlayerItEntersUnderChoosesAndYouControlMeansThatPlayer(int seats)
    {
        using var game = Table(seats);
        var controller = game.Game.PlayersAsSetUp[seats - 1];
        var mine = game.Place(game.Alice, "Hill Giant");
        var theirs = game.Place(controller, "Grizzly Bears");
        var image = game.Place(game.Alice, "Mirror Image", ZoneType.Hand);
        game.Script(controller).QueueFromPile(cards =>
        {
            cards.Should().Equal(theirs);
            cards.Should().NotContain(mine);
            return theirs;
        });

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(image, ZoneType.Hand, ZoneType.Battlefield,
                ResolutionContext.For(controller, game.Script(controller), game.Context(), null), controller);

        var permanent = (Permanent)image;
        permanent.Controller.Should().BeSameAs(controller);
        game.Services.Effects.Compute(permanent).Name.Should().Be("Grizzly Bears");
    }

    [Fact]
    public async Task APlayerWhoHasConcededOffersNothing()
    {
        using var game = Table(4);
        var leaving = game.Game.PlayersAsSetUp[3];
        game.Place(leaving, "Hill Giant");
        game.Place(leaving, "Grizzly Bears", ZoneType.Graveyard);
        var stays = game.Place(game.Bob, "Llanowar Elves", ZoneType.Graveyard);
        _ = game.Game.ConcedeWhenNextChecked(leaving);
        game.CheckStateBasedActions();
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            cards.Should().Equal(stays);
            return stays;
        });

        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");

        AssertVoqCopy(game, voq, "Llanowar Elves");
    }

    // ── A choice the copied card makes as it enters ────────────────────────────────────

    [Fact]
    public async Task ACopiedCardsOwnAsEntersChoiceIsAskedOfTheCopy()
    {
        using var game = new TestGame();
        var source = game.Place(game.Bob, "Adaptive Automaton");
        game.Script(game.Alice).QueueFromPile(_ => source);
        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o.ToString() == nameof(CardSubtype.Bear))]);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");

        var clone = await CastAndResolve(game, game.Alice, "Clone", "3U");

        game.Services.Effects.Compute(clone).Name.Should().Be("Adaptive Automaton");
        CreatureTypes.ChosenFor(clone).Should().Be(nameof(CardSubtype.Bear));
        bear.GetEffectivePower().Should().Be(3);
    }

    // ── Copiable values in forks ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOnTheBattlefieldIsTheSameInForksOfForks(bool supplied)
    {
        using var game = Table(4);
        var source = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(_ => source);
        var voq = await CastAndResolve(game, game.Alice, Voq, "3B");

        var fork = Fork(game.Game, supplied);
        var child = Fork(fork.Game, supplied: false);

        foreach (var sandbox in new[] { fork, child })
        {
            var there = (Permanent)sandbox.State.CardMap[voq.InstanceId];
            sandbox.Game.Services.Effects.Compute(there).Name.Should().Be("Grizzly Bears");
            there.HasEffectiveKeyword("Menace").Should().BeTrue();
        }

        AssertVoqCopy(game, voq, "Grizzly Bears");
    }

    [Fact]
    public async Task ASpellForkedOnTheStackMakesItsOwnChoice()
    {
        using var game = new TestGame();
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        var fork = Fork(game.Game, supplied: true);
        var chosen = new ScriptedAgent { PlainAnswers = true };
        chosen.QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, fork.State.CardMap[bear.InstanceId])));

        using (fork.Game.EnterScope())
            await fork.Game.Services.Resolver.ResolveTopAsync(fork.Game.Services.Stack, _ => chosen);

        fork.Game.Services.Effects.Compute((Permanent)fork.State.CardMap[clone.InstanceId]).Name.Should().Be("Grizzly Bears");
        clone.Zone.Should().Be(ZoneType.Stack);
        game.Script(game.Alice).QueueFromPile(_ => null);
        await game.ResolveAsync();
        clone.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Lands and replaced hand-written cards ──────────────────────────────────────────

    [Fact]
    public async Task VesuvaCopiesADualLandsTypesAndManaAndEntersTapped()
    {
        using var game = new TestGame();
        var dual = game.Place(game.Bob, "Volcanic Island");
        game.Script(game.Alice).QueueFromPile(_ => dual);

        var vesuva = await Land(game, "Vesuva");

        var actual = game.Services.Effects.Compute(vesuva);
        actual.Name.Should().Be("Volcanic Island");
        actual.Subtypes.Should().Contain([CardSubtype.Island, CardSubtype.Mountain]);
        vesuva.IsTapped.Should().BeTrue();
        vesuva.Untap();
        EffectiveManaAbilities.For(vesuva, game.Services.Effects, game.Alice)
            .Select(a => a.ManaGenerated).Should().Contain([ManaCost.Parse("U"), ManaCost.Parse("R")]);
    }

    [Fact]
    public async Task VesuvaCopyOfALegendaryLandIsLegendary()
    {
        using var game = new TestGame();
        var cradle = game.Place(game.Bob, "Gaea's Cradle");
        game.Script(game.Alice).QueueFromPile(_ => cradle);

        var vesuva = await Land(game, "Vesuva");

        vesuva.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    [Fact]
    public async Task VesuvaWithNoLandToCopyEntersAsItselfUntapped()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears");

        var vesuva = await Land(game, "Vesuva");

        game.Services.Effects.Compute(vesuva).Name.Should().Be("Vesuva");
        vesuva.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData("Ornithopter", 0, 2)]
    [InlineData("Grizzly Bears", 2, 2)]
    public async Task PhyrexianMetamorphCopiesAnArtifactOrACreatureAndStaysAnArtifact(string source, int power, int toughness)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, source);
        game.Script(game.Alice).QueueFromPile(_ => target);

        var metamorph = await CastAndResolve(game, game.Alice, "Phyrexian Metamorph", "3U");

        var actual = game.Services.Effects.Compute(metamorph);
        actual.Name.Should().Be(source);
        actual.Types.Should().Contain([CardType.Artifact, CardType.Creature]);
        (metamorph.GetEffectivePower(), metamorph.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    [Fact]
    public async Task PhyrexianMetamorphWithNothingToCopyIsAZeroZero()
    {
        using var game = new TestGame();

        var metamorph = await CastAndResolve(game, game.Alice, "Phyrexian Metamorph", "3U");

        metamorph.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────

    private static Player? Holder(ICard card) => (card as Permanent)?.Controller ?? card.Owner;

    private static TestGame Table(int seats, string[]? deck = null)
    {
        var seat = deck is null ? new TestSeat() : new TestSeat(Deck: deck);
        return seats == 4
            ? new TestGame(seat, new(), new(), dave: new())
            : new TestGame(seat);
    }

    private static EntersAsCopyDef FrameOf(string name)
    {
        var family = new EntersAsCopyFamily();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Majik.Core.CardText.PrintedLines.Of(row).Select(printed => family.Read(row, printed.Text))
            .Single(read => read is not null)!;
        return (EntersAsCopyDef)family.DefineOn(row, line)!.Value.Single();
    }

    private static async Task<Permanent> EnterTheCard(TestGame game, CardEntity row, string mana)
    {
        if (row.TypeLine.Contains("Land", StringComparison.Ordinal)) return await Land(game, row.Name);
        Card card;
        if (mana.Contains('X'))
        {
            card = game.Place(game.Alice, row.Name, ZoneType.Hand);
            var funds = mana.Replace("X", new string('C', ChosenX), StringComparison.Ordinal);
            await ScenarioKit.CastForX(game, game.Alice, card, ChosenX, funds);
        }
        else card = await ScenarioKit.Cast(game, game.Alice, row.Name, mana);
        await game.ResolveAsync();
        return (Permanent)card;
    }

    private static async Task<Permanent> Land(TestGame game, string name)
    {
        var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand((Majik.Core.Cards.Land)land))).Should().BeTrue();
        return land;
    }

    private static async Task<Permanent> CastAndResolve(TestGame game, Player player, string name, string mana)
    {
        game.SetTurn(player);
        var card = (Permanent)await ScenarioKit.Cast(game, player, name, mana);
        await game.ResolveAsync();
        return card;
    }

    private static void AssertVoqCopy(TestGame game, Permanent copy, string name)
    {
        var actual = game.Services.Effects.Compute(copy);
        actual.Name.Should().Be(name);
        actual.Subtypes.Should().Contain([CardSubtype.Klingon, CardSubtype.Spy]);
        copy.HasEffectiveKeyword("Menace").Should().BeTrue();
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game, bool supplied) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
