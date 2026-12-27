using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 601.2g, 605.3a. The greatest mana value among your commanders can't be projected past a sacrifice while a
/// control effect that the projection can't follow is in force. The spell stays on offer for a player, who can make the
/// mana first.</summary>
public sealed class UnprojectedManaMaximumInAGameTests
{
    [Fact]
    [ExpectsContainedFault]
    public async Task ThePlayerIsOfferedTheSpellAndPaysForItByHand()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Hill Giant"], Battlefield: ["Phyrexian Tower", "Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var giant = table.In(table.Alice, ZoneType.Hand, "Hill Giant");
        var tower = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Tower");
        var keeper = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var seat = Seat(table.Alice);
        var commander = new Creature("Fixture Commander", "{3}{G}", 2, 2);
        commander.SetOwner(table.Alice);
        table.PlaceBuilt(table.Alice, seat);
        table.PlaceBuilt(table.Alice, commander);
        Arrange(facade.Game, table.Alice, table.Bob, commander, keeper);
        table.PreferTargets.Add(keeper.InstanceId);

        var offered = false;
        var steps = table.InMain(
            () => new ActivateManaAbilityCommand(tower.InstanceId, "B"),
            () => new ActivateManaAbilityCommand(seat.InstanceId, "R"),
            () => LiveTable.Cast(giant));
        await table.RunAsync(prompt =>
        {
            if (table.AliceTurn && table.IsMain && !tower.IsTapped)
                offered |= prompt.LegalActions?.CastableCardIds.Contains(giant.InstanceId) == true;
            return steps(prompt);
        });

        offered.Should().BeTrue();
        table.Problems.Should().BeEmpty();
        keeper.Zone.Should().Be(ZoneType.Graveyard);
        commander.Controller.Should().BeSameAs(table.Alice);
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsContainedFault]
    public async Task ABotFinishesItsTurnWithoutTryingTheSpell(bool shippedBot)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Phyrexian Tower");
        var keeper = (Permanent)game.Place(you, "Grizzly Bears");
        var giant = game.Place(you, "Hill Giant", ZoneType.Hand);
        game.Place(you, Seat(you));
        var commander = game.Place(you, new Creature("Fixture Commander", "{3}{G}", 2, 2));
        Arrange(game.Game, you, game.Bob, commander, keeper);
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        giant.Zone.Should().Be(ZoneType.Hand);
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.Services.Decisions.IllegalAnswers(Majik.Core.Decisions.SeatKind.Bot).Should().Be(0);
    }

    private static Permanent Seat(Player owner) => (Permanent)DefinitionBuild.Build(
        CardDefinition.Artifact("Fixture Mana Seat", "{6}").WithAbility(new TapManaDef(default,
            Counted: new(new QuantityDef.InView(Quantity.GreatestManaValue(
                Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl)))))).Build(), owner);

    private static void Arrange(Majik.Core.Game.Game game, Player owner, Player borrower, Permanent commander, Permanent keeper)
    {
        game.Commanders.Designate(commander, owner, cards: null);
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(commander, borrower, keeper));
        game.Services.Effects.Register(new UnprojectedControl());
    }

    // Says that it can change who controls a commander, not when.
    private sealed class UnprojectedControl : ContinuousEffect
    {
        internal override ContinuousEffectDef PaymentFootprint { get; } = new(Selector.Permanents(new ObjectFilter.IsCommander()),
            [new LayerPart.Control(PlayerSelector.You)], DurationDef.Indefinite);
        public override Layer Layer => Layer.Control;
        public override bool AppliesTo(Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) { }
    }
}
