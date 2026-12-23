using System.Security.Claims;
using AgentsHub.Core;
using HotChocolate.Language;
using Microsoft.AspNetCore.Http;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><see cref="ReadOnlySession" /> fails closed where it cannot tell.</summary>
public sealed partial class ReadOnlySessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Now.AddMinutes(10);
    private static readonly DocumentNode Query = Utf8GraphQLParser.Parse("{ viewer { name } }");
    private static readonly DocumentNode Mutation = Utf8GraphQLParser.Parse("mutation { signOut }");

    private static ClaimsPrincipal ReadOnly(DateTimeOffset? until = null)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(ReadOnlySession.Claims("agent-1", until ?? End), "test"));
    }

    private static ClaimsPrincipal Owner()
    {
        return new ClaimsPrincipal(new ClaimsIdentity([new Claim("agentshub:site-session", "s1")], "test"));
    }

    // no document could be read: closed for the read-only session
    [Fact]
    public void RefusesOperation_NoDocument_ClosedForReadOnly()
    {
        Assert.True(ReadOnlySession.RefusesOperation(ReadOnly(), null));
        Assert.False(ReadOnlySession.RefusesOperation(Owner(), null));
        Assert.False(ReadOnlySession.RefusesOperation(null, null));
    }

    [Fact]
    public void RefusesOperation_ByOperationKind()
    {
        Assert.False(ReadOnlySession.RefusesOperation(ReadOnly(), Query));
        Assert.False(ReadOnlySession.RefusesOperation(ReadOnly(),
            Utf8GraphQLParser.Parse("subscription { changes(afterSeq: 0) { seq } }")));
        Assert.True(ReadOnlySession.RefusesOperation(ReadOnly(), Mutation));
        Assert.True(ReadOnlySession.RefusesOperation(ReadOnly(),
            Utf8GraphQLParser.Parse("query A { viewer { name } } mutation B { signOut }")));
        Assert.False(ReadOnlySession.RefusesOperation(Owner(), Mutation));
    }

    // the HTTP rule: the session's own end, the end the hub stores (null = signed out or unknown), then the method
    [Fact]
    public void Refuses_ByEnd_StoredSession_AndMethod()
    {
        var user = ReadOnly();
        Assert.Null(ReadOnlySession.Refuses(user, "POST", new PathString("/graphql"), Now, End));
        Assert.Null(ReadOnlySession.Refuses(user, "GET", new PathString("/tasks"), Now,
            null)); // a page: static files, no data
        Assert.Equal(401, ReadOnlySession.Refuses(user, "POST", new PathString("/graphql"), Now, null));
        Assert.Equal(401, ReadOnlySession.Refuses(user, "GET", new PathString("/graphql"), Now, Now));
        Assert.Equal(401, ReadOnlySession.Refuses(ReadOnly(Now), "POST", new PathString("/graphql"), Now, End));
        Assert.Equal(401, ReadOnlySession.Refuses(user, "POST", new PathString("/auth/signout"), Now, null));
        Assert.Equal(403, ReadOnlySession.Refuses(user, "POST", new PathString("/auth/passkeys/options"), Now, End));
        Assert.Equal(403, ReadOnlySession.Refuses(user, "DELETE", new PathString("/anything"), Now, End));
        Assert.Null(ReadOnlySession.Refuses(user, "POST", new PathString("/auth/signout"), Now, End));
        Assert.Null(ReadOnlySession.Refuses(Owner(), "POST", new PathString("/auth/passkeys/options"), Now, null));
    }
}
