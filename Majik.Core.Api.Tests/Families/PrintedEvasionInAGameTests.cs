using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays printed keywords in combat and against a pending spell.")]
public sealed class PrintedEvasionInAGameTests
{
    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Dauthi Marauder", "Shadow")]
    public Task ShadowRestrictsBothDirections() => CombatKeywordLinesInAGameTests.Plays("Dauthi Marauder", "shadow");

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Shu Cavalry", "Horsemanship")]
    public Task HorsemanshipRestrictsOnlyTheAttacker() => CombatKeywordLinesInAGameTests.Plays("Shu Cavalry", "horsemanship");

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Furtive Homunculus", "Skulk")]
    public Task SkulkAllowsEqualPower() => CombatKeywordLinesInAGameTests.Plays("Furtive Homunculus", "skulk");

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.FlankingRule, "Benalish Cavalry", "Flanking")]
    public Task FlankingWeakensOnlyTheNonFlankingBlocker() => CombatKeywordLinesInAGameTests.Plays("Benalish Cavalry", "flanking");

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Targeting, "Humble Budoka", "Shroud")]
    public Task PrintedShroudProtectsAgainstBothPlayers() => StaticKeywordProof.Plays("Humble Budoka", Variant.Plain);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingRemovalChecksShroudAgainOnResolution(bool regain)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Humble Budoka");
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(bearer, "Shroud"));
        await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", bearer);
        if (regain) game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(bearer, "Shroud"));
        var pending = game.Services.Stack.Top!;
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.ResolveAsync();

        bearer.Zone.Should().Be(regain ? ZoneType.Battlefield : ZoneType.Graveyard);
        resolved.Count(e => e.StackObject == pending).Should().Be(regain ? 0 : 1);
        if (regain)
        {
            await ScenarioKit.Cast(game, game.Alice, "Pyroclasm", "1R");
            await game.ResolveAsync();
            bearer.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Fact]
    public async Task AnObligationCannotOverrideEitherEvasionAbilityOrFlying()
    {
        using var game = CombatKeywordLinesInAGameTests.NewGame();
        var attacker = Body(game.Alice, "Shadow", "Horsemanship", "Flying");
        var legal = Body(game.Bob, "Shadow", "Horsemanship", "Reach");
        var grounded = Body(game.Bob, "Shadow", "Horsemanship");
        var withoutHorse = Body(game.Bob, "Shadow", "Reach");
        var withoutShadow = Body(game.Bob, "Horsemanship", "Reach");
        foreach (var candidate in new[] { legal, grounded, withoutHorse, withoutShadow })
            game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(candidate));

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (legal, attacker));

        fought.Refused.Should().BeEmpty();
        fought.Blocks.Should().ContainSingle().Which.Blocker.Should().BeSameAs(legal);

        Permanent Body(Majik.Core.Players.Player controller, params string[] keywords)
        {
            var definition = CardDefinition.Creature("Combatant", "{0}", 2, 4);
            foreach (var keyword in keywords) definition.WithKeyword(keyword);
            var card = game.Place(controller, (Permanent)DefinitionBuild.Build(definition, controller));
            card.ClearSummoningSickness();
            return card;
        }
    }

    [Fact]
    public async Task FaceDownAndLayerSixHideThePrintedKeywordsUntilTheyReturn()
    {
        using var game = new TestGame(bob: new(Deck: ["Wastes"]));
        string[] markers = ["Shroud", "Shadow", "Horsemanship", "Skulk", "Flanking"];
        var definition = CardDefinition.Creature("Keyword fixture", "{1}", 2, 4).WithKeyword("Rampage", 2);
        foreach (var marker in markers) definition.WithKeyword(marker);
        var bearer = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice), ZoneType.Library);
        ManifestEffect.Resolve(game.Alice, game.Services.Zones).Should().BeSameAs(bearer);
        game.Place(game.Alice, "Wastes", ZoneType.Library);
        var keywords = markers.Append("Rampage").ToArray();
        keywords.Should().NotContain(keyword => CombatAbilities.HasKeyword(bearer, keyword));

        game.AddMana(game.Alice, "C");
        (await game.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(bearer))).Should().BeTrue();
        keywords.Should().OnlyContain(keyword => CombatAbilities.HasKeyword(bearer, keyword));
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(bearer));
        keywords.Should().NotContain(keyword => CombatAbilities.HasKeyword(bearer, keyword));

        await game.RunTurnAsync(game.Alice);

        keywords.Should().OnlyContain(keyword => CombatAbilities.HasKeyword(bearer, keyword));
    }
}
