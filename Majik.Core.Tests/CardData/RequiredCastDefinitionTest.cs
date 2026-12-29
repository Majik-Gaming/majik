using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

internal static class RequiredCastDefinitionTest
{
    internal static SpellDefinition Build(string name, Player? caster = null)
    {
        caster ??= new Player("Caster", 20);
        return Build(NamedCardFactory.Create(name, caster), caster);
    }

    internal static SpellDefinition Build(ICard card, Player caster) =>
        SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared)!(card, caster, null)!;

    internal static void Resolve(string name, Player caster, params object[] targets)
    {
        var chosen = new ChosenSpellParams(null, null, targets.Length == 0 ? [] : [targets], PaymentPlan.Empty);
        var context = ResolutionContext.Legacy with { Controller = caster };
        foreach (var effect in Build(name, caster).EffectFactory(chosen))
            effect.ExecuteAsync(context).Sync();
    }
}
