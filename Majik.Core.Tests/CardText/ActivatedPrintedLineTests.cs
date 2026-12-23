using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6145 (part 1) - the line an activated frame prints is the printed line of the family that defines it, asked through
/// <see cref="AbilitySource.PrintedLine(AbilityDef, out bool)"/>, never named in <c>ActivatedAbilityDef.Bind</c>. The line is the
/// ability's label, which keys the once-each-turn count (CR 602.5b), so it is pinned byte for byte for every playable
/// card with that limit.
/// </summary>
[Trait("NotAGuard", "unit tests of the printed line; the guards are ActivatedFrameBindGuardTests and ReaderGuardTests")]
public sealed class ActivatedPrintedLineTests
{
    private sealed class Printer(Func<AbilityDef, string?> print) : IAbilitySourceWriter
    {
        public string? TryPrintAbility(AbilityDef ability) => print(ability);
    }

    private sealed class FixtureFamilyA;

    private sealed class FixtureFamilyB;

    private static AbilitySource.Candidate Candidate(string id, Type type, string? prints) =>
        new(id, type, new Printer(_ => prints));

    private static readonly ActivatedAbilityDef Tap = PayAndTapTargetFamily.Frame("{2}{W}");

    // ── The resolver ────────────────────────────────────────────────────

    [Fact]
    public void NoPrinter_PrintsNothing_AndTheOnePrinter_PrintsItsLine_WhateverTheDecoysAroundIt()
    {
        AbilitySource.PrintedLine(Tap, []).Should().BeNull();
        var decoy = Candidate("line.a", typeof(FixtureFamilyA), null);
        AbilitySource.PrintedLine(Tap, [decoy, decoy]).Should().BeNull();
        var printer = Candidate("line.b", typeof(FixtureFamilyB), "the line");
        AbilitySource.PrintedLine(Tap, [decoy, printer]).Should().Be("the line");
        AbilitySource.PrintedLine(Tap, [printer, decoy]).Should().Be("the line");
    }

    [Fact]
    public void TwoPrinters_AreAnError_NamingBoth_InAStableOrder_EvenIfTheyPrintTheSameBytes()
    {
        var a = Candidate("line.a", typeof(FixtureFamilyA), "same");
        var b = Candidate("line.b", typeof(FixtureFamilyB), "same");

        var forward = () => AbilitySource.PrintedLine(Tap, [a, b]);
        var backward = () => AbilitySource.PrintedLine(Tap, [b, a]);

        var message = forward.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("line.a (" + typeof(FixtureFamilyA).FullName + ") and line.b (" + typeof(FixtureFamilyB).FullName + ")");
        backward.Should().Throw<InvalidOperationException>().Which.Message.Should().Be(message);
    }

    // ── The label of each family's frame (#6145 test 1) ─────────────────

    public static TheoryData<string, ActivatedAbilityDef, string> Frames => new()
    {
        { "pump team", new PumpUntilEndOfTurnFamily.Activation("{1}{G}", null, 1, 1).ToFrame(), "{1}{G}: Creatures you control get +1/+1 until end of turn." },
        { "pump self, once each turn", new PumpUntilEndOfTurnFamily.Activation("{R}", "this creature", 2, 0).ToFrame(),
            "{R}: This creature gets +2/+0 until end of turn. Activate only once each turn." },
        { "artifact sacrifice draw", ArtifactSacrificeDrawFamily.Frame("{1}{U}", 2), "{1}{U}, {T}, Sacrifice this artifact: Draw two cards." },
        { "self trade", new SelfPtTradeFamily.Trade("{1}{B}", "this creature", 1, -1).ToFrame(), "{1}{B}: This creature gets +1/-1 until end of turn." },
        { "regenerate", RegenerateSelfFamily.Frame("{1}{G}", RegenerateEffectFamily.Self("this creature")), "{1}{G}: Regenerate this creature." },
        { "tap", Tap, "{2}{W}, {T}: Tap target creature." },
        { "tap, hybrid and phyrexian mana", PayAndTapTargetFamily.Frame("{W/P}"), "{W/P}, {T}: Tap target creature." },
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void ABoundFrame_IsLabelledWithItsFamilysPrintedLine_AndKeepsItsEffectDescription(string family, ActivatedAbilityDef frame, string line)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Grizzly Bears");

        var ability = frame.Bind(source, game.Alice);

        ability.Label.Should().Be(line, family);
        ability.Effects.Should().ContainSingle().Which.Description.Should().Be(
            frame.Effect is EffectDef.Tap ? "Grizzly Bears: ability" : line);
    }

