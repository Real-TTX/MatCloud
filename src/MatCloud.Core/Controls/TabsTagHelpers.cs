using Microsoft.AspNetCore.Razor.TagHelpers;

namespace MatCloud.Core.Controls;

/// <summary>
/// MatCloud's own tab bar (MatUi's Razor helpers have none yet; the table, the field and the button row are MatUi's &lt;mat-table&gt;, &lt;mat-field&gt;,
/// &lt;mat-buttons&gt;). The one code base of a tab bar whose tabs are pages of one item: <c>&lt;mc-tabs label="Konto"&gt;&lt;mc-tab href="/Account" active&gt;Allgemein&lt;/mc-tab&gt;&lt;/mc-tabs&gt;</c>.
/// Several tab bars can stand on one page.
/// </summary>
[HtmlTargetElement("mc-tabs")]
public sealed class TabsTagHelper : TagHelper
{
    [HtmlAttributeName("label")] public string Label { get; set; } = "Bereiche";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "nav";
        output.Attributes.SetAttribute("class", "mat-tabs");
        output.Attributes.SetAttribute("aria-label", Label);
    }
}

[HtmlTargetElement("mc-tab", ParentTag = "mc-tabs")]
public sealed class TabTagHelper : TagHelper
{
    [HtmlAttributeName("href")] public string Href { get; set; } = "#";

    [HtmlAttributeName("active")] public bool Active { get; set; }

    [HtmlAttributeName("icon")] public string? Icon { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "a";
        output.Attributes.SetAttribute("class", Active ? "mat-tab is-active" : "mat-tab");
        output.Attributes.SetAttribute("href", Href);
        if (Active)
        {
            output.Attributes.SetAttribute("aria-current", "page");
        }

        if (Icon is not null)
        {
            output.PreContent.SetHtmlContent(UiHtml.Icon(Icon));
        }
    }
}
