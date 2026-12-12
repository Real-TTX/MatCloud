using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Store;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatCloud.Tests;

/// <summary>The ticket of MatLauncher for the store of the Thix apps (contract 1.16.0): format, keys, rotation – without a database.</summary>
public sealed class StoreTicketUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    internal static StoreSigningKeys NewKeys() => new(new EphemeralDataProtectionProvider(), NullLogger<StoreSigningKeys>.Instance);

    [Fact]
    public void ATicketIsACompactJwsWithTheClaimsOfTheContractAndChecksWithThePublishedKey()
    {
        var keys = NewKeys();
        var key = keys.Create(StoreKeyState.Active, Now);
        using var signer = keys.Signer(key)!;
        var claims = new StoreTicketClaims("https://cloud.example.com", StoreTicketService.Subject("3f9c0a7e5b1d4c2e8a6f9b0c1d2e3f4a", 42), "Anna Beispiel", "anna",
            Now.ToUnixTimeSeconds(), "5c0f7c3e9a3b4f6e8f1d2a7b6c5d4e3f");

        var ticket = StoreTicketService.Create(key.Kid, signer, claims);

        var parts = ticket.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.DoesNotContain('=', ticket);
        Assert.True(ticket.Length <= StoreTicketService.MaxTicketLength);
        Assert.Equal($"{{\"alg\":\"ES256\",\"kid\":\"{key.Kid}\",\"typ\":\"JWT\"}}", Text(parts[0]));
        var iat = Now.ToUnixTimeSeconds();
        Assert.Equal(
            $"{{\"iss\":\"https://cloud.example.com\",\"aud\":\"thixapps-store\",\"sub\":\"3f9c0a7e5b1d4c2e8a6f9b0c1d2e3f4a:42\",\"name\":\"Anna Beispiel\",\"preferred_username\":\"anna\",\"iat\":{iat},\"exp\":{iat + 300},\"jti\":\"5c0f7c3e9a3b4f6e8f1d2a7b6c5d4e3f\"}}",
            Text(parts[1]));

        // the signature: 64 bytes (r‖s, IEEE P1363), checked with the key as the JWKS publishes it
        var jwk = JsonDocument.Parse(StoreJwk.KeySet([key])).RootElement.GetProperty("keys")[0];
        Assert.Equal(64, Base64Url.DecodeFromChars(parts[2]).Length);
        Assert.True(Verify(jwk, parts[0] + "." + parts[1], Base64Url.DecodeFromChars(parts[2])));
        Assert.False(Verify(jwk, parts[0] + "." + parts[1] + "x", Base64Url.DecodeFromChars(parts[2])));

        // the kid is the thumbprint of RFC 7638 of exactly this JWK
        var canonical = $"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{jwk.GetProperty("x").GetString()}\",\"y\":\"{jwk.GetProperty("y").GetString()}\"}}";
        Assert.Equal(Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), jwk.GetProperty("kid").GetString());
        Assert.Equal(43, key.Kid.Length);
    }

    [Fact]
    public void TheThumbprintIsTheOneOfRfc7638()
    {
        // RFC 7638 has no EC example: the value is computed from the canonical form, which an independent hash of the same text must give
        const string x = "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU";
        const string y = "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0";
        var expected = Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes("{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"" + x + "\",\"y\":\"" + y + "\"}")));
        Assert.Equal(expected, StoreJwk.Thumbprint(x, y));
        Assert.True(StoreJwk.IsCoordinate(x));
        Assert.False(StoreJwk.IsCoordinate(x + "="));
        Assert.False(StoreJwk.IsCoordinate(x[..42]));
    }

    [Fact]
    public void AProtectedKeyReadsBackTheSameAndAnUnreadableOneIsKeptUntilAnAdministratorMakesANewOne()
    {
        var keys = NewKeys();
        var key = keys.Create(StoreKeyState.Active, Now);
        Assert.NotNull(key.PrivateKey);
        Assert.DoesNotContain("PRIVATE", key.ToValue());

        // the stored value reads back to the same key, and the private key to the same signer
        var back = StoreSigningKey.Parse(key.SettingKey, key.ToValue());
        Assert.Equal(key, back);
        using (var signer = keys.Signer(back!)!)
        {
            var data = Encoding.ASCII.GetBytes("a.b");
            var signature = signer.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            var jwk = JsonDocument.Parse(StoreJwk.KeySet([key])).RootElement.GetProperty("keys")[0];
            Assert.True(Verify(jwk, "a.b", signature));
        }

        // other Data Protection keys (/data/keys lost, or not loaded for a moment): the key cannot be read, but tidying keeps it as it is – its
        // private key too, so it signs again once the keys are back
        var other = NewKeys();
        Assert.Null(other.Signer(key));
        Assert.False(other.IsReadable(key));
        Assert.Equal(key, Assert.Single(StoreSigningKeys.Tidy([key], other.IsReadable, Now)));
        Assert.True(keys.IsReadable(key));

        // only "Neuen Schlüssel erzeugen" retires it (without its private key), and only while it cannot be read
        Assert.False(StoreSigningKeys.Regenerated([key], keys.IsReadable, keys.Create(StoreKeyState.Active, Now), Now).Ok);
        var fresh = other.Create(StoreKeyState.Active, Now);
        var regenerated = StoreSigningKeys.Regenerated([key], other.IsReadable, fresh, Now).Value!;
        Assert.Equal(2, regenerated.Count);
        Assert.Equal(fresh.Kid, Assert.Single(regenerated, k => k.State == StoreKeyState.Active).Kid);
        var retired = Assert.Single(regenerated, k => k.State == StoreKeyState.Retired);
        Assert.Equal(key.Kid, retired.Kid);
        Assert.Equal(Now, retired.RetiredAt);
        Assert.Null(retired.PrivateKey);
        Assert.DoesNotContain("privateKey", retired.ToValue());

        // a row that is no key, or whose kid does not fit x/y, is not read
        Assert.Null(StoreSigningKey.Parse("Store.SigningKey.wrong", key.ToValue()));
        Assert.Null(StoreSigningKey.Parse(key.SettingKey, "{nope"));
    }

    [Fact]
    public void SeveralActiveKeysKeepTheFirstAndAPreparedKeyIsAtMostOne()
    {
        var keys = NewKeys();
        var first = keys.Create(StoreKeyState.Active, Now.AddMinutes(-5));
        var second = keys.Create(StoreKeyState.Active, Now);
        var tidy = StoreSigningKeys.Tidy([second, first], _ => true, Now);
        Assert.Equal(first.Kid, Assert.Single(tidy, k => k.State == StoreKeyState.Active).Kid);
        Assert.Null(Assert.Single(tidy, k => k.State == StoreKeyState.Retired).PrivateKey);

        // of several, the first one that can be read stays (another instance made the first one with other Data Protection keys)
        var readable = StoreSigningKeys.Tidy([second, first], k => k.Kid == second.Kid, Now);
        Assert.Equal(second.Kid, Assert.Single(readable, k => k.State == StoreKeyState.Active).Kid);
        Assert.Equal(first.Kid, Assert.Single(readable, k => k.State == StoreKeyState.Retired).Kid);

        var next = keys.Create(StoreKeyState.Next, Now);
        var prepared = StoreSigningKeys.Prepared([first], next);
        Assert.True(prepared.Ok);
        Assert.False(StoreSigningKeys.Prepared(prepared.Value!, keys.Create(StoreKeyState.Next, Now)).Ok);
    }

    [Fact]
    public void RotationActivatesThePreparedKeyAndRemovesARetiredOneOnlyAfterTenMinutes()
    {
        var keys = NewKeys();
        var active = keys.Create(StoreKeyState.Active, Now.AddDays(-30));
        Assert.False(StoreSigningKeys.Activated([active], Now).Ok);
        Assert.False(StoreSigningKeys.WithoutRetired([active], Now).Ok);

        var prepared = StoreSigningKeys.Prepared([active], keys.Create(StoreKeyState.Next, Now)).Value!;
        var next = Assert.Single(prepared, k => k.State == StoreKeyState.Next);
        var activated = StoreSigningKeys.Activated(prepared, Now).Value!;
        Assert.Equal(next.Kid, Assert.Single(activated, k => k.State == StoreKeyState.Active).Kid);
        var retired = Assert.Single(activated, k => k.State == StoreKeyState.Retired);
        Assert.Equal(active.Kid, retired.Kid);
        Assert.Equal(Now, retired.RetiredAt);
        Assert.Null(retired.PrivateKey);
        Assert.NotNull(keys.Signer(activated.Single(k => k.State == StoreKeyState.Active)));

        // a retired key goes only 10 minutes after it was retired (tickets live 5)
        var early = StoreSigningKeys.WithoutRetired(activated, Now.AddMinutes(9));
        Assert.False(early.Ok);
        Assert.Contains("10 Minuten", early.Error);
        Assert.False(StoreSigningKeys.IsRemovable(retired, Now.AddMinutes(9)));
        var removed = StoreSigningKeys.WithoutRetired(activated, Now.AddMinutes(10));
        Assert.True(removed.Ok);
        Assert.Equal(next.Kid, Assert.Single(removed.Value!).Kid);
    }

    [Fact]
    public void FiveKeysFitTheirRowsAndTheKeySetNeverHasAPrivatePart()
    {
        var keys = NewKeys();
        var all = new List<StoreSigningKey>
        {
            keys.Create(StoreKeyState.Active, Now),
            keys.Create(StoreKeyState.Next, Now),
        };
        for (var i = 1; i <= 3; i++)
        {
            all.Add(keys.Create(StoreKeyState.Active, Now.AddDays(-i)).Retire(Now.AddDays(-i).AddHours(1)));
        }

        foreach (var key in all)
        {
            Assert.True(key.SettingKey.Length <= 64);
            Assert.True(key.ToValue().Length < 2000);
            Assert.Equal(key, StoreSigningKey.Parse(key.SettingKey, key.ToValue()));
        }

        var set = StoreJwk.KeySet(all);
        var published = JsonDocument.Parse(set).RootElement.GetProperty("keys").EnumerateArray().ToList();
        Assert.Equal(5, published.Count);
        Assert.Equal(all.Select(k => k.Kid).Order(), published.Select(k => k.GetProperty("kid").GetString()!).Order());
        Assert.All(published, k =>
        {
            Assert.Equal(new[] { "kty", "crv", "x", "y", "kid", "use", "alg" }, k.EnumerateObject().Select(p => p.Name));
            Assert.Equal("ES256", k.GetProperty("alg").GetString());
            Assert.Equal("sig", k.GetProperty("use").GetString());
        });
        Assert.DoesNotContain("\"d\"", set);
        Assert.DoesNotContain("privateKey", set);
        Assert.Equal(all[0].Kid, published[0].GetProperty("kid").GetString());

        var entry = JsonDocument.Parse(StoreJwk.StoreEntry("https://cloud.example.com", all)).RootElement;
        Assert.Equal("https://cloud.example.com", entry.GetProperty("issuer").GetString());
        Assert.Equal(5, entry.GetProperty("keys").GetArrayLength());
    }

    [Fact]
    public void NeverMoreThanFiveKeysReachTheStore()
    {
        // the store refuses an entry with more than five keys – and with it every trusted MatCloud
        var keys = NewKeys();
        var active = keys.Create(StoreKeyState.Active, Now);
        var next = keys.Create(StoreKeyState.Next, Now);
        var retired = Enumerable.Range(1, 4).Select(i => keys.Create(StoreKeyState.Active, Now.AddDays(-i)).Retire(Now.AddDays(-i).AddHours(1))).ToList();
        var six = new List<StoreSigningKey> { retired[3], active, retired[0], next, retired[2], retired[1] };

        // written anyway: the active one, the prepared one, the three retired ones retired last
        var entry = JsonDocument.Parse(StoreJwk.StoreEntry("https://cloud.example.com", six)).RootElement.GetProperty("keys");
        Assert.Equal(StoreJwk.MaxKeys, entry.GetArrayLength());
        Assert.Equal(new[] { active.Kid, next.Kid, retired[0].Kid, retired[1].Kid, retired[2].Kid }, entry.EnumerateArray().Select(k => k.GetProperty("kid").GetString()));
        Assert.Equal(StoreJwk.MaxKeys, JsonDocument.Parse(StoreJwk.KeySet(six)).RootElement.GetProperty("keys").GetArrayLength());

        // "Neuen Schlüssel vorbereiten" refuses a sixth key: 1 active + 4 retired, after four rotations
        List<StoreSigningKey> five = [active, .. retired];
        var refused = StoreSigningKeys.Prepared(five, keys.Create(StoreKeyState.Next, Now));
        Assert.False(refused.Ok);
        Assert.Equal(StoreSigningKeys.TooManyKeysText, refused.Error);
        Assert.True(StoreSigningKeys.Prepared(five.Take(4).ToList(), keys.Create(StoreKeyState.Next, Now)).Ok);

        // a key made anew lets the oldest retired keys go that may go, and stays at five
        var regenerated = StoreSigningKeys.Regenerated(five, _ => false, keys.Create(StoreKeyState.Active, Now), Now).Value!;
        Assert.Equal(StoreJwk.MaxKeys, regenerated.Count);
        Assert.DoesNotContain(regenerated, k => k.Kid == retired[3].Kid);
        Assert.Contains(regenerated, k => k.Kid == active.Kid && k.State == StoreKeyState.Retired);
    }

    [Fact]
    public void TheIssuerIsThePlatformAddressBeforeTheStoredOneWithoutASlashAndOnlyHttps()
    {
        Assert.Equal("https://platform.example.com", StoreTicketService.Issuer("https://platform.example.com/", "https://stored.example.com"));
        Assert.Equal("https://stored.example.com", StoreTicketService.Issuer(null, "https://stored.example.com/"));
        Assert.Equal("https://stored.example.com", StoreTicketService.Issuer(" ", "https://stored.example.com"));
        Assert.Null(StoreTicketService.Issuer(null, null));

        Assert.Null(StoreTicketService.IssuerProblem("https://cloud.example.com"));
        Assert.Equal(StoreTicketService.NoPublicUrlText, StoreTicketService.IssuerProblem(null));
        Assert.Equal(StoreTicketService.NoPublicUrlText, StoreTicketService.IssuerProblem("cloud.example.com"));
        Assert.Equal(StoreTicketService.HttpPublicUrlText, StoreTicketService.IssuerProblem("http://cloud.example.com"));
    }

    [Fact]
    public void TheNameIsTheDisplayNameElseTheUserNameAtMostHundredCharacters()
    {
        Assert.Equal("Anna Beispiel", StoreTicketService.NameOf("Anna Beispiel", "anna"));
        Assert.Equal("anna", StoreTicketService.NameOf("  ", "anna"));
        Assert.Equal(100, StoreTicketService.NameOf(new string('ä', 150), "anna").Length);
        Assert.Equal("3f9c0a7e5b1d4c2e8a6f9b0c1d2e3f4a:42", StoreTicketService.Subject("3f9c0a7e5b1d4c2e8a6f9b0c1d2e3f4a", 42));
    }

    [Fact]
    public void TheWellKnownKeysAreOpenBeforeTheSetupAndDuringAForcedPasswordChange()
    {
        Assert.True(SetupRedirect.IsOpen("/.well-known/jwks.json"));
        Assert.False(SetupRedirect.IsOpen("/Admin/Store"));
        Assert.True(ForcePasswordChange.IsExempt("/.well-known/jwks.json"));
        Assert.True(ForcePasswordChange.IsExempt("/Account/Security"));
        Assert.True(ForcePasswordChange.IsExempt("/api/v1/store/ticket"));
        Assert.False(ForcePasswordChange.IsExempt("/"));
        Assert.False(ForcePasswordChange.IsExempt("/Admin/Store"));
    }

    internal static string Text(string part) => Encoding.UTF8.GetString(Base64Url.DecodeFromChars(part));

    /// <summary>Checks a signature as the store does: the key from the JWK, ES256 over the ASCII bytes of <c>header.payload</c>, IEEE P1363.</summary>
    internal static bool Verify(JsonElement jwk, string signingInput, byte[] signature)
    {
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Base64Url.DecodeFromChars(jwk.GetProperty("x").GetString()), Y = Base64Url.DecodeFromChars(jwk.GetProperty("y").GetString()) },
        });
        return signature.Length == 64
               && key.VerifyData(Encoding.ASCII.GetBytes(signingInput), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }
}

