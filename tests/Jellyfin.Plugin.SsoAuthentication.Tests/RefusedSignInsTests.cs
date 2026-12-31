using System.Net;
using Jellyfin.Plugin.SsoAuthentication.Api;
using MediaBrowser.Controller.Events.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Jellyfin.Plugin.SsoAuthentication.Tests;

/// <summary>
/// How a refused sign-in is reported to Jellyfin. Which ones are is in the tests of each flow.
/// </summary>
public sealed class RefusedSignInsTests
{
    private const string Kind = "SSO (test): No allowed role";

    private readonly RefusalRecorder _refusals = new();
    private readonly DefaultHttpContext _context = new();

    public RefusedSignInsTests()
    {
        _context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.7");
    }

    [Fact]
    public async Task Everyone_the_provider_named_is_reported_every_time()
    {
        await _refusals.Reporter.Report(_context, Kind, "mallory");
        await _refusals.Reporter.Report(_context, Kind, "mallory");
        await _refusals.Reporter.Report(_context, Kind, "trudy");

        Assert.Equal(["mallory", "mallory", "trudy"], _refusals.Reported.Select(refusal => refusal.Username));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Refusals_without_a_name_are_reported_once_a_minute_for_each_kind(string? username)
    {
        await _refusals.Reporter.Report(_context, Kind, username);
        _refusals.Clock.Now += TimeSpan.FromSeconds(59);
        await _refusals.Reporter.Report(_context, Kind, username);
        _refusals.AssertOnly("(unknown)", Kind);

        await _refusals.Reporter.Report(_context, "SSO (other): No allowed role", username);
        _refusals.Clock.Now += TimeSpan.FromSeconds(1);
        await _refusals.Reporter.Report(_context, Kind, username);

        Assert.Equal([Kind, "SSO (other): No allowed role", Kind], _refusals.Reported.Select(refusal => refusal.App));
    }

    [Fact]
    public async Task An_ipv4_address_is_reported_as_one()
    {
        _context.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:192.0.2.7");

        await _refusals.Reporter.Report(_context, Kind);

        _refusals.AssertOnly("(unknown)", Kind);
    }

    [Fact]
    public async Task A_report_that_fails_is_logged_and_changes_nothing()
    {
        _refusals.Events.PublishAsync(Arg.Any<AuthenticationRequestEventArgs>())
            .Returns(Task.FromException(new InvalidOperationException("No database")));

        await new RefusedSignIns(_refusals.Events, _refusals.Log).Report(_context, Kind, "mallory");

        Assert.Equal((LogLevel.Error, "Could not report a refused sign-in to Jellyfin"), Assert.Single(_refusals.Log.Entries));
    }
}
