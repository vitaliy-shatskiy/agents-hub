using System.Security.Claims;
using AgentsHub.Core;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class ReadOnlySessionTests
{
    // a site request with no signed-in user is refused; the hub's own use of the executor passes
    [Fact]
    public void RefusesRequest_OverTheSiteWithNoSignedInUser_Closed()
    {
        Assert.True(ReadOnlySession.RefusesRequest([null, null], true, Query));
        Assert.True(ReadOnlySession.RefusesRequest([new ClaimsPrincipal(new ClaimsIdentity())], true, Query));
        Assert.False(ReadOnlySession.RefusesRequest([null, null], false, Mutation));
        Assert.False(ReadOnlySession.RefusesRequest([Owner()], true, Mutation));
        Assert.False(ReadOnlySession.RefusesRequest([null, Owner()], true, Query));
    }

    // either principal being read-only refuses the write
    [Fact]
    public void RefusesRequest_AnyReadOnlyPrincipal_RefusesTheWrite()
    {
        Assert.True(ReadOnlySession.RefusesRequest([Owner(), ReadOnly()], true, Mutation));
        Assert.True(ReadOnlySession.RefusesRequest([ReadOnly(), null], true, Mutation));
        Assert.True(ReadOnlySession.RefusesRequest([null, ReadOnly()], true, null));
        Assert.False(ReadOnlySession.RefusesRequest([null, ReadOnly()], true, Query));
    }
}
