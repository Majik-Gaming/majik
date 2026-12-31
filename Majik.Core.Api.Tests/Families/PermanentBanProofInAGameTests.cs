using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PermanentBanProofInAGameTests
{
    public static TheoryData<string> Cards() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null)
            .Where(card => PermanentBanGame.AuraLine(card) is { } line && new StaticCombatRestrictionFamily().Read(card, line) is not null
                || Majik.Core.CardText.PrintedLines.Of(card).Any(line => PermanentBanGame.IsDetain(line.Text)))
            .Select(card => card.Name)];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ThePrintedBanWorksForTwoAndFourSeats(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var aura = PermanentBanGame.AuraLine(card);
        foreach (var seats in new[] { 2, 4 })
        {
            using var table = Table.SeatAtLeast(seats);
            if (aura is not null) await PermanentBanGame.PlayAura(name, aura, Variant.Plain);
            else await PermanentBanGame.PlayDetain(name, Majik.Core.CardText.PrintedLines.Of(card).Single(line => PermanentBanGame.IsDetain(line.Text)).Text, Variant.Plain);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOptionalDetainResolvesWithNoTargetsOrWithTheSurvivingTarget(bool chooseTwo)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        var first = PermanentBanGame.Druid(game, game.Bob);
        var second = PermanentBanGame.Druid(game, game.Carol);
        var card = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets(chooseTwo ? [first, second] : []);
        Assert.True(await game.CastAsync(game.Alice, card));
        if (chooseTwo) game.Leave(first, ZoneType.Exile);
        var receipts = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();

        Assert.Equal(chooseTwo, game.Services.Effects.HasActivationRestriction(second));
        Assert.False(game.Services.Effects.HasActivationRestriction(first));
        var action = Assert.Single(receipts.Where(receipt => receipt.Action == KeywordActionFamilies.Detain));
        if (chooseTwo) Assert.Same(second, Assert.Single(action.Objects));
        else Assert.Empty(action.Objects);
    }

    [Fact]
    public async Task DetainOutlivesThePlayerUntilTheirNextTurnWouldHaveBegun()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var target = PermanentBanGame.Druid(game, game.Bob);
        var source = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();

        game.Game.Leave([game.Alice], LeaveReason.Conceded);
        Assert.True(game.Services.Effects.HasActivationRestriction(target));
        var states = new List<bool>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(_ => states.Add(game.Services.Effects.HasActivationRestriction(target)));
        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 4);
        Assert.Equal([true, false], states);
    }

    [Theory]
    [InlineData(false, "Arrest", "2W")]
    [InlineData(true, "Arrest", "2W")]
    [InlineData(false, "Lyev Decree", "1W")]
    [InlineData(true, "Lyev Decree", "1W")]
    public async Task BothBotsTargetTheUsefulEnemyPermanent(bool client, string name, string cost)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        var locked = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var ordinary = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var druid = PermanentBanGame.Druid(game, game.Players[3]);
        var ourDruid = PermanentBanGame.Druid(game, game.Alice);
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, locked));
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotBlock, locked));
        effects.Register(RuleEffects.CantActivate(locked, excludesManaAbilities: false));

        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, cost);
        game.SetAgent(game.Alice, client
            ? BotSeat.Create(game.Alice, "Default", seed: 361, strategy: "heuristic")
            : new HeuristicBotAgent());
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.True(effects.HasActivationRestriction(druid));
        Assert.Equal(name == "Lyev Decree", effects.HasActivationRestriction(ordinary));
        Assert.False(effects.HasActivationRestriction(ourDruid));
    }
}
