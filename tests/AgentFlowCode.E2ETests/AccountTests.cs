namespace AgentFlowCode.E2ETests;

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Playwright;
using Shouldly;
using Xunit;
using static Microsoft.Playwright.Assertions;

/// <summary>The own settings, the users, and signing in with an authenticator app (issues #110, #111).</summary>
public sealed class AccountTests(RunningApp app) : BrowserTest(app)
{
    private const string Password = "another long password";

    [Fact]
    public Task NameLeadsToTheOwnSettings_AndTheMenuToTheUsers() => this.InBrowserAsync(async page =>
    {
        var (project, _, _) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}");
        await page.ClickAsync(".af-user-menu summary");
        await page.ClickAsync(".af-project summary"); // One list at a time.
        await Expect(page.Locator(".af-user-list")).ToBeHiddenAsync();
        await Expect(page.Locator(".page-sub .af-projects")).ToBeVisibleAsync();
        await ShotAsync(page, "project");
        var (other, _, _) = await this.App.ProjectAsync();
        await OpenAsync(page, $"/projects/{project}/backlog");
        await page.ClickAsync(".af-project summary");
        await page.ClickAsync($".af-projects a[href='projects/{other}/backlog']");
        await page.WaitForURLAsync($"**/projects/{other}/backlog");
        await Expect(page.Locator(".af-projects a[aria-current]")).ToHaveAttributeAsync("href", $"projects/{other}/backlog");
        await page.ClickAsync(".af-user-name");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Your settings");
        await ShotAsync(page, "own");
        foreach (var part in new[] { "Account", "Name", "Password", "Two-factor sign-in" })
        {
            await Expect(page.Locator($".own[aria-label='{part}']")).ToBeVisibleAsync();
        }

        await Expect(page.Locator(".own")).ToHaveCountAsync(4); // Colours, language and keys have pages of their own (issue #130).
        await LooksRightAsync(page);

        await page.ClickAsync(".af-user-menu summary");
        await page.ClickAsync(".af-user-list a[href=users]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Users");
        await page.GetByLabel("Search the users").FillAsync("ada");
        await Expect(page.Locator(".users tbody tr")).ToHaveCountAsync(1);
        await page.GetByLabel("Search the users").FillAsync("nobody has this name");
        await Expect(page.GetByText("No user matches the search.")).ToBeVisibleAsync();
        await page.GetByLabel("Search the users").FillAsync("");
        await Expect(page.Locator(".users tbody tr").First).ToBeVisibleAsync();
        await ShotAsync(page, "users");
        await LooksRightAsync(page);

        foreach (var (entry, title) in new[] { ("appearance", "Colours and language"), ("api-keys", "API keys") })
        {
            await page.ClickAsync(".af-user-menu summary");
            await page.ClickAsync($".af-user-list a[href='account/{entry}']");
            await Expect(page.Locator("h1")).ToHaveTextAsync(title);
            await LooksRightAsync(page);
            await ShotAsync(page, entry);
        }

        // The language from the header, on any page; it stays there.
        await page.SelectOptionAsync(".af-top [data-language]", "de");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "de");
        await Expect(page.Locator("h1")).ToHaveTextAsync("API-Schlüssel");
        await page.SelectOptionAsync(".af-top [data-language]", "en");
        await Expect(page.Locator("h1")).ToHaveTextAsync("API keys");
    });

    [Fact]
    public Task AuthenticatorApp_IsSetUp_AndAskedForWhenSigningIn() => this.InBrowserAsync(async page =>
    {
        var user = RunningApp.Unique("eva").Replace(' ', '-');
        await this.App.PostAsync("users", new { userName = user, displayName = "Eva", password = Password, isAdmin = false });
        async Task SignInAsync()
        {
            await page.FillAsync("#user", user);
            await page.FillAsync("#password", Password);
            await page.ClickAsync("button[type=submit]");
        }

        await page.GotoAsync("/account");
        await SignInAsync();
        var open = page.Locator(".own[aria-label='Two-factor sign-in'] .btn");
        var side = page.Locator(".side");
        for (var left = 20; left > 0 && !await side.IsVisibleAsync(); left--)
        {
            await open.ClickAsync(); // Until the page answers.
            await Task.Delay(250);
        }

        await page.FillAsync("#own-password", Password);
        await side.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();
        await Expect(page.Locator(".own-code svg")).ToBeVisibleAsync();
        await LooksRightAsync(page);
        var key = (await page.Locator(".side pre").InnerTextAsync()).Trim();
        await page.FillAsync("#own-number", Number(key, 0));
        await side.GetByRole(AriaRole.Button, new() { Name = "Turn on", Exact = true }).ClickAsync();
        await Expect(side.GetByText("It is on.")).ToBeVisibleAsync();
        var code = (await page.Locator(".side pre").InnerTextAsync()).Split('\n')[0].Trim();
        await side.GetByRole(AriaRole.Button, new() { Name = "I have kept them" }).ClickAsync();

        foreach (var proof in new[] { Number(key, 1), code })
        {
            await page.ClickAsync(".af-user-menu summary");
            await page.GetByRole(AriaRole.Button, new() { Name = "Log out" }).ClickAsync();
            await SignInAsync();
            await Expect(page.Locator("#number")).ToBeVisibleAsync();
            await Expect(page.Locator(".af-user-name")).ToHaveCountAsync(0);
            await page.FillAsync("#number", "WRONG-WRONG");
            await page.ClickAsync("button[type=submit]");
            await Expect(page.Locator(".error-text")).ToBeVisibleAsync();
            await page.FillAsync("#number", proof);
            await page.ClickAsync("button[type=submit]");
            await Expect(page.Locator(".af-user-name")).ToContainTextAsync("Eva");
        }
    }, signedIn: false);

    /// <summary>Pictures for a person who wants to look at it: SHOTS names the folder.</summary>
    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("SHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"p-acc-{name}.png") });
        }
    }

    /// <summary>What the app on the phone does (RFC 6238), written apart from the code it checks.</summary>
    private static string Number(string key, int ahead)
    {
        var bits = string.Concat(key.Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c, StringComparison.Ordinal), 2).PadLeft(5, '0')));
        var secret = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) + ahead);
        var hash = HMACSHA1.HashData(secret, counter);
        return ((BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[19] & 15, 4)) & int.MaxValue) % 1_000_000).ToString("000000", CultureInfo.InvariantCulture);
    }
}
