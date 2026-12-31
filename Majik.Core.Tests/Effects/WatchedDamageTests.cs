using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Effects;

public sealed class WatchedDamageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRecipientSeesTheTotalAndTheSourceWatcherSeesEachDealer(bool preventFirst)
    {
        using var game = new TestGame();
        var bob = game.Bob;
        var alice = game.Alice;
        var victim = Install("Recipient", "Creature", "Whenever a source deals damage to this creature");
        var aura = Install("Attached Watcher", "Enchantment", "When enchanted creature is dealt damage");
        var repercussion = Install("Recipient Watcher", "Enchantment", "Whenever a creature is dealt damage");
        aura.AttachTo(victim);
        var first = game.Place(alice, new Creature("First dealer", "", 2, 2));
        var second = game.Place(alice, new Creature("Second dealer", "", 3, 3));
        if (preventFirst)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => ReferenceEquals(hit.Source, first), (_, _) => null));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(victim, 2, first);
            DamageFunnel.Deal(victim, 3, second);
        }

        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(preventFirst ? 3 : 5, victim.MarkedDamage);
        Assert.Equal(preventFirst ? 3 : 5, Assert.Single(firings, item => item.Source == aura).TriggeringAmount);
        Assert.Equal(preventFirst ? 3 : 5, Assert.Single(firings, item => item.Source == repercussion).TriggeringAmount);
        Assert.Equal(preventFirst ? new int?[] { 3 } : [2, 3],
            firings.Where(item => item.Source == victim).Select(item => item.TriggeringAmount));

        Permanent Install(string name, string type, string head)
        {
            var card = new CardEntity { Name = name, TypeLine = type };
            var grammar = Grammar.Engine.Start(card);
            var definition = type == "Creature" ? CardDefinition.Creature(name, "", 1, 8)
                : CardDefinition.Enchantment(name, "");
            if (grammar.Read<TriggerDef>(NodeKind.Trigger, new Phrase(head, card)) is { } trigger)
                definition.WithAbility(new TriggeredAbilityDef(trigger, new EffectDef.GainLife(new QuantityDef.Fixed(1))));
            return game.Place(type == "Creature" ? bob : alice, (Permanent)DefinitionBuild.Build(definition.Build(), alice));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AllocationBaselineWithoutWatchers(int objects)
    {
        using var game = new TestGame();
        var dealer = game.Place(game.Alice, new Creature("Dealer", "", 1, 1));
        var recipients = Enumerable.Range(0, objects).Select(i =>
            game.Place(game.Bob, new Creature($"Recipient {i}", "", 1, 100))).ToArray();
        var before = recipients.Sum(recipient => recipient.MarkedDamage);
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            using var together = DamageFunnel.Simultaneously();
            foreach (var recipient in recipients)
                DamageFunnel.Deal(recipient, 1, dealer);
        });
        var after = recipients.Length == 0 ? 0 : recipients[0].MarkedDamage;
        Assert.Equal(before + after, recipients.Length == 0 ? 0 : recipients.Min(recipient => recipient.MarkedDamage));
        Assert.Equal(after * recipients.Length, recipients.Sum(recipient => recipient.MarkedDamage));
        output.WriteLine($"Objects: {objects}. Damage per object and pass: 1. Allocated bytes: {samples.RequireClean()}.");
    }
}
