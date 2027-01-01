using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6518 — the group-removal family's reader and writer: what each wording says, and which permanents it picks.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class GroupRemovalWriterTests
{
    private static readonly GroupRemovalFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    private static CardEntity Sorcery(string text, string cost = "{4}") =>
        new() { Name = "Fixture", TypeLine = "Sorcery", ManaCost = cost, OracleText = text };

    private static SpellDef Read(string text, string cost = "{4}")
    {
        var card = Sorcery(text, cost);
        var reading = Family.Read(card, text).Should().NotBeNull($"{text} is read").And.Subject.As<LineReading>();
        Family.TryRender(reading).Should().Be(text);
        Family.Cite(reading).Should().NotContain(",", "a record's citation holds none");
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        return Family.DefineSpell(reading)!;
    }

    // Alice casts. Her permanents and Bob's, one of each kind a wording tells apart.
    private static readonly (bool Mine, string Name)[] Board =
    [
        (true, "Grizzly Bears"), (true, "Sol Ring"),
        (false, "Serra Angel"), (false, "Hill Giant"), (false, "Darksteel Myr"), (false, "Seal of Fire"),
        (false, "Forest"), (false, "Tropical Island"), (false, "Plains"), (false, "Goblin Piker"), (false, "Shivan Dragon"),
    ];

    private const string Creatures = "Grizzly Bears|Serra Angel|Hill Giant|Darksteel Myr|Goblin Piker|Shivan Dragon";

    [Theory]
    [InlineData("Destroy all creatures.", Creatures)]
    [InlineData("Destroy each creature.", Creatures)]
    [InlineData("Destroy all other creatures.", Creatures)]
    [InlineData("Exile all creatures.", Creatures)]
    [InlineData("Destroy all creatures. They can't be regenerated.", Creatures)]
    [InlineData("Destroy each creature. It can't be regenerated.", Creatures)]
    [InlineData("Destroy all lands.", "Forest|Tropical Island|Plains")]
    [InlineData("Destroy all nonbasic lands.", "Tropical Island")]
    [InlineData("Destroy all Forests.", "Forest|Tropical Island")]
    [InlineData("Destroy all Plains.", "Plains")]
    [InlineData("Destroy all Goblins.", "Goblin Piker")]
    [InlineData("Destroy all non-Dragon creatures.", "Grizzly Bears|Serra Angel|Hill Giant|Darksteel Myr|Goblin Piker")]
    [InlineData("Destroy all artifacts and enchantments.", "Sol Ring|Darksteel Myr|Seal of Fire")]
    [InlineData("Destroy all artifacts, creatures, and lands.",
        "Grizzly Bears|Sol Ring|Serra Angel|Hill Giant|Darksteel Myr|Forest|Tropical Island|Plains|Goblin Piker|Shivan Dragon")]
    [InlineData("Destroy all tapped creatures.", "Hill Giant")]
    [InlineData("Destroy all white creatures.", "Serra Angel")]
    [InlineData("Destroy all red creatures.", "Hill Giant|Goblin Piker|Shivan Dragon")]
    [InlineData("Destroy all creatures with flying.", "Serra Angel|Shivan Dragon")]
    [InlineData("Destroy all creatures without flying.", "Grizzly Bears|Hill Giant|Darksteel Myr|Goblin Piker")]
    [InlineData("Destroy all creatures with power 4 or greater.", "Serra Angel|Shivan Dragon")]
    [InlineData("Destroy all creatures with power 2 or less.", "Grizzly Bears|Darksteel Myr|Goblin Piker")]
    [InlineData("Destroy all creatures with mana value 4 or greater.", "Serra Angel|Hill Giant|Shivan Dragon")]
    [InlineData("Destroy all creatures with mana value 2 or less.", "Grizzly Bears|Goblin Piker")]
    [InlineData("Destroy all creatures you control.", "Grizzly Bears")]
    [InlineData("Destroy all creatures you don't control.", "Serra Angel|Hill Giant|Darksteel Myr|Goblin Piker|Shivan Dragon")]
    [InlineData("Exile all creatures your opponents control.", "Serra Angel|Hill Giant|Darksteel Myr|Goblin Piker|Shivan Dragon")]
    public void AWording_RoundTrips_IsWritten_AndPicksItsPermanents(string text, string picked)
    {
        var spell = Read(text);
        spell.Targets.Should().BeEmpty();
        var group = spell.Effect.Removes!;
        var source = Writer.TryWriteSpell(spell, "Fixture");
        source.Should().NotBeNull($"{text} is written");
        source!.Value.Call.Should().Contain(text.StartsWith("Exile ", StringComparison.Ordinal) ? "new EffectDef.Exile(" : "new EffectDef.Destroy(");
        source.Value.Call.Contains("CantBeRegenerated = true", StringComparison.Ordinal)
            .Should().Be(text.EndsWith("can't be regenerated.", StringComparison.Ordinal));

        using var game = new TestGame();
        var board = Board.Select(b => (Permanent)game.Place(b.Mine ? game.Alice : game.Bob, b.Name)).ToList();
        board.Single(p => p.Name == "Hill Giant").Tap();
        using var scope = game.Game.EnterScope();
        board.Where(p => group.Includes(p, game.Alice)).Select(p => p.Name).Should().BeEquivalentTo(picked.Split('|'), text);
    }

    [Theory]
    [InlineData("Destroy all creatures that entered this turn.")]
    [InlineData("Destroy all creatures that entered the battlefield this turn.")]
    public void ARecentGroupRoundTripsAndPicksOnlyCreaturesThatEntered(string text)
    {
        var spell = Read(text);
        Writer.TryWriteSpell(spell, "Fixture").Should().NotBeNull();
        var group = spell.Effect.Removes!;
        using var game = new TestGame();
        var older = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var entrant = (Permanent)game.Enter(game.Bob, "Hill Giant");
        var land = (Permanent)game.Enter(game.Alice, "Forest");

        group.Includes(older, game.Alice).Should().BeFalse();
        group.Includes(entrant, game.Alice).Should().BeTrue();
        group.Includes(land, game.Alice).Should().BeFalse();
    }

    [Fact]
    public async Task ANameMatchesCardsAndTokensIncludingCopies()
    {
        const string text = "Destroy all creatures named Grizzly Bears.";
        var spell = Read(text, "{0}");
        Writer.TryWriteSpell(spell, "Fixture").Should().NotBeNull();

        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var copy = TokenFactory.CreateCopies((Permanent)bears, game.Bob, zones: game.Services.Zones).Single();
        using (game.Game.EnterScope())
            await TokenFactory.CreateOnBattlefieldAsync(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bear],
                Named: "Grizzly Bears"), game.Alice, ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
        var namedToken = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.IsToken);
        var other = game.Place(game.Bob, "Hill Giant");
        var namesake = game.Place(game.Bob,
            DefinitionBuild.Build(CardDefinition.Artifact("Grizzly Bears", "{0}").Build(), game.Bob));
        var fixture = game.Place(game.Alice,
            DefinitionBuild.Build(CardDefinition.Sorcery("Fixture", "{0}").WithSpell(spell).Build(), game.Alice), ZoneType.Hand);

        (await game.CastAsync(game.Alice, fixture)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        copy.Zone.Should().NotBe(ZoneType.Battlefield);
        namedToken.Zone.Should().NotBe(ZoneType.Battlefield);
        other.Zone.Should().Be(ZoneType.Battlefield);
        namesake.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void AGroupOfManaValueX_IsReadOnlyWithAnXToAnnounce()
    {
        const string text = "Destroy each nonland permanent with mana value X or less.";
        Read(text, "{X}{B}").Effect.Removes!.ManaValue!.Value.Should().Be(QuantityDef.AnnouncedX);
        Family.Read(Sorcery(text, "{3}{B}"), text).Should().BeNull("CR 107.3a: no X is announced");
    }

    [Theory]
    [InlineData("Destroy all creatures except for Dragons.")]
    [InlineData("Destroy all creatures of the chosen type.")]
    [InlineData("Destroy all creatures target player controls.")]
    [InlineData("Destroy all creatures you control. Draw a card.")]
    [InlineData("Destroy all creatures. You gain 1 life for each creature destroyed this way.")]
    [InlineData("Exile all creatures. They can't be regenerated.")]
    [InlineData("Destroy all creatures. It can't be regenerated.")]
    [InlineData("Destroy each creature. They can't be regenerated.")]
    [InlineData("Destroy all creature.")]
    [InlineData("Destroy each creatures.")]
    [InlineData("Destroy all creatures and creatures.")]
    [InlineData("Destroy all creatures that entered under your control this turn.")]
    [InlineData("Destroy all creatures named Grizzly Bears with vigilance or reach.")]
    [InlineData("Destroy all creatures without protection from red.")]
    [InlineData("Destroy all creatures that are enchanted and tapped.")]
    [InlineData("Destroy each nonland permanent with mana value equal to the number of charge counters on this artifact.")]
    [InlineData("Destroy all cards.")]
    [InlineData("Exile all graveyards.")]
    [InlineData("Destroy all.")]
    [InlineData("Destroy target creature.")]
    [InlineData("Return all creatures.")]
    [InlineData("Sacrifice all creatures.")]
    public void AnotherLineIsNotRead(string text) => Family.Read(Sorcery(text), text).Should().BeNull();

    [Fact]
    public void APermanentCardsLineIsNotRead() => Family.Read(
        new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird", OracleText = "Destroy all creatures." },
        "Destroy all creatures.").Should().BeNull();

    [Fact]
    public void AModesLineIsNotReadOnItsOwn() =>
        Family.Read(Sorcery("Choose one —\n• Destroy all creatures.\n• Destroy all lands."), "Destroy all creatures.")
            .Should().BeNull("a mode is step 4");

    [Fact]
    public void TheWriterRefusesEveryOtherSpell()
    {
        var group = new Affected.Each(Selector.Permanents(ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Creature)));
        SpellDef[] others =
        [
            new(Seq<TargetSpec>.Empty, new EffectDef.Destroy(new Affected.ThisObject())),
            new(Seq<TargetSpec>.Empty, new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Destroy(group),
                new EffectDef.GainLife(new QuantityDef.Fixed(1))))),
            new(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.Destroy(group)),
            new(Seq<TargetSpec>.Empty, new EffectDef.Destroy(new Affected.Each(Selector.Permanents(ObjectFilter.Other)))),
            new(Seq<TargetSpec>.Empty, new EffectDef.Destroy(group) { CantBeRegenerated = true }),
        ];
        // The last is the one spell of these the family does write.
        foreach (var spell in others[..^1]) Writer.TryWriteSpell(spell, "Fixture").Should().BeNull($"{spell} is not a group line");
        Writer.TryWriteSpell(others[^1], "Fixture").Should().NotBeNull();
    }
}
