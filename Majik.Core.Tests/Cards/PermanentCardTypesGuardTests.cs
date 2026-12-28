using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Targeting;
using Majik.Core.Tests.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// CR 110.4. "Permanent card" has one list of types, <see cref="CurrentCharacteristics.IsPermanentCard"/>.
/// A hand-written copy leaves Battle out, so a Siege is not returned or put onto the battlefield.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PermanentCardTypesGuardTests
{
    // Four or more types named close together in one expression: tests joined by "or", a pattern
    // ("is A or B"), or a list. A semicolon, brace, arrow or assignment ends the expression.
    private static readonly Regex Chain = new(@"CardType\.\w+(?:[^;{}=?]{0,80}?CardType\.\w+){3,}", RegexOptions.Compiled);
    private static readonly string[] OldPermanentTypes = ["Artifact", "Creature", "Enchantment", "Planeswalker"];

    // A list that names these types on purpose, with the printed text that does.
    private static readonly string[] PrintedWithoutBattle =
    [
        "AjaniNacatlPariahFactory.cs", // "chooses an artifact, a creature, an enchantment, and a planeswalker"
        "MercilessEviction.cs", // one mode each: "Exile all artifacts", "creatures", "enchantments", "planeswalkers"
        "OpponentsSacrificeNontokenEffectFamily.cs", // one printed noun a row: "a nontoken creature", "artifact", ...; "permanent" is any type
        "ScryfallCardFactory.cs", // an order of preference, which falls back to the printed type
    ];

    [Fact]
    public void NoSourceListsThePermanentTypesWithoutBattle()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Majik.sln"))) root = root.Parent;
        root.Should().NotBeNull();

        var offenders =
            from project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot" }
            from file in Directory.EnumerateFiles(Path.Combine(root!.FullName, project), "*.cs", SearchOption.AllDirectories)
            where !PrintedWithoutBattle.Contains(Path.GetFileName(file)) && LeavesBattleOut(File.ReadAllText(file))
            select Path.GetFileName(file);

        offenders.Should().BeEmpty("use CurrentCharacteristics.IsPermanentCard or IsNonlandPermanentCard (CR 110.4)");
    }

    // The generated definitions are read as declarations, so this holds for C# and for stored text alike.
    [Fact]
    public void NoGeneratedDefinitionListsThePermanentTypesWithoutBattle()
    {
        var entries = GeneratedCardInventory.Entries;
        entries.Should().NotBeEmpty();
        entries.Where(entry => LeavesBattleOut(entry.Declaration)).Select(entry => entry.Name)
            .Should().BeEmpty("a filter for permanent cards lists every permanent type (CR 110.4)");
    }

    [Theory]
    [InlineData(new[] { CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Planeswalker }, true)]
    [InlineData(new[] { CardType.Land, CardType.Planeswalker, CardType.Enchantment, CardType.Creature, CardType.Artifact }, true)]
    [InlineData(new[] { CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Planeswalker }, false)]
    [InlineData(new[] { CardType.Artifact, CardType.Creature, CardType.Enchantment }, false)]
    public void TheGuardSeesTheListInADecodedDefinition(CardType[] types, bool leftOut)
    {
        var filter = types.Select(ObjectFilter.Is).Aggregate((left, right) => left | right);
        LeavesBattleOut(Decoded(new EffectDef.Destroy(new Affected.Each(Selector.Permanents(filter))))).Should().Be(leftOut);
        LeavesBattleOut(Decoded(new EffectDef.RevealTopIf(filter, new EffectDef.Draw(new QuantityDef.Fixed(1))))).Should().Be(leftOut);
        // One effect for each printed noun is no list.
        LeavesBattleOut(Decoded(new EffectDef.Sequence(Seq.Of(types.Select(EffectDef (type) =>
                new EffectDef.Destroy(new Affected.Each(Selector.Permanents(ObjectFilter.Is(type))))).ToArray()))))
            .Should().BeFalse();
    }

    private static CardDefinition Decoded(EffectDef effect)
    {
        const string name = "Zz Fixture Permanent Types";
        var key = DefinitionGenerator.ClassName(name);
        var written = CardDefinition.Sorcery(name, "{B}").Spell(static _ => { }, effect).Build();
        return DefinitionText.Read(DefinitionText.Write(key, written), key, name);
    }

    private static bool LeavesBattleOut(CardDefinition definition) =>
        StoredDefinitionRecords.OfType<ObjectFilter.Or>(definition)
            .Select(either => StoredDefinitionRecords.OfType<ObjectFilter.HasCardType>(either).Select(one => one.Type).ToArray())
            .Concat(StoredDefinitionRecords.OfType<Seq<CardType>>(definition).Select(list => list.ToArray()))
            .Any(types => LeavesBattleOut(types.Select(type => type.ToString()).ToHashSet()));

    [Theory]
    [InlineData("c.HasType(CardType.Artifact) || c.HasType(CardType.Creature)\n || c.HasType(CardType.Enchantment) || c.HasType(CardType.Planeswalker)", true)]
    [InlineData("HasType(e.Card, CardType.Creature) || HasType(e.Card, CardType.Artifact) || HasType(e.Card, CardType.Planeswalker) || HasType(e.Card, CardType.Enchantment)", true)]
    [InlineData("type is CardType.Artifact or CardType.Creature or CardType.Enchantment or CardType.Land or CardType.Planeswalker", true)]
    [InlineData("[CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Planeswalker]", true)]
    [InlineData("[CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Planeswalker]", false)]
    [InlineData("c.HasType(CardType.Artifact) || c.HasType(CardType.Creature)", false)]
    public void TheGuardSeesEveryShapeOfTheList(string code, bool leftOut) => LeavesBattleOut(code).Should().Be(leftOut);

    private static bool LeavesBattleOut(string source) =>
        Chain.Matches(Regex.Replace(source, @"//[^\n]*", ""))
            .Select(chain => Regex.Matches(chain.Value, @"CardType\.(\w+)").Select(m => m.Groups[1].Value).ToHashSet())
            .Any(LeavesBattleOut);

    private static bool LeavesBattleOut(HashSet<string> named) =>
        OldPermanentTypes.All(named.Contains) && !named.Contains("Battle");

    [Theory]
    [InlineData(CardType.Artifact, true)]
    [InlineData(CardType.Battle, true)]
    [InlineData(CardType.Creature, true)]
    [InlineData(CardType.Enchantment, true)]
    [InlineData(CardType.Land, true)]
    [InlineData(CardType.Planeswalker, true)]
    [InlineData(CardType.Instant, false)]
    [InlineData(CardType.Sorcery, false)]
    public void APermanentCardHasAPermanentType(CardType type, bool permanent)
    {
        var card = new Card("Probe", "", [type]);

        CurrentCharacteristics.IsPermanentCard(card).Should().Be(permanent);
        CurrentCharacteristics.IsNonlandPermanentCard(card).Should().Be(permanent && type != CardType.Land);
    }
}
