using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Authentication;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SsoAuthentication.Api;

/// <summary>
/// Tells Jellyfin about each sign-in this plugin refuses, with the event Jellyfin itself raises for
/// a wrong password. So they are in the dashboard's activity, and reach whatever else listens, such
/// as the Webhook plugin's Authentication Failure.
/// </summary>
/// <remarks>
/// Successful sign-ins need nothing of the kind: Jellyfin raises that event when it opens the session.
/// </remarks>
public class RefusedSignIns
{
    /// <summary>
    /// The username of a sign-in that ended before the provider said whose it was. What the request
    /// claims is not used: anyone can claim anything.
    /// </summary>
    internal const string Unknown = "(unknown)";

    /// <summary>
    /// How long one kind of refusal without a name stays quiet once reported. Anyone can cause
    /// those, as often as they like, and each is kept in Jellyfin's database.
    /// </summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private readonly IEventManager _events;
    private readonly ILogger<RefusedSignIns> _logger;
    private readonly TimeProvider _clock;

    // One for each kind, of which there are a few for each provider.
    private readonly Dictionary<string, DateTimeOffset> _reported = new();
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RefusedSignIns"/> class.
    /// </summary>
    /// <param name="events">Instance of the <see cref="IEventManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{RefusedSignIns}"/> interface.</param>
    /// <param name="clock">The time, or null for the system's.</param>
    public RefusedSignIns(IEventManager events, ILogger<RefusedSignIns> logger, TimeProvider clock = null)
    {
        _events = events;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>
    /// Reports a refused sign-in.
    /// </summary>
    /// <param name="context">The request that was refused.</param>
    /// <param name="what">Which sign-in it was, and why it was refused. Nothing from the request belongs in it.</param>
    /// <param name="username">Who the provider says is signing in, or null if it has not.</param>
    /// <returns>A task that ends when everyone who listens has been told.</returns>
    public async Task Report(HttpContext context, string what, string username = null)
    {
        if (string.IsNullOrEmpty(username) && !IsDue(what))
        {
            return;
        }

        try
        {
            // The event has no field for a reason. The app is the one that is shown and not known.
            await _events.PublishAsync(new AuthenticationRequestEventArgs(new AuthenticationRequest
            {
                Username = string.IsNullOrEmpty(username) ? Unknown : username,
                App = what,
                RemoteEndPoint = context.GetNormalizedRemoteIP().ToString()
            })).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The answer to whoever is signing in stays what it was.
            _logger.LogError(e, "Could not report a refused sign-in to Jellyfin");
        }
    }

    private bool IsDue(string what)
    {
        var now = _clock.GetUtcNow();
        lock (_lock)
        {
            if (_reported.TryGetValue(what, out var last) && now - last < Quiet)
            {
                return false;
            }

            _reported[what] = now;
            return true;
        }
    }
}
