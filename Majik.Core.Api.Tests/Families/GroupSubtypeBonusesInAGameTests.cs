using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GroupSubtypeBonusesInAGameTests
{
    private const string Crucible = "Crucible of Fire";
    private const string Dragon = "Shivan Dragon";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionAdmitsTheNineGeneratedCardsAndCastsCrucibleInCommander(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Crucible, "Battle Sliver", "Cleaving Sliver", "Daru Warchief", "Long-Forgotten Gohei",
            "Megantic Sliver", "Predatory Sliver", "Steelform Sliver", "Undead Warchief"], repository, seats).Should().BeEmpty();
        CardPlayability.RefusedIn(["Captain Kirk, Boldly Going"], repository, seats).Should().ContainSingle();
        CardPlayability.RefusedIn(["Master of Waves"], repository, seats).Should().ContainSingle();

        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var own = (Permanent)game.Place(caster, Dragon);
        var foes = game.Players.Where(seat => seat != caster).Select(seat => (Permanent)game.Place(seat, Dragon)).ToArray();
        var source = await ScenarioKit.Cast(game, caster, Crucible, "{3}{R}");
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        StaticBonusProof.Stats(own).Should().Be((8, 8));
        foreach (var foe in foes) StaticBonusProof.Stats(foe).Should().Be((5, 5));
    }

    [Fact]
    public async Task TheBonusReadsLiveTypeSubtypeAndControlAfterAnimation()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Crucible);
        var vault = (Permanent)game.Place(game.Alice, "Mutavault");
        var dragon = (Permanent)game.Place(game.Bob, Dragon);
        var effects = game.Services.Effects;
        CurrentCharacteristics.IsCreatureOnBattlefield(vault).Should().BeFalse();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        StaticBonusProof.Stats(vault).Should().Be((5, 5));

        var subtypeRemoval = TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(vault);
        effects.Register(subtypeRemoval);
        StaticBonusProof.Stats(vault).Should().Be((2, 2));
        effects.Unregister(subtypeRemoval);
        effects.Register(TypeEffects.NotACreature(vault));
        CurrentCharacteristics.IsCreatureOnBattlefield(vault).Should().BeFalse();
        StaticBonusProof.Stats(vault).Should().Be((0, 0));

        var takeSource = ControlEffects.Gain(source, game.Bob);
        effects.Register(takeSource);
        StaticBonusProof.Stats(dragon).Should().Be((8, 8));
        effects.Register(ControlEffects.Gain(dragon, game.Alice));
        StaticBonusProof.Stats(dragon).Should().Be((5, 5));
        effects.Unregister(takeSource);
        StaticBonusProof.Stats(dragon).Should().Be((8, 8));
    }

    [Fact]
    public void CopiesKeepThePrintedBonusAndLayersAreRecomputedInAFork()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Crucible);
        var dragon = (Permanent)game.Place(game.Alice, Dragon);
        var sourceCopy = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        var dragonCopy = TokenFactory.CreateCopies(dragon, game.Bob, zones: game.Services.Zones).Single();
        StaticBonusProof.Stats(dragonCopy).Should().Be((5, 5), "the creature copy has its printed base (CR 707.2)");
        var effects = game.Services.Effects;
        effects.Register(PtEffects.BecomesPt(dragon, 1, 2));
        CountersService.Add(dragon, CounterType.PlusOnePlusOne, 1);
        StaticBonusProof.Stats(dragon).Should().Be((8, 9), "7c adds both bonuses and a counter after 7b sets the base");

        var fork = SandboxGame.From(game.Players, new GameRandom(15), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkDragon = (Permanent)fork.State.CopyOf(dragon);
        var forkSource = (Permanent)fork.State.CopyOf(source);
        using (fork.Driver.Open())
        {
            StaticBonusProof.Stats(forkDragon).Should().Be((8, 9));
            fork.Game.Services.Zones.MoveCard(forkSource, ZoneType.Battlefield, ZoneType.Exile);
            StaticBonusProof.Stats(forkDragon).Should().Be((5, 6));
        }
        StaticBonusProof.Stats(dragon).Should().Be((8, 9));

        dragon.MarkDamage(4);
        effects.Register(AbilityEffects.LoseAll(source));
        game.CheckStateBasedActions();
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        StaticBonusProof.Stats(dragon).Should().Be((5, 6));
        ScenarioKit.Leave(game, sourceCopy);
        game.CheckStateBasedActions();
        dragon.Zone.Should().Be(ZoneType.Graveyard, "marked damage is lethal once the remaining bonus ends (CR 704.5g)");
    }
}
