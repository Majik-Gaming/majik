using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// The objects an effect acts on, as the printed words say them: "this creature",
/// "target creature", "the chosen creature", "creatures you control". An effect
/// holds one; it never reaches for the game itself.
/// </summary>
public abstract partial record Affected : IDefinitionData
{
    private protected Affected() { }

    /// <summary>What "it" can refer to after changing this object (CR 608.2c). No group or target slot is implied.</summary>
    internal virtual Referent AsAntecedent => Referent.None;

    /// <summary>The objects, as the effect resolves. An illegal target at
    /// resolution is not among them (CR 608.2b).</summary>
    internal abstract IReadOnlyList<object> Resolve(EffectContext context);

    /// <summary>The exact object named by a single-object instruction, with history for a source or event object (CR 400.7, 608.2h).</summary>
    internal virtual (Card? Card, ObjectRef? Object) NamedObject(EffectContext context) => default;

    /// <summary>What a "you may" question calls these objects (CR 603.5); null when they have no name there.</summary>
    internal virtual string? AskedAbout(IReadOnlyList<Targeting.TargetSpec> targets) => "those creatures";

    /// <summary>The target slot this subject uses, if it takes one.</summary>
    internal virtual int? TargetSlot => null;

    /// <summary>Which cards this subject names as a group in a graveyard (CR 404.1).</summary>
    internal virtual ObjectFilter? GraveyardGroupFilter => null;

    /// <summary>The same subject with its target slot remapped when joining instructions.</summary>
    internal virtual Affected? AtTargetSlot(int slot) => null;

    /// <summary>The links this reads (CR 607.2d).</summary>
    internal virtual IEnumerable<LinkDef> Links => [];

    /// <summary>Whether an object this picks is affected only while it is a creature: true for
    /// one picked as a creature ("target creature", whose target is illegal once it is not one,
    /// CR 608.2b; "creatures you control"). False for an object the words name ("this creature",
    /// "the chosen creature"): the effect modifies that object (CR 611.2c), and its power and
    /// toughness count whenever it is a creature this turn (CR 208.3).</summary>
    internal virtual bool OnlyWhileACreature => true;

    /// <summary>This as C#, for a generated definition (#6076); null when it has no spelling there.</summary>
    internal virtual string? SourceIn(DefinitionSourceWriter writer) => null;

    /// <summary>The printed words this names its source by (CR 201.5), or null for none.</summary>
    internal virtual string? SelfWords => null;

    /// <summary>The subject as printed in a complete instruction.</summary>
    internal virtual string InstructionWords(IRenderer renderer) => renderer.Render(NodeKind.Filter, this);

    internal virtual TriggerOffer DeclarationOffers => TriggerOffer.None;

    internal virtual string? DeclarationWords(IRenderer renderer) => InstructionWords(renderer);

    /// <summary>The permanents this could act on if a bot activated <paramref name="activation"/> now: a group whole, a
    /// target as each legal candidate. Empty for a kind no bot judges before activating.</summary>
    internal virtual IEnumerable<Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) => [];

    /// <summary>The current permanent named through the ability's source, before the activation pays its costs.</summary>
    internal virtual Permanent? FromSource(ICard source) => null;

    /// <summary>The printed subject of a delayed instruction, which may refer to an earlier instruction's object (CR 603.7c).</summary>
    internal virtual string DelayedWords(IRenderer renderer, string? earlierWord) => SelfWords ?? InstructionWords(renderer);

    /// <summary>The public object this operand names during a watched attack forecast.</summary>
    internal virtual object? CombatForecastObject(Permanent? subject, object? side, Player? namedPlayer) => null;

    /// <summary>Whether what entered this turn decides which permanents this names (CR 400.7).</summary>
    internal virtual bool ReadsEntryHistory(IReadOnlyList<Targeting.TargetSpec> targets) => false;
}
