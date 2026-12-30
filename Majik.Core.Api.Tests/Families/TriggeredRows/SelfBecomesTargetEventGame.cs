using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfBecomesTargetEventGame : TriggerEventGame
{
    internal const string Friendly = "Whenever this creature becomes the target of a spell or ability you control for the first time each turn";
    internal const string Either = "Whenever this creature becomes the target of a spell or ability for the first time each turn";
    internal const string OpposingSpell = "Whenever this creature becomes the target of a spell an opponent controls";
    internal const string Unrestricted = "When this creature becomes the target of a spell or ability";
    internal const string AnySpell = "When this creature becomes the target of a spell";
    internal const string Enchanted = "When enchanted creature becomes the target of a spell or ability";
    internal const string EnchantedSpell = "When enchanted creature becomes the target of a spell";

    internal override string Id => "self-becomes-target";
    internal override IReadOnlyList<string> Heads => [Friendly, Either, OpposingSpell, Unrestricted, AnySpell];
    internal override IReadOnlyList<string> HostedHeads => [Enchanted, EnchantedSpell];
    internal override bool ItNamesSource => true;
    internal override bool ItNamesSourceFor(string head) => head is not (Enchanted or EnchantedSpell);

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head is Enchanted or EnchantedSpell && words.StartsWith("tap enchanted ", StringComparison.Ordinal)
            ? "CR 303.4f: tapping the Aura's host is proved as the Aura enters." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var actor = head == Friendly ? you : game.Players.Last(seat => seat != you);
        var target = source;
        if (head is Enchanted or EnchantedSpell)
        {
            target = source.AttachedTo ?? Creature(game, actor);
            if (source.AttachedTo is null) source.AttachTo(target);
        }
        var spell = Hold(game, actor, targetSpec: TargetSpec.Permanent());
        game.Script(actor).QueueNextTargets([target]);
        Assert.True(await game.ActAsync(actor, new PriorityAction.CastSpell(spell, [])));
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    internal static Card Hold(TestGame game, Player owner, bool uncounterable = false, bool twice = false,
        TargetSpec? targetSpec = null)
    {
        var target = targetSpec ?? TargetSpec.AnyTarget();
        var targets = twice ? Seq.Of(target, target) : Seq.Of(target);
        var definition = CardDefinition.Instant("Fixture Targeting Spell", "{0}").WithSpell(
            new SpellDef(targets, new EffectDef.GainLife(QuantityDef.Of(0))));
        if (uncounterable) definition.WithKeyword(KeywordMarkers.Uncounterable);
        return game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner), ZoneType.Hand);
    }
}
