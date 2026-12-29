using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(SpellCascadeGrantFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class SpellCascadeGrantProofTests
{
    private static readonly SpellCascadeGrantFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name) is not null;
    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayGrant);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task AtTwoSeats(string name) => PlayGrant(name);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AtFourSeats(string name)
    {
        using var floor = Table.SeatAtLeast(4);
        await PlayGrant(name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACounteredCastBeforeTheGrantArrivedStillUsedTheFirstCast(bool fromExile)
    {
        using var game = Table.New();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        await CastBear();
        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        game.Place(alice, fromExile ? "Wild-Magic Sorcerer" : "Maelstrom Nexus");
        await CastBear();
        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.DoesNotContain(game.Services.Stack.GetAll().OfType<TriggeredAbility>(),
            trigger => trigger.KeywordName == CascadeHelper.Keyword);

        async Task CastBear()
        {
            var bear = game.Place(alice, "Grizzly Bears", fromExile ? ZoneType.Exile : ZoneType.Hand);
            game.AddMana(alice, "1G");
            await CastTestSpell(game, alice, bear, fromExile);
        }
    }

    private static async Task PlayGrant(string name)
    {
        var usesCommander = name == "Flamekin Herald";
        string[] commander = ["Isamaru, Hound of Konda"];
        using var game = Table.New(commanders: usesCommander ? [commander, commander, commander, commander] : null);
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        if (name == "Abaddon the Despoiler")
        {
            await ScenarioKit.Cast(game, alice, "Lightning Bolt", "R", bob);
            await game.ResolveAsync();
        }
        game.Place(alice, name);
        var (castName, mana, expected, from) = name switch
        {
            "Flamekin Herald" => ("Isamaru, Hound of Konda", "W", 1, ZoneType.Command),
            "Imoti, Celebrant of Bounty" => ("Colossal Dreadmaw", "4GG", 1, ZoneType.Hand),
            "Quandrix, the Proof" => ("Divination", "2U", 1, ZoneType.Hand),
            "The First Sliver" => ("Predatory Sliver", "1G", 1, ZoneType.Hand),
            "Zhulodok, Void Gorger" => ("Myr Enforcer", "7", 2, ZoneType.Hand),
            "Wild-Magic Sorcerer" => ("Grizzly Bears", "1G", 1, ZoneType.Exile),
            "Abaddon the Despoiler" => ("Centaur Courser", "2G", 1, ZoneType.Hand),
            "Maelstrom Nexus" => ("Bloodbraid Elf", "2RG", 2, ZoneType.Hand),
            _ => throw new InvalidOperationException($"No real-game fixture for {name}."),
        };
        for (var i = 0; i < expected; i++)
        {
            game.Place(alice, "Mishra's Bauble", ZoneType.Library);
            game.Script(alice).QueueYesNo(true);
        }
        if (castName == "Divination")
        {
            game.Place(alice, "Forest", ZoneType.Library);
            game.Place(alice, "Forest", ZoneType.Library);
        }

        var casts = game.Record<SpellCastEvent>();
        var card = from == ZoneType.Command ? Assert.Single(game.CommandersOf(alice)) : game.Place(alice, castName, from);
        game.AddMana(alice, mana);
        await CastTestSpell(game, alice, card, from == ZoneType.Exile);

        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.Equal(expected, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == CascadeHelper.Keyword));
        await game.ResolveAsync();
        Assert.Equal(expected, casts.Count(cast => cast.Spell.Card.Name == "Mishra's Bauble"));
    }

    private static async Task CastTestSpell(TestGame game, Player caster, Card card, bool fromExile)
    {
        if (fromExile)
        {
            card.GrantRuntimeExileCast(caster, PermittedCastPrice.ItsManaCost);
            Assert.True(await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
                AlternativeCost: new ExileCastAlternativeCost("Cast from exile", card.RuntimeExileCastCost!))));
        }
        else Assert.True(await game.CastAsync(caster, card));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void BoardsWithoutProvidersHaveNoCandidatesAndAllocateNothing(int permanents)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        for (var i = 0; i < permanents; i++) game.Place(alice, "Grizzly Bears");
        var card = game.Place(alice, "Hill Giant", ZoneType.Hand);
        var spell = new Majik.Core.Spells.Spell(card, alice);
        var view = game.Context(alice);
        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var before = Fingerprint();

        Assert.Empty(game.Services.Effects.SpellKeywordGrants ?? []);
        Assert.Empty(Majik.Core.Rules.CastKeywordGrants.AsCast(spell, alice, ZoneType.Hand, view));
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) Majik.Core.Rules.CastKeywordGrants.AsCast(spell, alice, ZoneType.Hand, view);
        });
        Assert.Equal(0, bytes.RequireClean());
        Assert.Equal(before, Fingerprint());

        game.Place(alice, "Maelstrom Nexus");
        Assert.Single(game.Services.Effects.SpellKeywordGrants ?? []);
        Assert.Single(Majik.Core.Rules.CastKeywordGrants.AsCast(spell, alice, ZoneType.Hand, view));
    }
}
