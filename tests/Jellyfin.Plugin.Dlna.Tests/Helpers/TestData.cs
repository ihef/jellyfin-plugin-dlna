using System;
using System.IO;

namespace Jellyfin.Plugin.Dlna.Tests.Helpers;

/// <summary>
/// Reads the files in the TestData folder, which the build copies next to the test assembly.
/// </summary>
internal static class TestData
{
    public static string Read(string relativePath)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", relativePath));
}
