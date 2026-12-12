using System.Net;
using System.Text.RegularExpressions;
using MatCloud.Core.Business;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatCloud.Tests;

/// <summary>The welcome page (/ for a visitor) and the registration: an account of one's own with an e-mail address while the administration keeps it open.</summary>
public sealed class WelcomeTests
{
    [Theory]
    [InlineData("anna@example.com", true)]
    [InlineData("anna.meier+cloud@mail.example.de", true)]
    [InlineData("anna", false)]
    [InlineData("anna@example", false)]
    [InlineData("anna@@example.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("anna@example.com.", false)]
    [InlineData("", false)]
    public void Email_addresses(string email, bool ok) => Assert.Equal(ok, UserService.EmailProblem(email) is null);

    [DbFact]
    public async Task A_visitor_sees_the_welcome_page_registers_and_is_signed_in()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("admin", password: "admin-password", admin: true);
        await using var app = TestApp.Create(test);
        var visitor = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        var welcome = await visitor.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, welcome.StatusCode);
        var page = await welcome.Content.ReadAsStringAsync();
        Assert.Contains("href=\"/Account/Register\"", page);
        Assert.Contains("href=\"/Account/Login\"", page);
        Assert.DoesNotContain("style=", page); // the CSP allows no inline styles
        Assert.Single(Regex.Matches(page, "<h1"));

        var answer = await RegisterAsync(visitor, "Anna@Example.com", "anna-password");
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal("/", answer.Headers.Location?.OriginalString);
        Assert.Contains("Hallo Anna", await visitor.GetStringAsync("/"));

        await using var db = test.NewContext();
        var anna = await UserService.SignInAsync(db, "anna@example.com", "anna-password");
        Assert.True(anna.Ok);
        Assert.False(anna.Value!.IsAdmin);
        Assert.False(anna.Value.MustChangePassword);

        var again = await RegisterAsync(app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true }), "anna@example.com", "other-password");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("gibt es schon ein Konto", WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync()));
    }

    [DbFact]
    public async Task A_closed_registration_makes_no_account_and_the_welcome_page_offers_only_the_sign_in()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", password: "admin-password", admin: true);
        await SystemService.SetRegistrationOpenAsync(test.NewContext(), new Actor(admin.Id, true), open: false);
        await using var app = TestApp.Create(test);
        var visitor = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        var welcome = await visitor.GetStringAsync("/");
        Assert.DoesNotContain("/Account/Register", welcome);
        Assert.Contains("geschlossen", WebUtility.HtmlDecode(await visitor.GetStringAsync("/Account/Register")));

        var outcome = await UserService.RegisterAsync(test.NewContext(), "anna@example.com", "Anna", "anna-password", "anna-password");
        Assert.False(outcome.Ok);
        Assert.False((await UserService.SignInAsync(test.NewContext(), "anna@example.com", "anna-password")).Ok);
        Assert.Throws<NotAllowedException>(() => SystemService.SetRegistrationOpenAsync(test.NewContext(), new Actor(admin.Id + 1, false), true).GetAwaiter().GetResult());
    }

    private static async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string password)
    {
        var form = await client.GetStringAsync("/Account/Register");
        var token = Regex.Match(form, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync("/Account/Register", new FormUrlEncodedContent(
            [new("Email", email), new("DisplayName", ""), new("Password", password), new("Repeat", password), new("Website", ""), new("__RequestVerificationToken", token)]));
    }
}
