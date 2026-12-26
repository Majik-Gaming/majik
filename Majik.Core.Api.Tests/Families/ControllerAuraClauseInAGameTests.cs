using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ControllerAuraClauseInAGameTests
{
    internal const string Own = "creature you control";
    internal const string Opponent = "creature an opponent controls";
    internal const string Other = "creature you don't control";
    private const string Bear = "Grizzly Bears";
    private const string Fixture = "Pacifism";
    private static readonly EnchantCreatureFamily Family = new();

    [Theory]
    [InlineData(Own, "CreatureYouControl", false)]
    [InlineData(Opponent, "CreatureAnOpponentControls", false)]
    [InlineData(Other, "CreatureYouDontControl", false)]
    [InlineData(Opponent, "CreatureAnOpponentControls", true)]
    [InlineData(Other, "CreatureYouDontControl", true)]
    public async Task AFrameKeepsItsExactRelationThroughCastingAndCopying(string clause, string member, bool teammateSteals)
    {
        var text = $"Enchant {clause}";
        var row = new CardEntity { Name = Fixture, Layout = "normal", TypeLine = "Enchantment — Aura", OracleText = text };
        var reading = Assert.IsType<LineReading>(Family.Read(row, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var frame = Assert.IsType<EnchantCreatureFamily.EnchantCreatureDef>(Family.Define(reading)!.Value.Single());
        Assert.Equal(text, frame.Words);
        Assert.Equal($"WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.{member}))",
            ((IAbilitySourceWriter)Family).TryWriteAbility(frame, Fixture)?.Call);
        foreach (var mutant in new[]
        {
            reading with { Family = "other" }, reading with { Parameters = clause + " with flying" },
            reading with { Self = Fixture }, reading with { Rest = "draw a card" },
        })
        {
            Assert.Null(Family.TryRender(mutant));
            Assert.Null(Family.Define(mutant));
        }
        Assert.Null(Family.Read(row, text + " with flying"));
        Assert.Null(Family.Read(new CardEntity { Name = Fixture, Layout = "transform", TypeLine = row.TypeLine }, text));
        Assert.Null(Family.Read(new CardEntity { Name = Fixture, Layout = "normal", TypeLine = "Enchantment" }, text));

        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1));
        // Keep an admitted Aura's identity while installing only the candidate frame.
        var aura = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment(Fixture, "{W}")
            .WithSubtype(CardSubtype.Aura).WithAbility(frame).Build(), game.Alice), ZoneType.Hand);
        var own = (Permanent)game.Place(game.Alice, Bear);
        var ally = (Permanent)game.Place(game.Carol!, Bear);
        var enemy = (Permanent)game.Place(game.Bob, Bear);
        var otherEnemy = (Permanent)game.Place(game.Players[3], Bear);
        game.Place(game.Alice, "Plains");
        game.AddMana(game.Alice, "W");

        var host = clause == Own ? own : enemy;
        var targets = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        var expected = clause switch
        {
            Own => new object[] { own },
            Opponent => [enemy, otherEnemy],
            _ => [ally, enemy, otherEnemy],
        };
        Assert.True(expected.ToHashSet().SetEquals(targets));
        if (teammateSteals) host.ChangeController(game.Carol!);
        await game.ResolveAsync();
        if (teammateSteals && clause == Opponent)
        {
            Assert.Equal(ZoneType.Graveyard, aura.Zone);
            Assert.Null(aura.AttachedTo);
            return;
        }
        Assert.Same(host, aura.AttachedTo);

        // CR 303.4f, 707.2: the copy uses its own controller and the inherited enchant clause.
        var copyHost = clause == Own ? enemy : own;
        var copy = Assert.Single(TokenFactory.CreateCopies(aura, game.Bob, 1, game.Services.Zones,
            auraEntry: AuraEntry.AttachedTo(copyHost)));
        Assert.Same(copyHost, copy.AttachedTo);
        Assert.Single(copy.Abilities.OfType<KeywordAbility>(), marker => marker.Keyword == text);
        Assert.Equal(clause == Other, AuraEnchant.CanEnchant(copy, otherEnemy));
        Assert.Equal(clause == Other, AuraEnchant.CanEnchant(aura, ally));
    }
}