/// <summary>The keys in the database and the route of the tickets over HTTP, against a real PostgreSQL (MATCLOUD_TEST_DB).</summary>
public sealed class StoreTicketTests
{
    private static readonly Dictionary<string, string?> PublicUrl = new() { ["MAT_PUBLIC_URL"] = "https://cloud.example.com/" };

    [DbFact]
    public async Task TheKeysAreMadeOnceStoredPerRowAndTheInstallationStays()
    {
        await using var test = await TestDatabase.CreateAsync();
        var keys = StoreTicketUnitTests.NewKeys();

        Assert.Empty(await StoreSigningKeys.ReadAsync(test.Db));
        var made = await keys.EnsureAsync(test.NewContext());
        var active = Assert.Single(made);
        Assert.Equal(StoreKeyState.Active, active.State);
        Assert.Equal(made, await keys.EnsureAsync(test.NewContext()));
        Assert.Equal(active.SettingKey, Assert.Single(await test.NewContext().SystemSettings.Where(s => s.Key.StartsWith("Store.SigningKey.")).Select(s => s.Key).ToListAsync()));

        // made at the same time from two places: one installation id
        var ids = await Task.WhenAll(StoreSigningKeys.InstallationAsync(test.NewContext()), StoreSigningKeys.InstallationAsync(test.NewContext()));
        Assert.Equal(ids[0], ids[1]);
        Assert.Matches("^[0-9a-f]{32}$", ids[0]);
        Assert.Equal(ids[0], await StoreSigningKeys.InstallationAsync(test.NewContext()));

        // 1 active + 1 prepared + 3 retired keys: stored and read back, one row each
        var all = new List<StoreSigningKey> { active, keys.Create(StoreKeyState.Next, DateTimeOffset.UtcNow) };
        for (var i = 1; i <= 3; i++)
        {
            all.Add(keys.Create(StoreKeyState.Active, DateTimeOffset.UtcNow.AddDays(-i)).Retire(DateTimeOffset.UtcNow.AddDays(-i).AddHours(1)));
        }

        await StoreSigningKeys.SaveAsync(test.NewContext(), made, all);
        var back = await StoreSigningKeys.ReadAsync(test.NewContext());
        Assert.Equal(all.OrderBy(k => k.Kid), back.OrderBy(k => k.Kid));
        Assert.All(await test.NewContext().SystemSettings.Select(s => s.Value).ToListAsync(), v => Assert.True(v.Length < 2000));
        Assert.Equal(back.OrderBy(k => k.Kid), (await keys.EnsureAsync(test.NewContext())).OrderBy(k => k.Kid));
    }

