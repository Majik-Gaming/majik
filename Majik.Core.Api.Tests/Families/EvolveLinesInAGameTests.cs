using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(EvolveKeywordFamily.FamilyName, GroupEvolveGrantFamily.FamilyName,
    CounterRegenerationFamily.FamilyName)]
public sealed class EvolveLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static IPlaysLine LineGame => new CardLineGame(Play);

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Cloudfin Raptor", "Evolve")]
    public async Task CloudfinRaptorGrowsWhenABiggerCreatureEnters()
    {
        using var game = new TestGame();
        var raptor = (Permanent)game.Place(game.Alice, "Cloudfin Raptor");
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, raptor.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines)
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
            var source = (Permanent)game.Place(game.Alice, name);
            switch (line.Reading.Family)
            {
                case EvolveKeywordFamily.FamilyName:
                    await Grow(game, source);
                    break;
                case GroupEvolveGrantFamily.FamilyName:
                    var recipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                    if (line.Reading.Parameters.Contains("tokens", StringComparison.Ordinal))
                        recipient = TokenFactory.CreateCopies(recipient, game.Alice, 1, game.Services.Zones).Single();
                    await Grow(game, recipient);
                    break;
                case CounterRegenerationFamily.FamilyName:
                    await Regenerate(game, name, source, line.Reading);
                    break;
            }
        }
    }

    private static async Task Grow(TestGame game, Permanent creature)
    {
        var before = creature.Counters.Count(CounterType.PlusOnePlusOne);
        var entrant = CardDefinition.Creature("Fixture Large Creature", "", 12, 12).Build();
        game.Enter(game.Alice, (Card)DefinitionBuild.Build(entrant, game.Alice));
        await game.ResolveAsync();
        Assert.Equal(before + 1, creature.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static async Task Regenerate(TestGame game, string name, Permanent source, LineReading reading)
    {
        var definition = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = FamilyRegistry.LineFamily(CounterRegenerationFamily.FamilyName);
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(family.DefineOn(definition, reading)!.Value));
        var cost = Assert.IsType<CostDef.RemoveCounters>(Assert.Single(frame.Costs));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a => a.Definition == frame);
        CountersService.Add(source, cost.Counter, cost.Count);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(cost.Counter));
        Assert.Equal(1, source.RegenerationShieldCount);
    }

}
