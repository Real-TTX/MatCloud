using Microsoft.AspNetCore.Html;

namespace MatCloud.Core.Web;

/// <summary>MatCloud's own bits of markup: its name, accent and logo, sizes in bytes. Icons, initials and numbers are MatUi's <see cref="UiHtml"/>.</summary>
public static class Ui
{
    public const string AppId = "matcloud";
    public const string AppName = "MatCloud";

    /// <summary>The accent of MatCloud (the sky blue of the logo, as in MatDesign <c>AppRegistry.cs</c>). White text on it reaches 5.9:1.</summary>
    public const string Accent = "#0369a1";

    /// <summary>The logo of the menu and the sign-in: the app icon of MatCloud.</summary>
    public static IHtmlContent Logo(string size = "md")
    {
        var px = size switch { "lg" => 56, "sm" => 28, _ => 36 };
        return new HtmlString($"<img class=\"mc-logo mc-logo--{size}\" src=\"/img/logo.svg\" alt=\"{AppName}\" width=\"{px}\" height=\"{px}\" />");
    }

    /// <summary>A size in bytes as people read it (German: 1,4 MB), the number and the unit held together by a no-break space.</summary>
    public static string Bytes(long? bytes)
    {
        if (bytes is null)
        {
            return "–";
        }

        const char space = ' ';
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        string Format(double value, string unit) => value.ToString(value < 10 ? "0.0" : "0", culture).Replace('.', ',') + space + unit;
        return bytes.Value switch
        {
            < 1024 => $"{bytes.Value}{space}B",
            < 1024 * 1024 => Format(bytes.Value / 1024d, "KB"),
            < 1024L * 1024 * 1024 => Format(bytes.Value / 1024d / 1024d, "MB"),
            _ => Format(bytes.Value / 1024d / 1024d / 1024d, "GB"),
        };
    }
}
