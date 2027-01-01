using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6518 — the group-damage family's reader and writer: what each wording says, and which permanents it picks.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class GroupDamageWriterTests
{
    private static readonly GroupDamageFamily Family = new();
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
        (false, "Serra Angel"), (false, "Hill Giant"), (false, "Darksteel Myr"), (false, "Shivan Dragon"), (false, "Forest"),
    ];

    private const string Creatures = "Grizzly Bears|Serra Angel|Hill Giant|Darksteel Myr|Shivan Dragon";

    [Theory]
    [InlineData("Fixture deals 2 damage to each creature.", Creatures, DamagedPlayers.None)]
    [InlineData("Fixture deals 2 damage to each other creature.", Creatures, DamagedPlayers.None)]
    [InlineData("Fixture deals 1 damage to each creature and each player.", Creatures, DamagedPlayers.Each)]
    [InlineData("Fixture deals 1 damage to each creature and each opponent.", Creatures, DamagedPlayers.Opponents)]
    [InlineData("Fixture deals 1 damage to each creature your opponents control.",
        "Serra Angel|Hill Giant|Darksteel Myr|Shivan Dragon", DamagedPlayers.None)]
    [InlineData("Fixture deals 1 damage to each creature you don't control.",
        "Serra Angel|Hill Giant|Darksteel Myr|Shivan Dragon", DamagedPlayers.None)]
    [InlineData("Fixture deals 2 damage to each opponent and each creature they control.",
        "Serra Angel|Hill Giant|Darksteel Myr|Shivan Dragon", DamagedPlayers.Opponents)]
    [InlineData("Fixture deals 3 damage to each creature with flying and each player.", "Serra Angel|Shivan Dragon", DamagedPlayers.Each)]
    [InlineData("Fixture deals 3 damage to each creature without flying.", "Grizzly Bears|Hill Giant|Darksteel Myr", DamagedPlayers.None)]
    [InlineData("Fixture deals 2 damage to each non-Dragon creature.", "Grizzly Bears|Serra Angel|Hill Giant|Darksteel Myr", DamagedPlayers.None)]
    [InlineData("Fixture deals 2 damage to each nonartifact creature.", "Grizzly Bears|Serra Angel|Hill Giant|Shivan Dragon", DamagedPlayers.None)]
    public void AWording_RoundTrips_IsWritten_AndPicksItsRecipients(string text, string picked, DamagedPlayers players)
    {
        var spell = Read(text);
        spell.Targets.Should().BeEmpty();
        var damage = spell.Effect.Should().BeOfType<EffectDef.DealDamage>().Subject;
        damage.Players.Should().Be(players);
        var source = Writer.TryWriteSpell(spell, "Fixture");
        source.Should().NotBeNull($"{text} is written");
        source!.Value.Call.Should().Contain("new EffectDef.DealDamage(");

        using var game = new TestGame();
        var board = Board.Select(b => (Permanent)game.Place(b.Mine ? game.Alice : game.Bob, b.Name)).ToList();
        using var scope = game.Game.EnterScope();
        var group = damage.Recipient.Should().BeOfType<Affected.Each>().Subject;
        board.Where(p => group.Includes(p, game.Alice)).Select(p => p.Name).Should().BeEquivalentTo(picked.Split('|'), text);
    }

    [Theory]
    [InlineData("Fixture deals X damage to each creature.", "{X}{R}")]
    [InlineData("Fixture deals X damage to each creature without flying and each player.", "{X}{R}")]
    [InlineData("Fixture deals X damage to each creature, where X is the number of creatures on the battlefield.", "{2}{R}")]
    [InlineData("Fixture deals X damage to each creature, where X is the number of Gates you control.", "{2}{R}")]
    public void AnXWording_RoundTrips_AndIsWritten(string text, string cost) =>
        Writer.TryWriteSpell(Read(text, cost), "Fixture").Should().NotBeNull($"{text} is written");

    [Fact]
    public void AnAnnouncedXIsReadOnlyWithAnXToAnnounce() =>
        Family.Read(Sorcery("Fixture deals X damage to each creature."), "Fixture deals X damage to each creature.")
            .Should().BeNull("CR 107.3a: no X is announced");

    [Theory]
    [InlineData("Fixture deals 2 damage to each creature except for Dragons.")]
    [InlineData("Fixture deals 2 damage to each creature of the chosen type.")]
    [InlineData("Fixture deals 2 damage to each creature target player controls.")]
    [InlineData("Fixture deals 2 damage to each player.")]
    [InlineData("Fixture deals 2 damage to each opponent.")]
    [InlineData("Fixture deals 2 damage to each opponent and each creature you control.")]
    [InlineData("Fixture deals 2 damage to each player and each creature they control.")]
    [InlineData("Fixture deals 1 damage to each opponent and 2 damage to each creature your opponents control.")]
    [InlineData("Fixture deals 2 damage to each land.")]
    [InlineData("Fixture deals 2 damage to each artifact.")]
    [InlineData("Fixture deals 2 damage to each creature and each land.")]
    [InlineData("Fixture deals 2 damage to each untapped creature that didn't attack this turn.")]
    [InlineData("Fixture deals 2 damage to each creature. Draw a card.")]
    [InlineData("Fixture deals 2 damage to each creature. If a creature dealt damage this way would die this turn, exile it instead.")]
    [InlineData("Fixture deals 2 damage divided among each creature.")]
    [InlineData("Fixture deals 0 damage to each creature.")]
    [InlineData("Fixture deals 2 damage to any target.")]
    [InlineData("Fixture deals 2 damage to each creature, where X is the number of Gates you control.")]
    [InlineData("Fixture deals X damage to each creature, where X is the number of cards in your hand.")]
    [InlineData("Another deals 2 damage to each creature.")]
    [InlineData("Target creature deals 2 damage to each creature.")]
    public void AnotherLineIsNotRead(string text) => Family.Read(Sorcery(text), text).Should().BeNull();

    [Fact]
    public void APermanentCardsLineIsNotRead() => Family.Read(
        new CardEntity { Name = "Fixture", TypeLine = "Creature — Bird", OracleText = "Fixture deals 2 damage to each creature." },
        "Fixture deals 2 damage to each creature.").Should().BeNull();

    [Fact]
    public void AModesLineIsNotReadOnItsOwn() => Family.Read(
            Sorcery("Choose one —\n• Fixture deals 2 damage to each creature.\n• Draw a card."),
            "Fixture deals 2 damage to each creature.")
        .Should().BeNull("a mode is step 4");

    [Fact]
    public void TheWriterRefusesEveryOtherSpell()
    {
        var group = new Affected.Each(Selector.Permanents(ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Creature)));
        var two = new QuantityDef.Fixed(2);
        SpellDef[] others =
        [
            new(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.DealDamage(new Affected.Target(0), two)),
            new(Seq<TargetSpec>.Empty, new EffectDef.DealDamage(group, new QuantityDef.Fixed(0))),
            new(Seq<TargetSpec>.Empty, new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.DealDamage(group, two),
                new EffectDef.GainLife(new QuantityDef.Fixed(1))))),
            new(Seq<TargetSpec>.Empty, new EffectDef.DealDamage(
                new Affected.Each(Selector.Permanents(ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Land))), two)),
        ];
        foreach (var spell in others) Writer.TryWriteSpell(spell, "Fixture").Should().BeNull($"{spell} is not a group line");
    }
}
