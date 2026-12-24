using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

public static class SiteVerbs
{
    public static Command Site(Bind bind)
    {
        var site = new Command("site", "The hub's web site");
        var enroll = new Command("enroll",
            "Print a one-time link that registers a passkey for the site, live 10 minutes; writes at once (owner only, an elevated terminal)");
        // never queued: a link printed later would be expired, or used by whoever reads the queue
        bind(enroll, false, async run =>
        {
            SiteEnrollReply reply;
            try
            {
                reply = await run.Memory.SiteEnrollAsync(new SiteEnrollRequest { Envelope = run.WriteEnvelope() },
                    run.Call);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable)
            {
                await run.Error
                    .WriteLineAsync(
                        "error: hub unavailable - start the hub and run aghub site enroll again; nothing was queued")
                    .ConfigureAwait(false);
                return Exit.Refused;
            }

            var url = $"http://localhost:{reply.SitePort.ToString(CultureInfo.InvariantCulture)}/enroll#{reply.Token}";
            return await run.PrintAsync(reply, () => OneTimeLink(url, reply.ExpiresUnixMs));
        });
        site.Subcommands.Add(enroll);
        site.Subcommands.Add(SigninLink(bind));
        return site;
    }

    /// <summary>
    ///     <c>site signin-link [--minutes N]</c>: a one-time link that opens a read-only site session for an agent; never
    ///     queued. The token is printed here only.
    /// </summary>
    private static Command SigninLink(Bind bind)
    {
        var command = new Command("signin-link",
            "Print a one-time link that opens a READ-ONLY site session for an agent; the link and its session both end --minutes from now (default 120, at most 480); writes at once (owner only, an elevated terminal)");
        var minutes = new Option<int>("--minutes")
        {
            Description = "Minutes from now until the link and the session it opens end, 1-480",
            DefaultValueFactory = _ => 120
        };
        minutes.UpTo(480);
        command.Options.Add(minutes);
        bind(command, false, async run =>
        {
            var asked = run.Value(minutes);
            SiteSigninLinkReply reply;
            try
            {
                reply = await run.Memory.SiteSigninLinkAsync(
                    new SiteSigninLinkRequest { Envelope = run.WriteEnvelope(), Minutes = asked }, run.Call);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable)
            {
                await run.Error
                    .WriteLineAsync(
                        "error: hub unavailable - start the hub and run aghub site signin-link again; nothing was queued")
                    .ConfigureAwait(false);
                return Exit.Refused;
            }

            var url =
                $"http://localhost:{reply.SitePort.ToString(CultureInfo.InvariantCulture)}/signin-link?token={reply.Token}";
            return await run.PrintAsync(reply, () => OneTimeLink(url, reply.ExpiresUnixMs,
                " The session it opens is read-only and ends at the same time."));
        });
        return command;
    }

    /// <summary>
    ///     The link alone on its line, not a TOON row: a person clicks or copies it in a terminal, which takes every
    ///     character that touches it.
    /// </summary>
    private static string OneTimeLink(string url, long expiresUnixMs, string more = "")
    {
        var until = DateTimeOffset.FromUnixTimeMilliseconds(expiresUnixMs).ToLocalTime()
            .ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        return $"{url}\nWorks once, until {until}.{more}\n";
    }
}