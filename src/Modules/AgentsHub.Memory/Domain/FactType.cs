namespace AgentsHub.Memory.Domain;

/// <summary>A fact's type, from its card's <c>metadata.type</c> (D99); stored as its name.</summary>
public enum FactType
{
    User,
    Feedback,
    Project,
    Reference
}