using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class ActivationConditionControlGuardTests
{
    // The same printed condition can appear on several cards, or twice on one.
    public static TheoryData<string, string, string> ManaLines => new()
    {
        { "Hushwood Verge", "W", "Forest" },
        { "Floodfarm Verge", "U", "Plains" },
        { "Gloomlake Verge", "B", "Island" },
        { "Blazemire Verge", "R", "Swamp" },
        { "Mox Jasper", "U", "Shivan Dragon" },
        { "Thornspire Verge", "G", "Mountain" },
        { "Nimbus Maze", "U", "Plains" },
        { "Spire of Industry", "U", "Ornithopter" },
        { "Riverpyre Verge", "U", "Island" },
        { "Willowrush Verge", "G", "Forest" },
        { "Mox Opal", "U", "Metalcraft" },
        { "Sunbillow Verge", "R", "Mountain" },
        { "Wastewood Verge", "B", "Swamp" },
        { "Bleachbone Verge", "W", "Plains" },
        { "Nimbus Maze", "W", "Island" },
    };

    public static TheoryData<string, string> BattlefieldLines => new()
    {
        { "Bonders' Enclave", "Shivan Dragon" },
        { "Sea Gate Wreckage", "Empty hand" },
        { "Hired Claw", "Opponent lost life" },
        { "Tectonic Edge", "Opponent controls four lands" },
    };

    public static TheoryData<string, string> GraveyardLines => new()
    {
        { "Vivien's Jaguar", "Vivien Reid" },
        { "Fleshless Gladiator", "Poisoned opponent" },
        { "Heron-Blessed Geist", "Glorious Anthem" },
        { "Bloodsoaked Champion", "Attacked" },
    };

    [Fact]
    public void EveryImplementedCatalogOccurrenceHasAScenario()
    {
        var cards = AbilityCatalog.Pool()
            .Where(card => card.IsImplemented || CardRecords.All.ContainsKey(card.Name))
            .SelectMany(card => PrintedLines.Of(card)
                .Where(line => line.Text.Contains("Activate only if you ", StringComparison.Ordinal)
                            || line.Text.Contains("Activate only if an opponent ", StringComparison.Ordinal))
                .Select(_ => card.Name));
        var scenarios = ManaLines.Select(row => (string)row[0])
            .Concat(BattlefieldLines.Select(row => (string)row[0]))
            .Concat(GraveyardLines.Select(row => (string)row[0]))
            .Append("Fanatic of Rhonas")
            .Append("Falkenrath Pit Fighter")
            .Append("Sungold Sentinel");
        scenarios.Should().BeEquivalentTo(cards);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4074")]
    public Task FanaticOfRhonasChecksTheActivatorsCreatures() =>
        ManaConditionFollowsControl("Fanatic of Rhonas", "GGGG", "Shivan Dragon");

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4325")]
    public async Task FalkenrathPitFighterChecksTheActivatorsOpponents()
    {
        foreach (var bobMeetsCondition in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            game.SetTurn(game.Bob, turn: 2);
            var source = Steal(game, "Falkenrath Pit Fighter");
            var discard = game.Place(game.Bob, "Forest", ZoneType.Hand);
            game.Script(game.Bob).QueueFromHand(discard);
            game.Script(game.Bob).QueueFromBattlefield(source);
            (bobMeetsCondition ? game.Alice : game.Bob).LoseLife(1);
            game.AddMana(game.Bob, "1R");
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();
            (await game.ActivateAsync(game.Bob, ability)).Should().Be(bobMeetsCondition);
        }
    }

    [Theory]
    [MemberData(nameof(ManaLines))]
    public async Task ManaConditionFollowsControl(string name, string output, string requirement)
    {
        foreach (var bobMeetsCondition in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            game.SetTurn(game.Bob, turn: 2);
            var source = Steal(game, name);
            source.ClearSummoningSickness();
            var qualifyingPlayer = bobMeetsCondition ? game.Bob : game.Alice;
            if (requirement == "Metalcraft")
            {
                // Mox Opal counts itself for Bob. Give Alice three other artifacts.
                game.Place(qualifyingPlayer, "Ornithopter");
                game.Place(qualifyingPlayer, "Memnite");
                if (!bobMeetsCondition) game.Place(qualifyingPlayer, "Darksteel Citadel");
            }
            else
            {
                game.Place(qualifyingPlayer, requirement);
            }

            var mana = source.Abilities.OfType<IManaAbility>()
                .Single(ability => ability.ManaGenerated.Equals(ManaCost.Parse(output)));
            await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(source, mana));
            source.IsTapped.Should().Be(bobMeetsCondition, "{0}'s {1} ability uses Bob's battlefield", name, output);
        }
    }

    [Theory]
    [MemberData(nameof(BattlefieldLines))]
    public async Task BattlefieldConditionFollowsControl(string name, string requirement)
    {
        foreach (var bobMeetsCondition in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            game.SetTurn(game.Bob, turn: 2);
            var source = Steal(game, name);
            var qualifyingPlayer = bobMeetsCondition ? game.Bob : game.Alice;
            var otherPlayer = bobMeetsCondition ? game.Alice : game.Bob;
            object[] targets = [];
            switch (requirement)
            {
                case "Empty hand":
                    game.Place(otherPlayer, "Forest", ZoneType.Hand);
                    break;
                case "Opponent lost life":
                    otherPlayer.LoseLife(1);
                    break;
                case "Opponent controls four lands":
                    // Bob already controls Tectonic Edge.
                    for (var i = 0; i < (bobMeetsCondition ? 4 : 3); i++)
                        game.Place(otherPlayer, "Forest");
                    targets = [game.Place(game.Carol, "Mutavault")];
                    break;
                default:
                    game.Place(qualifyingPlayer, requirement);
                    break;
            }

            game.AddMana(game.Bob, "5CR");
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();
            (await game.ActivateAsync(game.Bob, ability, targets)).Should().Be(bobMeetsCondition, name);
        }
    }

    [Theory]
    [MemberData(nameof(GraveyardLines))]
    public async Task GraveyardConditionFollowsOwnerAfterControlEnds(string name, string requirement)
    {
        foreach (var aliceMeetsCondition in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var qualifyingPlayer = aliceMeetsCondition ? game.Alice : game.Bob;
            var otherPlayer = aliceMeetsCondition ? game.Bob : game.Alice;
            game.SetTurn(requirement == "Attacked" ? qualifyingPlayer : game.Alice, turn: 2);
            var source = Steal(game, name);
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(source);
            switch (requirement)
            {
                case "Poisoned opponent":
                    otherPlayer.PoisonCounters = 3;
                    break;
                case "Attacked":
                    var attacker = (Permanent)game.Place(qualifyingPlayer, "Grizzly Bears");
                    game.Place(qualifyingPlayer, "Forest", ZoneType.Library);
                    game.Script(qualifyingPlayer).QueueAttackers(
                        new CombatPlan([new AttackerDeclaration(attacker, game.Carol)]));
                    await game.RunTurnAsync(qualifyingPlayer, turn: 2);
                    break;
                default:
                    game.Place(qualifyingPlayer, requirement);
                    break;
            }

            game.AddMana(game.Alice, "5WBG");
            game.AddMana(game.Bob, "5WBG");
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();
            (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse("only the owner can activate from a graveyard");
            (await game.ActivateAsync(game.Alice, ability)).Should().Be(aliceMeetsCondition, name);
        }
    }

    private static Permanent Steal(TestGame game, string name)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.Owner.Should().BeSameAs(game.Alice);
        source.Controller.Should().BeSameAs(game.Bob);
        return source;
    }
}
