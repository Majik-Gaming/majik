using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AnnouncedPowerDamageDivisionFamily.FamilyName)]
public sealed class AnnouncedPowerDamageDivisionInAGameTests
{
    private const string Onslaught = "Monstrous Onslaught";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Onslaught;

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task GreatestEffectivePowerSetsTheAnnouncedShares(int seats, bool removeTarget)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var greatest = ScenarioKit.Steal(game, game.Alice, caster, "Hill Giant");
        CountersService.Add(greatest, CounterType.PlusOnePlusOne, 2);
        game.Place(caster, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        var second = (Permanent)game.Place(game.Players[^2], "Colossal Dreadmaw");
        game.Script(caster).QueueDamageDivision((total, targets) =>
        {
            Assert.Equal(5, total);
            Assert.Equal(new object[] { first, second }, targets);
            return [3, 2];
        });

        game.Script(caster).QueueTargets([first, second]);
        var spell = await ScenarioKit.Cast(game, caster, Onslaught, "3GG");
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(new[] { 3, 2 }, cast.ChosenDamageDivision!.Select(share => share.Amount));
        Assert.Equal(5, game.Script(caster).TargetRequestsSeen.Last().MaxTargets);
        ScenarioKit.Leave(game, greatest);
        if (removeTarget)
        {
            ScenarioKit.Leave(game, first, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        else game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(first, 1));
        var hits = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(removeTarget ? 0 : 2, first.MarkedDamage);
        Assert.Equal(2, second.MarkedDamage);
        Assert.Equal(removeTarget ? 1 : 2, hits.Count);
        Assert.All(hits, hit =>
        {
            Assert.Same(spell, hit.SourceCard);
            Assert.Equal(DamageType.Spell, hit.DamageType);
        });
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ZeroPermitsAnEmptyCastWithAZeroTargetMaximum(bool negative)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        if (negative)
        {
            var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bear, -3, 0));
            Assert.Equal(-1, bear.GetEffectivePower());
        }
        var spell = game.Place(game.Alice, Onslaught, ZoneType.Hand);
        game.AddMana(game.Alice, "3GG");

        game.Script(game.Alice).QueueTargets([]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(0, game.Script(game.Alice).TargetRequestsSeen.Last().MaxTargets);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(0, target.MarkedDamage);
    }

    [Fact]
    public async Task SacrificingThePowerWitnessForManaLeavesTheSharesLocked()
    {
        using var game = new TestGame(carol: new());
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var witness = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(witness, CounterType.PlusOnePlusOne, 2);
        var first = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var second = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        var spell = game.Place(game.Alice, Onslaught, ZoneType.Hand);
        game.AddMana(game.Alice, "3G");
        game.Script(game.Alice).QueueMana(request =>
        {
            Assert.Equal(ZoneType.Battlefield, witness.Zone);
            return request.AnswerFrom([altar]);
        });
        game.Script(game.Alice).QueueDamageDivision(3, 2);
        game.Script(game.Alice).QueueTargets([first, second]);

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Graveyard, witness.Zone);
        await game.ResolveAsync();
        Assert.Equal((3, 2), (first.MarkedDamage, second.MarkedDamage));
    }

    [Fact]
    public async Task CopiedAndRetargetedSharesResolveTheSameWayInAFork()
    {
        using var game = new TestGame(carol: new());
        var witness = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(witness, CounterType.PlusOnePlusOne, 2);
        var first = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var second = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        var replacement = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        game.Script(game.Alice).QueueDamageDivision(3, 2);
        game.Script(game.Alice).QueueTargets([first, second]);
        await ScenarioKit.Cast(game, game.Alice, Onslaught, "3GG");
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        ScenarioKit.Leave(game, witness);
        game.Script(game.Bob).QueueTargets([replacement]);
        game.Script(game.Bob).QueueTargets([]);

        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, original, game.Services.Decisions,
            game.Context(game.Bob), game.Bob);

        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(new[] { (replacement, 3), (second, 2) }, copy.ChosenDamageDivision!
            .Select(share => ((Permanent)share.Target, share.Amount)));
        var fork = SandboxGame.From(game.Players, new GameRandom(183), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(3, ((Permanent)fork.State.CardMap[replacement.InstanceId]).MarkedDamage);
        Assert.Equal(4, ((Permanent)fork.State.CardMap[second.InstanceId]).MarkedDamage);
        Assert.Equal(0, first.MarkedDamage);
        Assert.Equal(0, replacement.MarkedDamage);
        await game.ResolveAsync();
        Assert.Equal((3, 4, 3), (first.MarkedDamage, second.MarkedDamage, replacement.MarkedDamage));
    }

    [Fact]
    public async Task ARealBotCanCastWithMoreCandidatesThanDamage()
    {
        using var game = new TestGame(carol: new());
        var caster = game.Alice;
        game.Place(caster, "Grizzly Bears");
        var enemies = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Bob, "Hill Giant")).ToArray();
        var card = game.Place(caster, Onslaught, ZoneType.Hand);
        game.AddMana(caster, "3GG");
        game.SetAgent(caster, new BotPlayerAgent(caster, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183)));

        Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [])));
        var division = Assert.IsType<Spell>(game.Services.Stack.Top).ChosenDamageDivision!;
        Assert.InRange(division.Count, 1, 2);
        Assert.Equal(2, division.Sum(share => share.Amount));
        await game.ResolveAsync();
        Assert.Equal(2, enemies.Sum(enemy => enemy.MarkedDamage));
    }
}
