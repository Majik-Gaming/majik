using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Primitives;
using Majik.Core.Spells;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KickedConditionGame : TriggerConditionGame
{
    internal override string Id => "kicked";
    internal override IReadOnlyList<string> Texts => [TriggeredIfWitness.Kicked];
    internal override bool HasDedicatedGame => true;
    internal override bool CanBecomeFalse => false;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The kick is paid on the cast that causes the entry.");

    // Resolve one spell through the game's resolver, leaving its triggered abilities waiting (CR 603.3).
    internal static async Task<Permanent> Enter(TestGame game, Player caster, Card card, Player? copyController = null,
        ConditionDef.SourceWasKicked? condition = null)
    {
        if (card.PrintedKickers.Length == 2)
        {
            game.SetTurn(caster);
            var kicks = condition switch
            {
                { ExactCount: 2 } => new KickerChoices(1, 1),
                { KickerIndex: 1 } => new KickerChoices(0, 1),
                _ => new KickerChoices(1),
            };
            await LinkedKickerInAGameTests.PayPrintedKickers(game, card, kicks, caster);
        }
        else await Cast(game, caster, card, kicked: true);
        using (game.Game.EnterScope())
        {
            if (copyController is not null)
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, copyController);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
            if (copyController is not null)
            {
                // The proof examines the copy's entry alone.
                var copy = Assert.Single(copyController.Zones.Battlefield.GetCards().OfType<Permanent>(),
                    candidate => candidate.IsToken && candidate.Name == card.Name);
                Fx.Counter(game.Services.Stack, Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top));
                return copy;
            }
        }

        return Assert.IsAssignableFrom<Permanent>(card);
    }

    internal static async Task Cast(TestGame game, Player caster, Card card, bool kicked)
    {
        game.SetTurn(caster);
        if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura))
        {
            var host = game.Players.Where(player => player != caster)
                .SelectMany(player => player.Zones.Battlefield.GetCards())
                .FirstOrDefault(CurrentCharacteristics.IsCreature);
            if (host is not null) game.Script(caster).QueueTargets([host]);
        }
        game.AddMana(caster, card.ManaCost);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        if (kicked) game.AddMana(caster, kicker.KickerCost.ToBraceString());
        Assert.True(await game.ActAsync(caster,
            new PriorityAction.CastSpell(card, [], AdditionalCosts: kicked ? [kicker] : [])));
    }
}
