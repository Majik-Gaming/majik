using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class CasterAwareEntryInAGameTests
{
    private const string Head = "When this creature enters";
    private const string Words = "if you cast it, draw a card";
    private const string Fixture = "Fixture Caster Witness";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerOfAStolenSpellDidNotCastIt(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game);
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, source));

        using (game.Game.EnterScope())
        {
            // Model a spell-control change while keeping the exact card object and
            // its cast. The alternate controller resolves it via the normal stack path.
            Assert.IsType<Spell>(game.Services.Stack.Pop());
            OntoTheStack.Put(game.Services.Stack, new Spell(source, game.Bob), events: null);
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Same(game.Bob, source.Controller);
        Assert.True(source.WasCast);
        Assert.Equal(game.Alice.Id, source.CasterSeatId);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2, "control")]
    [InlineData(4, "control")]
    [InlineData(2, "leave")]
    [InlineData(4, "leave")]
    [InlineData(2, "blink")]
    [InlineData(4, "blink")]
    [InlineData(2, "additional firing")]
    [InlineData(4, "additional firing")]
    public async Task TheFiringKeepsItsControllerAndReadsItsOwnSource(int seats, string change)
    {
        using var game = Seats(seats);
        var source = Source(game);
        await CastAndStackEntry(game, source);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var original = Assert.IsType<TriggeredAbility>(entry.Object);

        switch (change)
        {
            case "control":
                source.ChangeController(game.Bob);
                break;
            case "leave":
            case "blink":
                game.Leave(source, ZoneType.Exile);
                if (change == "blink") game.MoveOntoBattlefield(game.Bob, source);
                Assert.Null(source.CasterSeatId);
                Assert.Equal(game.Alice.Id, ObjectViews.CasterOf(source, original.SourceObject));
                Assert.Equal(0, game.Services.Triggers.PendingCount);
                break;
            case "additional firing":
                using (game.Game.EnterScope())
                {
                    var extra = original.NewFiring();
                    extra.NoteSourceWhenTriggered(waitsForTheStack: false);
                    OntoTheStack.Put(stack, extra, game.Services.EventBus);

                    // Supply a waiting firing for Bob so the resolution check can fail
                    // independently of the check at the entry event.
                    var mismatched = original.NewFiring();
                    source.ChangeController(game.Bob);
                    mismatched.NoteSourceWhenTriggered(waitsForTheStack: false);
                    source.ChangeController(game.Alice);
                    Assert.Same(game.Bob, mismatched.Controller);
                    OntoTheStack.Put(stack, mismatched, game.Services.EventBus);
                }
                Assert.Equal(3, stack.Count);
                break;
        }

        await game.ResolveAsync();
        Assert.Equal(change == "additional firing" ? 2 : 1, game.Alice.Zones.Hand.GetCards().Count());
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Graveyard)]
    public async Task MovingItOntoTheBattlefieldMakesNoFiring(ZoneType from)
    {
        using var game = Seats(2);
        var source = Source(game, from);
        game.MoveOntoBattlefield(game.Alice, source);

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Null(source.CasterSeatId);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(ZoneType.Hand, false)]
    [InlineData(ZoneType.Exile, false)]
    [InlineData(ZoneType.Graveyard, false)]
    [InlineData(ZoneType.Exile, true)]
    public async Task AFreeCastStampsTheActualSeatFromEachZone(ZoneType from, bool castCopy)
    {
        using var game = Seats(4);
        var source = Source(game, from, mana: "{4}");
        source.IsCardCopy = castCopy;
        var caster = from == ZoneType.Hand ? game.Alice : game.Bob;
        game.SetTurn(caster);
        var effect = Effect.WithContext("Cast the witness", async context =>
            await context.Game!.CastWhileResolving!(caster, source, EffectCast.WithoutPaying(), context.Ct));
        game.PushSpell(caster, new Sorcery("Fixture Permission", ""), effect);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Same(caster, source.Controller);
        Assert.Equal(caster.Id, source.CasterSeatId);
        Assert.Equal(from == ZoneType.Hand, source.WasCastFromHand);
        Assert.Single(caster.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task ACopyOfAPermanentSpellEntersWithoutTheCasterStamp()
    {
        using var game = Seats(4);
        var source = Source(game);
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, source));
        using (game.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
            await ResolveOne(game);
        }

        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        Assert.Null(token.CasterSeatId);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task SuspendDoesNotStampUntilTheCast()
    {
        using var game = Seats(2);
        var source = Source(game, mana: "{4}");
        var suspend = new SuspendAlternativeCost(1, ManaCost.Zero);
        source.SetPrintedSuspend(suspend);
        SuspendAbility.Attach(source, game.Alice);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AlternativeCost: suspend)));
        Assert.True(source.IsSuspended);
        Assert.Null(source.CasterSeatId);

        game.Script(game.Alice).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.True(source.WasCastFromSuspend);
        Assert.Equal(game.Alice.Id, source.CasterSeatId);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task TheCasterConcedesWithTheEntryAbilityWaiting()
    {
        using var game = Seats(4);
        var source = Source(game);
        await CastAndStackEntry(game, source);
        source.ChangeController(game.Bob);
        var departure = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.True(game.Alice.HasLost);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        Assert.Equal(0, game.Services.Stack.Count);
    }

    [Fact]
    public async Task KickerAndTheCasterAreBothKept()
    {
        using var game = Seats(2);
        var source = Source(game);
        var kicker = new KickerAdditionalCost(source, ManaCost.Parse("{1}"));
        source.SetPrintedKickerCost(kicker.KickerCost);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AdditionalCosts: [kicker])));
        await game.ResolveAsync();

        Assert.True(source.WasKicked);
        Assert.Equal(game.Alice.Id, source.CasterSeatId);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task EscapeAndTheCasterAreBothKept()
    {
        using var game = Seats(2);
        var source = Source(game, ZoneType.Graveyard);
        source.SetPrintedCastCosts(null, null, escape: new EscapeDescriptor(ManaCost.Zero, 1));
        var payment = game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        game.SetTurn(game.Alice);

        var escape = new EscapeAlternativeCost(ManaCost.Zero, 1, source);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AlternativeCost: escape)));
        await game.ResolveAsync();

        Assert.True(source.WasCastForEscape);
        Assert.Equal(ZoneType.Exile, payment.Zone);
        Assert.Equal(game.Alice.Id, source.CasterSeatId);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task EachOfAHundredCastsAndReentriesUsesTheCurrentObject()
    {
        using var game = Seats(2);
        var source = Source(game);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 100; i++)
        {
            Assert.True(await game.CastAsync(game.Alice, source));
            await game.ResolveAsync();
            Assert.Equal(game.Alice.Id, source.CasterSeatId);
            var drawn = Assert.Single(game.Alice.Zones.Hand.GetCards());
            using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(drawn, ZoneType.Library);

            game.Leave(source, ZoneType.Graveyard);
            game.MoveOntoBattlefield(game.Alice, source);
            Assert.Null(source.CasterSeatId);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            game.Leave(source, ZoneType.Hand);
        }
    }

    [Fact]
    public void TheConditionRoundTripsThroughTheReaderAndSourceWriter()
    {
        var frame = TriggerProductGame.Frame(Head, Words);
        Assert.IsType<ConditionDef.SourceWasCastByYou>(frame.If);
        Assert.Equal("caster", TriggerProduct.ConditionOf(frame.If!)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
        var session = Grammar.Engine.Start();
        Assert.Equal($"{Head}, {Words}.", session.Render(NodeKind.Ability, frame));
        var written = Assert.Single(AbilitySource.Writers.Select(writer => writer.Writer.TryWriteAbility(frame, Fixture))
            .OfType<AbilitySourceCall>());
        Assert.Contains("If = new ConditionDef.SourceWasCastByYou()", written.Call);
    }

    [Theory]
    [InlineData(Head, "if it was cast, draw a card")]
    [InlineData(Head, "if you cast it from your hand, draw a card")]
    [InlineData(Head, "if you cast it, draw a card, then discard a card")]
    [InlineData("Whenever this creature attacks", Words)]
    public void DifferentHeadsAndUnprovedCombinationsAreRefused(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    private static TestGame Seats(int seats) => new(
        alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
        carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null,
        dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null);

    private static Permanent Source(TestGame game, ZoneType zone = ZoneType.Hand, string mana = "{0}") =>
        (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature(Fixture, mana, 2, 2)
                .WithAbility(TriggerProductGame.Frame(Head, Words)).Build(), game.Alice), zone);

    private static async Task ResolveOne(TestGame game) =>
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());

    private static async Task CastAndStackEntry(TestGame game, Permanent source)
    {
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, source));
        using var scope = game.Game.EnterScope();
        await ResolveOne(game);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
    }
}
