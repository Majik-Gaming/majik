using System.Reflection;
using System.Text;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class DefinitionTextTests
{
    private const string Header = """{"version":1,"classKey":"TestCard","name":"Test Card","definition":""";
    private const string Body = """
        {"layout":"Normal","faces":[{"printed":{"manaCost":"","types":[],"subtypes":[],"supertypes":[]},"abilities":[]}]}
        """;

    [Theory]
    [InlineData("Cathar Commando", 10_000, 4_128)]
    [InlineData("Expansion // Explosion", 15_000, 7_656)]
    public void WarmReadsHaveAnAllocationBudget(string name, int budget, int baseline)
    {
        var bytes = DefinitionText.Write("Fixture", NamedCardFactory.RequireDefinition(name));
        const int maxAttempts = 128;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            // The reader holds its constructor and setter calls weakly. A collection can clear
            // calls already warmed during a read, so include both warm-up reads in the check.
            var collections = GC.CollectionCount(0);
            _ = DefinitionText.Read(bytes, "Fixture", name);
            // Reflection invokers can allocate their invocation stubs on the second call.
            var first = DefinitionText.Read(bytes, "Fixture", name);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var second = DefinitionText.Read(bytes, "Fixture", name);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (GC.CollectionCount(0) != collections)
                continue;

            Assert.InRange(allocated, 1, budget);
            // The absolute budget alone leaves enough headroom to miss a 30% warm-read regression.
            Assert.True(allocated <= baseline * 5 / 4,
                $"{name} allocated {allocated} bytes against a warm baseline of {baseline} bytes plus 25%.");
            Assert.Equal(first, second);
            Assert.NotSame(first, second);
            Assert.NotSame(first.Faces[0], second.Faces[0]);
            return;
        }

        Assert.Fail($"Could not measure a warm read of {name}: a garbage collection occurred in all {maxAttempts} attempts.");
    }

    [Theory]
    [InlineData("""{"layout":"Normal","faces":[{"printed":{"types":[],"manaCost":"","power":2147483648}}]}""", "faces[0].printed.power")]
    [InlineData("""{"layout":"Normal","faces":[null]}""", "faces[0]")]
    [InlineData("""{"layout":"Normal","faces":[],"extra":1}""", "extra")]
    [InlineData("""{"layout":"Normal","layout":"Normal","faces":[]}""", "layout")]
    [InlineData("""{"layout":"Normal","faces":false}""", "faces")]
    [InlineData("""{"layout":"Normal"}""", "faces")]
    [InlineData("""{"layout":"not-a-layout","faces":[]}""", "layout")]
    [InlineData("""{"layout":1,"faces":[]}""", "layout")]
    [InlineData("""{"layout":null,"faces":[]}""", "layout")]
    [InlineData("""{"layout":"Normal","faces":[{"abilities":["Typo"]}]}""", "faces[0].abilities[0]")]
    [InlineData("""{"layout":"Normal","faces":[{"abilities":["EffectDef.Draw"]}]}""", "faces[0].abilities[0]")]
    public void ReportsTheMemberOfBadInput(string body, string path) => Refuses(Header + body + "}", path);

    [Fact]
    public void RefusesBadFraming()
    {
        Refuses(Header, "definition");
        Refuses(Header + """{"layout":"Normal","faces":[""", "faces[0]");
        Refuses(Header + Body, "definition");
        Refuses(Header + Body + "}true", "definition");
        Refuses(Header.Replace(":1,", ":2,", StringComparison.Ordinal) + Body + "}", "version");
        Refuses(Header.Replace("TestCard", "OtherCard", StringComparison.Ordinal) + Body + "}", "classKey");
        Refuses(Header.Replace("Test Card", "Other Card", StringComparison.Ordinal) + Body + "}", "name");
        Refuses(Header + """{"layout":"Normal",/* comment */"faces":[]}""" + "}", "definition");
        Refuses(Header + """{"layout":"Normal","faces":[],}""" + "}", "definition");
    }

    [Fact]
    public void RefusesBrokenUtf8()
    {
        var input = Header + Body + "}";
        var bytes = Encoding.UTF8.GetBytes(input);
        bytes[input.IndexOf("Test Card", StringComparison.Ordinal)] = 0xFF;
        var error = Assert.Throws<FormatException>(() => DefinitionText.Read(bytes, "TestCard", "Test Card"));
        Assert.Contains("name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesExcessiveDepth()
    {
        const string prefix = """{"layout":"Normal","faces":[{"spell":{"effect":{"$type":"Destroy","who":{"$type":"Each","filter":{"$type":"ZoneSelector","zone":"Battlefield","filter":""";
        const string nested = """{"$type":"Not","a":""";
        var input = Encoding.UTF8.GetBytes(Header + prefix + string.Concat(Enumerable.Repeat(nested, 70))
            + """ "AnyObject" """ + new string('}', 74) + "]} }");
        var error = Assert.Throws<FormatException>(() => DefinitionText.Read(input, "TestCard", "Test Card"));
        Assert.Contains("depth", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("faces[0].spell.effect.who.filter", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsExplicitDefaultsAndNormalizesConditionFirst()
    {
        var body = Body.Replace("\"abilities\":[]", "\"abilities\":[],\"spell\":null", StringComparison.Ordinal);
        var input = Encoding.UTF8.GetBytes(Header + body + "}");
        var value = DefinitionText.Read(input, "TestCard", "Test Card");
        var rewritten = Encoding.UTF8.GetString(DefinitionText.Write("TestCard", value));
        Assert.DoesNotContain("spell", rewritten, StringComparison.Ordinal);
        var timing = DefinitionText.ReadValue("""{"window":"AnyTime","limit":"None","conditionFirst":true}"""u8, typeof(TimingDef));
        Assert.Same(TimingDef.AnyTime, timing);
        Assert.DoesNotContain("conditionFirst", Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(TimingDef), timing)),
            StringComparison.Ordinal);
    }

    private sealed record Planted(int Number, string Caption) : IDefinitionData;

    [Fact]
    public void ReadsAnOrdinaryNewRecordAndKeepsPrintableUnicode()
    {
        var schema = new DefinitionSchema([typeof(Planted)]);
        var original = new Planted(7, "Élan — 🦊");
        var bytes = DefinitionText.WriteValue(typeof(IDefinitionData), original, schema);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(original.Caption, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.Equal(original, DefinitionText.ReadValue(bytes, typeof(IDefinitionData), schema));
    }

    [Fact]
    public void StandaloneValuesRefuseEngineRecordsOutsideTheRoster()
    {
        var error = Assert.Throws<FormatException>(() => DefinitionText.ReadValue(
            """{"color1":"White","color2":"Blue"}"""u8, typeof(HybridPip)));
        Assert.Contains("expected '$type' for HybridPip", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThirtyTwoColdReadersGetIndependentCards()
    {
        var cards = new[] { "Cathar Commando", "Expansion // Explosion" }.Select(NamedCardFactory.RequireDefinition).ToArray();
        var bytes = cards.Select(card => DefinitionText.Write("Fixture", card)).ToArray();
        var schema = new DefinitionSchema();
        using var ready = new Barrier(32);
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(index => Task.Factory.StartNew(() =>
        {
            var card = index % cards.Length;
            ready.SignalAndWait();
            return DefinitionText.Read(bytes[card], "Fixture", cards[card].Name, schema);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        for (var i = 0; i < results.Length; i++)
        {
            Assert.Equal(cards[i % cards.Length], results[i]);
            if (i >= cards.Length)
                Assert.NotSame(results[i - cards.Length], results[i]);
        }
    }

    [Fact]
    public void AReadersShapeHoldsNoReflectionObjectAndReadsOnAfterACollection()
    {
        // Such an object keeps all members of its type: 5 MB for the records of every card (item 359007826).
        const string name = "Cathar Commando";
        var card = NamedCardFactory.RequireDefinition(name);
        var bytes = DefinitionText.Write("Fixture", card);
        var schema = new DefinitionSchema();
        Assert.Equal(card, DefinitionText.Read(bytes, "Fixture", name, schema));
        var shape = schema.Get(typeof(PrintedFace));
        Assert.All(shape.Members, member => Assert.Null(member.Property));
        foreach (var field in typeof(DefinitionShape).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            var type = field.FieldType.GetElementType() ?? field.FieldType;
            Assert.False(typeof(MemberInfo).IsAssignableFrom(type) && type != typeof(Type) || type == typeof(ParameterInfo)
                || type == typeof(MethodInvoker) || type == typeof(ConstructorInvoker), $"{field.Name} keeps the members of a record's type.");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Equal(card, DefinitionText.Read(bytes, "Fixture", name, schema));
    }

    [Fact]
    public void EscapedNamesResolveLikePlainUtf8()
    {
        var schema = new DefinitionSchema();
        Assert.Equal(new EffectDef.Draw(QuantityDef.Of(1)), DefinitionText.ReadValue(
            """{"$t\u0079pe":"Dr\u0061w","c\u006funt":1}"""u8, typeof(EffectDef), schema));
        Assert.Equal(CardSubtype.Human, DefinitionText.ReadValue("\"H\\u0075man\""u8, typeof(CardSubtype), schema));
    }

    [Fact]
    public void PreservesTheOperandsAndAssociationOfLogicalFilters()
    {
        var a = ObjectFilter.Is(CardType.Artifact);
        var b = ObjectFilter.Is(CardType.Creature);
        var c = ObjectFilter.Is(CardType.Enchantment);
        Distinct<ObjectFilter>((a & b) & c, a & (b & c), copy =>
        {
            var both = Assert.IsType<ObjectFilter.And>(copy);
            Assert.IsType<ObjectFilter.And>(both.A);
            Assert.Equal(c, both.B);
        });
        Distinct<ObjectFilter>((a | b) | c, a | (b | c), copy =>
        {
            var either = Assert.IsType<ObjectFilter.Or>(copy);
            Assert.IsType<ObjectFilter.Or>(either.A);
            Assert.Equal(c, either.B);
        });
        foreach (var tag in new[] { "And", "Or" })
        {
            var invalid = Encoding.UTF8.GetBytes($$"""{"$type":"{{tag}}","operands":[]}""");
            Assert.Contains("operands", Assert.Throws<FormatException>(() =>
                DefinitionText.ReadValue(invalid, typeof(ObjectFilter))).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PreservesTheStoredTargetFilterAndRules()
    {
        var described = TargetSpec.Target("another target creature");
        var typed = described with { Filter = Selector.Permanents(ObjectFilter.Is(CardType.Creature)) };
        Distinct(described, typed, copy => Assert.Equal(described.Filter, copy.Filter));
        Distinct(described, described with { Rules = TargetRules.None }, copy => Assert.Equal(described.Rules, copy.Rules));
        var unlabelled = new TargetSpec(typed.Filter, 1, 1, TargetRules.None);
        Distinct(unlabelled, unlabelled with { Filter = Selector.Permanents(ObjectFilter.Is(CardType.Artifact)) },
            copy => Assert.Equal(unlabelled.Filter, copy.Filter));
    }

    [Fact]
    public void PreservesEachInstructionWithItsJoinAndSubject()
    {
        var original = (EffectDef.Instructions)Majik.Core.Tests.Definitions.Cases.DefinitionCases.All[typeof(EffectDef.Instructions)].Example();
        var changed = original with { Subjects = Seq.Of(EffectDef.StepSubject.Named, EffectDef.StepSubject.Shared) };
        Distinct<EffectDef>(changed, original, value =>
        {
            var copy = Assert.IsType<EffectDef.Instructions>(value);
            Assert.Equal(changed.Steps, copy.Steps);
            Assert.Equal(changed.Joins, copy.Joins);
            Assert.Equal(changed.Subjects, copy.Subjects);
        });
    }

    [Theory]
    [InlineData(typeof(ManaCost), "2WU", "brace mana cost")]
    [InlineData(typeof(PredefinedToken), "Unknown", "predefined token name")]
    [InlineData(typeof(PlayerRef), "Someone", "symbolic defending player")]
    public void RefusesBadScalarNames(Type slot, string value, string expected)
    {
        var text = Encoding.UTF8.GetBytes($"\"{value}\"");
        var error = Assert.Throws<FormatException>(() => DefinitionText.ReadValue(text, slot));
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KeepsTheFixedCreatureTypePromptAndOtherPrompts()
    {
        const string prompt = "Choose a creature type.";
        var fixedChoice = new AsEntersChoiceDef();
        var custom = new AsEntersChoiceDef(ChoiceSlot.Creature, ObjectFilter.Any, prompt);
        Distinct<FrameDef>(fixedChoice, custom, copy => Assert.Equal(prompt, Assert.IsType<AsEntersChoiceDef>(copy).Prompt));
        Distinct<FrameDef>(custom, new AsEntersChoiceDef(ChoiceSlot.Creature, ObjectFilter.Any, "Choose a creature."),
            copy => Assert.Equal(prompt, Assert.IsType<AsEntersChoiceDef>(copy).Prompt));
    }

    // A reviewer has to see which way a bound goes.
    [Fact]
    public void AManaValueBoundSaysItsDirection()
    {
        Written(ObjectFilter.PermanentManaValueAtLeast(4), """{"$type": "PermanentManaValue", "value": 4, "atLeast": true}""");
        Written(ObjectFilter.PermanentManaValueAtMost(4), """{"$type": "PermanentManaValue", "value": 4, "atLeast": false}""");
        Written(ObjectFilter.CardManaValueAtMost(3), """{"$type": "CardManaValue", "atMost": 3}""");

        static void Written(ObjectFilter filter, string text) =>
            Assert.Equal(text + "\n", Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(ObjectFilter), filter)));
    }

    [Fact]
    public void EveryCreatureTypeIsWrittenAsAFlag()
    {
        var all = TypeChange.Remove(subtypes: Majik.Core.Effects.CreatureTypes.AllSubtypes);
        Assert.Equal("""{"$type": "RemoveTypes", "types": [], "supertypes": [], "allCreatureTypes": true}""" + "\n",
            Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(TypeChange), all)));
        foreach (var other in new[]
        {
            TypeChange.Remove(subtypes: Majik.Core.Effects.CreatureTypes.AllSubtypes.Skip(1)),
            TypeChange.Remove(subtypes: Majik.Core.Effects.CreatureTypes.AllSubtypes.Reverse()),
            TypeChange.Remove(types: [CardType.Artifact]),
        })
        {
            Distinct(all, other, copy => Assert.Equal(all, copy));
            Distinct(other, all, copy => Assert.Equal(other, copy));
        }
        foreach (var members in new[] { "", ""","subtypes":["Elf"],"allCreatureTypes":true""" })
            Assert.Contains("subtypes", Assert.Throws<FormatException>(() => DefinitionText.ReadValue(
                Encoding.UTF8.GetBytes("""{"$type":"RemoveTypes","types":[],"supertypes":[]""" + members + "}"), typeof(TypeChange))).Message,
                StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(EffectDef), """{"$type":"Drow","count":1}""", "did you mean 'Draw'?")]
    [InlineData(typeof(EffectDef), """{"$type":"destroy"}""", "did you mean 'Destroy'?")]
    [InlineData(typeof(EffectDef), "\"SacrificeSelf\"", "'SacrificeSelf' is CostDef.SacrificeSelf")]
    [InlineData(typeof(CardSubtype), "\"Humen\"", "did you mean 'Human'?")]
    [InlineData(typeof(QuantityDef), "1.5", "a whole number")]
    [InlineData(typeof(CostDef), """{"$type":"Mana","cost":"{2/}{U}"}""", "{2/} lacks a half")]
    public void AMessageSaysHowToMendTheSlip(Type slot, string text, string help)
    {
        var error = Assert.Throws<FormatException>(() => DefinitionText.ReadValue(Encoding.UTF8.GetBytes(text), slot));
        Assert.Contains(help, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FlatMembersShareALineAndRecordsDoNot()
    {
        EffectDef pump = new EffectDef.ModifyPt(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
            QuantityDef.Of(1), QuantityDef.Of(2), DurationDef.UntilEndOfTurn);
        Assert.Equal("""
            {"$type": "ModifyPt",
              "who": {"$type": "Each", "filter": {"$type": "ZoneSelector", "filter": {"$type": "And", "operands": [
                {"$type": "HasCardType", "type": "Creature"},
                "ControlledByYou"
              ]}}},
              "power": 1, "toughness": 2, "duration": "UntilEndOfTurnDuration"
            }

            """.ReplaceLineEndings("\n"), Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(EffectDef), pump)));
    }

    [Fact]
    public void AChosenXUsesNoFixedCount()
    {
        var chosen = CostDef.TapPermanents.ChosenX("creatures");
        var text = Encoding.UTF8.GetString(DefinitionText.WriteValue(typeof(CostDef), chosen));
        Assert.DoesNotContain("count", text, StringComparison.Ordinal);
        Assert.Equal(chosen, DefinitionText.ReadValue(Encoding.UTF8.GetBytes(text), typeof(CostDef)));
        var error = Assert.Throws<FormatException>(() =>
            DefinitionText.ReadValue("""{"noun":"creatures"}"""u8, typeof(CostDef.TapPermanents)));
        Assert.Contains("count", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedWrappersBreakBeforeTheColumnLimit()
    {
        QuantityDef quantity = QuantityDef.Of(2);
        for (var i = 0; i < 14; i++)
            quantity = new QuantityDef.Negated(quantity);
        var bytes = DefinitionText.WriteValue(typeof(QuantityDef), quantity);
        Assert.All(Encoding.UTF8.GetString(bytes).Split('\n'), line => Assert.InRange(line.Length, 0, 110));
        Assert.Equal(quantity, DefinitionText.ReadValue(bytes, typeof(QuantityDef)));
    }

    [Fact]
    public void DiagnosticsCountUtf8Bytes()
    {
        var text = Header.Replace("Test Card", "Café", StringComparison.Ordinal) + """{"layout":"Normal","faces":[null]}}""";
        var offset = Encoding.UTF8.GetByteCount(text.AsSpan(0, text.IndexOf("null", StringComparison.Ordinal)));
        var error = Assert.Throws<FormatException>(() => DefinitionText.Read(Encoding.UTF8.GetBytes(text), "TestCard", "Café"));
        Assert.Contains($"faces[0], byte {offset}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FlagsUseNamesAndRejectUnknownBits()
    {
        var slot = typeof(TriggerCountObjects);
        var flags = TriggerCountObjects.Artifact | TriggerCountObjects.Creature;
        Assert.Equal("""["Artifact", "Creature"]""" + "\n", Encoding.UTF8.GetString(DefinitionText.WriteValue(slot, flags)));
        Assert.Equal(flags, DefinitionText.ReadValue("""["Artifact", "Creature"]"""u8, slot));
        Assert.Equal((TriggerCountObjects)0, DefinitionText.ReadValue("[]"u8, slot));
        Assert.Throws<FormatException>(() => DefinitionText.ReadValue("""["Artifact", "Unknown"]"""u8, slot));
        Assert.Throws<InvalidOperationException>(() => DefinitionText.WriteValue(slot, (TriggerCountObjects)256));
    }

    private static void Distinct<T>(T original, T different, Action<T> check)
    {
        var text = DefinitionText.WriteValue(typeof(T), original);
        Assert.False(text.AsSpan().SequenceEqual(DefinitionText.WriteValue(typeof(T), different)));
        var copy = Assert.IsAssignableFrom<T>(DefinitionText.ReadValue(text, typeof(T)));
        Assert.Equal(original, copy);
        check(copy);
    }

    private static void Refuses(string text, string path)
    {
        var error = Assert.Throws<FormatException>(() =>
            DefinitionText.Read(Encoding.UTF8.GetBytes(text), "TestCard", "Test Card"));
        Assert.Contains("Test Card", error.Message, StringComparison.Ordinal);
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Matches(@"byte [0-9]+", error.Message);
    }
}
