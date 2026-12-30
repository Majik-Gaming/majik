using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The card name in a quoted ability is its granter (CR 201.5a), over the whole pool.</summary>
[Trait("Category", "Guard")]
public sealed class StaticGrantGranterGuardTests
{
    // Over the whole pool: no text holds the mark, and every reading marks a name exactly when its frame uses the granter.
    [Fact]
    public void ThePoolHoldsNoGranterMarkAndEveryReadingMatchesIt()
    {
        var family = new StaticGrantFamily();
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var read = 0;
        foreach (var card in pool)
        {
            var text = card.OracleText ?? "";
            text.Should().NotContain(QuotedAbility.GranterMark, card.Name);
            if (!text.Contains('"')) continue;
            foreach (var line in text.Split('\n'))
            {
                if (family.Read(card, line) is not { } reading) continue;
                read++;
                var frame = family.DefineOn(card, reading)?.OfType<AbilityDef.Static>().Single().Effect.Parts
                    .OfType<LayerPart.Abilities>().Select(p => p.Change).OfType<AbilityChange.AddAbilities>()
                    .SelectMany(a => a.Added).OfType<FrameDef>().Single();
                var namesGranter = frame switch
                {
                    TriggeredAbilityDef trigger => trigger.NamesGranter,
                    ActivatedAbilityDef activation => Affected.Granter.IsNamedBy(activation),
                    _ => throw new InvalidOperationException($"Unexpected quoted ability on {card.Name}: {frame}"),
                };
                SelfReference.MarkNames(line, card, QuotedAbility.GranterMark)[line.IndexOf('"')..]
                    .Contains(QuotedAbility.GranterMark, StringComparison.Ordinal).Should().Be(namesGranter, card.Name);
            }
        }
        read.Should().BeGreaterThan(0);
    }
}