    [Fact]
    public void ALinePassedToBind_StillWins_AndAFrameNoFamilyPrints_KeepsNoLabel()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Grizzly Bears");
        var handWritten = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default,
            new EffectDef.Draw(new QuantityDef.Fixed(6)), TimingDef.AnyTime);

        Tap.Bind(source, game.Alice, "the passed line").Label.Should().Be("the passed line");
        var unlabelled = handWritten.Bind(source, game.Alice);
        unlabelled.Label.Should().BeNull();
        unlabelled.Effects.Single().Description.Should().Be("Grizzly Bears: ability");
        AbilitySource.PrintedLine(handWritten, out _).Should().BeNull();
    }

    [Fact]
    public void TheTapPrinterRequiresTheWholeFrame()
    {
        ActivatedAbilityDef[] changed =
        [
            Tap with { Boast = true }, Tap with { MaxSpeed = true }, Tap with { ActivatedFrom = ZoneType.Graveyard },
            Tap with { SourceParagraph = new FaceParagraph(1, "other") }, PayAndTapTargetFamily.Frame("{X}"),
            new(Tap.Costs, Tap.Targets, Tap.Effect, TimingDef.OncePerTurn),
            new(Tap.Costs, Tap.Targets, Tap.Effect, TimingDef.AnyTime, "Word"),
            new(Tap.Costs, Tap.Targets, new EffectDef.Tap(new Affected.Target(1)), TimingDef.AnyTime),
        ];
        foreach (var frame in changed) AbilitySource.PrintedLine(frame, out _).Should().BeNull();
    }

    // ── The ledger key does not change (#6145 tests 2 and 3a) ───────────

    // The label of the once-each-turn definition frame of each playable card with that limit, as `main` made it before the
    // line came from the family: the ledger keys the use of the ability by it (ActivatedAbility.UseKey, CR 602.5b).
    private static readonly (string Card, string Label)[] Limited =
    [
        ("Azimaet Drake", "{U}: This creature gets +1/+0 until end of turn. Activate only once each turn."),
        ("Blazing Rootwalla", "{R}: This creature gets +2/+0 until end of turn. Activate only once each turn."),
        ("Boreal Centaur", "{S}: This creature gets +1/+1 until end of turn. Activate only once each turn."),
        ("Darkthicket Wolf", "{2}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Drake Hatchling", "{U}: This creature gets +1/+0 until end of turn. Activate only once each turn."),
        ("Fire Drake", "{R}: This creature gets +1/+0 until end of turn. Activate only once each turn."),
        ("Frilled Oculus", "{1}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Frilled Sandwalla", "{1}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Frostwalla", "{S}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Ghor-Clan Bloodscale", "{3}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Knight of the Skyward Eye", "{3}{G}: This creature gets +3/+3 until end of turn. Activate only once each turn."),
        ("Kraven's Cats", "{2}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Mindful Biomancer", "{2}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Plated Rootwalla", "{2}{G}: This creature gets +3/+3 until end of turn. Activate only once each turn."),
        ("Rootwalla", "{1}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Setessan Griffin", "{2}{G}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Snarling Wolf", "{1}{G}: This creature gets +2/+2 until end of turn. Activate only once each turn."),
        ("Spitting Drake", "{R}: This creature gets +1/+0 until end of turn. Activate only once each turn."),
        ("Viashino Slaughtermaster", "{B}{G}: This creature gets +1/+1 until end of turn. Activate only once each turn."),
        ("Wild Aesthir", "{W}{W}: This creature gets +2/+0 until end of turn. Activate only once each turn."),
        ("Wolfsbane, Highland Hero", "{2}{G}: Wolfsbane gets +2/+2 until end of turn. Activate only once each turn."),
    ];

    public static IEnumerable<object[]> LimitedCards => Limited.Select(l => new object[] { l.Card, l.Label });

    [Theory]
    [MemberData(nameof(LimitedCards))]
    public void ThePlayableCardsWithAOncePerTurnFrame_KeepTheirLabelByteForByte(string card, string label)
    {
        using var game = new TestGame();
        var placed = game.Place(game.Alice, card, ZoneType.Hand);

        placed.Abilities.OfType<ActivatedAbility>().Where(a => a.Definition is ActivatedAbilityDef && a.OnceEachTurn)
            .Should().ContainSingle().Which.Label.Should().Be(label);
    }

    [Fact]
    public async Task BlazingRootwalla_CountsItsUseUnderTheLiteralPrintedLine()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var rootwalla = (Creature)game.Place(game.Alice, "Blazing Rootwalla");
        game.AddMana(game.Alice, "R");
        var ability = rootwalla.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();

        rootwalla.TimesActivatedOnTurn("{R}: This creature gets +2/+0 until end of turn. Activate only once each turn.", 1).Should().Be(1);
        ability.IsUsedUpOnTurn(1).Should().BeTrue();
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("CR 602.5b");
    }

    [Fact]
    public async Task AnAbilityAnAgathasSoulCauldronGrantsFromAnAkroanJailer_IsOneWorkingAbilityWithTheJailersLine()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var jailer = game.Place(game.Alice, "Akroan Jailer");
        var cauldron = game.Place(game.Alice, "Agatha's Soul Cauldron");
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var jailerRow = EmbeddedCardRepository.Shared.GetByName("Akroan Jailer");

        var granted = GrantedActivatedAbilities.For([jailer], bearer, game.Alice, cauldron, name => name == "Akroan Jailer" ? jailerRow : null);

        var ability = granted.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbility>().Subject;
        ability.Source.Should().BeSameAs(bearer);
        ability.Label.Should().Be("{2}{W}, {T}: Tap target creature.");
        ability.GrantedFrom!.Text.Should().Be("{2}{W}, {T}: Tap target creature.");

        bearer.AddAbility(ability);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "2W");
        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        bearer.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        target.IsTapped.Should().BeTrue();
    }
}
