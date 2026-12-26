using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastMarkerCountersInAGameTests
{
    private const string Post = "Adaptive Training Post";
    private const string Research = "Firemind's Research";

    [Theory]
    [InlineData(Post)]
    [InlineData(Research)]
    public void ThePrintedCastLineIsOwnedByOneReader(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card)[1].RecordText;
        DefinitionGenerator.Readers.Select(reader => reader.Read(card, line)).OfType<LineReading>()
            .Should().ContainSingle();
    }

    [Theory]
    [InlineData("it")]
    [InlineData("this artifact")]
    public void TheThresholdTriggerRoundTripsThroughItsSourceWriter(string recipient)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Post)!;
        var printed = PrintedLines.Of(card)[1].RecordText;
        var line = printed[..^"it.".Length] + recipient + ".";
        var host = recipient == "it" ? card
            : new CardEntity { Name = card.Name, TypeLine = card.TypeLine, OracleText = line };
        var family = new TriggeredLineFamily();
        var reading = family.Read(host, line);
        Assert.NotNull(reading);

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        frame.If.Should().Be(new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3, "this artifact"));
        frame.Effect.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject(recipient), CounterType.Charge, 1));

        var printedAgain = family.TryRender(reading);
        printedAgain.Should().Be(line);
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(printedAgain!, host, out _).Should().Be(frame);
        var source = AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call;
        source.Should().Contain($"new Affected.ThisObject(\"{recipient}\")")
            .And.Contain("new ConditionDef.SelfHasFewerCounters(CounterType.Charge, 3, \"this artifact\")");
    }

    [Fact]
    public async Task TwoCastsBelowTheThresholdFireButOnlyOneCanResolveBelowIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = InstallFirstLine(game, Post);
        source.Counters.Add(CounterType.Charge, 2);
        game.SetTurn(game.Alice);

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);

        game.Services.Triggers.PendingCount.Should().Be(1);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle();
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Charge).Should().Be(3);

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(0);
        source.Counters.Remove(CounterType.Charge, 1);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    // CR 603.4, 707.2: three firings wait together, each asks again as it resolves, and only of its own source.
    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public async Task ThreeCastsInARowStopAtTheThresholdOnEachSource(int before, int after)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = InstallFirstLine(game, Post);
        source.Counters.Add(CounterType.Charge, before);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        copy.Counters.Add(CounterType.Page, 5);

        for (var cast = 0; cast < 3; cast++)
            await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        source.Counters.Count(CounterType.Charge).Should().Be(before);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Charge).Should().Be(after);
        copy.Counters.Count(CounterType.Charge).Should().Be(3);
    }

    [Theory]
    [InlineData("Doubling Season", 4)]
    [InlineData("Solemnity", 2)]
    public async Task ReplacementAppliesToThePlacementAfterTheThresholdCheck(string replacement, int result)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = InstallFirstLine(game, Post);
        source.Counters.Add(CounterType.Charge, 2);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Charge).Should().Be(result);
    }

    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(3, 0, false)]
    public async Task TheConditionReadsTheDepartedObjectAndNothingIsPutOnTheReturnedOne(int beforeBlink, int afterBlink, bool met)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = InstallFirstLine(game, Post);
        source.Counters.Add(CounterType.Charge, 2);
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        var firing = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle().Which;

        using (game.Game.EnterScope())
        {
            if (beforeBlink == 3) source.Counters.Add(CounterType.Charge);
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            if (afterBlink > 0) source.Counters.Add(CounterType.Charge, afterBlink);
        }
        firing.CanBePutOnStack().Should().Be(met);

        await game.ResolveAsync();
        source.Counters.Count(CounterType.Charge).Should().Be(afterBlink);
    }

    [Fact]
    public async Task ASpellCopyDoesNotFireEitherSourceAndOnlyItsOwnControllerCanTriggerEach()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var first = InstallFirstLine(game, Post);
        var second = InstallFirstLine(game, Post);

        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Carol);
        game.Services.Triggers.PendingCount.Should().Be(2);
        using (game.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
            game.Services.Effects.Register(ControlEffects.Gain(second, game.Bob));
        }
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();
        first.Counters.Count(CounterType.Charge).Should().Be(1);
        second.Counters.Count(CounterType.Charge).Should().Be(1);
        second.Controller.Should().BeSameAs(game.Bob);

        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        await game.ResolveAsync();
        first.Counters.Count(CounterType.Charge).Should().Be(1);
        second.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    [Fact]
    public async Task OnePreventionStopsOnePlacementAndLaterCastsStopAtTheThreshold()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = InstallFirstLine(game, Post);
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == source, (_, _) => null, oneShot: true, prohibition: true));
        var additions = game.Record<CounterAddedEvent>();
        var (spell, _) = CastSpells.Of("Whenever you cast an instant or sorcery spell");
        game.SetTurn(game.Alice);
        for (var cast = 0; cast < 100; cast++)
        {
            await CastSpells.Cast(game, game.Alice, CastSpells.Hold(game, game.Alice, spell!));
            game.Services.Triggers.PendingCount.Should().Be(cast < 4 ? 1 : 0);
            await game.ResolveAsync();
        }
        additions.Select(added => added.Amount).Should().Equal(1, 1, 1);
        source.Counters.Count(CounterType.Charge).Should().Be(3);
    }

    [Fact]
    public async Task AFourthSeatCanConcedeWhileThePlacementReplacementsAreBeingOrdered()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var source = InstallFirstLine(game, Post);
        source.Counters.Add(CounterType.Charge, 2);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == source, (intent, _) => intent with { Amount = intent.Amount + 1 }));
        var decisions = 0;
        game.Services.Replacements.OrderChooser = (player, options) =>
        {
            player.Should().BeSameAs(game.Alice);
            options.Should().HaveCount(2);
            decisions++;
            game.Game.Leave(game.Players[3], LeaveReason.Conceded);
            return 0;
        };

        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
        await game.ResolveAsync();

        decisions.Should().Be(1);
        source.Counters.Count(CounterType.Charge).Should().BeOneOf(5, 6);
    }

    private static Permanent InstallFirstLine(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card)[1].RecordText;
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, card, out _);
        frame.Should().NotBeNull();
        var definition = CardDefinition.Artifact("Fixture Source", "{0}").WithAbility(frame!);
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
    }
}
