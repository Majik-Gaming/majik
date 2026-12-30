using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed partial class ActivationConditionControlGuardTests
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
        { "Fanatic of Rhonas", "GGGG", "Shivan Dragon" },
        { "Whisperer of the Wilds", "GG", "Shivan Dragon" },
        { "Temple of the False God", "CC", "Five lands" },
        { "Dark Fortress", "B", "Forest" },
        { "Gathering Place", "G", "Forest" },
        { "Gleaming Bastion", "W", "Forest" },
        { "Hidden Lair", "U", "Forest" },
        { "Training Compound", "R", "Forest" },
    };

    public static TheoryData<string, string> BattlefieldLines => new()
    {
        { "Bonders' Enclave", "Shivan Dragon" },
        { "Sea Gate Wreckage", "Empty hand" },
        { "Hired Claw", "Opponent lost life" },
        { "Tectonic Edge", "Opponent controls four lands" },
        { "Barbarian Ring", "Seven cards in graveyard" },
        { "Cabal Pit", "Seven cards in graveyard" },
        { "Centaur Garden", "Seven cards in graveyard" },
        { "Cephalid Coliseum", "Seven cards in graveyard" },
        { "Shifting Woodland", "Four card types in graveyard" },
        { "Cabal Torturer", "Seven cards in graveyard" },
        { "Chainflinger", "Seven cards in graveyard" },
        { "Nomad Decoy", "Seven cards in graveyard" },
        { "Raving Visionary", "Four card types in graveyard" },
        { "Reaper of Flight Moonsilver", "Four card types in graveyard" },
        { "Stallion of Ashmouth", "Four card types in graveyard" },
        { "Wall of Forgotten Pharaohs", "Desert" },
    };

    public static TheoryData<string, string> GraveyardLines => new()
    {
        { "Vivien's Jaguar", "Vivien Reid" },
        { "Fleshless Gladiator", "Poisoned opponent" },
        { "Heron-Blessed Geist", "Glorious Anthem" },
        { "Bloodsoaked Champion", "Attacked" },
        { "Dread Wanderer", "Small hand" },
        { "Gutterbones", "Opponent lost life" },
        { "Haunt of the Dead Marshes", "Isamaru, Hound of Konda" },
        { "Kuldotha Phoenix", "Three artifacts in upkeep" },
        { "Resurrected Cultist", "Four card types in graveyard" },
        { "Uchbenbak, the Great Mistake", "Eight permanent cards in graveyard" },
    };

    // Lines whose "Activate only if" is about the source, not about a player.
    private static readonly string[] NotAboutAPlayer = ["Glint-Horn Buccaneer", "Mirrex"];

    private static readonly Regex ConditionalRestriction = new(@"Activate only\b[^.]*\bif\b", RegexOptions.Compiled);

    private static IEnumerable<string> BespokeScenarios() => ManaLines.Select(row => (string)row[0])
        .Concat(BattlefieldLines.Select(row => (string)row[0]))
        .Concat(GraveyardLines.Select(row => (string)row[0]))
        .Concat(ReleaseLines.Select(row => (string)row[0]))
        .Append("Falkenrath Pit Fighter")
        .Append("Sungold Sentinel")
        .Append("Skarrgan Hellkite")
        .Append("Hall of Oracles")
        .Append("Xerex Strobe-Knight");

    [Fact]
    public void EveryImplementedCatalogOccurrenceHasAScenario()
    {
        var cards = AbilityCatalog.Pool()
            .Where(card => card.HasRules || CardRecords.All.ContainsKey(card.Name))
            .SelectMany(card => PrintedLines.Of(card)
                .Where(line => ConditionalRestriction.IsMatch(line.Text) && !NotAboutAPlayer.Contains(card.Name))
                .Select(_ => card.Name));
        var scenarios = BespokeScenarios().Concat(GeneratedRestrictionLines().Select(row => row.Card));
        scenarios.Should().BeEquivalentTo(cards);
    }

    [Fact]
    public async Task XerexStrobeKnightCountsSpellsCastByItsNewController()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob, turn: 2);
        var knight = Steal(game, "Xerex Strobe-Knight");
        knight.ClearSummoningSickness();
        var ability = knight.Abilities.OfType<ActivatedAbility>().Single();

        // CR 109.5, 601.2i, 602.5. Two casts by the previous controller do not qualify the new one.
        await CastAndResolve(game.Alice);
        await CastAndResolve(game.Alice);
        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse();
        await CastAndResolve(game.Bob);
        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse();
        knight.IsTapped.Should().BeFalse();

        await CastAndResolve(game.Bob);
        (await game.ActivateAsync(game.Bob, ability)).Should().BeTrue();
        await game.ResolveAsync();
        knight.IsTapped.Should().BeTrue();
        var token = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(card => card.IsToken).Which;
        token.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((2, 2));

        async Task CastAndResolve(Player caster)
        {
            await ScenarioKit.Cast(game, caster, "Shock", "R", game.Carol);
            await game.ResolveAsync();
        }
    }

    [Fact]
    public async Task HallOfOraclesChecksItsControllersInstantAndSorceryCasts()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob, turn: 2);
        var hall = Steal(game, "Hall of Oracles");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ability = hall.Abilities.OfType<ActivatedAbility>().Single();

        var opponentsSpell = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, opponentsSpell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse();

        var creatureSpell = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Bob, "1G");
        (await game.CastAsync(game.Bob, creatureSpell)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse();
        hall.IsTapped.Should().BeFalse();

        var instant = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, instant, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Bob, ability, target)).Should().BeTrue();
        await game.ResolveAsync();
        hall.IsTapped.Should().BeTrue();
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task SkarrganHellkiteReadsItsOwnCounterUnderItsNewController()
    {
        using var game = new TestGame(carol: new());
        game.Script(game.Alice).QueueYesNo(true);
        var source = (Permanent)await game.EnterAsync(game.Alice, "Skarrgan Hellkite");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.Controller.Should().BeSameAs(game.Bob);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Bob, "3R");
        game.AddMana(game.Alice, "3R");
        (await game.ActivateAsync(game.Alice, ability, game.Carol)).Should().BeFalse();
        CountersService.RemoveAll(source, CounterType.PlusOnePlusOne).Should().Be(1);
        (await game.ActivateAsync(game.Bob, ability, game.Carol)).Should().BeFalse();
        game.Bob.ManaPool.Total.Should().Be(4);
        CountersService.Add(source, CounterType.PlusOnePlusOne);
        (await game.ActivateAsync(game.Bob, ability, game.Carol)).Should().BeTrue();
        await game.ResolveAsync();
        game.Carol.LifeTotal.Should().Be(18);
    }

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
            else if (requirement == "Five lands")
            {
                // Bob controls the stolen land and is exactly one land short in the negative case.
                for (var i = 0; i < (bobMeetsCondition ? 4 : 3); i++) game.Place(game.Bob, "Forest");
                if (!bobMeetsCondition)
                    for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest");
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
            source.ClearSummoningSickness();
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
                case "Seven cards in graveyard":
                    for (var i = 0; i < 7; i++)
                        game.Place(qualifyingPlayer, "Forest", ZoneType.Graveyard);
                    targets = name switch
                    {
                        "Cabal Pit" or "Cabal Torturer" or "Centaur Garden" => [game.Place(game.Carol, "Hill Giant")],
                        "Nomad Decoy" => [game.Place(game.Carol, "Grizzly Bears"), game.Place(game.Carol, "Hill Giant")],
                        _ => [game.Carol],
                    };
                    break;
                case "Four card types in graveyard":
                    // Only the qualifying player has delirium. Stock any legal choices in both games.
                    PlaceFourCardTypes(game, qualifyingPlayer);
                    if (name == "Shifting Woodland")
                        targets = [game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard)];
                    if (name == "Reaper of Flight Moonsilver")
                        game.Script(game.Bob).QueueFromBattlefield(game.Place(game.Bob, "Grizzly Bears"));
                    break;
                case "Desert":
                    game.Place(qualifyingPlayer, "Desert", ZoneType.Graveyard);
                    targets = [game.Carol];
                    break;
                default:
                    game.Place(qualifyingPlayer, requirement);
                    break;
            }

            game.AddMana(game.Bob, "5CWWUBBRGG");
            var abilities = source.Abilities.OfType<ActivatedAbility>().ToArray();
            var ability = abilities is [var only] ? only
                : abilities.Single(ability => ability.Definition is ActivatedAbilityDef { Timing.If: not null });
            if (targets.Length > 0) game.Script(game.Bob).QueueTargets(targets);
            (await game.ActivateAsync(game.Bob, ability)).Should().Be(bobMeetsCondition, name);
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
            game.SetTurn(
                requirement == "Attacked" ? qualifyingPlayer : game.Alice,
                requirement == "Three artifacts in upkeep" ? StepStateType.Upkeep : StepStateType.PreCombatMain,
                turn: 2);
            var source = Steal(game, name);
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(source);
            switch (requirement)
            {
                case "Small hand":
                    game.Place(otherPlayer, "Forest", ZoneType.Hand);
                    game.Place(otherPlayer, "Forest", ZoneType.Hand);
                    break;
                case "Opponent lost life":
                    // Bob losing life is Alice's opponent losing life; the reverse is not.
                    otherPlayer.LoseLife(1);
                    break;
                case "Three artifacts in upkeep":
                    game.Place(qualifyingPlayer, "Ornithopter");
                    game.Place(qualifyingPlayer, "Memnite");
                    game.Place(qualifyingPlayer, "Darksteel Citadel");
                    break;
                case "Four card types in graveyard":
                    PlaceFourCardTypes(game, qualifyingPlayer);
                    break;
                case "Eight permanent cards in graveyard":
                    for (var i = 0; i < 8; i++)
                        game.Place(qualifyingPlayer, "Forest", ZoneType.Graveyard);
                    break;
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

            game.AddMana(game.Alice, "5WUBBG");
            game.AddMana(game.Bob, "5WUBBG");
            var ability = source.Abilities.OfType<ActivatedAbility>().Single();
            (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse("only the owner can activate from a graveyard");
            (await game.ActivateAsync(game.Alice, ability)).Should().Be(aliceMeetsCondition, name);
        }
    }

    private static void PlaceFourCardTypes(TestGame game, Player player)
    {
        foreach (var name in new[] { "Forest", "Grizzly Bears", "Lightning Bolt", "Divination" })
            game.Place(player, name, ZoneType.Graveyard);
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
