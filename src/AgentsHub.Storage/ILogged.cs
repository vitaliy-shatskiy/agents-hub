namespace AgentsHub.Storage;

/// <summary>An entity whose every change is written to <c>log_Change</c>; never hard-deleted.</summary>
public interface ILogged
{
    long Id { get; }

    /// <summary>Set by the change-log interceptor (1 on create, +1 on update); configure it as the concurrency token.</summary>
    long Revision { get; set; }
}

public interface IProjectScoped
{
    long ProjectId { get; }
}

public interface IOrgScoped
{
    long OrgId { get; }
}

/// <summary>The <c>Entity</c> name written to <c>log_Change</c> for this class.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LogEntityAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}