using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>CR 707.9 — the words after "except": one reader and one writer, which refuse any word they do not understand.</summary>
public class CopyExceptionPhraseTests
{
    private const string Own = "Sarkhan, Soul Aflame";

    [Theory]
    [InlineData("its name is Sarkhan, Soul Aflame")]
    [InlineData("it's legendary in addition to its other types")]
    [InlineData("its name is Sarkhan, Soul Aflame and it's legendary in addition to its other types")]
    [InlineData("it's a 4/4 Dragon creature with flying in addition to its other types")]
    [InlineData("it's a 1/1 Soldier creature in addition to its other types")]
    [InlineData("it's a 4/4 Construct artifact creature in addition to its other types")]
    [InlineData("it's an 8/8 Dragon creature with first strike in addition to its other types")]
    [InlineData("it's an 80/80 Dragon creature in addition to its other types")]
    [InlineData("its name is Sarkhan, Soul Aflame, it's legendary in addition to its other types, and it's a 4/4 Dragon creature with flying in addition to its other types")]
    [InlineData("it isn't legendary")]
    [InlineData("it has flying")]
    [InlineData("it has haste")]
    [InlineData("it has haste and dethrone")]
    [InlineData("it's an artifact and it has \"{T}: Add {U}.\"")]
    [InlineData("it's white")]
    [InlineData("it's colorless")]
    [InlineData("it has \"{2}{U}{U}: Draw a card.\"")]
    [InlineData("it's an artifact in addition to its other types")]
    [InlineData("it's an enchantment in addition to its other types")]
    [InlineData("it has flying and it isn't legendary")]
    [InlineData("it has \"This creature's power and toughness are each equal to the number of differently named lands you control.\"")]
    public void WhatIsRead_IsWrittenBackWordForWord(string words)
    {
        var read = CopyExceptionPhrase.Read(words, Own);

        read.Should().NotBeNull();
        CopyExceptionPhrase.Write(read!, Own).Should().Be(words);
        CopyExceptionPhrase.Read(CopyExceptionPhrase.Write(read!, Own)!, Own).Should().Be(read);
    }

    // "The token" is the subject a card may give the last two clauses.
    [Theory]
    [InlineData("the token has flying and it isn't legendary", "it has flying and it isn't legendary")]
    [InlineData("the token isn't legendary", "it isn't legendary")]
    public void TheToken_SaysWhatItSays(string words, string same) =>
        CopyExceptionPhrase.Read(words, Own).Should().NotBeNull().And.Be(CopyExceptionPhrase.Read(same, Own));

