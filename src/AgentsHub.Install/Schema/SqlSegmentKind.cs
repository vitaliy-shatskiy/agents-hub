namespace AgentsHub.Install.Schema;

public enum SqlSegmentKind
{
    /// <summary>SQL outside quotes and comments.</summary>
    Code,

    /// <summary>A string literal, <c>'...'</c>.</summary>
    Literal,

    /// <summary>A quoted name, <c>"..."</c>, <c>`...`</c> or <c>[...]</c>.</summary>
    Name,

    /// <summary>A comment, <c>--</c> to the line's end or <c>/* ... */</c>.</summary>
    Comment,
}
