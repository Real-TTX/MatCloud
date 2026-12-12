using System.Text.Json;
using System.Text.Json.Serialization;

// The two pieces of ThixDo.Core that the copy in ThixDo/ names and that live in ThixDo's folder code (Files/LibraryFiles.cs, Files/LibraryLayout.cs):
// the JSON options of the format and its version. Kept the same as ThixDo's.
namespace ThixDo.Core.Files;

/// <summary>ThixDo's JSON of the format (docs/FORMAT.md): camelCase, enums as names, no nulls written, the umlauts as they are.</summary>
public static class LibraryFiles
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>The version of the format this MatCloud writes: a record of a higher one is shown but not written.</summary>
public static class LibraryLayout
{
    public const int FormatVersion = 1;
}
