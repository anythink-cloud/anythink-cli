using System.Net;
using System.Net.Sockets;
using AnythinkCli.Client;
using AnythinkCli.Commands;
using AnythinkCli.Config;
using FluentAssertions;
using RichardSzalay.MockHttp;

namespace AnythinkCli.Tests;

[Collection("SequentialConfig")]
public class ProfileSelectionTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory().FullName;

    // The login tests must reach only the platform they save, never one named by the caller's environment.
    private static readonly string[] PlatformEnvVars =
    [
        "MYANYTHINK_API_URL", "ANYTHINK_PLATFORM_API_URL",
        "BILLING_API_URL", "ANYTHINK_BILLING_URL",
        "MYANYTHINK_ORG_ID", "ANYTHINK_PLATFORM_ORG_ID",
        "ANYTHINK_PLATFORM_TOKEN", "ANYTHINK_ACCOUNT_ID",
    ];

    public ProfileSelectionTests()
    {
        foreach (var name in PlatformEnvVars) Environment.SetEnvironmentVariable(name, null);
        ConfigService.ConfigDirOverride = _tempDir;
        ConfigService.SaveProfile("active", new Profile { OrgId = "123", InstanceApiUrl = "https://active.example.com" });
    }

    public void Dispose()
    {
        ProfileContext.Current = null;
        ClientContext.Current = null;
        ConfigService.ConfigDirOverride = null;
        Directory.Delete(_tempDir, true);
    }

    // stripped: the name Program.cs moved into ProfileContext; bound: the name Spectre bound.
    [Theory]
    [InlineData("work", null, "work")]
    [InlineData(null, null, "99999")]
    [InlineData("", null, "99999")]
    [InlineData("work", "bound", "bound")]
    public async Task Login_DirectCredentials_ActivatesRequestedProfileOrOrgId(string? stripped, string? bound, string expected)
    {
        ProfileContext.Current = stripped;
        var code = await new PlatformLoginCommand().ExecuteAsync(null!, new PlatformLoginSettings
        {
            OrgId = "99999",
            ApiKey = "test-key",
            Profile = bound,
        });

        code.Should().Be(0);
        var config = ConfigService.Load();
        config.DefaultProfile.Should().Be(expected);
        config.Profiles.Keys.Should().BeEquivalentTo("active", expected);
        config.Profiles[expected].Alias.Should().Be(expected);
        config.Profiles[expected].OrgId.Should().Be("99999");
        config.Profiles["active"].OrgId.Should().Be("123");
    }

    [Fact]
    public async Task Login_EmailAndPassword_SavesRequestedProfile()
    {
        var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)tcp.LocalEndpoint).Port}";
        tcp.Stop();
        using var listener = new HttpListener { Prefixes = { url + "/" } };
        listener.Start();
        var served = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync("""{"access_token":"jwt","expires_in":3600}"""u8.ToArray());
            ctx.Response.Close();
            return $"{ctx.Request.HttpMethod} {ctx.Request.Url!.AbsolutePath}";
        });
        ConfigService.SaveAndActivatePlatform("local", new PlatformConfig { MyAnythinkUrl = url });
        ProfileContext.Current = "work";

        var code = await new PlatformLoginCommand().ExecuteAsync(null!, new PlatformLoginSettings
        {
            Email = "ada@example.com",
            Password = "secret",
            OrgId = "99999",
        });

        code.Should().Be(0);
        (await served.WaitAsync(TimeSpan.FromSeconds(5))).Should().StartWith("POST ").And.EndWith("/auth/v1/token");
        var config = ConfigService.Load();
        config.DefaultProfile.Should().Be("work");
        config.Profiles.Keys.Should().BeEquivalentTo("active", "work");
        config.Profiles["work"].OrgId.Should().Be("99999");
        config.Profiles["work"].AccessToken.Should().Be("jwt");
    }

    [Fact]
    public void Logout_NamedProfile_LeavesActiveProfileIntact()
    {
        ConfigService.SaveProfile("work", new Profile { OrgId = "99999" });
        ProfileContext.Current = "work";

        new LogoutCommand().Execute(null!, new LogoutSettings()).Should().Be(0);

        var config = ConfigService.Load();
        config.DefaultProfile.Should().Be("active");
        config.Profiles.Should().ContainKey("active").And.NotContainKey("work");
    }

    [Fact]
    public void Logout_MissingProfile_LeavesActiveProfileIntact()
    {
        ProfileContext.Current = "missing";

        new LogoutCommand().Execute(null!, new LogoutSettings()).Should().Be(1);

        var config = ConfigService.Load();
        config.DefaultProfile.Should().Be("active");
        config.Profiles.Keys.Should().BeEquivalentTo("active");
    }

    [Fact]
    public void Logout_NoProfile_RemovesActiveProfile()
    {
        new LogoutCommand().Execute(null!, new LogoutSettings()).Should().Be(0);

        ConfigService.Load().Profiles.Should().BeEmpty();
    }

    [Fact]
    public async Task ApiKeysCreate_SaveAs_UsesSelectedClientsOrgAndUrl()
    {
        using var mock = new MockHttpMessageHandler();
        mock.ReplyWith(HttpMethod.Get, CommandRunner.Org + "/permissions",
            """[{"id":1,"name":"data:read"}]""");
        mock.ReplyWith(HttpMethod.Post, CommandRunner.Org + "/api-keys",
            """{"id":2,"name":"backup","key":"new-key","permissions":[{"id":1,"name":"data:read"}]}""");
        ClientContext.Current = CommandRunner.ClientFor(mock);

        var code = await new ApiKeysCreateCommand().ExecuteAsync(null!, new ApiKeyCreateSettings
        {
            Name = "backup",
            Permissions = "data:read",
            SaveAs = "saved",
            Yes = true,
        });

        code.Should().Be(0);
        var config = ConfigService.Load();
        config.DefaultProfile.Should().Be("active");
        var saved = config.Profiles["saved"];
        saved.OrgId.Should().Be("99999");
        saved.InstanceApiUrl.Should().Be("https://api.example.com");
        saved.ApiKey.Should().Be("new-key");
    }
}
