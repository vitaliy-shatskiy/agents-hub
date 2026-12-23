using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;
using AgentsHub.Formats;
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
            var expires = DateTimeOffset.FromUnixTimeMilliseconds(reply.ExpiresUnixMs).ToLocalTime()
                .ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            return await run.PrintAsync(reply,
                () => $"enroll{{url,expires}}: {Toon.Scalar(url)},{Toon.Scalar(expires)}\n");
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
        minutes.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > 480))
                r.AddError($"--minutes must be 1 to 480, not {n.ToString(CultureInfo.InvariantCulture)}");
        });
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
            var expires = DateTimeOffset.FromUnixTimeMilliseconds(reply.ExpiresUnixMs).ToLocalTime()
                .ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            return await run.PrintAsync(reply, () =>
                $"signinLink{{url,access,minutes,expires}}: {Toon.Scalar(url)},read-only,{reply.Minutes.ToString(CultureInfo.InvariantCulture)},{Toon.Scalar(expires)}\n");
        });
        return command;
    }
}