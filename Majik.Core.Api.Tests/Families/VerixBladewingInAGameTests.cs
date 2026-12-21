using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using SpellOnStack = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(KickedEntryTokenFamily.FamilyName)]
public sealed partial class VerixBladewingInAGameTests
{
    private const string Verix = "Verix Bladewing";
    private const string Karox = "Karox Bladewing";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    internal static bool Selects(CardEntity card) => card.Name == Verix;

    [Fact]
    public void ThePrintedCardCanBeGenerated()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Verix)!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.Empty(generated.Refusals);
        Assert.NotNull(generated.Card);
    }

    [Fact]
    public async Task AResolvingKickedPermanentSpellCopyCarriesItsKicker()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Goblin Bushwhacker", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        var original = Assert.IsType<SpellOnStack>(game.Services.Stack.Top);
        Assert.True(original.WasKicked);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Bob);
        var copy = Assert.IsType<SpellOnStack>(game.Services.Stack.Top);
        Assert.True(copy.WasKicked);

        await ResolveTop(game);

        var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Bob.Zones.Battlefield.CardsView));
        Assert.True(token.IsToken);
        Assert.True(token.WasKicked);
        Assert.Same(original, game.Services.Stack.Top);
    }

    private static Task ResolveTop(TestGame game) =>
        game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
}
