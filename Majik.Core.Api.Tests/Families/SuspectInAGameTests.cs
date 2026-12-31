using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SuspectInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BecomingSuspectedGrantsBothAbilitiesAtTheTimeOfTheAction(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var printed = EmbeddedCardRepository.Shared.GetByName("Barbed Servitor")!;
        var line = PrintedLines.Of(printed).Single(line => line.Text.Contains("suspect it", StringComparison.Ordinal));
        var definition = CardDefinition.Creature("Suspect fixture", "{B}", 2, 2);
        if (new TriggeredLineFamily().Read(printed, line) is { } read
            && TriggeredLineFamily.Frame(read) is TriggeredAbilityDef trigger)
            definition.WithAbility(trigger);

        var source = game.Enter(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        var olderLoss = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(olderLoss);
        await game.ResolveAsync();

        Assert.True(source.HasEffectiveKeyword("Menace"));
        Assert.True(CombatAbilities.HasCantBlock(source));

        var laterLoss = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(laterLoss);
        Assert.False(source.HasEffectiveKeyword("Menace"));
        Assert.False(CombatAbilities.HasCantBlock(source));
        game.Services.Effects.Unregister(laterLoss);
        Assert.True(source.HasEffectiveKeyword("Menace"));
        Assert.True(CombatAbilities.HasCantBlock(source));
    }
}
