using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BaseSizeBotInAGameTests
{
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotCopiesABiggerEntrantAndDeclinesASmallerOne(bool client, int seats)
    {
        foreach (var grows in new[] { false, true })
        {
            using var game = Table(client, seats);
            var mimic = (Permanent)game.Place(game.Alice, "Eldrazi Mimic");
            game.Place(game.Players.Last(), "Air Elemental");
            var entrant = (Permanent)game.Place(game.Alice, grows ? "Juggernaut" : "Memnite", ZoneType.Hand);

            await game.EnterAsync(game.Alice, entrant);
            await game.ResolveAsync();

            Assert.Equal(grows ? (5, 3) : (2, 1), (mimic.GetEffectivePower(), mimic.GetEffectiveToughness()));
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotUsesMassDiminishOnlyAgainstAnImpendingLethalAttack(bool client, int seats)
    {
        foreach (var lethal in new[] { false, true })
        {
            using var game = Table(client, seats);
            var you = game.Alice;
            var attacker = (Permanent)game.Place(game.Players.Last(), "Air Elemental");
            var own = (Permanent)game.Place(you, "Grizzly Bears");
            you.SetLifeTotal(lethal ? 4 : 10);
            game.Place(you, "Island");
            game.Place(you, "Island");
            var spell = game.Place(you, "Mass Diminish", ZoneType.Hand);

            await game.RunTurnAsync(you);

            Assert.Equal(lethal ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
            Assert.Equal(lethal ? 1 : 4, attacker.GetEffectivePower());
            Assert.Equal(2, own.GetEffectivePower());
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotKeepsTheIslandUntappedWhenTheOnlyFlyerAlreadyHasZeroPower(bool client, int seats)
    {
        using var game = Table(client, seats);
        var you = game.Alice;
        var island = (Permanent)game.Place(you, "Island of Wak-Wak");
        game.Place(you, "Grizzly Bears");
        var flyer = (Permanent)game.Place(game.Players[^1], "Ornithopter");

        await game.RunTurnAsync(game.Players[^1]);

        Assert.Equal(0, flyer.GetEffectivePower());
        Assert.False(island.IsTapped);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotSpendsItsManaInCombatOnlyIfItCanAvoidShrinkingItsTeam(bool client, int seats)
    {
        foreach (var mana in new[] { 0, 2, 5 })
        {
            using var game = Table(client, seats, out var bot);
            var you = game.Alice;
            var attacker = (Permanent)game.Place(you, "Mirror Entity");
            var other = (Permanent)game.Place(you, "Air Elemental");
            game.SetTurn(you, StepStateType.DeclareBlockers, 3);
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(you, game.Players.Last(), attacker);
            LiveAttack.NoBlocks(you);
            if (mana > 0) game.AddMana(you, mana.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (mana < 4)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                continue;
            }
            Assert.True(await game.ActAsync(you, Assert.IsType<PriorityAction.ActivateAbility>(action)));
            await game.ResolveAsync();
            Assert.Equal((5, 5), (attacker.GetEffectivePower(), other.GetEffectivePower()));
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotCopiesTheLargestPowerOnlyOnce(bool client, int seats)
    {
        using var game = Table(client, seats, out var bot);
        var you = game.Alice;
        var reader = (Permanent)game.Place(you, "Riptide Mangler");
        game.Place(you, "Grizzly Bears");
        game.Place(game.Players.Last(), "Air Elemental");
        game.SetTurn(you);
        game.AddMana(you, "2UU");
        using var scope = game.Game.EnterScope();
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(4, reader.GetEffectivePower());
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotChoosesToughnessToKillAWoundedAttacker(bool client, int seats)
    {
        using var game = Table(client, seats, out var bot);
        var you = game.Alice;
        var foe = game.Players.Last();
        var source = (Permanent)game.Place(you, "Vhati il-Dal");
        source.ClearSummoningSickness();
        var attacker = (Permanent)game.Place(foe, "Air Elemental");
        game.SetTurn(foe, StepStateType.DeclareBlockers, 3);
        using var scope = game.Game.EnterScope();
        LiveAttack.Declare(foe, you, attacker);
        LiveAttack.NoBlocks(you);
        attacker.MarkDamage(1);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task AnAnimationGivesABodyToAnArtifactAndLeavesTheLargerCreatureAlone(bool client, int seats)
    {
        using var game = Table(client, seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Iron Man, Futurist Paragon");
        var large = (Permanent)game.Place(you, "Juggernaut");
        game.Services.Effects.Register(PtEffects.BecomesPt(large, 7, 7));
        var ring = (Permanent)game.Place(you, "Sol Ring");
        var opposing = (Permanent)game.Place(game.Players.Last(), "Grizzly Bears");

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.ResolveAsync();

        Assert.Equal(5, ring.GetEffectivePower());
        Assert.True(ring.HasEffectiveKeyword("Flying"));
        Assert.Equal(7, large.GetEffectivePower());
        Assert.Equal(2, opposing.GetEffectivePower());
    }

    // CR 509.1b, 704.5g: flying helps before blocks, and only when the creature survives.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotGivesFlyingOnlyBeforeBlocksAndWithoutLethalDamage(bool client, int seats)
    {
        foreach (var (blocked, wounded) in new[] { (false, false), (false, true), (true, false) })
        {
            using var game = Table(client, seats, out var bot);
            var you = game.Alice;
            var foe = game.Players.Last();
            game.Place(you, "Chariot of the Sun");
            var attacker = (Permanent)game.Place(you, "Grizzly Bears");
            var blocker = (Permanent)game.Place(foe, "Memnite");
            game.SetTurn(you, blocked ? StepStateType.DeclareBlockers : StepStateType.DeclareAttackers, 3);
            using var scope = game.Game.EnterScope();
            LiveAttack.Declare(you, foe, attacker);
            if (blocked) LiveAttack.Block(blocker, attacker);
            if (wounded) attacker.MarkDamage(1);
            game.AddMana(you, "2");

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (blocked || wounded)
            {
                Assert.IsType<PriorityAction.PassAction>(action);
                continue;
            }
            Assert.True(await game.ActAsync(you, Assert.IsType<PriorityAction.ActivateAbility>(action)));
            await game.ResolveAsync();
            Assert.True(attacker.HasEffectiveKeyword("Flying"));
            Assert.Equal(1, attacker.GetEffectiveToughness());
        }
    }

    // CR 508.2, 509.1b: the cast trigger lets this attacker get through if the bot acts before blocks.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotCastsTheHybridPumpBeforeBlocksWhenItsTriggerGrantsEvasion(bool client, int seats)
    {
        using var game = Table(client, seats, out var bot);
        var you = game.Alice;
        var foe = game.Players.Last();
        var attacker = (Permanent)game.Place(you, "Nightsky Mimic");
        game.Place(foe, "Grizzly Bears");
        var trick = CardDefinition.Instant("Fixture Hybrid", "{W/B}").WithSpell(new SpellDef(
            Seq.Of(TargetSpec.CreaturePermanent),
            new EffectDef.ModifyPt(new Affected.Target(0), QuantityDef.Of(2), QuantityDef.Of(2), DurationDef.UntilEndOfTurn)));
        game.Place(you, (Card)DefinitionBuild.Build(trick.Build(), you), ZoneType.Hand);
        game.SetTurn(you, StepStateType.DeclareAttackers, 3);
        using var scope = game.Game.EnterScope();
        LiveAttack.Declare(you, foe, attacker);
        game.AddMana(you, "B");

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.True(attacker.HasEffectiveKeyword("Flying"));
        Assert.Equal(6, attacker.GetEffectivePower());
    }

    private static TestGame Table(bool client, int seats) => Table(client, seats, out _);

    private static TestGame Table(bool client, int seats, out IPlayerAgent bot)
    {
        static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 10)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats == 4 ? Seat() : null, dave: seats == 4 ? Seat() : null);
        bot = client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default")) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return game;
    }
}
