using System.Runtime.CompilerServices;
using Majik.TestSupport;

internal static class PackedDefinitionsInitializer
{
#pragma warning disable CA2255 // Each test process can select its definition source before the catalog starts.
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_TEST_PACKED_DEFINITIONS") == "1")
            PackedDefinitionTestSetup.Install();
    }
#pragma warning restore CA2255
}
