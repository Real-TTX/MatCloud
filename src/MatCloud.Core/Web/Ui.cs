using Microsoft.AspNetCore.Html;

namespace MatCloud.Core.Web;

/// <summary>MatCloud's own bits of markup: its name, accent and logo (the platform's). Icons, initials, numbers and sizes are MatUi's <see cref="UiHtml"/>.</summary>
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
}