    [DbFact]
    public async Task ManyCallersAtOnceAlwaysGetOneInstallationId()
    {
        await using var test = await TestDatabase.CreateAsync();
        for (var round = 0; round < 20; round++)
        {
            await test.NewContext().SystemSettings.Where(s => s.Key == StoreSigningKeys.InstallationKey).ExecuteDeleteAsync();
            if (round % 2 == 1)
            {
                // a row that cannot be an id: replaced once, by one of them
                var broken = test.NewContext();
                broken.SystemSettings.Add(new SystemSetting { Key = StoreSigningKeys.InstallationKey, Value = "kaputt" });
                await broken.SaveChangesAsync();
            }

            // started a little apart (0.25 ms each), so that one reads while another has just written
            var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
            {
                var start = System.Diagnostics.Stopwatch.StartNew();
                while (start.Elapsed.TotalMilliseconds < i * 0.25 * (round % 4 + 1))
                {
                    Thread.SpinWait(10);
                }

                return StoreSigningKeys.InstallationAsync(test.NewContext());
            })));
            Assert.Single(ids.Distinct());
            Assert.Equal(ids[0], await StoreSigningKeys.InstallationAsync(test.NewContext()));
        }
    }

    [DbFact]
    public async Task SeveralInstancesOnOneDatabaseMakeOneActiveKeyAndPrepareOneKey()
    {
        await using var test = await TestDatabase.CreateAsync();

        // each instance of MatCloud has its own singleton (its own lock in the process) and the same Data Protection keys
        var protection = new EphemeralDataProtectionProvider();
        var instances = Enumerable.Range(0, 6).Select(_ => new StoreSigningKeys(protection, NullLogger<StoreSigningKeys>.Instance)).ToList();
        for (var round = 0; round < 10; round++)
        {
            await test.NewContext().SystemSettings.Where(s => s.Key.StartsWith(StoreSigningKey.SettingPrefix)).ExecuteDeleteAsync();

            var made = await Task.WhenAll(instances.Select(instance => Task.Run(() => instance.EnsureAsync(test.NewContext()))));
            var stored = await StoreSigningKeys.ReadAsync(test.NewContext());
            var active = Assert.Single(stored);
            Assert.Equal(StoreKeyState.Active, active.State);
            Assert.All(made, keys => Assert.Equal(active, Assert.Single(keys)));

            // "Neuen Schlüssel vorbereiten" pressed on every instance at once: one prepared key, the others are refused
            var outcomes = await Task.WhenAll(instances.Select(instance => Task.Run(() =>
            {
                var fresh = instance.Create(StoreKeyState.Next, DateTimeOffset.UtcNow);
                return instance.ChangeAsync(test.NewContext(), all => StoreSigningKeys.Prepared(all, fresh));
            })));
            Assert.Single(outcomes, o => o.Ok);
            Assert.Single(await StoreSigningKeys.ReadAsync(test.NewContext()), k => k.State == StoreKeyState.Next);
        }
    }

    [DbFact]
    public async Task AKeyThatCannotBeReadIsKeptAndOnlyAnAdministratorMakesANewOne()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = new Actor((await test.AddUserAsync("admin", admin: true)).Id, true);
        var anna = new Actor((await test.AddUserAsync("anna")).Id, false);
        var original = StoreTicketUnitTests.NewKeys();
        var before = Assert.Single(await original.EnsureAsync(test.Db));

        // the Data Protection keys cannot be read (another provider): no ticket, but the key stays as it was – nothing is retired or made
        var keys = StoreTicketUnitTests.NewKeys();
        Assert.Null(await keys.ActiveAsync(test.NewContext()));
        Assert.Equal(before, Assert.Single(await StoreSigningKeys.ReadAsync(test.NewContext())));
        var overview = await StoreTicketService.KeysAsync(test.NewContext(), admin, keys);
        Assert.True(overview.ActiveUnreadable);
        Assert.True(Assert.Single(overview.Keys).Unreadable);
        Assert.Equal(before, Assert.Single(await StoreSigningKeys.ReadAsync(test.NewContext())));

        // the keys are back (a key ring that failed to load once): the same key signs again
        var (again, signer) = (await original.ActiveAsync(test.NewContext()))!.Value;
        signer.Dispose();
        Assert.Equal(before.Kid, again.Kid);
        Assert.False((await StoreTicketService.KeysAsync(test.NewContext(), admin, original)).ActiveUnreadable);
        Assert.False((await StoreTicketService.RegenerateKeyAsync(test.NewContext(), admin, original)).Ok);

        // lost for good: only an administrator makes a new key; the old one is retired without its private key
        await Assert.ThrowsAsync<NotAllowedException>(() => StoreTicketService.RegenerateKeyAsync(test.NewContext(), anna, keys));
        Assert.True((await StoreTicketService.RegenerateKeyAsync(test.NewContext(), admin, keys)).Ok);
        var (active, fresh) = (await keys.ActiveAsync(test.NewContext()))!.Value;
        fresh.Dispose();
        Assert.NotEqual(before.Kid, active.Kid);
        var retired = Assert.Single(await StoreSigningKeys.ReadAsync(test.NewContext()), k => k.State == StoreKeyState.Retired);
        Assert.Equal(before.Kid, retired.Kid);
        Assert.Null(retired.PrivateKey);
        Assert.False((await StoreTicketService.KeysAsync(test.NewContext(), admin, keys)).ActiveUnreadable);
    }

    [DbFact]
    public async Task TheLauncherGetsA503WhileTheSigningKeyCannotBeRead()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");

        // a key made with other Data Protection keys than the app's
        await StoreTicketUnitTests.NewKeys().EnsureAsync(test.Db);
        await using var app = TestApp.Create(test, settings: PublicUrl);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");

        var refused = await launcher.PostAsJsonAsync(StoreContract.Ticket, new StoreTicketRequest(StoreContract.Audience), CloudContract.Json);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(StoreTicketService.UnreadableKeyText, (await refused.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
    }

    [DbFact]
    public async Task OnlyAnAdministratorRotatesTheKeys()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = new Actor((await test.AddUserAsync("admin", admin: true)).Id, true);
        var anna = new Actor((await test.AddUserAsync("anna")).Id, false);
        var keys = StoreTicketUnitTests.NewKeys();

        await Assert.ThrowsAsync<NotAllowedException>(() => StoreTicketService.KeysAsync(test.Db, anna, keys));
        await Assert.ThrowsAsync<NotAllowedException>(() => StoreTicketService.PrepareKeyAsync(test.NewContext(), anna, keys));

        var first = Assert.Single((await StoreTicketService.KeysAsync(test.NewContext(), admin, keys)).Keys);
        Assert.True((await StoreTicketService.PrepareKeyAsync(test.NewContext(), admin, keys)).Ok);
        Assert.False((await StoreTicketService.PrepareKeyAsync(test.NewContext(), admin, keys)).Ok);
        Assert.True((await StoreTicketService.ActivateKeyAsync(test.NewContext(), admin, keys)).Ok);
        var overview = await StoreTicketService.KeysAsync(test.NewContext(), admin, keys);
        Assert.Equal(StoreKeyState.Retired, overview.Keys.Single(k => k.Kid == first.Kid).State);
        Assert.False(overview.CanRemoveRetired);
        Assert.False((await StoreTicketService.RemoveRetiredKeysAsync(test.NewContext(), admin, keys)).Ok);

        // ten minutes later
        var stored = await StoreSigningKeys.ReadAsync(test.NewContext());
        await StoreSigningKeys.SaveAsync(test.NewContext(), stored,
            stored.Select(k => k.State == StoreKeyState.Retired ? k with { RetiredAt = DateTimeOffset.UtcNow.AddMinutes(-11) } : k).ToList());
        Assert.True((await StoreTicketService.RemoveRetiredKeysAsync(test.NewContext(), admin, keys)).Ok);
        Assert.Equal(StoreKeyState.Active, Assert.Single(await StoreSigningKeys.ReadAsync(test.NewContext())).State);
    }

    [DbFact]
    public async Task TheLauncherGetsATicketThatChecksAgainstThePublishedKeys()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test, settings: PublicUrl);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");

        var answer = await launcher.PostAsJsonAsync(StoreContract.Ticket, new StoreTicketRequest(StoreContract.Audience), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        var ticket = (await answer.Content.ReadFromJsonAsync<StoreTicket>(CloudContract.Json))!;
        Assert.Equal("https://cloud.example.com", ticket.Issuer);
        Assert.InRange(ticket.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5.1));

        var parts = ticket.Ticket.Split('.');
        using var header = JsonDocument.Parse(StoreTicketUnitTests.Text(parts[0]));
        using var payload = JsonDocument.Parse(StoreTicketUnitTests.Text(parts[1]));
        var claims = payload.RootElement;
        Assert.Equal("https://cloud.example.com", claims.GetProperty("iss").GetString());
        Assert.Equal(StoreContract.Audience, claims.GetProperty("aud").GetString());
        Assert.Matches($"^[0-9a-f]{{32}}:{anna.Id}$", claims.GetProperty("sub").GetString());
        Assert.Equal("anna", claims.GetProperty("name").GetString());
        Assert.Equal("anna", claims.GetProperty("preferred_username").GetString());
        Assert.Equal(300, claims.GetProperty("exp").GetInt64() - claims.GetProperty("iat").GetInt64());
        Assert.Equal(ticket.ExpiresAt.ToUnixTimeSeconds(), claims.GetProperty("exp").GetInt64());

        // the store's check: the key of the kid from the anonymous JWKS
        var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var jwks = await anonymous.GetAsync(StoreContract.Keys);
        Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
        Assert.Equal("application/json", jwks.Content.Headers.ContentType?.MediaType);
        Assert.Equal("public, max-age=300", jwks.Headers.CacheControl?.ToString());
        Assert.False(jwks.Headers.Contains(CloudContract.ProtocolHeader));
        using var set = JsonDocument.Parse(await jwks.Content.ReadAsStringAsync());
        var kid = header.RootElement.GetProperty("kid").GetString();
        var jwk = set.RootElement.GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("kid").GetString() == kid);
        Assert.False(jwk.TryGetProperty("d", out _));
        Assert.True(StoreTicketUnitTests.Verify(jwk, parts[0] + "." + parts[1], Base64Url.DecodeFromChars(parts[2])));

        // the client of the contract asks the same
        var login = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-MAC");
        var client = new MatCloudClient(app.Server.BaseAddress.ToString(), login.Login.Token, "MatLauncher/0.1.42 (windows)", app.Server.CreateHandler());
        var again = await client.RequestStoreTicketAsync(new StoreTicketRequest(StoreContract.Audience), CancellationToken.None);
        Assert.Equal(claims.GetProperty("sub").GetString(), JsonDocument.Parse(StoreTicketUnitTests.Text(again.Ticket.Split('.')[1])).RootElement.GetProperty("sub").GetString());
    }

    [DbFact]
    public async Task OnlyALauncherOfAnAccountWithAnHttpsAddressGetsATicket()
    {
        await using var test = await TestDatabase.CreateAsync();
        var admin = await test.AddUserAsync("admin", admin: true);
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");
        var (clip, _) = await TestApp.DeviceAsync(app, CloudApps.Clip, "ANNA-PC");
        var request = new StoreTicketRequest(StoreContract.Audience);

        // no public address, then an http one: 503 with the message for the administration
        var none = await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, none.StatusCode);
        Assert.Equal(StoreTicketService.NoPublicUrlText, (await none.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.True((await SystemService.SetPublicUrlAsync(test.NewContext(), new Actor(admin.Id, true), "http://cloud.example.com")).Ok);
        var http = await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, http.StatusCode);
        Assert.Equal(StoreTicketService.HttpPublicUrlText, (await http.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.True((await SystemService.SetPublicUrlAsync(test.NewContext(), new Actor(admin.Id, true), "https://cloud.example.com/")).Ok);
        var ok = await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("https://cloud.example.com", (await ok.Content.ReadFromJsonAsync<StoreTicket>(CloudContract.Json))!.Issuer);

        // another app, no token, a wrong audience
        var other = await clip.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Equal(StoreTicketService.OnlyLauncherText, (await other.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json)).StatusCode);
        var wrong = await launcher.PostAsJsonAsync(StoreContract.Ticket, new StoreTicketRequest("another-store"), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var error = (await wrong.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!;
        Assert.Equal(("audience", StoreTicketService.UnknownStoreText), (error.Field, error.Message));
        Assert.Equal("audience", (await (await launcher.PostAsync(StoreContract.Ticket, JsonContent.Create(new { }))).Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);

        // the launcher switched off
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), new Actor(admin.Id, true), CloudApps.Launcher, false)).Ok);
        var off = await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
        Assert.Equal(AppService.SwitchedOffText(CloudApps.Launcher), (await off.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
    }

    [DbFact]
    public async Task TheTicketsAreLimitedToThirtyAMinute()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        await using var app = TestApp.Create(test, settings: PublicUrl);
        var (launcher, _) = await TestApp.DeviceAsync(app, CloudApps.Launcher, "ANNA-PC");
        var request = new StoreTicketRequest(StoreContract.Audience);

        for (var i = 0; i < StoreTicketService.RateLimitPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json)).StatusCode);
        }

        var limited = await launcher.PostAsJsonAsync(StoreContract.Ticket, request, CloudContract.Json);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(StoreTicketService.TooManyText, (await limited.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
    }

    [DbFact]
    public async Task ThePublicKeysAnswerBeforeTheSetupAndTheStorePageOnlyAdministrators()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var app = TestApp.Create(test, settings: PublicUrl);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // a fresh installation: the pages lead to the setup, the keys answer (no key made yet)
        Assert.Equal("/Account/Setup", (await client.GetAsync("/")).Headers.Location?.OriginalString);
        var jwks = await client.GetAsync(StoreContract.Keys);
        Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
        Assert.Equal("application/json", jwks.Content.Headers.ContentType?.MediaType);
        Assert.Equal("{\"keys\":[]}", await jwks.Content.ReadAsStringAsync());

        await test.AddUserAsync("admin", admin: true, password: "admin-password");
        await test.AddUserAsync("anna", password: "anna-password");
        var anna = await SignInAsync(app, "anna", "anna-password");
        var refused = await anna.GetAsync("/Admin/Store");
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Contains("403", refused.Headers.Location?.OriginalString);

        var admin = await SignInAsync(app, "admin", "admin-password");
        var page = await admin.GetAsync("/Admin/Store");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Eintrag für den Store", html);
        Assert.Contains("https://cloud.example.com", html);
        Assert.Contains("aktiv", html);

        // the page made the first key: now it is published
        using var set = JsonDocument.Parse(await client.GetStringAsync(StoreContract.Keys));
        Assert.Equal(1, set.RootElement.GetProperty("keys").GetArrayLength());

        // "Neuen Schlüssel vorbereiten" through the page
        var prepared = await admin.PostAsync("/Admin/Store?handler=Prepare", Form(html));
        Assert.Equal(HttpStatusCode.Redirect, prepared.StatusCode);
        using var two = JsonDocument.Parse(await client.GetStringAsync(StoreContract.Keys));
        Assert.Equal(2, two.RootElement.GetProperty("keys").GetArrayLength());
    }

    [DbFact]
    public async Task ThePublicKeysAnswerDuringAForcedPasswordChange()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna", password: "anna-password");
        anna.MustChangePassword = true;
        await test.Db.SaveChangesAsync();
        await using var app = TestApp.Create(test, settings: PublicUrl);
        var browser = await SignInAsync(app, "anna", "anna-password");

        // the session must choose a password first: a page leads there, the keys answer as JSON
        Assert.Equal("/Account/Security?force=1", (await browser.GetAsync("/")).Headers.Location?.OriginalString);
        var jwks = await browser.GetAsync(StoreContract.Keys);
        Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
        Assert.Equal("application/json", jwks.Content.Headers.ContentType?.MediaType);
        using var set = JsonDocument.Parse(await jwks.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, set.RootElement.GetProperty("keys").ValueKind);
    }

    /// <summary>A browser signed in (the cookie stays in the client).</summary>
    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string userName, string password)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var answer = await client.PostAsync("/Account/Login", Form(login, ("UserName", userName), ("Password", password)));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }

    /// <summary>The fields of a post with the anti-forgery token of the page it came from.</summary>
    private static FormUrlEncodedContent Form(string page, params (string Name, string Value)[] fields)
    {
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)).Append(new("__RequestVerificationToken", token)));
    }
}
