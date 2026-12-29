using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CastTargetsThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Arena Athlete", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Leonin Iconoclast", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Wavecrash Triton", 1, OpponentWordings.AnOpponent)]
    public async Task AHeroicInstructionCanChooseEitherOpponentsCreature(string name)
    {
        foreach (var third in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            game.SetTurn(game.Alice);
            var source = game.Place(game.Alice, name);
            var bob = EnchantmentCreature(game, game.Bob);
            var carol = EnchantmentCreature(game, game.Carol!);
            var (chosen, other) = third ? (carol, bob) : (bob, carol);

            await Cast(game, game.Alice, "Giant Growth", "G", source);
            game.Script(game.Alice).QueueTargets([chosen]);
            await game.ResolveAsync();

            var offered = game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates;
            Assert.Contains(bob, offered);
            Assert.Contains(carol, offered);
            Assert.DoesNotContain(source, offered);
            Assert.True(other.IsPresentOnBattlefield);
            switch (name)
            {
                case "Arena Athlete":
                    Assert.True(game.Services.Effects.HasRestriction(chosen, CombatRestriction.CannotBlock));
                    Assert.False(game.Services.Effects.HasRestriction(other, CombatRestriction.CannotBlock));
                    break;
                case "Leonin Iconoclast":
                    Assert.Equal(ZoneType.Graveyard, chosen.Zone);
                    break;
                case "Wavecrash Triton":
                    Assert.True(chosen.IsTapped);
                    Assert.False(other.IsTapped);
                    game.Place(chosen.Controller!, "Forest", ZoneType.Library);
                    await game.RunTurnAsync(chosen.Controller!);
                    Assert.True(chosen.IsTapped);
                    break;
            }
        }
    }

    [Fact]
    [ThreeSeatProof("Danitha, Spear of Agony", 2, OpponentWordings.AnOpponent)]
    public async Task DanithaSeesBothOpponentsAndTheirCreatures()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Danitha, Spear of Agony");
        foreach (var player in game.Players)
        {
            await Cast(game, game.Alice, "Shock", "R", player);
            await game.ResolveAsync();
            await Cast(game, game.Alice, "Shock", "R", EnchantmentCreature(game, player));
            await game.ResolveAsync();
        }
        Assert.Equal(4, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [ThreeSeatProof("Reparations", 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsSpellCanOfferADraw()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Reparations");
        var friend = EnchantmentCreature(game, game.Alice);
        foreach (var player in game.Players.Skip(1))
        {
            game.SetTurn(player);
            game.Place(game.Alice, "Forest", ZoneType.Library);
            game.Script(game.Alice).QueueYesNo(true);
            await Cast(game, player, "Shock", "R", player == game.Bob ? game.Alice : friend);
            await game.ResolveAsync();
        }
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    [ThreeSeatProof("Melancholic Poet", 1, OpponentWordings.EachOpponent)]
    public async Task ReparteeDrainsBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, "Melancholic Poet");
        await Cast(game, game.Alice, "Giant Growth", "G", source);
        await game.ResolveAsync();
        Assert.Equal((21, 19, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol!.LifeTotal));
    }

    private static Permanent EnchantmentCreature(TestGame game, Player owner)
    {
        var body = CardDefinition.Creature("Fixture Enchantment Creature", "", 2, 4)
            .WithType(CardType.Enchantment).Build();
        return (Permanent)game.Place(owner, DefinitionBuild.Build(body, owner));
    }

    private static async Task Cast(TestGame game, Player player, string name, string mana, object target)
    {
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, spell, target));
    }
}
