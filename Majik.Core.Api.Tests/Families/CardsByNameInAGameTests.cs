using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CardsByNameInAGameTests
{
    [Theory]
    [InlineData(2, 0, false, 1)]
    [InlineData(2, 2, false, 3)]
    [InlineData(4, 2, false, 3)]
    [InlineData(4, 2, true, 2)]
    public Task KnowledgeCountsExactNamesAcrossGraveyardsAsItResolves(
        int seats, int copies, bool exileInResponse, int draws) =>
        PlayNamedDraw("Accumulated Knowledge", seats, copies, exileInResponse, draws, useGenerated: true);

    internal static bool ReadsNamedDraw(string printed) =>
        printed.StartsWith("Draw a card, then draw cards equal to the number of cards named ", StringComparison.Ordinal)
        && (printed.EndsWith(" in your graveyard.", StringComparison.Ordinal)
            || printed.EndsWith(" in all graveyards.", StringComparison.Ordinal));

    internal static Task PlayNamedDraw(string name, string printed, int seats) =>
        PlayNamedDraw(name, seats, copies: 2, exileInResponse: false,
            draws: printed.EndsWith(" in your graveyard.", StringComparison.Ordinal) ? 2 : 3, useGenerated: false);

    private static async Task PlayNamedDraw(string name, int seats, int copies, bool exileInResponse, int draws,
        bool useGenerated)
    {
        using var game = Table.New(atLeast: seats);
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var definition = NamedCardFactory.DeclaredDefinitionOf(name);
        if (useGenerated)
        {
            var generated = DefinitionGenerator.Generate(printed);
            Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
            definition = generated.Card.Definition;
        }
        Assert.NotNull(definition);
        Card Place(Player owner, ZoneType zone) => useGenerated
            ? game.Place(owner, (Card)DefinitionBuild.Build(definition, owner), zone)
            : game.Place(owner, name, zone);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var similar = new CardDefinition(name + " and Power", definition.Layout,
            Seq.Of(new FaceDef(definition.Faces[0].Printed with { Name = name + " and Power" })));
        game.Place(opponent, (Card)DefinitionBuild.Build(similar, opponent), ZoneType.Graveyard);
        Card? opponentCopy = null;
        if (copies > 0)
        {
            Place(you, ZoneType.Graveyard);
            opponentCopy = Place(opponent, ZoneType.Graveyard);
        }
        var library = new[] { "Island", "Forest", "Plains", "Swamp" }
            .Select(name => game.Place(you, name, ZoneType.Library)).ToArray();
        var top = you.Zones.Library.GetCards().ToArray();
        Assert.Equal(library.Length, top.Length);
        var spell = Place(you, ZoneType.Hand);
        game.AddMana(you, printed.ManaCost!);
        game.SetTurn(you);
        Assert.True(await game.CastAsync(you, spell), CardImplementation.RefusalBeforeProof(spell)?.Reason);
        Assert.Equal(ZoneType.Stack, spell.Zone);
        if (exileInResponse)
            await game.Services.Zones.MoveCardAsync(opponentCopy!, ZoneType.Graveyard, ZoneType.Exile,
                ResolutionContext.For(you, null, null, chosenTargets: null));

        await game.ResolveAsync();

        Assert.Equal(top.Take(draws), you.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KnowledgeCountsTheCardsThatADredgedFirstDrawMills(int seats)
    {
        const string name = "Accumulated Knowledge";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var imp = game.Place(you, "Stinkweed Imp", ZoneType.Graveyard);
        foreach (var milled in new[] { name, "Island", name, "Forest", "Plains" }) game.Place(you, milled, ZoneType.Library);
        var drawn = new[] { "Swamp", "Mountain" }.Select(land => game.Place(you, land, ZoneType.Library)).ToArray();
        var left = game.Place(you, "Wastes", ZoneType.Library);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1U");
        game.Script(you).QueueYesNo(true);

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        // CR 608.2c, 608.2h: the second instruction counts what the first has put into the graveyard.
        Assert.Equal([imp, .. drawn], you.Zones.Hand.GetCards());
        Assert.Same(left, Assert.Single(you.Zones.Library.GetCards()));
    }

    [Fact]
    public async Task ACardThatMatchesBothSplitNamesCountsAsOneCard()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var split = game.Place(game.Bob, "Fire // Ice", ZoneType.Graveyard);
        var top = game.Place(you, "Island", ZoneType.Library);
        var other = game.Place(you, "Forest", ZoneType.Library);
        var count = Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Named("Fire") | ObjectFilter.Named("Ice")));
        var spell = game.Place(you, DefinitionBuild.Build(CardDefinition.Instant("Fixture Split Count", "{U}")
            .Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.InView(count))).Build(), you), ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "{U}");

        Assert.True(CardNames.Has(split, "Fire"));
        Assert.True(CardNames.Has(split, "Ice"));
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        Assert.Equal(top, Assert.Single(you.Zones.Hand.GetCards()));
        Assert.Equal(other, Assert.Single(you.Zones.Library.GetCards()));
    }

    [Theory]
    [Validates("Aether Burst", 1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AetherBurstKeepsTheAnnouncedCeilingAndResolvesWithPartlyLegalTargets(int seats)
    {
        const string name = "Aether Burst";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var first = game.Place(opponent, "Hill Giant");
        var second = game.Place(you, "Grizzly Bears");
        var third = game.Place(opponent, "Ornithopter");
        var unchosen = game.Place(you, "Memnite");
        var ownCopy = game.Place(you, name, ZoneType.Graveyard);
        var opposingCopy = game.Place(opponent, name, ZoneType.Graveyard);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1U");
        game.Script(you).QueueTargets([first, second, third]);

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(spell, [])));
        Assert.Equal((0, 3), game.Script(you).TargetRequestsSeen.Select(request => (request.MinTargets, request.MaxTargets)).Single());
        var announced = Assert.IsType<Spell>(game.Services.Stack.Top);
        var context = ResolutionContext.For(you, null, null, chosenTargets: null);
        await game.Services.Zones.MoveCardAsync(ownCopy, ZoneType.Graveyard, ZoneType.Exile, context);
        await game.Services.Zones.MoveCardAsync(opposingCopy, ZoneType.Graveyard, ZoneType.Exile, context);
        game.Leave(second, ZoneType.Exile);
        Assert.Equal(3, Assert.Single(announced.RetargetRequests!)!.MaxTargets);

        await game.ResolveAsync();

        Assert.Contains(first, opponent.Zones.Hand.GetCards());
        Assert.Contains(third, opponent.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(ZoneType.Battlefield, unchosen.Zone);
    }

    [Theory]
    [InlineData(2, true, 5)]
    [InlineData(4, true, 2)]
    [InlineData(4, false, 0)]
    [InlineData(2, true, 0)]
    public async Task NamedLibrarySearchShowsOnlyMatchesAndShufflesAfterTheChoice(int seats, bool searches, int take)
    {
        const string name = "Battalion Foot Soldier";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var hidden = game.Place(opponent, name, ZoneType.Library);
        var matches = Enumerable.Range(0, 5).Select(_ => game.Place(you, name, ZoneType.Library)).ToArray();
        var similar = game.Place(you, DefinitionBuild.Build(CardDefinition.Creature(name + " Witness", "", 2, 2).Build(), you),
            ZoneType.Library);
        var revealed = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var picks = 0;
        game.Script(you).QueueYesNo(searches);
        if (searches)
            for (var step = 0; step < Math.Min(matches.Length, take + 1); step++)
                game.Script(you).QueueLibraryPick(cards =>
                {
                    Assert.Equal(matches.Skip(picks).OrderBy(card => card.InstanceId),
                        cards.OrderBy(card => card.InstanceId));
                    return picks < take ? matches[picks++] : null;
                });

        var source = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "2W");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();

        Assert.Equal(take, picks);
        Assert.Equal(matches.Take(take), you.Zones.Hand.GetCards());
        Assert.Equal(take, revealed.Count);
        Assert.All(revealed, show => Assert.Null(show.Viewers));
        Assert.Equal(searches ? 1 : 0, shuffles.Count);
        Assert.Contains(similar, you.Zones.Library.GetCards());
        Assert.Contains(hidden, opponent.Zones.Library.GetCards());
    }

    [Theory]
    [Validates("Myr Servitor", 1)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ServitorsAreReturnedToTheirOwnersOnlyWhileTheSameServitorIsPresent(int seats, bool leaves)
    {
        const string name = "Myr Servitor";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, name);
        var buried = game.Players.Select(seat => game.Place(seat, name, ZoneType.Graveyard)).ToArray();
        var other = game.Place(game.Bob, "Myr Retriever", ZoneType.Graveyard);
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            if (leaves)
            {
                game.Leave(source, ZoneType.Exile);
                game.MoveOntoBattlefield(you, source);
            }
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        foreach (var card in buried)
        {
            Assert.Equal(leaves ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
            if (!leaves) Assert.Same(card.Owner, card.Controller);
        }
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    [Theory]
    [Validates("Muscle Burst", 1)]
    [InlineData(2, false, 5)]
    [InlineData(4, true, 4)]
    public Task FarmhandAddsOneOnlyToTheNamedSpellsCountWhileInTheGraveyard(int seats, bool exiled, int boost) =>
        CountContribution("Diligent Farmhand", "Muscle Burst", "Muscle Burst", seats, exiled, boost);

    internal static async Task CountContribution(string contributor, string name, string countedName, int seats, bool exiled, int boost)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, countedName, ZoneType.Graveyard);
        var farmhand = game.Place(opponent, contributor, ZoneType.Graveyard);
        var spell = game.Place(you, name, ZoneType.Hand);
        var definition = NamedCardFactory.DeclaredDefinitionOf(name)!;
        var fixture = DefinitionBuild.Build(CardDefinition.Instant("Fixture Different Spell", "{G}")
            .WithSpell(definition.Faces[0].Spell!).Build(), you);
        game.Place(you, fixture, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1GG");
        Assert.True(await game.CastAsync(you, fixture, target));
        await game.ResolveAsync();

        Assert.Equal(6, target.GetEffectivePower());
        Assert.False(CardNames.Has(farmhand, countedName));
        Assert.True(await game.CastAsync(you, spell, target));
        if (exiled)
            await game.Services.Zones.MoveCardAsync(farmhand, ZoneType.Graveyard, ZoneType.Exile,
                ResolutionContext.For(you, null, null, chosenTargets: null));
        await game.ResolveAsync();

        Assert.Equal(6 + boost, target.GetEffectivePower());
        Assert.Equal(6 + boost, target.GetEffectiveToughness());
    }
}
