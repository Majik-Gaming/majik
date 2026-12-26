using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Padeem, Consul of Innovation in real games: "you control the artifact with the greatest mana value or tied for the
/// greatest mana value" (CR 603.4, 202.3), and the hexproof line.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GreatestManaValueInAGameTests
{
    private const string Padeem = "Padeem, Consul of Innovation";
    private const int Seed = 3529;

    public static TheoryData<int, string, string, bool> Boards()
    {
        var data = new TheoryData<int, string, string, bool>();
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add(seats, "{4}", "{3}", true);
            data.Add(seats, "{3}", "{3}", true);
            data.Add(seats, "{3}", "{4}", false);
            data.Add(seats, "", "", false);
            data.Add(seats, "", "{2}", false);
            data.Add(seats, "{0}", "", true);
            // Padeem (mana value 4) is no artifact.
            data.Add(seats, "{1}", "{2}", false);
        }

        return data;
    }

    // The other artifact is the last seat's, so every opponent is asked.
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task DrawsOnlyWithAGreatestArtifact(int seats, string yours, string theirs, bool draws)
    {
        using var game = Seats(seats);
        var padeem = Place(game, game.Alice, Padeem);
        if (yours.Length > 0) Relic(game, game.Alice, yours);
        if (theirs.Length > 0) Relic(game, game.Players[^1], theirs);

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem);

        Assert.Equal(draws, stacked);
        Assert.Equal(draws ? 1 : 0, drawn);
    }

    // CR 202.3, 202.3b, 202.3e, 707.2: X is zero, a copy has the copied cost, a token without one has zero, and a transforming
    // back face has its front face's.
    [Theory]
    [InlineData("x", "{1}", false)]
    [InlineData("x", "{0}", true)]
    [InlineData("copy", "{5}", true)]
    [InlineData("copy", "{6}", false)]
    [InlineData("treasure", "{1}", false)]
    [InlineData("treasure", "", true)]
    [InlineData("transformed", "{1}", true)]
    [InlineData("transformed", "{2}", false)]
    [InlineData("became a copy", "{5}", true)]
    [InlineData("became a copy", "{6}", false)]
    public async Task TheManaValueIsThePermanents(string kind, string theirs, bool draws)
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        switch (kind)
        {
            case "x": Relic(game, game.Alice, "{X}{X}"); break;
            case "copy": Assert.Single(TokenFactory.CreateCopies(Relic(game, game.Bob, "{5}"), game.Alice)); break;
            case "treasure":
                using (game.Game.EnterScope()) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
                break;
            case "became a copy":
                var trinket = Relic(game, game.Alice, "{1}");
                var model = Relic(game, game.Bob, "{5}");
                using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, trinket, model);
                break;
            default:
                var gargoyle = Place(game, game.Alice, "Thraben Gargoyle");
                using (game.Game.EnterScope()) gargoyle.MdfcState!.Transform();
                Assert.Equal("Stonewing Antagonizer", gargoyle.Name);
                break;
        }

        // For the copy, the original is Bob's and ties it; a greater third artifact is Carol's.
        if (theirs.Length > 0 && theirs != "{5}") Relic(game, game.Players[2], theirs);

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem);

        Assert.Equal(draws, stacked);
        Assert.Equal(draws ? 1 : 0, drawn);
    }

    [Theory]
    [InlineData("a creature made an artifact counts", true)]
    [InlineData("a permanent that lost the type does not", false)]
    [InlineData("a creature of greater value is ignored", true)]
    public async Task OnlyArtifactsAreCompared(string board, bool draws)
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        if (board.StartsWith("a creature made", StringComparison.Ordinal))
        {
            var giant = Place(game, game.Alice, "Hill Giant");
            game.Services.Effects.Register(TypeEffects.AddType(giant, CardType.Artifact));
            Relic(game, game.Bob, "{3}");
        }
        else if (board.StartsWith("a permanent that lost", StringComparison.Ordinal))
        {
            Relic(game, game.Alice, "{5}", "Fixture Trinket");
            game.Services.Effects.Register(new DefinedStaticEffect(
                ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Named("Fixture Trinket")),
                    new LayerPart.Type(TypeChange.Remove(types: [CardType.Artifact]))),
                Layer.Type, Place(game, game.Bob, "Grizzly Bears")));
            Relic(game, game.Alice, "{1}");
            Relic(game, game.Bob, "{3}");
        }
        else
        {
            Relic(game, game.Alice, "{1}");
            Place(game, game.Bob, "Hill Giant");
        }

        var (_, drawn) = await Upkeep(game, game.Alice, padeem);

        Assert.Equal(draws ? 1 : 0, drawn);
    }

    // CR 603.4: asked again as it resolves.
    [Theory]
    [InlineData(2, "destroyed")]
    [InlineData(4, "destroyed")]
    [InlineData(2, "outgrown")]
    [InlineData(4, "outgrown")]
    public async Task AResponseThatEndsTheConditionStopsTheDraw(int seats, string response)
    {
        using var game = Seats(seats);
        var padeem = Place(game, game.Alice, Padeem);
        var mine = Relic(game, game.Alice, "{3}");

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem, () =>
        {
            if (response == "destroyed") game.Leave(mine, ZoneType.Graveyard);
            else Relic(game, game.Players[^1], "{4}");
        });

        Assert.True(stacked);
        Assert.Equal(0, drawn);
    }

    // CR 603.4: not met as upkeep begins, so nothing triggers, whatever happens later.
    [Fact]
    public async Task BecomingGreatestAfterUpkeepBeganDrawsNothing()
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        Relic(game, game.Alice, "{3}");
        var theirs = Relic(game, game.Bob, "{4}");

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem, () => game.Leave(theirs, ZoneType.Graveyard));

        Assert.False(stacked);
        Assert.Equal(0, drawn);
    }

    // CR 603.4, 800.4a: the last opponent holds the greatest artifact and leaves while the ability would wait.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheGreatestOwnerConceding(bool triggered)
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        Relic(game, game.Alice, "{3}");
        var last = game.Players[^1];
        if (!triggered) Relic(game, last, "{5}");

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem, () =>
        {
            if (triggered) Relic(game, last, "{5}");
            _ = game.Game.ConcedeWhenNextChecked(last);
        });

        Assert.Equal(triggered, stacked);
        Assert.Equal(triggered ? 1 : 0, drawn);
    }

    // CR 603.3a, 113.7a: "you" is the ability's controller, and the source leaving changes nothing.
    [Theory]
    [InlineData("stolen")]
    [InlineData("gone")]
    public async Task TheAbilityKeepsItsControllerAndOutlivesPadeem(string response)
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        Relic(game, game.Alice, "{3}");
        Relic(game, game.Bob, "{2}");

        var (stacked, drawn) = await Upkeep(game, game.Alice, padeem, () =>
        {
            if (response == "stolen") padeem.ChangeController(game.Bob);
            else game.Leave(padeem, ZoneType.Graveyard);
        });

        Assert.True(stacked);
        Assert.Equal(1, drawn);
    }

    // CR 707.2: a token copy under another player asks that player's board on that player's upkeep.
    [Fact]
    public async Task ATokenCopyAsksItsOwnController()
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        var copy = Assert.Single(TokenFactory.CreateCopies(padeem, game.Bob));
        Relic(game, game.Bob, "{3}");
        Relic(game, game.Alice, "{2}");

        var (stacked, drawn) = await Upkeep(game, game.Bob, copy);

        Assert.True(stacked);
        Assert.Equal(1, drawn);
    }

    // CR 702.11b: the other line, with the controller of Padeem. The engine refuses the illegal target the script names.
    [ExpectsContainedFault]
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ArtifactsYouControlHaveHexproof(int seats)
    {
        using var game = Seats(seats);
        var padeem = Place(game, game.Alice, Padeem);
        var mine = Relic(game, game.Alice, "{2}");
        var other = game.Players[^1];

        Assert.False(await Shatter(game, other, mine));
        Assert.True(await Shatter(game, game.Alice, Relic(game, game.Alice, "{2}", "Fixture Spare")));
        await game.ResolveAsync();

        padeem.ChangeController(other);
        game.CheckStateBasedActions();
        Assert.True(await Shatter(game, other, mine));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABotCastsPadeemAndDrawsWithIt(int seats)
    {
        using var game = Seats(seats);
        foreach (var seat in game.Players) game.SetAgent(seat, new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 1)));
        for (var i = 0; i < 4; i++) Place(game, game.Alice, "Island");
        Relic(game, game.Alice, "{5}");
        var card = (Card)game.Place(game.Alice, Padeem, ZoneType.Hand);

        game.SetTurn(game.Alice);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        var library = game.Alice.Zones.Library.GetCards().Count();

        await game.RunTurnAsync(game.Alice, turn: 2 + seats);

        Assert.Equal(library - 2, game.Alice.Zones.Library.GetCards().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASaveWithTheAbilityWaitingReplays(int seats)
    {
        var mine = new Seat(Battlefield: [Padeem, "Darksteel Relic"]);
        GameFacade Position() => (seats == 2 ? LiveTable.Create(mine, new Seat())
            : LiveTable.Create(mine, new Seat(), new Seat(), new Seat())).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var priority = await Next(prompts);
        while (live.LiveStack.IsEmpty) priority = await Answer(live, prompts, priority, SnapshotReplayTests.NextCommand(live, priority));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var hand = live.Seats[0].Zones.Hand.GetCards().Count();
        var expected = await Resolve(live, prompts, priority);
        Assert.Equal(hand + 1, live.Seats[0].Zones.Hand.GetCards().Count());

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(expected, await Resolve(replay, repeated, restored));
    }

    [Fact]
    public void TheBoundConditionAllocatesNothingOnAWarmBoard()
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        var trigger = Assert.Single(padeem.Abilities.OfType<TriggeredAbility>());
        foreach (var seat in game.Players) Relic(game, seat, "{3}");
        var met = true;
        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 100; i++) met &= trigger.CanBePutOnStack();
        });

        Assert.True(met);
        Assert.Equal(0, bytes);
    }

    [Theory]
    [InlineData(GreatestMeasure.Power)]
    [InlineData(GreatestMeasure.Toughness)]
    public void AResolutionConditionReusesItsFilter(GreatestMeasure measure)
    {
        using var game = Seats(4);
        var source = Place(game, game.Alice, TargetPowerAndGreatestTieInAGameTests.Thicket);
        Place(game, game.Alice, "Grizzly Bears");
        var condition = new ConditionDef.YouControlGreatest(CardType.Creature, measure);
        var met = true;
        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 100; i++) met &= condition.Holds(source, game.Alice);
        });

        Assert.True(met);
        Assert.Equal(0, bytes);
    }

    // The temporary type applies before the grant and expires in cleanup (CR 613.1d, 613.1f, 702.11b, 514.2).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyAnArtifactPadeemProtectsItselfAndCountsForTheDraw(int seats)
    {
        using var game = Seats(seats);
        var padeem = Place(game, game.Alice, Padeem);
        var theirs = Relic(game, game.Players[^1], "{3}");
        Assert.False(padeem.HasEffectiveKeyword("Hexproof"));
        Assert.False(theirs.HasEffectiveKeyword("Hexproof"));
        game.Services.Effects.Register(TypeEffects.AddType(padeem, CardType.Artifact, untilEndOfTurn: true));
        Assert.True(padeem.HasEffectiveKeyword("Hexproof"));
        Assert.Equal((true, 1), await Upkeep(game, game.Alice, padeem));
        Assert.False(padeem.HasEffectiveKeyword("Hexproof"));
        Assert.Equal((false, 0), await Upkeep(game, game.Alice, padeem));
    }

    // The face-down creature still has no mana cost after gaining a type (CR 708.2a, 202.3a).
    [Theory]
    [InlineData("{0}", true)]
    [InlineData("{1}", false)]
    public async Task AFaceDownCreatureMadeAnArtifactHasManaValueZero(string cost, bool draws)
    {
        using var game = Seats(4);
        var padeem = Place(game, game.Alice, Padeem);
        var hidden = Place(game, game.Alice, "Hill Giant");
        hidden.MarkFaceDown();
        game.Services.Effects.Register(TypeEffects.AddType(hidden, CardType.Artifact, untilEndOfTurn: true));
        Relic(game, game.Players[^1], cost);
        Assert.Equal((draws, draws ? 1 : 0), await Upkeep(game, game.Alice, padeem));
    }

    [Theory]
    [InlineData("if you control the artifact with the greatest mana value, draw a card")]
    [InlineData("if you control the artifact with the greatest mana value or tied for the greatest power, draw a card")]
    [InlineData("if you control the creature with the greatest power or tied for the greatest power, draw a card")]
    [InlineData("if you control the creature with the greatest toughness or tied for the greatest toughness, draw a card")]
    [InlineData("if you control the creature with the greatest mana value or tied for the greatest mana value, draw a card")]
    [InlineData("draw a card if you control the artifact with the greatest mana value or tied for the greatest mana value")]
    [InlineData("draw a card if you control the creature with the greatest power or tied for the greatest power")]
    [InlineData("if you control the artifact with the greatest mana value or tied for the greatest mana value, draw a card instead")]
    public void OtherGreatestWordingsAreNotClaimed(string words) => Assert.True(
        TriggerProductGame.TryFrame("At the beginning of your upkeep", words) is not { } frame
        || TriggeredLineFamily.ProofOf(frame) is null);

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority)
    {
        while (!game.LiveStack.IsEmpty) priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand action)
    {
        await game.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<bool> Shatter(TestGame game, Player caster, Permanent target)
    {
        var shatter = game.Place(caster, "Shatter", ZoneType.Hand);
        game.AddMana(caster, "{1}{R}");
        return await game.CastAsync(caster, shatter, target);
    }

    private static TestGame Seats(int seats)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return seats == 2 ? new TestGame(alice: Seat(), bob: Seat())
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
    }

    private static Permanent Place(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static Permanent Relic(TestGame game, Player owner, string cost, string name = "Fixture Relic") =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(CardDefinition.Artifact(name, cost).Build(), owner));

    // The upkeep of <paramref name="you"/>: whether Padeem's ability waited there, and the cards drawn beside the turn's own.
    private static async Task<(bool Stacked, int Drawn)> Upkeep(TestGame game, Player you, Permanent padeem,
        Action? response = null)
    {
        game.SetTurn(you);
        var stacked = false;
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            stacked = game.Services.Stack.GetAll().Any(item => item is TriggeredAbility ability && ability.Source == padeem);
            response?.Invoke();
            return PriorityAction.Pass;
        });
        var hand = you.Zones.Hand.GetCards().Count();

        await game.RunTurnAsync(you);

        return (stacked, you.Zones.Hand.GetCards().Count() - hand - 1);
    }
}
