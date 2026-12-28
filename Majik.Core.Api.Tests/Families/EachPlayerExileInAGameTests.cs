using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ActivatedEachPlayerExilesFamily.FamilyName)]
public sealed partial class EachPlayerExileInAGameTests
{
    private const string CardName = "S.S. Botany Bay";
    private const string FamilyId = "line." + ActivatedEachPlayerExilesFamily.FamilyName;
    internal const string Fixture = "Exile fixture";
    internal const string Words = "{T}: Each opponent exiles a card from their graveyard. You may exile a card from your graveyard.";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedActivation,
        canPlay: name => NamedCardFactory.DeclaredDefinitionOf(name) is not null);

    private static async Task PlayPrintedActivation(string name)
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, name);
        var removed = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var stored = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueFromPile(stored);
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        Assert.Equal(ZoneType.Exile, removed.Zone);
        Assert.Equal(ZoneType.Exile, stored.Zone);
    }

    private const string Reader = "When this artifact leaves the battlefield, return the exiled cards to the battlefield under their owners' control.";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OpponentsChooseBeforeAnyCardMovesAndTheControllerMayDecline(int seats)
    {
        using var game = Table(seats);
        var source = Install(game, game.Alice, PrintedActivation());
        var ability = Activation(source);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var yards = game.Players.Skip(1).Select(player => game.Place(player, "Forest", ZoneType.Graveyard)).ToArray();
        var passedOver = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();

        game.SetTurn(game.Players[^1]);
        var asked = new List<Player>();
        foreach (var card in yards)
        {
            var chooser = card.Owner!;
            game.Script(chooser).QueueFromPile(options =>
            {
                asked.Add(chooser);
                Assert.Contains(card, options);
                Assert.All(options, option => Assert.Same(chooser, option.Owner));
                Assert.All(yards, pending => Assert.Equal(ZoneType.Graveyard, pending.Zone));
                return card;
            });
        }
        game.Script(game.Alice).QueueFromPile(options =>
        {
            Assert.Same(own, Assert.Single(options));
            Assert.All(yards, moved => Assert.Equal(ZoneType.Exile, moved.Zone));
            return null;
        });

        Assert.Empty(ability.TargetRequests);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(source.IsTapped);
        Assert.Empty(asked);
        await game.ResolveAsync();

        Assert.Equal(game.Players.Skip(seats - 1).Concat(game.Players.Skip(1).Take(seats - 2)), asked);
        Assert.All(yards, card => Assert.Equal(ZoneType.Exile, card.Zone));
        var exile = moves.Where(move => move.ToZone == ZoneType.Exile).ToArray();
        Assert.Equal(seats - 1, exile.Length);
        if (seats == 4) Assert.NotNull(Assert.Single(exile.Select(move => move.Simultaneous).Distinct()));
        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Graveyard, passedOver.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Wording = "each player")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Wording = "each opponent")]
    public async Task EachPlayerIncludesTheControllerAndSkipsEmptyYards(bool eachPlayer)
    {
        using var game = Table(3);
        var words = eachPlayer ? Words.Replace("Each opponent", "Each player", StringComparison.Ordinal) : Words;
        var frame = ReadFixture(words);
        var source = Install(game, game.Bob, frame);
        game.SetTurn(game.Carol);
        var first = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var second = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var carol = game.Place(game.Carol, "Island", ZoneType.Graveyard);
        if (eachPlayer) game.Script(game.Bob).QueueFromPile(first);
        game.Script(game.Bob).QueueFromPile(second);
        Assert.True(await game.ActivateAsync(game.Bob, Activation(source)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, carol.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(eachPlayer ? ZoneType.Exile : ZoneType.Graveyard, first.Zone);
    }

    [Fact]
    public async Task AllEmptyYardsStillAllowTheAbilityToResolve()
    {
        using var game = Table(4);
        var source = Install(game, game.Alice, PrintedActivation());
        var resolved = game.Record<StackObjectResolvedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        var stackObject = game.Services.Stack.Top;
        await game.ResolveAsync();
        Assert.Contains(resolved, result => ReferenceEquals(stackObject, result.StackObject));
        Assert.All(game.Players, player => Assert.Empty(player.Zones.Exile.CardsView));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task TheActivatorUsesTheirOwnYardAndOnlyCommittedExileObjectsAreLinked(int seats)
    {
        using var game = Table(seats);
        var source = Install(game, game.Alice, LinkedFrame());
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        var redirected = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        var chosen = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        game.Script(game.Bob).QueueFromPile(chosen);
        Assert.True(await game.ActivateAsync(game.Bob, Activation(source)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, redirected.Zone);
        Assert.Same(chosen, Assert.Single(game.Game.ExiledWith(source.Ref)));
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCardTo(chosen, ZoneType.Graveyard);
            game.Services.Zones.MoveCardTo(chosen, ZoneType.Exile);
        }
        Assert.Empty(game.Game.ExiledWith(source.Ref));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public async Task AbilityCopiesShareTheSourceButPermanentCopiesHaveTheirOwnLinks(int seats)
    {
        using var game = Table(seats);
        var source = Install(game, game.Alice, LinkedFrame());
        var shell = (Permanent)game.Place(game.Alice, "Sol Ring");
        var bobFirst = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var bobSecond = game.Place(game.Bob, "Island", ZoneType.Graveyard);
        var ownFirst = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var ownSecond = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        game.Script(game.Bob).QueueFromPile(bobFirst);
        game.Script(game.Bob).QueueFromPile(bobSecond);
        game.Script(game.Alice).QueueFromPile(ownFirst);
        game.Script(game.Alice).QueueFromPile(ownSecond);

        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
                game.Alice, game.Services.EventBus);
        await game.ResolveAsync();
        Assert.Equal(new[] { bobFirst, ownFirst, bobSecond, ownSecond }, game.Game.ExiledWith(source.Ref));

        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, shell, source, expiresAtEndOfTurn: true);
        var third = game.Place(game.Bob, "Mountain", ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Alice, Activation(shell)));
        await game.ResolveAsync();
        Assert.Same(third, Assert.Single(game.Game.ExiledWith(shell.Ref)));
        Assert.Equal(4, game.Game.ExiledWith(source.Ref).Count);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task ASourceThatLeavesAndReturnsDoesNotInheritAnOutstandingActivationsLinks()
    {
        using var game = Table(4);
        var source = Install(game, game.Alice, LinkedFrame());
        var previous = source.Ref;
        var card = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        IReadOnlyList<ICard>? oldLinks = null;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => oldLinks = game.Game.ExiledWith(previous));
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        using (game.Game.EnterScope())
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.NotEqual(previous, source.Ref);
        Assert.Same(card, Assert.Single(oldLinks!));
        Assert.Empty(game.Game.ExiledWith(source.Ref));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderStaysLinkedOnlyWhileItStaysInExile(bool toCommandZone)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Bob)[0];
        game.Place(game.Bob, commander, ZoneType.Graveyard);
        var source = Install(game, game.Alice, LinkedFrame());
        game.Script(game.Bob).QueueFromPile(commander);
        game.Script(game.Bob).QueueYesNo(toCommandZone);
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        await game.ResolveAsync();

        Assert.Equal(toCommandZone ? ZoneType.Command : ZoneType.Exile, commander.Zone);
        Assert.Equal(toCommandZone ? Array.Empty<ICard>() : [commander], game.Game.ExiledWith(source.Ref));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task EachSeatCanChooseFromALargeYardAndOnlyTheSelectedCardsMove(int count)
    {
        using var game = Table(4);
        var source = Install(game, game.Alice, PrintedActivation());
        foreach (var player in game.Players.Skip(1))
        {
            for (var i = 1; i < count; i++) game.Place(player, "Forest", ZoneType.Graveyard);
            var selected = game.Place(player, "Island", ZoneType.Graveyard);
            game.Script(player).QueueFromPile(options =>
            {
                Assert.Equal(count, options.Count);
                return selected;
            });
        }
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        await game.ResolveAsync();
        Assert.All(game.Players.Skip(1), player =>
        {
            Assert.Equal(count - 1, player.Zones.Graveyard.Count);
            Assert.Equal("Island", Assert.Single(player.Zones.Exile.CardsView).Name);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsPreserveGraveyardUtilityAndStoreACreatureOnlyWithALiveLink(bool clientBot, bool linked)
    {
        using var game = Table(2);
        var source = Install(game, game.Alice, linked ? LinkedFrame() : PrintedActivation());
        var reanimate = game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var flashback = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        var opposing = game.Place(game.Bob, "Island", ZoneType.Graveyard);
        var threat = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? BotSeat.Create(player, "Default", seed: 1, strategy: "heuristic") : new HeuristicBotAgent());
        await game.ResolveAsync();
        Assert.Equal(linked ? ZoneType.Exile : ZoneType.Graveyard, reanimate.Zone);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Graveyard, flashback.Zone);
        Assert.Equal(ZoneType.Exile, opposing.Zone);
        Assert.Equal(ZoneType.Graveyard, threat.Zone);
    }

    [Fact]
    public void ASecondExileWriterWithoutLinkSupportRefusesTheFace()
    {
        var row = Row(Words + "\n" + Reader + "\nSacrifice a Treasure: Exile the top card of your library. You may play it this turn.");
        var result = DefinitionGenerator.Generate(row);
        Assert.Null(result.Card);
        Assert.Contains(result.Refusals, reason => reason.Contains("without recording them", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnrecordedExileOnARecordingLineACostOrAReplacementRefusesTheFace()
    {
        var frame = LinkedFrame();
        Assert.Null(Problem(Words, frame));
        Assert.Contains("line 1 ", Problem(Words[..^1] + ", then exile the top card of your library.", frame));
        Assert.Contains("line 1 ", Problem("Exile a card from your hand, " + Words, frame));
        Assert.Contains("line 2 ", Problem(Words + "\nIf a creature would die, exile it instead.", frame, new AbilityDef.Keyword("Fixture")));

        static string? Problem(string words, params AbilityDef[] abilities) => ExileLinkage.Problem(Row(words),
            [.. abilities.Select((ability, index) => new GeneratedLine(index + 1, new LineReading("fixture", ""), "", Seq.Of(ability)))]);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, false, true)]
    [InlineData(4, true, true)]
    public async Task TheLinkedLineOfTheSameObjectReturnsWhatTheActivationExiled(int seats, bool copied, bool phasesOut)
    {
        using var game = Table(seats);
        var card = DefinitionGenerator.Generate(Row(Words + "\n" + Reader)).Card!;
        var original = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(card.Definition, game.Alice));
        var source = original;
        if (copied)
        {
            source = (Permanent)game.Place(game.Alice, "Sol Ring");
            using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, source, original);
            original.Tap(); // A bot's priority must not activate this one too.
        }
        var given = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var own = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        if (!phasesOut) game.Script(game.Alice).QueueFromPile(own);

        Assert.True(await game.ActivateAsync(game.Alice, Activation(source)));
        if (phasesOut)
        {
            // CR 702.26b,d: phasing out in response is no zone change, so the same object still has the card.
            game.SetAgent(game.Alice, new HeuristicBotAgent());
            source.SetPhasedStatus(new(game.Alice.Id));
        }
        await game.ResolveAsync();
        if (phasesOut) source.SetPhasedStatus(null);
        Assert.Equal(ZoneType.Exile, given.Zone);
        // The bot stores nothing under a source it can't use now.
        Assert.Equal(phasesOut ? ZoneType.Graveyard : ZoneType.Exile, own.Zone);

        if (copied) game.Leave(original, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, given.Zone);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, given.Zone);
        Assert.Same(game.Bob, given.Controller);
        Assert.Equal(phasesOut ? ZoneType.Graveyard : ZoneType.Battlefield, own.Zone);
    }

    private static TestGame Table(int seats) => new(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static ActivatedAbility Activation(Permanent source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
        candidate => candidate.Definition is ActivatedAbilityDef
        {
            Effect: EffectDef.EachPlayerExiles or EffectDef.Sequence
                { Steps: [EffectDef.EachPlayerExiles, EffectDef.EachPlayerExiles] },
        });

    internal static Permanent Install(TestGame game, Player owner, ActivatedAbilityDef frame) =>
        (Permanent)game.Place(owner, BuildFixture(owner, frame));

    internal static ICard BuildFixture(Player owner, ActivatedAbilityDef frame) =>
        DefinitionBuild.Build(CardDefinition.Artifact(Fixture, "{0}").WithAbility(frame).Build(), owner);

    private static CardEntity Row(string words) => new()
        { Name = Fixture, TypeLine = "Artifact", ManaCost = "{0}", Layout = "normal", OracleText = words };

    internal static ActivatedAbilityDef ReadFixture(string words) => ReadActivation(Row(words));

    internal static ActivatedAbilityDef LinkedFrame()
    {
        var result = DefinitionGenerator.Generate(Row(Words + "\n" + Reader));
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        Assert.Contains("ForLinked = true", DefinitionSource.Write(result.Card), StringComparison.Ordinal);
        var frame = Assert.Single(result.Card.Lines.SelectMany(line => line.Abilities).OfType<ActivatedAbilityDef>());
        Assert.All(Assert.IsType<EffectDef.Sequence>(frame.Effect).Steps,
            step => Assert.True(Assert.IsType<EffectDef.EachPlayerExiles>(step).ForLinked));
        return frame;
    }

    private static ActivatedAbilityDef PrintedActivation() => ReadActivation(EmbeddedCardRepository.Shared.GetByName(CardName)!);

    private static ActivatedAbilityDef ReadActivation(CardEntity row)
    {
        var line = Assert.Single(PrintedLines.Of(row), line => line.Text.StartsWith("{T}: ", StringComparison.Ordinal));
        var family = Assert.Single(DefinitionGenerator.Readers, family => family.Read(row, line) is not null);
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line.Text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), row));
        return Assert.IsType<ActivatedAbilityDef>(Assert.Single(family.Define(reading)!.Value));
    }
}
