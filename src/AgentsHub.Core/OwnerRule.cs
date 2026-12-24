using System.Diagnostics.CodeAnalysis;
using AgentsHub.Storage;
using Grpc.Core;
using HotChocolate;

namespace AgentsHub.Core;

/// <summary>
///     The proof that the caller is the owner (D65, D112, D126): an elevated pipe caller, or on the site its signed-in
///     session, with a step-up grant where the action needs a fresh passkey. A transport offers only its own proof.
/// </summary>
public abstract record OwnerProof
{
    private OwnerProof()
    {
    }

    /// <summary>The pipe's caller; the owner when <see cref="ICallerIdentity.IsOwner" /> says so. A grant never counts here.</summary>
    [SuppressMessage("Design", "CA1034",
        Justification = "a closed set of proofs, named as OwnerProof.Pipe")]
    public sealed record Pipe(ServerCallContext Call) : OwnerProof;

    /// <summary>A step-up grant (<see cref="IStepUpGrants.Issue" />) of the sign-in session <paramref name="Session" />.</summary>
    [SuppressMessage("Design", "CA1034", Justification = "a closed set of proofs")]
    public sealed record StepUp(string Grant, string Session) : OwnerProof;

    /// <summary>
    ///     The site's signed-in session: enough for an owner write that needs no fresh passkey (resolving a back-flow
    ///     conflict,
    ///     keeping a similar pair apart), never for a step-up action.
    /// </summary>
    [SuppressMessage("Design", "CA1034", Justification = "a closed set of proofs")]
    public sealed record SignedIn(string Session) : OwnerProof;
}

/// <summary>The step-up action names (D112, D126); the server hands them to the client.</summary>
public static class OwnerActions
{
    public const string SwitchDirectory = "switch-directory";

    public const string SwitchBackDirectory = "switch-back-directory";

    public const string ImportDirectory = "import-directory";

    public const string MergeFacts = "merge-facts";
}

/// <summary>The owner rule of every owner-only write, for the pipe and the site alike.</summary>
public sealed class OwnerRule(ICallerIdentity caller, IStepUpGrants grants)
{
    /// <summary>The GraphQL error code of a step-up action without a usable grant.</summary>
    public const string StepUpRequired = "STEP_UP_REQUIRED";

    /// <summary>
    ///     An owner action that needs a fresh passkey on the site: the pipe's elevated owner, or a grant of this sign-in
    ///     session for
    ///     exactly <paramref name="action" /> on <paramref name="subject" />, used up here.
    /// </summary>
    /// <param name="does">What the owner does, for the pipe's refusal ("flips a memory directory").</param>
    /// <param name="siteDoes">The same in the site's words, for its step-up message ("switch a memory directory").</param>
    /// <param name="command">The CLI command the pipe's refusal names.</param>
    /// <exception cref="RefusedException">A pipe caller that is not the owner.</exception>
    /// <exception cref="GraphQLException">
    ///     <see cref="StepUpRequired" />: no grant, or one that does not match or is used or
    ///     expired.
    /// </exception>
    public void Require(OwnerProof proof, string action, string subject, string does, string command, string siteDoes)
    {
        ArgumentNullException.ThrowIfNull(proof);
        switch (proof)
        {
            case OwnerProof.Pipe pipe:
                RequirePipe(pipe, does, command);
                return;
            case OwnerProof.StepUp step
                when step.Session.Length > 0 && grants.Consume(step.Grant, action, subject, step.Session):
                return;
            default:
                throw StepUpNeeded(siteDoes);
        }
    }

    /// <summary>
    ///     <see cref="Require" /> without using the grant up, for a write that reveals something about its subject before it
    ///     acts.
    /// </summary>
    /// <exception cref="RefusedException">A pipe caller that is not the owner.</exception>
    /// <exception cref="GraphQLException">
    ///     <see cref="StepUpRequired" />: no grant, or one that does not match or is used or
    ///     expired.
    /// </exception>
    public void Check(OwnerProof proof, string action, string subject, string does, string command, string siteDoes)
    {
        ArgumentNullException.ThrowIfNull(proof);
        switch (proof)
        {
            case OwnerProof.Pipe pipe:
                RequirePipe(pipe, does, command);
                return;
            case OwnerProof.StepUp step
                when step.Session.Length > 0 && grants.Holds(step.Grant, action, subject, step.Session):
                return;
            default:
                throw StepUpNeeded(siteDoes);
        }
    }

    private static GraphQLException StepUpNeeded(string siteDoes)
    {
        return new GraphQLException(ErrorBuilder.New().SetMessage($"Confirm with your passkey to {siteDoes}.")
            .SetCode(StepUpRequired)
            .Build());
    }

    /// <summary>
    ///     An owner action that needs no fresh passkey on the site: the pipe's elevated owner, or the site's signed-in
    ///     session.
    /// </summary>
    /// <exception cref="RefusedException">A pipe caller that is not the owner, or no sign-in session.</exception>
    public void RequireOwner(OwnerProof proof, string does, string command)
    {
        ArgumentNullException.ThrowIfNull(proof);
        switch (proof)
        {
            case OwnerProof.Pipe pipe:
                RequirePipe(pipe, does, command);
                return;
            case OwnerProof.SignedIn { Session.Length: > 0 }:
                return;
            default:
                throw new RefusedException($"only the owner {does}: sign in to the site");
        }
    }

    /// <summary>A call open to every process of the owner's account, elevated or not; never the envelope or a grant.</summary>
    /// <exception cref="RefusedException">A pipe caller of another account.</exception>
    public void RequireOwnerUser(OwnerProof.Pipe pipe, string does)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        if (!caller.IsOwnerUser(pipe.Call))
            throw new RefusedException($"only a process of the owner's account {does}");
    }

    /// <summary>Refuses a pipe caller that is not an elevated session of the owner's account (D65).</summary>
    private void RequirePipe(OwnerProof.Pipe pipe, string does, string command)
    {
        if (!caller.IsOwner(pipe.Call))
            throw new RefusedException(
                $"only the owner {does}: run {command} from an elevated terminal of the owner's account");
    }
}