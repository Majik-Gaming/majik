using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class TurnProhibitionsInAGameTests
{
    [Fact]
    public void ATurnProhibitionWithoutAGameBusLeavesLifeGainAlone()
    {
        var player = GameBuilder.CreateSpectator();
        player.Replacements.Should().BeNull();
        var startingLife = player.LifeTotal;
        CantGainLife.RegisterThisTurn(player, opponentsOnly: false, source: null);
        player.GainLife(5);
        player.LifeTotal.Should().Be(startingLife + 5);
    }

    [Fact]
    public async Task BothBotsFinishASeededFourSeatGameWithTheConvertedCards()
    {
        const int seed = 39;
        var seat = new TestSeat(Life: 9, Deck: ["Mountain", "Mountain", "Memnite", "Mountain", "Lightning Bolt"]);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, index % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: seed + index, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }

        game.Place(game.Alice, "Roiling Vortex");
        game.Place(game.Bob, "Roiling Vortex");
        game.Place(game.Alice, "Hope of Ghirapur");
        game.Place(game.Carol, "Hope of Ghirapur");
        var skullcrack = game.Place(game.Alice, "Skullcrack", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();
        KeywordLines.Offer(game, game.Alice).CastableCardIds.Should().Contain(skullcrack.InstanceId);

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 20).WaitAsync(HangGuard.Bound);

        casts.Should().Contain(cast => cast.Spell.Card == skullcrack);
        result.Winner.Should().NotBeNull();
        faults.Faults.Should().BeEmpty();
    }

    // CR 115.1a, 306.7, 608.2b–c, 615.12.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public Task SkullcrackNamesAPlayerOrPlaneswalkerAndDoesNothingIfItsOnlyTargetLeaves(int seats, bool bounce) =>
        PlayDamageSpell("Skullcrack", seats, bounce);

    internal static async Task PlayDamageSpell(string name, int seats, bool bounce)
    {
        using var game = Table.New(atLeast: seats);
        var walker = (Planeswalker)game.Place(game.Bob, "Chandra, Torch of Defiance");
        var warden = game.Place(game.Bob, "Soul Warden");
        game.Place(game.Bob, "Boon Reflection");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var damage = game.Record<DamageDealtEvent>();
        var finiteShield = new PreventNextNDamageToAnyTargetShield(2, walker);
        game.Services.Replacements.Register(finiteShield);

        game.AddMana(game.Alice, spell.ManaCost);
        (await game.CastAsync(game.Alice, spell, walker)).Should().BeTrue();
        var target = game.Script(game.Alice).TargetRequestsSeen.Single();
        (target.MinTargets, target.MaxTargets, target.Description).Should().Be((1, 1, "target player or planeswalker"));
        target.LegalCandidates.Should().BeEquivalentTo(game.Players.Cast<object>().Append(walker));
        target.LegalCandidates.Should().NotContain(warden);

        if (bounce)
        {
            var intoTheRoil = game.Place(game.Bob, "Into the Roil", ZoneType.Hand);
            game.AddMana(game.Bob, "1U");
            (await game.CastAsync(game.Bob, intoTheRoil, walker)).Should().BeTrue();
        }
        else
        {
            var endure = game.Place(game.Bob, "Endure", ZoneType.Hand);
            game.AddMana(game.Bob, "3WW");
            (await game.CastAsync(game.Bob, endure)).Should().BeTrue();
        }
        await game.ResolveAsync();

        if (bounce)
        {
            damage.Should().BeEmpty();
            game.Services.Replacements.CantBePrevented(new DamageIntent(spell, 1, TargetPlayer: game.Bob))
                .Should().BeFalse("the illegal sole target stops the entire spell");
        }
        else
        {
            walker.Loyalty.Should().Be(1);
            damage.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(spell);
            finiteShield.RemainingPool.Should().Be(2, "unpreventable damage consumes none of a finite shield (CR 615.12)");
        }

        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(bounce ? 22 : 20);
    }

    // CR 601.2c, 602.2b, 611.2a: combat damage makes just one player eligible. Their other spells
    // remain absent from the cast offers even across cleanup until the activator's next turn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task HopeRestrictsTheActualCombatVictimUntilTheActivatorsNextTurn(int seats) =>
        PlayCastingProhibition("Hope of Ghirapur", seats);

    internal static async Task PlayCastingProhibition(string name, int seats)
    {
        using var game = Table.New(deck: ["Forest", "Forest"], atLeast: seats);
        var hope = (Permanent)game.Place(game.Alice, name);
        game.Place(game.Alice, "Glorious Anthem");
        var victim = game.Players.Last();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(hope, victim)]));
        var dealt = hope.GetEffectivePower();
        await game.RunTurnAsync(game.Alice, 1);
        victim.LifeTotal.Should().Be(20 - dealt);
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);

        var ability = hope.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, ability, victim)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().Equal([victim]);
        hope.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        var bolt = game.Place(victim, "Lightning Bolt", ZoneType.Hand);
        var bears = game.Place(victim, "Grizzly Bears", ZoneType.Hand);
        await game.RunTurnAsync(victim, 2);
        game.SetTurn(victim, turn: 2);
        game.AddMana(victim, "1RG");
        var offers = KeywordLines.Offer(game, victim).CastableCardIds;
        offers.Should().Contain(bears.InstanceId).And.NotContain(bolt.InstanceId);

        var fork = SandboxGame.From(game.Players, new GameRandom(12), _ => new ScriptedAgent { PlainAnswers = true });
        using (fork.Driver.Open())
        {
            var forkedVictim = fork.State.PlayerFor(victim);
            CastingRestrictions.CannotCastNoncreatureSpell(forkedVictim).Should().BeTrue();
            await fork.Driver.RunTurnAsync(fork.State.PlayerFor(game.Alice), 3);
            CastingRestrictions.CannotCastNoncreatureSpell(forkedVictim).Should().BeFalse();
        }
        CastingRestrictions.CannotCastNoncreatureSpell(victim).Should().BeTrue();

        await game.RunTurnAsync(game.Alice, 3);
        game.SetTurn(victim, turn: 4);
        game.AddMana(victim, "R");
        KeywordLines.Offer(game, victim).CastableCardIds.Should().Contain(bolt.InstanceId);
    }
}
