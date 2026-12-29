using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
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
[Trait("Category", "Guard")]
[PlaysFamily(EvolveKeywordFamily.FamilyName, GroupEvolveGrantFamily.FamilyName)]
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
        {
            using var game = Table.New();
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

    /// <summary>CR 118.3, 201.5, 701.19a — the counters grown pay for a shield on that creature, whether the line says
    /// "this creature" or "it".</summary>
    [Theory]
    [InlineData("Experiment One")]
    [InlineData("Feral Thallid")]
    public async Task CountersOfTheCreatureBuyItsOwnShield(string name)
    {
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, name);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var cost = Assert.IsType<CostDef.RemoveCounters>(Assert.Single(Assert.IsType<ActivatedAbilityDef>(ability.Definition).Costs));
        CountersService.Add(source, cost.Counter, cost.Count);
        CountersService.Add(other, cost.Counter, cost.Count);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(cost.Counter));
        Assert.Equal(cost.Count, other.Counters.Count(cost.Counter));
        Assert.Equal(1, source.RegenerationShieldCount);
        Assert.Equal(0, other.RegenerationShieldCount);
        Assert.False(await game.ActivateAsync(game.Alice, ability));
    }
}
