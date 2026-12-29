using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed partial class ManaAbilityCostsGuardTests
{
    [Theory]
    [InlineData("Aether Hub", null, "Pay {E}")]
    [InlineData("Servant of the Conduit", null, "Pay {E}")]
    [InlineData("Solar Transformer", null, "Pay {E}")]
    [InlineData("Millikin", null, "Mill a card")]
    [InlineData("Channeler Initiate", null, "counter from")]
    [InlineData("Mana Bloom", null, "charge counter")]
    [InlineData("Baxter Building", null, "combination")]
    [InlineData("Orb of Dragonkind", null, "combination")]
    [InlineData("Crypt of Agadeem", null, "for each")]
    [InlineData("Marwyn, the Nurturer", null, "an amount of {G}")]
    [InlineData("Castle Garenbrig", null, "six {G}")]
    [InlineData("Victory Chimes", null, "adds {C}")]
    [InlineData("Doubling Cube", null, "Double the amount")]
    [InlineData("Golden Egg", null, "Sacrifice this artifact")]
    [InlineData("Havengul Laboratory // Havengul Mystery", "Havengul Mystery", "Pay 1 life")]
    public void InventoryReadsPreviouslySkippedPrintedModes(string card, string? face, string text)
    {
        var print = Repo.Search(card, implementedOnly: false, limit: int.MaxValue).Single(c => c.Name == card);
        var lines = ReadPrintedModes(print);
        Assert.Contains(lines, line => line.Printed.Face == face && line.Printed.Text.Contains(text));
    }

    [Theory]
    [InlineData("0: Add {G}.")]
    [InlineData("−1: Add {G}.")]
    [InlineData("+1: Add {G}.")]
    [InlineData("This creature has “{T}: Add {G}.”")]
    [InlineData("({T}: Add {G}.)")]
    [InlineData("{T}: Add one mana of any color that target land could produce.")]
    [InlineData("{T}: Add {G}. Untap target land.")]
    [InlineData("{T}: Target player adds {G}.")]
    [InlineData("{T}: Add a charge counter.")]
    public void InventoryExcludesNonManaAbilities(string text) =>
        Assert.Null(ReadPrintedMode(new PrintedLine(1, text, LineSection.None, [], null), ["Example"]));

    [Theory]
    [InlineData("Add a novel amount of mana.")]
    [InlineData("Add {2/W}.")]
    [InlineData("Add {2}.")]
    public void InventoryKeepsUnknownProductionUnresolved(string production)
    {
        var printed = new PrintedLine(1, "{T}, Mill a card: " + production, LineSection.None, [], null);
        var mode = Assert.IsType<PrintedMode>(ReadPrintedMode(printed, ["Example"]));
        Assert.NotNull(mode.Unknown);
        Assert.NotEmpty(CollectMissing([mode], []).Single().Reason);
    }

    [Theory]
    [InlineData("Tap two untapped Elves you control", "Tap three untapped Elves you control")]
    [InlineData("Tap an untapped creature you control", "Tap another untapped creature you control")]
    [InlineData("Sacrifice a Goblin", "Sacrifice a creature")]
    public void InventoryRequiresThePrintedMaterialPrice(string correct, string wrong)
    {
        using var game = new TestGame();
        var source = game.Game.CreateCard(game.Alice, "Grizzly Bears");
        TapManaDef Frame(string text) => new(Seq.Of("{G}"), Tap: false, MaterialCost: ReadMaterialPrice(text));
        var printed = new PrintedLine(1, $"{correct}: Add {{G}}.", LineSection.None, [], null);
        var mode = Assert.IsType<PrintedMode>(ReadPrintedMode(printed, [source.Name]));

        Assert.Empty(CollectMissing([mode], Frame(correct).FixedAbilities(source, game.Alice)));
        Assert.Single(CollectMissing([mode], Frame(wrong).FixedAbilities(source, game.Alice)));
    }

    [Fact]
    public void InventoryConsumesOneExactModeOnlyOnce_AndFreeOutputCannotCoverPaidOutput()
    {
        using var game = new TestGame();
        var source = game.Game.CreateCard(game.Alice, "Aether Hub");
        var free = new ManaAbility(source, game.Alice, ManaCost.Parse("{C}"));
        var paid = new ManaAbility(source, game.Alice, ManaCost.Parse("{C}")) { ExtraCost = new(Life: 1) };
        PrintedMode Line(int n, string cost) => ReadPrintedMode(
            new PrintedLine(n, cost + ": Add {C}.", LineSection.None, [], null), ["Aether Hub"])!;
        var lines = new[] { Line(1, "{T}"), Line(2, "{T}, Pay 1 life"), Line(3, "{T}, Pay 1 life") };

        Assert.Equal([2, 3], CollectMissing(lines, [free]).Select(m => m.Line.Number));
        Assert.Equal([3], CollectMissing(lines, [free, paid]).Select(m => m.Line.Number));
    }

    [Fact]
    public void InventoryRequiresEveryColoredModeToCarryThePrintedSpellFilter()
    {
        using var game = new TestGame();
        var entity = Repo.GetByName("Haven of the Spirit Dragon")!;
        var source = game.Game.CreateCard(game.Alice, entity.Name);
        var printed = ReadPrintedModes(entity);
        var abilities = source.Abilities.OfType<ManaAbility>().ToArray();
        Assert.Empty(CollectMissing(printed, abilities));

        var red = abilities.Single(a => a.ManaGenerated == ManaCost.Parse("R"));
        red.RestrictSpending(SpendRestriction.ForCreatureSpell(CostSpellFilter.CreatureOfSubtype(CardSubtype.Goblin)));
        Assert.Equal("incomplete set of bound choices", CollectMissing(printed, abilities).Single().Reason);

        // The same label and the same five outputs do not verify an opaque predicate.
        red.RestrictSpending(new SpendRestriction("Dragon creature spell", static _ => true));
        Assert.Equal("incomplete set of bound choices", CollectMissing(printed, abilities).Single().Reason);
    }

    [Fact]
    public void OnceEachTurnChoicesMustShareTheirLimit()
    {
        using var game = new TestGame();
        var source = game.Game.CreateCard(game.Alice, "Aether Hub");
        var printed = new PrintedLine(1, "{T}: Add {C} or {U}. Activate only once each turn.", LineSection.None, [], null);
        var mode = ReadPrintedMode(printed, ["Aether Hub"])!;
        ManaAbility Choice(string pip, string key) => new(source, game.Alice, ManaCost.Parse(pip)) { OnceEachTurnLine = key };

        Assert.Single(CollectMissing([mode], [Choice("{C}", "one"), Choice("{U}", "two")]));
        Assert.Empty(CollectMissing([mode], [Choice("{C}", "one"), Choice("{U}", "one")]));

        var second = mode with { Printed = printed with { Number = 2 } };
        Assert.NotEmpty(CollectMissing([mode, second],
            [Choice("{C}", "one"), Choice("{U}", "one"), Choice("{C}", "one"), Choice("{U}", "one")]));
        Assert.Empty(CollectMissing([mode, second],
            [Choice("{C}", "one"), Choice("{U}", "one"), Choice("{C}", "two"), Choice("{U}", "two")]));
    }

    [Fact]
    public void InventoryRecognizesTheDeclaredEnergyPaymentAndFixedQuantity()
    {
        using var game = new TestGame();
        var source = game.Game.CreateCard(game.Alice, "Aether Hub");
        var printed = new PrintedLine(1, "{T}, Pay {E}: Add six {G}.", LineSection.None, [], null);
        var mode = ReadPrintedMode(printed, [source.Name])!;
        var paid = new ManaAbility(source, game.Alice, ManaCost.Parse("{G}{G}{G}{G}{G}{G}"),
            ManaRead.Cost(static () => true), ManaAbilityCosts.PayEnergy(1));
        Assert.Empty(CollectMissing([mode], [paid]));
    }

    [Theory]
    [InlineData("Ifnir Deadlands", null)]
    [InlineData("Shefet Dunes", null)]
    [InlineData("Agadeem's Awakening // Agadeem, the Undercrypt", "Agadeem, the Undercrypt")]
    public void InventoryComparesTheDeckRouteAndItsModalBackFace(string name, string? face)
    {
        using var game = new TestGame();
        var print = Repo.GetByName(name)!;
        var built = game.Game.CreateCard(game.Alice, name);
        var modes = ReadPrintedModes(print).Where(m => m.Printed.Face == face).ToList();
        Assert.NotEmpty(modes);
        Assert.Empty(CollectMissing(modes, FaceManaAbilities(print, built, face, game)));
    }

    // CR 106.7 — a "could produce" line is bound only by abilities that read the very set it prints: every
    // type of it, its scope and colors or types. A plain ability of the same color binds none of it.
    [Theory]
    [InlineData("{T}: Add one mana of any color that a land an opponent controls could produce.")]
    [InlineData("{T}: Add one mana of any type that a land you control could produce.")]
    [InlineData("{T}: Add one mana of any color that a land you control could produce.")]
    [InlineData("{T}: Add one mana of any color that a basic land you control could produce.")]
    public void InventoryBindsAReadSetOnlyToAbilitiesThatReadIt(string text)
    {
        using var game = new TestGame();
        var printed = new PrintedLine(1, text, LineSection.None, [], null);
        var mode = ReadPrintedMode(printed, ["Example"])!;
        Assert.Null(mode.Unknown);
        var set = (ManaOutputSet.CouldProduce)mode.Reads!;

        List<ManaAbility> Bound(ManaOutputSet read)
        {
            var source = (Permanent)game.Game.CreateCard(game.Alice, "Sol Ring");
            return [.. OutputSetMana.Abilities(source, game.Alice, read)];
        }

        Assert.Empty(CollectMissing([mode], Bound(set)));
        Assert.NotEmpty(CollectMissing([mode], Bound(set with { ColorsOnly = !set.ColorsOnly }).Where(a => a.ManaGenerated.Generic == 0)
            .Take(set.ColorsOnly ? 5 : 4)));
        foreach (var other in Enum.GetValues<ReflectedLands>().Where(lands => lands != set.Lands))
            Assert.NotEmpty(CollectMissing([mode], Bound(set with { Lands = other })));
        Assert.NotEmpty(CollectMissing([mode], Bound(set).Skip(1)));
        var plain = (Permanent)game.Game.CreateCard(game.Alice, "Sol Ring");
        Assert.NotEmpty(CollectMissing([mode],
            "WUBRG".Select(pip => new ManaAbility(plain, game.Alice, ManaCost.Parse($"{{{pip}}}")))));
    }

    // CR 903.4 — the identity line is bound only by abilities that read the commander's identity, one for each color.
    [Fact]
    public void InventoryBindsTheIdentityLineOnlyToAbilitiesThatReadIt()
    {
        using var game = new TestGame();
        var printed = new PrintedLine(1, "{T}: Add one mana of any color in your commander's color identity.", LineSection.None, [], null);
        var mode = ReadPrintedMode(printed, ["Example"])!;
        Assert.Null(mode.Unknown);
        Assert.Equal(new ManaOutputSet.CommanderIdentity(), mode.Reads);
        Assert.Equal(5, mode.Outputs.Length);

        var source = (Permanent)game.Game.CreateCard(game.Alice, "Sol Ring");
        Assert.Empty(CollectMissing([mode], OutputSetMana.Abilities(source, game.Alice, new ManaOutputSet.CommanderIdentity())));
        Assert.NotEmpty(CollectMissing([mode], OutputSetMana.Abilities(source, game.Alice, new ManaOutputSet.CommanderIdentity()).Skip(1)));
        Assert.NotEmpty(CollectMissing([mode], OutputSetMana.Abilities(source, game.Alice,
            new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: true))));
        Assert.NotEmpty(CollectMissing([mode],
            "WUBRG".Select(pip => new ManaAbility(source, game.Alice, ManaCost.Parse($"{{{pip}}}")))));
    }

    [Fact]
    public void InventoryRequiresAllFiveCountedChoicesAndRejectsFixedManaOfTheSameAmount()
    {
        using var game = new TestGame(carol: new());
        GiveManaInventoryAttackHistory(game);
        var printed = new PrintedLine(1, "Battlefront — {T}: " + CountedAttackOutput, LineSection.None, [], null);
        var mode = ReadPrintedMode(printed, ["Example"])!;
        Assert.Null(mode.Unknown);

        var frame = new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn()));
        var definition = CardDefinition.Artifact("Counted tap fixture", "{2}").WithAbility(frame).Build();
        var source = DefinitionBuild.Build(definition, game.Alice);
        var abilities = source.Abilities.OfType<ManaAbility>().ToArray();
        Assert.Empty(CollectMissing([mode], abilities));
        Assert.Single(CollectMissing([mode], abilities.Skip(1)));
        Assert.Single(CollectMissing([mode], mode.Outputs.Select(mana => new ManaAbility(source, game.Alice, mana))));
    }

    [Fact]
    public void InventoryRequiresTheRecentEntryConditionOnEachPrintedManaChoice()
    {
        using var game = new TestGame();
        const string text = "{T}: Add {U} or {B}. Activate only if this land entered this turn or if you control a basic land.";
        var mode = ReadPrintedMode(new PrintedLine(1, text, LineSection.None, [], null), ["Example"])!;
        Assert.Null(mode.Unknown);
        var entry = new ConditionDef.SourceEnteredThisTurn("this land");
        var basic = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic));
        Assert.Empty(CollectMissing([mode], Abilities(new ConditionDef.EntryOrControl(entry, basic))));
        Assert.Single(CollectMissing([mode], Abilities(entry)));
        Assert.Single(CollectMissing([mode], Abilities(basic)));
        Assert.Single(CollectMissing([mode], Abilities(null)));

        IEnumerable<ManaAbility> Abilities(ConditionDef? restriction)
        {
            var definition = CardDefinition.Land("Restricted tap fixture")
                .WithAbility(new TapManaDef(Seq.Of("{U}", "{B}"), ActivationCondition: restriction)).Build();
            return DefinitionBuild.Build(definition, game.Alice).Abilities.OfType<ManaAbility>();
        }
    }

    [Theory]
    [InlineData("{T}: Add one mana of any color that a Gate you control could produce.")]
    [InlineData("{T}: Add one mana of any type that a Gate you control could produce.")]
    [InlineData("{T}: Add three mana of any type that a land you control could produce.")]
    [InlineData("{T}: Add one mana of any type that that land could produce.")]
    public void InventoryLeavesAnUnbuiltReadSetUnresolved(string text) =>
        Assert.Equal("unverified output expression", ReadPrintedMode(new PrintedLine(1, text, LineSection.None, [], null), ["Example"])!.Unknown);

    [Fact]
    public void InventoryRatchetRejectsEqualCountSwap_AndMissingRowsOnEitherSide()
    {
        var a = new InventoryRow(new("Example", "", 1, "{T}: Add {C}."), "no exact bound mode");
        var b = a with { Key = a.Key with { Number = 2 } };
        Assert.Contains("new", Assert.Single(CompareInventory([b], [b], [a])));
        Assert.Contains("missing", Assert.Single(CompareInventory([a], [], [a])));
        Assert.Contains("stale", Assert.Single(CompareInventory([], [a], [a])));
        Assert.Contains("duplicate", Assert.Single(CompareInventory([a], [a, a], [a])));
        Assert.Contains("missing reason", Assert.Single(CompareInventory([a with { Reason = "" }], [a with { Reason = "" }], [a])));
        Assert.Empty(CompareInventory([], [], [a]));
    }

    [Fact]
    public void InventoryBootstrapRejectsMissingBaseOrInventoryInAnEstablishedTree()
    {
        Assert.Throws<InvalidOperationException>(() => ReadBaseInventory(null, "snapshot", inCi: true));
        Assert.Throws<InvalidOperationException>(() => ReadBaseInventory(
            new InventoryTree((InventoryGuardFile, "guard")), "snapshot", inCi: true));
        Assert.Throws<InvalidOperationException>(() => ReadBaseInventory(new InventoryTree(), "edited snapshot", inCi: true));
    }

    private sealed class InventoryTree(params (string Path, string Text)[] files) : Ratchet.ITree
    {
        public string? Read(string path) => files.FirstOrDefault(f => f.Path == path).Text;
        public byte[] ReadBytes(string path) => throw new NotSupportedException();
        public IReadOnlyList<string> Files(string folder) => throw new NotSupportedException();
    }
}
