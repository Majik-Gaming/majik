using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One simultaneous exile event followed by optional casts during the same resolution (CR 406.2, 608.2g).</summary>
public sealed class ExileTopOfEachLibraryAndCastSpellsEffectFamily : INodeFamily<EffectDef.ExileTopOfEachLibraryAndCastSpells>
{
    internal const string Words = "exile the top card of each player's library, then you may cast any number of spells "
        + "from among those cards without paying their mana costs";

    public string Id => "effect.exile-top-of-each-library-and-cast-spells";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ExileTopOfEachLibraryAndCastSpells);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 118.9", "CR 406.2", "CR 608.2g");

    public EffectDef.ExileTopOfEachLibraryAndCastSpells? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Words ? new() : null;

    public string Render(EffectDef.ExileTopOfEachLibraryAndCastSpells node, IRenderer renderer) => Words;
}
