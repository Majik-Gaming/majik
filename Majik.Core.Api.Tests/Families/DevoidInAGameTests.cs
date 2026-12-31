using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(DevoidFamily))]
[PlaysFamily("devoid")]
public sealed class DevoidInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.devoid";
    private const string Vestige = "Vestige of Emrakul";
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("devoid");
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachPrintedDevoidLineWorksInEveryZone(string name) => Play(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline() => ProofRunner.For(new DevoidProof()).Baseline(new LineReading("devoid", "devoid"));

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ANewControllerStillHasAColorlessObject() => Sweep(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task TheThirdSeatStillHasAColorlessObject() => Sweep(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task ACopyKeepsDevoid() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) => new DevoidProof().Sweep("", variant, Play, output);

    internal static async Task PlayAtSeats(string name, int seats)
    {
        using var table = Table.SeatAtLeast(seats);
        await Play(name, Variant.Plain);
    }

    private static async Task Play(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = game.Place(table.Owner, name, ZoneType.Library);
        AssertColorlessWithDevoid(card);
        foreach (var zone in new[] { ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile })
        {
            game.Services.Zones.MoveCard(card, card.Zone, zone);
            Assert.Equal(zone, card.Zone);
            AssertColorlessWithDevoid(card);
        }

        if (card is Permanent)
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
            var body = AuraEnchant.Clause(printed.OracleText) is not null
                ? WatchedDamagePrintedGames.StageAura(game, table, printed)
                : table.Put(name);
            Assert.Same(table.You, body.Controller);
            AssertColorlessWithDevoid(body);
            return;
        }

        var spell = game.PushSpell(variant == Variant.Copy ? table.Owner : table.You, card);
        AssertColorlessWithDevoid(spell.Card);
        if (variant != Variant.Copy) return;

        var copies = new List<Spell>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is Spell { IsCopy: true } copy) copies.Add(copy);
        });
        var reverberate = game.Place(table.You, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(table.You, "RR");
        Assert.True(await game.CastAsync(table.You, reverberate, spell));
        await game.ResolveAsync();
        var copied = Assert.Single(copies);
        Assert.Same(table.You, copied.Controller);
        AssertColorlessWithDevoid(copied.Card);
    }

    private static void AssertColorlessWithDevoid(ICard card)
    {
        Assert.Empty(CurrentCharacteristics.Colors(card));
        Assert.Contains(card.Abilities.OfType<KeywordAbility>(), marker => marker.Keyword == "Devoid");
        Assert.Contains("Devoid", StateSnapshotter.SplitKeywords(card).Enforced);
    }

    [Theory]
    [InlineData("Creature — Eldrazi Drone", "Devoid (This card has no color.)")]
    [InlineData("Instant", "Devoid")]
    [InlineData("Sorcery", "Devoid")]
    public void ReadsTheCompleteKeywordOnPermanentsAndSpells(string type, string text)
    {
        var card = new CardEntity { Name = "Devoid fixture", TypeLine = type, OracleText = text };
        var line = PrintedLines.Of(card).Single(line => line.Number == 1);
        var reading = Family.Read(card, line);
        Assert.Equal(new LineReading("devoid", "devoid"), reading);
        Assert.Equal("Devoid", Family.TryRender(reading!));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading!), card));
    }

    [Theory]
    [InlineData("Creature", "devoid")]
    [InlineData("Creature", "Devoid, trample")]
    [InlineData("Creature", "This creature has devoid.")]
    [InlineData("Creature", "Devoid.")]
    [InlineData("Creature // Creature", "Devoid")]
    [InlineData("Creature", "Level up {1}\nLEVEL 2-3\n2/2\nDevoid")]
    public void RefusesOtherLinesAndUnprovedFaces(string type, string text)
    {
        var card = new CardEntity { Name = "Devoid fixture", TypeLine = type, OracleText = text };
        Assert.All(PrintedLines.Of(card), line => Assert.Null(Family.Read(card, line)));
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.Characteristic, Vestige, "Devoid")]
    public async Task AGeneratedCreatureCostsRedManaAndEntersColorless()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Vestige)!;
        Assert.Equal(ColorSet.Red, row.Identity);
        var generation = DefinitionGenerator.Generate(row);
        Assert.True(generation.Card is not null, string.Join("; ", generation.Refusals));

        using var game = new TestGame();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(generation.Card!.Definition, game.Alice),
            ZoneType.Hand);
        AssertColorlessWithDevoid(card);
        game.AddMana(game.Alice, "3R");
        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.Equal(ZoneType.Stack, card.Zone);
        AssertColorlessWithDevoid(card);
        await game.ResolveAsync();
        Assert.True(card.IsPresentOnBattlefield);
        AssertColorlessWithDevoid(card);
    }

    [Fact]
    public void ColorChangesApplyAndAbilityLossDoesNotRestorePrintedManaColors()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Vestige);
        AssertColorlessWithDevoid(card);
        var blue = ColorEffects.BecomesColors(card, [ManaColor.Blue]);
        game.Services.Effects.Register(blue);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(card));
        Assert.Contains("Devoid", StateSnapshotter.SplitKeywords(card).Enforced);
        game.Services.Effects.Unregister(blue);
        var allColors = ColorEffects.AllColors(card, Selector.Source);
        game.Services.Effects.Register(allColors);
        Assert.Equal(5, CurrentCharacteristics.Colors(card).Count);
        game.Services.Effects.Unregister(allColors);
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(card));
        Assert.Empty(card.Abilities);
        Assert.DoesNotContain("Devoid", StateSnapshotter.SplitKeywords(card).Enforced);
        Assert.Empty(CurrentCharacteristics.Colors(card));
        game.Services.Effects.Register(ColorEffects.BecomesColors(card, [ManaColor.Blue]));
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(card));
    }

    [Fact]
    public void ADevoidCreatureThatCopiesAGreenCreatureBecomesGreen()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Vestige);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, card, bear);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(card));
        Assert.False(card.HasEffectiveKeyword("Devoid"));
        Assert.DoesNotContain("Devoid", StateSnapshotter.SplitKeywords(card).Enforced);
    }

    // CR 707.2, 514.2: a permanent has Devoid only while it copies a permanent that has it.
    [Fact]
    public async Task APermanentThatStopsCopyingADevoidCreatureLosesTheKeyword()
    {
        var seat = new TestSeat(Deck: ["Island", "Island"]);
        using var game = new TestGame(seat, seat);
        var mirror = (Permanent)game.Place(game.Alice, "Mirage Mirror");
        var vestige = game.Place(game.Bob, Vestige);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, mirror.Abilities.OfType<IActivatedAbility>().Single(), vestige));
        await game.ResolveAsync();
        Assert.Empty(CurrentCharacteristics.Colors(mirror));
        Assert.True(mirror.HasEffectiveKeyword("Devoid"));
        Assert.Contains("Devoid", StateSnapshotter.SplitKeywords(mirror).Enforced);
        await game.RunTurnAsync(game.Bob, 2);
        Assert.Equal("Mirage Mirror", mirror.GetEffectiveName());
        Assert.False(mirror.HasEffectiveKeyword("Devoid"));
        Assert.DoesNotContain("Devoid", StateSnapshotter.SplitKeywords(mirror).Enforced);
    }

    // CR 613.3: copiable values and colors apply before Dress Down removes abilities in layer 6.
    [Fact]
    public async Task ACloneOfADevoidCreatureStaysColorlessWhenItLosesItsAbilities()
    {
        using var game = new TestGame();
        var vestige = game.Place(game.Bob, Vestige);
        var clone = (Permanent)game.Place(game.Alice, "Clone", ZoneType.Hand);
        game.AddMana(game.Alice, "3U");
        game.Script(game.Alice).QueueYesNo(true);
        Assert.True(await game.CastAsync(game.Alice, clone));
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(clone));
        await game.ResolveAsync();
        Assert.Equal(vestige.Name, clone.GetEffectiveName());
        Assert.Empty(CurrentCharacteristics.Colors(clone));
        Assert.True(clone.HasEffectiveKeyword("Devoid"));
        Assert.Contains("Devoid", StateSnapshotter.SplitKeywords(clone).Enforced);
        game.Place(game.Bob, "Dress Down");
        Assert.Empty(clone.Abilities);
        Assert.Empty(CurrentCharacteristics.Colors(clone));
        game.Leave(clone, ZoneType.Graveyard);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(clone));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public void ProtectionUsesTheDamageSourcesColorFromBeforeItLeft()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Vestige);
        var knight = (Permanent)game.Place(game.Bob, "Silver Knight");
        var red = game.Place(game.Alice, "Hill Giant");
        Assert.True(Protection.IsProtectedFrom(knight, red));
        Assert.False(Protection.IsProtectedFrom(knight, card));
        game.Services.Effects.Register(ColorEffects.BecomesColors(card, [ManaColor.Red]));
        Assert.True(Protection.IsProtectedFrom(knight, card));

        var departed = card.Ref;
        game.Leave(card, ZoneType.Exile);
        AssertColorlessWithDevoid(card);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(card, departed));
    }
}

public sealed class DevoidProof : WholeLineProof<DevoidFamily>
{
    private const string Name = "Devoid fixture";
    protected override CardEntity Host(LineReading node) => new() { Name = Name, TypeLine = "Creature" };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Creature(Name, "{R}", 2, 2);
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, card));
        scene.Facts["stack has no colors"] = CurrentCharacteristics.Colors(card).Count == 0;
        await game.ResolveAsync();
        scene.Facts["battlefield has no colors"] = CurrentCharacteristics.Colors(card).Count == 0;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.Equal(true, scene.Facts["stack has no colors"]);
        Assert.Equal(true, scene.Facts["battlefield has no colors"]);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = "changeling" };
    }
}
