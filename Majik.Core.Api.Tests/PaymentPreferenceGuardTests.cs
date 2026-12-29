using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class PaymentPreferenceGuardTests
{
    [Fact]
    public void EveryDefinedReaderOfPaymentCompositionReachesThePlanner()
    {
        var missing = new List<string>();
        var properties = new Dictionary<Type, PropertyInfo[]>();
        foreach (var name in NamedCardFactory.ContextEntryPointNames)
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is not { } definition) continue;
            foreach (var face in definition.Faces)
            {
                foreach (var count in Reads(face, properties))
                {
                    if (count.PaymentWish is { } expected
                        && PaymentPreference.OfFace(face) is { } found
                        && expected.Measure == found.Measure && expected.Color == found.Color) continue;
                    missing.Add($"{face.Printed.Name}: {count.GetType().Name}");
                }
            }
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    /// <summary>By the printed text, so a card that a hand-written factory builds is asked too. An amount of mana is what
    /// it is, and none is none: no payment changes those lines.</summary>
    [Fact]
    public void EveryPlayableCardThatPrintsWhatWasSpentOnItHasAWish()
    {
        using var game = new TestGame();
        var context = PaymentContext.For(game.Alice);
        var (missing, readers) = (new List<string>(), 0);
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            var name = row.Name;
            if (row.OracleText?.Split('\n').Any(ReadsHowItWasPaid) != true || !row.IsImplemented) continue;
            readers++;
            if (ReadsOtherSpells.Contains(name)) continue;
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            if (PaymentPreference.For(TotalCost.ForCast(card, game.Alice, game.Players), context) is null) missing.Add(name);
        }
        Assert.True(readers >= 18, $"only {readers} playable cards read their payment: the pattern no longer finds them");
        Assert.True(missing.Count == 0, "no payment wish (PaymentPreference.For): " + string.Join(", ", missing));
    }

    // Permanents that read the payment of every spell you cast. Their games: CastManaPreferenceInAGameTests,
    // AlchemistsTalentInAGameTests.
    private static readonly string[] ReadsOtherSpells = ["Alchemist's Talent", "Rain of Riches"];

    private static bool ReadsHowItWasPaid(string line) =>
        Regex.IsMatch(line, @"(?<!\bbe )\bspent to cast\b(?! an? )", RegexOptions.IgnoreCase)
        && !Regex.IsMatch(line, @"\bno mana was spent\b|\bamount of mana spent\b|\bat least \w+ mana was spent\b", RegexOptions.IgnoreCase);

    private static IEnumerable<QuantityDef.CastManaSpent> Reads(object? node, Dictionary<Type, PropertyInfo[]> properties)
    {
        if (node is null or string) yield break;
        if (node is QuantityDef.CastManaSpent read and not QuantityDef.CastManaSpent.Total)
        {
            yield return read;
            yield break;
        }

        if (node is IEnumerable items)
        {
            foreach (var child in items)
                foreach (var count in Reads(child, properties))
                    yield return count;
        }
        else if (DefinitionSchema.Shared.IsRecord(node.GetType()))
        {
            var type = node.GetType();
            if (!properties.TryGetValue(type, out var members))
            {
                members = [.. DefinitionShape.StoredMembers(type).Select(member => member.Property).OfType<PropertyInfo>()];
                properties.Add(type, members);
            }

            foreach (var member in members)
                foreach (var count in Reads(member.GetValue(node), properties))
                    yield return count;
        }
    }
}