    [Fact]
    public void EveryKindOfException_IsReadIntoItsField()
    {
        CopyExceptionPhrase.Read("its name is Sarkhan, Soul Aflame and it's legendary in addition to its other types", Own)
            .Should().Be(new CopyExceptionsDef(Name: Own, AddSupertypes: Seq.Of(CardSupertype.Legendary)));
        CopyExceptionPhrase.Read("it has flying and it isn't legendary", Own).Should().Be(new CopyExceptionsDef(
            RemoveSupertypes: Seq.Of(CardSupertype.Legendary), AddKeywords: Seq.Of("Flying")));
        CopyExceptionPhrase.Read("it's an artifact in addition to its other types", Own)
            .Should().Be(new CopyExceptionsDef(AddTypes: Seq.Of(CardType.Artifact)));
        CopyExceptionPhrase.Read("it's a 4/4 Dragon creature with flying in addition to its other types", Own)
            .Should().Be(new CopyExceptionsDef(PowerToughness: (4, 4), AddTypes: Seq.Of(CardType.Creature),
                AddSubtypes: Seq.Of(CardSubtype.Dragon), AddKeywords: Seq.Of("Flying")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("its name is Lazav, Dimir Mastermind")]
    [InlineData("its name is Sarkhan, Soul Aflame and it has this ability")]
    [InlineData("its name is Sarkhan, Soul Aflame, it's legendary in addition to its other types, and it has hexproof and this ability")]
    [InlineData("it has \"{2}{U}{U}: Draw one half of a card.\"")]
    [InlineData("it has \"This creature's power and toughness are each equal to the number of differently named lands you control plus one.\"")]
    [InlineData("it's a 1/1 white Spirit creature with flying in addition to its other types")]
    [InlineData("it's a 3/3 black Zombie creature in addition to its other types")]
    [InlineData("it enters with a +1/+1 counter on it if it's a creature")]
    [InlineData("it's a 4/4 Dragon creature with flying and haste in addition to its other types")]
    [InlineData("it's a 4/4 Dragon creature with flying in addition to its other types and it has haste")]
    [InlineData("it's a 5/5 artifact creature in addition to its other types")]
    [InlineData("it's a 4/4 Dragon in addition to its other types")]
    [InlineData("it's a 4/4 Dragon creature with crew 3 in addition to its other types")]
    [InlineData("it's a Zombie in addition to its other types")]
    [InlineData("it's legendary in addition to its other types and has haste")]
    [InlineData("it's legendary in addition to its other types and ")]
    [InlineData("it's a 4/4 Dragon creature with melee 2 in addition to its other types")]
    [InlineData("it's a 80/80 Dragon creature in addition to its other types")]
    [InlineData("it's a 4/4 Time Lord creature in addition to its other types")]
    [InlineData("it's a 4/4 Ctan creature in addition to its other types")]
    [InlineData("it's legendary")]
    [InlineData("it isn't legendary and is a Mutant in addition to its other types")]
    [InlineData("it's not legendary")]
    [InlineData("they're not legendary")]
    [InlineData("it has this ability")]
    [InlineData("it has haste and dethrone 2")]
    [InlineData("it has no mana cost")]
    [InlineData("the token's name is Sarkhan, Soul Aflame")]
    public void AnyWordItDoesNotUnderstand_RefusesThePhrase(string words) =>
        CopyExceptionPhrase.Read(words, Own).Should().BeNull();

    [Fact]
    public void AHostMayReadAnAbilityKeeperWithoutEmbeddingItsDefinition()
    {
        const string words = "it has this ability";
        var except = CopyExceptionPhrase.Read(words, Own, allowKeeper: true);
        except.Should().Be(new CopyExceptionsDef(KeepAbility: true));
        CopyExceptionPhrase.Write(except!, Own).Should().Be(words);
        except!.AddAbilities.Should().BeEmpty();
    }

    [Fact]
    public void WhatHasNoWords_IsNotWritten()
    {
        CopyExceptionPhrase.Write(new CopyExceptionsDef(RemoveSupertypes: Seq.Of(CardSupertype.Basic)), Own).Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(AddSupertypes: Seq.Of(CardSupertype.Snow)), Own).Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(Name: "Someone Else"), Own).Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(AddKeywords: Seq.Of("Haste", "Flying")), Own).Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(AddTypes: Seq.Of(CardType.Artifact, CardType.Creature)), Own)
            .Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(AddSubtypes: Seq.Of(CardSubtype.Dragon)), Own).Should().BeNull();
        CopyExceptionPhrase.Write(new CopyExceptionsDef(PowerToughness: (4, 4)), Own).Should().BeNull();
    }

    // Words the reader would not take back are never written.
    [Theory]
    [InlineData(4, CardType.Creature, CardSubtype.TimeLord)]
    [InlineData(4, CardType.Creature, CardSubtype.AssemblyWorker)]
    [InlineData(4, CardType.Creature, CardSubtype.Ctan)]
    [InlineData(4, CardType.Planeswalker, CardSubtype.Dragon)]
    [InlineData(-1, CardType.Creature, CardSubtype.Dragon)]
    [InlineData(100, CardType.Creature, CardSubtype.Dragon)]
    public void WhatTheReaderWouldNotTakeBack_IsNotWritten(int power, CardType type, CardSubtype subtype) =>
        CopyExceptionPhrase.Write(new CopyExceptionsDef(PowerToughness: (power, 4), AddTypes: Seq.Of(type),
            AddSubtypes: Seq.Of(subtype)), Own).Should().BeNull();

    [Fact]
    public void ARecordWithEveryKind_HasOneSource_AndEqualRecordsHaveTheSameOne()
    {
        static CopyExceptionsDef Make() => new(Name: Own, PowerToughness: (4, 4), AddTypes: Seq.Of(CardType.Creature),
            AddSubtypes: Seq.Of(CardSubtype.Dragon), AddSupertypes: Seq.Of(CardSupertype.Legendary),
            RemoveSupertypes: Seq.Of(CardSupertype.Basic), AddKeywords: Seq.Of("Flying", "Haste"));
        var writer = new DefinitionSourceWriter(Own);

        var source = new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1), Make()).SourceIn(writer);

        Make().Should().Be(Make());
        Make().GetHashCode().Should().Be(Make().GetHashCode());
        source.Should().Be(new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1), Make()).SourceIn(new DefinitionSourceWriter(Own)))
            .And.Be("new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1), new CopyExceptionsDef(Name: CardName, "
                + "PowerToughness: (4, 4), AddTypes: Seq.Of(CardType.Creature), AddSubtypes: Seq.Of(CardSubtype.Dragon), "
                + "AddSupertypes: Seq.Of(CardSupertype.Legendary), RemoveSupertypes: Seq.Of(CardSupertype.Basic), "
                + "AddKeywords: Seq.Of(\"Flying\", \"Haste\")))");
        writer.Namespaces.Should().Contain("Majik.Core.Cards.Types");
    }

    // Guard: Esika's Chariot's definition text is what it was.
    [Fact]
    public void ATokenCopyWithNoExceptions_IsWrittenWithoutThem() =>
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1))
            .SourceIn(new DefinitionSourceWriter("Esika's Chariot"))
            .Should().Be("new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1))");
}
