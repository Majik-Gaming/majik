using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in StationSymbolDef (CR 721).</summary>
internal static class StationSymbolDefCases
{
    internal sealed class StationSymbolDefCase : NoGeneratedCardYetFrameCase<StationSymbolDef>
    {
        protected override StationSymbolDef Make() => new(8, default, new StationCreature(4, 4));
    }
}
