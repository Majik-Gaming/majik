using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>How a single token batch introduces its own rules text (CR 111.3).</summary>
public enum TokenQuoteJoin { With, And, ItHas, TheyHave }

/// <summary>The printed self reference for a frame whose executable data does not store it.</summary>
public enum TokenQuoteReference { None, Token, Creature }

/// <summary>An intrinsic ability defined by token creation (CR 111.3, 707.2).</summary>
public sealed record QuotedAbilityDef(Seq<AbilityDef> Abilities, TokenQuoteJoin Join,
    TokenQuoteReference Reference = TokenQuoteReference.None) : FrameDef
{
    internal bool CanBind => Abilities.Count != 0 && Abilities.All(ability => ability switch
    {
        AbilityDef.Keyword { Value: null, Name: Combat.CombatAbilities.CantBlock or Combat.CombatAbilities.Unblockable
            or Combat.CombatAbilities.CanBlockOnlyFlying } => true,
        TriggeredAbilityDef { NamesGranter: false, FunctionsIn: Zones.ZoneType.Battlefield } trigger =>
            !trigger.Reads.Any() && trigger.Sets is null,
        ActivatedAbilityDef { ActivatedFrom: null } activation => !activation.Reads.Any() && activation.Sets is null,
        TapManaDef { Tap: false, SacrificeSelf: true, IsPlainMana: true } => true,
        _ => false,
    });

    internal override string? TokenAbilitySourceIn(DefinitionSourceWriter writer) => QuotedAbility.SourceOf(this, writer);

    internal override bool CanCopyAsException => Join == TokenQuoteJoin.With && CanBind
        && Reference is TokenQuoteReference.Creature or TokenQuoteReference.Token
        && Abilities.All(ability => ability is AbilityDef.Keyword);

    internal override void Materialize(FrameBuildContext context)
    {
        foreach (var ability in Bind((Permanent)context.Card, context.Owner, ActivationText()))
            context.Add(ability);
    }

    internal string ActivationText() => Abilities is [ActivatedAbilityDef] ? QuotedAbility.Render(this) : "";

    // Bind to the independently created bearer. The token spec retains the data, so a copy binds its own objects too.
    internal IEnumerable<IAbility> Bind(Permanent bearer, Player controller, string printed)
    {
        foreach (var ability in Abilities)
        {
            switch (ability)
            {
                case AbilityDef.Keyword marker:
                    yield return new KeywordAbility(marker.Name, bearer, controller, arg: marker.Value);
                    break;
                case TriggeredAbilityDef trigger:
                    yield return trigger.Build(bearer, controller);
                    break;
                case ActivatedAbilityDef activation:
                    yield return activation.Bind(bearer, controller, printed);
                    break;
                case TapManaDef mana:
                    foreach (var output in mana.FixedAbilities(bearer, controller))
                        yield return output;
                    break;
                default:
                    throw new InvalidOperationException("The quoted ability has no bearer binding.");
            }
        }
    }
}
