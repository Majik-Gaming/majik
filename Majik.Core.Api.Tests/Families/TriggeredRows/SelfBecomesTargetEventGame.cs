using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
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

    // The watched heads as cards print them. Only printed lines are played on them: they stay out of the product.
    private const string AnyCreature = "Whenever a creature becomes the target of a spell or ability";
    private const string Another = "Whenever another permanent you control becomes the target of a spell or ability an opponent controls";
    private const string Cleric = "Whenever a Cleric creature you control becomes the target of a spell or ability";
    private const string CreatureOrWalker =
        "Whenever a creature or planeswalker you control becomes the target of a spell or ability an opponent controls";
    private const string YouAndYours =
        "Whenever you and/or at least one permanent you control becomes the target of a spell or ability an opponent controls";
    private const string YourAbility = "Whenever a player or permanent becomes the target of an ability you control";
    private const string YourCreature = "Whenever a creature you control becomes the target of a spell or ability an opponent controls";
    private const string Wolf = "Whenever a Wolf or Werewolf you control becomes the target of an instant or sorcery spell";
    private const string Countered =
        "Whenever a creature you control with a +1/+1 counter on it becomes the target of a spell an opponent controls";
    private const string CounteredByAnything =
        "Whenever a creature you control with a +1/+1 counter on it becomes the target of a spell or ability an opponent controls";
    private const string YourPermanent =
        "Whenever a permanent you control becomes the target of a spell or ability an opponent controls";
    private const string YourCreatureBySpell = "Whenever a creature you control becomes the target of a spell";
    private const string YourCreatureByInstant = "Whenever a creature you control becomes the target of an instant or sorcery spell";

    private static readonly string[] Watched =
    [
        AnyCreature, Another, Cleric, CreatureOrWalker, YouAndYours, YourAbility, YourCreature, Wolf, Countered,
        CounteredByAnything, YourPermanent, YourCreatureBySpell, YourCreatureByInstant,
    ];

    /// <summary>The permanent the watched heads' spell or ability is aimed at, which is never the source.</summary>
    internal const string Witness = "Fixture Named";

    /// <summary>Whether "that creature" after this head is one permanent other than the source.</summary>
    internal static bool NamesCreature(string head) =>
        head is Enchanted or EnchantedSpell || head != YourAbility && Watched.Contains(head, StringComparer.Ordinal);

    /// <summary>The permanent the waiting firing names (CR 603.2).</summary>
    internal static Permanent Named(TestGame game, Permanent source) => Assert.IsAssignableFrom<Permanent>(
        Assert.Single(game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source).Distinct()).TriggeringObject?.Card);

    internal override bool PlaysPrintedHead(string head) =>
        base.PlaysPrintedHead(head) || Watched.Contains(head, StringComparer.Ordinal);

    internal override bool NamesPlayer(string head) => head == YouAndYours;

    internal override string Id => "self-becomes-target";
    internal override IReadOnlyList<string> Heads => [Friendly, Either, OpposingSpell, Unrestricted, AnySpell];
    internal override IReadOnlyList<string> HostedHeads => [Enchanted, EnchantedSpell];
    internal override bool ItNamesSource => true;
    internal override bool ItNamesSourceFor(string head) => !NamesCreature(head);

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head is Enchanted or EnchantedSpell && words.StartsWith("tap enchanted ", StringComparison.Ordinal)
            ? "CR 303.4f: tapping the Aura's host is proved as the Aura enters." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        if (Watched.Contains(head, StringComparer.Ordinal))
        {
            await CauseWatched(game, you, head, watch);
            return;
        }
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

    private static async Task CauseWatched(TestGame game, Player you, string head, Func<Action<int>> watch)
    {
        var definition = CardDefinition.Creature(Witness, "", 1, 4);
        if (head == Cleric) definition.WithSubtypes(CardSubtype.Cleric);
        if (head == Wolf) definition.WithSubtypes(CardSubtype.Wolf);
        var witness = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(definition.Build(), you));
        if (head is Countered or CounteredByAnything) witness.Counters.Add(CounterType.PlusOnePlusOne, 1);

        if (head == YourAbility)
        {
            var icy = (Permanent)game.Place(you, "Icy Manipulator");
            game.AddMana(you, "1");
            Assert.True(await game.ActivateAsync(you, icy.Abilities.OfType<IActivatedAbility>().Single(), [witness]));
        }
        else
        {
            var actor = game.Players.Last(seat => seat != you);
            var spell = Hold(game, actor, targetSpec: TargetSpec.Permanent());
            game.Script(actor).QueueNextTargets([witness]);
            Assert.True(await game.ActAsync(actor, new PriorityAction.CastSpell(spell, [])));
        }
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
