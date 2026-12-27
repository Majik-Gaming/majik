using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedNextCastCopyInAGameTests
{
    [Fact]
    public async Task PayingInResponseCanRestoreTheThresholdByResolution()
    {
        using var game = Table(4);
        var post = Install(game, 2);
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await CounterAbilityGame.PutPending(game, game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        post.Counters.Add(CounterType.Charge);
        Assert.True(await Activate(game, post));
        Assert.Equal(0, Charges(post));
        await game.ResolveAsync();
        Assert.Equal(1, Charges(post));
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Single(copies);
        Assert.Equal(2, Charges(post));
    }

    [Theory]
    [InlineData("{1}")]
    [InlineData("{T}")]
    [InlineData("{1}, {T}, Remove three charge counters from this artifact")]
    public async Task SupportedPriceRowsRoundTripAndPayBeforeRegistering(string price)
    {
        const string instruction =
            "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.";
        using var game = Table(4);
        var line = price + ": " + instruction;
        var card = Printing(line);
        var family = new SimpleActivationFamily();
        var reading = Assert.Single(DefinitionGenerator.Readers.Select(reader => reader.Read(card, line)).OfType<LineReading>());
        Assert.Equal(Row, family.PartitionOf(reading));
        Assert.Equal(line, family.TryRender(reading));
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.Contains("new EffectDef.CopyNextInstantOrSorcery()", AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call);
        var mandatory = line.Replace("may choose", "choose", StringComparison.Ordinal);
        var twice = line.Replace("copy that spell", "copy that spell twice", StringComparison.Ordinal);
        Assert.Null(family.Read(Printing(mandatory), mandatory));
        Assert.Null(family.Read(Printing(twice), twice));

        var builder = CardDefinition.Artifact(card.Name, "{2}").WithAbility(frame);
        var fixture = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(builder.Build(), game.Alice));
        var run = new SimpleActivationGame(game, game.Alice, fixture, line);
        run.Arrange();
        var copies = game.Record<SpellCopiedEvent>();
        Assert.True(await run.ActivateAsync(Assert.Single(fixture.Abilities.OfType<ActivatedAbility>())));
        run.CheckPaid();
        await game.ResolveAsync();
        run.Check();
        await ScenarioKit.Cast(game, game.Alice, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Single(copies);

        static CardEntity Printing(string words) =>
            new() { Name = "Copy Fixture", TypeLine = "Artifact", OracleText = words };
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public async Task ATokenCopyAtThreeSeatsStillCopiesASpellCounteredToExile()
    {
        using var game = new TestGame(carol: new TestSeat());
        game.SetTurn(game.Alice);
        var post = Install(game, 0);
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateCopies(post, game.Alice, zones: game.Services.Zones).Single();
        token.Counters.Add(CounterType.Charge, 3);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        Assert.True(await Activate(game, token));
        await game.ResolveAsync();

        var copies = game.Record<SpellCopiedEvent>();
        var shock = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, "Shock", ZoneType.Hand), "R", game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", shock);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, shock.Card.Zone);
        Assert.Same(game.Alice, Assert.Single(copies).Spell.Controller);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task AnOpponentConcedingDuringRetargetLeavesTheOtherSeatsOffered()
    {
        using var game = Table(4);
        var post = Install(game, 3);
        Assert.True(await Activate(game, post));
        await game.ResolveAsync();
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        Task? concession = null;
        game.Script(game.Alice).OtherTargets = request =>
        {
            if (concession is not null)
            {
                Assert.DoesNotContain(game.Bob, request.LegalCandidates);
                return [game.Carol];
            }
            Assert.Contains(game.Bob, request.LegalCandidates);
            concession = game.Game.ConcedeWhenNextChecked(game.Bob);
            return [];
        };
        await game.ResolveAsync();
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Single(copies);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartingControllerTakesTheirActivationOrRegistrationWithThem(bool resolved)
    {
        using var game = Table(4);
        var post = Install(game, 3);
        Assert.True(await Activate(game, post));
        if (resolved) await game.ResolveAsync();

        using (game.Game.EnterScope())
            game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, trigger => trigger.Controller == game.Alice);
        var copies = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Bob, "Dark Ritual", "B");
        await game.ResolveAsync();
        Assert.Empty(copies);
    }
}
