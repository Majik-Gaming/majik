using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ControllerCreatureAuraInAGameTests
{
    internal const string Knowledge = "Cartouche of Knowledge";
    internal const string Bear = "Grizzly Bears";
    internal const string OtherAura = "Pacifism";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SecondEffectCase]
    public async Task TheCartoucheDoesNotEnterOrDrawWhenItsTargetIsStolen(bool stolen)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Knowledge)!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        using var game = new TestGame(alice: new(Deck: [Knowledge, "Island"]),
            definitions: new Dictionary<string, CardDefinition> { [Knowledge] = generated.Card!.Definition });
        var aura = (Permanent)game.Alice.Zones.Library.GetCards().First();
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        game.Place(game.Bob, Bear);
        game.AddMana(game.Alice, "1U");
        Assert.False(await game.CastAsync(game.Alice, aura));
        var host = (Permanent)game.Place(game.Alice, Bear);
        Assert.True(await game.CastAsync(game.Alice, aura, host));

        // CR 608.2b, 608.3c: check the same relation again before the Aura can enter.
        if (stolen) host.ChangeController(game.Bob);
        await game.ResolveAsync();
        Assert.Equal(stolen ? ZoneType.Graveyard : ZoneType.Battlefield, aura.Zone);
        Assert.Same(stolen ? null : host, aura.AttachedTo);
        Assert.Equal(stolen ? 2 : 3, host.GetEffectivePower());
        Assert.Equal(stolen ? 2 : 3, host.GetEffectiveToughness());
        Assert.Equal(!stolen, CombatAbilities.HasKeyword(host, "Flying"));
        Assert.Equal(!stolen, game.Alice.Zones.Hand.GetCards().Any(card => card.Name == "Island"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [SecondEffectCase]
    public async Task TheNextStateBasedCheckUsesBothCurrentControllers(bool moveHost, bool moveAura)
    {
        using var game = new TestGame(carol: new(), playersGame: true);
        var host = (Permanent)game.Place(game.Alice, Bear);
        var other = (Permanent)await ScenarioKit.Cast(game, game.Alice, OtherAura, "1W", host);
        await game.ResolveAsync();
        game.Place(game.Alice, "Island", ZoneType.Library);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, Knowledge, "1U", host);
        await game.ResolveAsync();

        if (moveHost) host.ChangeController(game.Carol!);
        if (moveAura) aura.ChangeController(game.Carol!);
        game.CheckStateBasedActions();
        Assert.Equal(moveHost && moveAura ? ZoneType.Battlefield : ZoneType.Graveyard, aura.Zone);
        Assert.Same(moveHost && moveAura ? host : null, aura.AttachedTo);
        Assert.Same(host, other.AttachedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShroudAllowsAnUntargetedEntryButProtectionDoesNot(bool protectedFromBlue)
    {
        using var game = new TestGame(playersGame: true);
        var host = (Permanent)game.Place(game.Alice, Bear);
        host.AddAbility(new KeywordAbility("Shroud", host, game.Alice));
        if (protectedFromBlue) host.AddAbility(new ProtectionAbility("blue"));
        var aura = (Permanent)game.Place(game.Alice, Knowledge, ZoneType.Hand);
        var spec = AuraEnchant.SpecOf(Knowledge)!;
        Assert.Empty(TargetEvaluator.Candidates(spec, game.Context(), new TargetChooser(game.Alice, aura)));
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: AuraEntry.AttachedTo(host));
        Assert.Equal(protectedFromBlue ? ZoneType.Hand : ZoneType.Battlefield, aura.Zone);
        Assert.Same(protectedFromBlue ? null : host, aura.AttachedTo);
    }

    [Fact]
    public async Task GainingHexproofOrShroudKeepsTheAuraUntilItsHostGainsProtection()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), playersGame: true);
        var host = (Permanent)game.Place(game.Alice, Bear);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, Knowledge, "1U", host);
        await game.ResolveAsync();
        foreach (var keyword in new[] { "Hexproof", "Shroud" })
        {
            host.AddAbility(new KeywordAbility(keyword, host, game.Alice));
            game.CheckStateBasedActions();
            Assert.Same(host, aura.AttachedTo);
        }
        host.AddAbility(new ProtectionAbility("blue"));
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Empty(host.Attachments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAuraCannotFollowAHostThatBlinksOrLeavesWithItsController(bool concede)
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(), playersGame: true);
        var host = (Permanent)game.Place(concede ? game.Bob : game.Alice, Bear);
        if (concede)
        {
            host.ChangeController(game.Alice);
            game.Services.Decisions.Decided += entry =>
            {
                if (entry.Decision is ChooseTargets) _ = game.Game.ConcedeWhenNextChecked(game.Bob);
            };
        }
        var aura = (Permanent)game.Place(game.Alice, Knowledge, ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.Equal(!concede, await game.CastAsync(game.Alice, aura, host));
        if (!concede) await ScenarioKit.Cast(game, game.Alice, "Flicker of Fate", "1W", host);
        await game.ResolveAsync();
        Assert.Equal(concede, game.Bob.HasLost);
        Assert.Equal(concede ? ZoneType.Hand : ZoneType.Graveyard, aura.Zone);
        Assert.Empty(host.Attachments);
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.GetCards()).Name);
    }

    [Fact]
    public async Task TheStackedAuraRechecksTheStolenHostInANestedFork()
    {
        using var live = new TestGame(alice: new(Deck: ["Island"]), carol: new(), dave: new(), playersGame: true);
        var host = (Permanent)live.Place(live.Alice, Bear);
        var aura = await ScenarioKit.Cast(live, live.Alice, Knowledge, "1U", host);
        var fork = Fork(live.Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open())
            ((Permanent)fork.State.CardMap[host.InstanceId]).ChangeController(fork.State.PlayerFor(live.Bob));
        var nested = Fork(fork.Game);
        Assert.True(nested.State.IsComplete);
        foreach (var branch in new[] { fork, nested })
        {
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Graveyard, branch.State.CardMap[aura.InstanceId].Zone);
            Assert.Empty(branch.Game.Players[0].Zones.Hand.GetCards());
        }
        Assert.Equal(ZoneType.Stack, aura.Zone);
        await live.ResolveAsync();
        Assert.Same(host, ((Permanent)aura).AttachedTo);
        Assert.Equal("Island", Assert.Single(live.Alice.Zones.Hand.GetCards()).Name);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
