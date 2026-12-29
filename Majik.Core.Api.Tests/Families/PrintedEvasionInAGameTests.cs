using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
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
    }
}
