using System.Reflection;

namespace VideoScrap2000;

internal static class BuildInfo
{
    internal static string Number { get; } = typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "BuildNumber").Value!;
}
