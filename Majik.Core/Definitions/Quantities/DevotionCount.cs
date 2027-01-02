using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 700.5. The controller's devotion to a color at the time the amount is read.</summary>
    internal sealed record DevotionCount(ManaColor Color) : QuantityDef
    {
        private const string Symbols = " mana symbol in the mana costs of permanents you control";
        internal bool PrintsSymbols { get; init; }

        internal static DevotionCount? ReadSymbols(string noun) =>
            noun.EndsWith(Symbols, StringComparison.Ordinal)
            && Enum.TryParse<ManaColor>(noun.AsSpan(0, noun.Length - Symbols.Length), ignoreCase: true, out var color)
            && color is ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green
            && new DevotionCount(color) { PrintsSymbols = true } is { } amount
            && amount.CountedNoun(plural: false) == noun ? amount : null;

        internal override bool CanReadForPlayer => true;
        internal override int For(Player you) => Game.Devotion.To(you, Color);
        internal override int Evaluate(EffectContext context) => For(context.Controller);
        internal override string? CountedNoun(bool plural) =>
            PrintsSymbols && !plural ? Color.ToString().ToLowerInvariant() + Symbols : null;
        internal override string? CountValueWords => PrintsSymbols ? null : $"your devotion to {Color.ToString().ToLowerInvariant()}";
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.ValueObjects", $"new QuantityDef.DevotionCount(ManaColor.{Color})"
                + (PrintsSymbols ? " { PrintsSymbols = true }" : ""));
    }
}
